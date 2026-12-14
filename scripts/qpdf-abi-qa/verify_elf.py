"""Static verifier for the diagnostic ABI marker, not an Android runtime test."""
import re
import subprocess
import sys

SONAME = "libcamlab_qpdf_abi_qa.so"
MARKER = "Java_com_camlab_diagnostics_QpdfAbiMarker_versionMarker"
NDK_SYSTEM = {"libc.so", "libm.so", "libdl.so", "libz.so", "liblog.so"}
MACHINE = {"arm64-v8a": "AArch64", "x86_64": "Advanced Micro Devices X86-64"}


def verify(abi, header, dynamic, program, symbols):
    def need(condition, why):
        if not condition:
            raise ValueError(why)

    need(re.search(r"^\s*Class:\s+ELF64\s*$", header, re.M), "Not ELF64")
    machine = re.search(r"^\s*Machine:\s+(.+)$", header, re.M)
    need(machine and machine[1].strip() == MACHINE[abi], "Unexpected ELF machine")
    sonames = re.findall(r"\(SONAME\).*?\[([^]]+)\]", dynamic)
    need(sonames == [SONAME], "Unexpected SONAME")
    deps = set(re.findall(r"\(NEEDED\).*?\[([^]]+)\]", dynamic))
    need("libc.so" in deps and deps <= NDK_SYSTEM, f"Non-allowlisted libraries: {sorted(deps)}")
    need(not re.search(r"\((?:RPATH|RUNPATH|TEXTREL)\)", dynamic), "RPATH, RUNPATH or text relocations")
    loads = []
    for line in program.splitlines():
        parts = line.split()
        if not parts or parts[0] != "LOAD":
            continue
        offset, vaddr, align = int(parts[1], 16), int(parts[2], 16), int(parts[-1], 16)
        need(align >= 16384 and align & (align - 1) == 0 and (vaddr - offset) % align == 0,
             f"LOAD segment is not 16 KiB compatible: {line}")
        loads.append(align)
    need(bool(loads), "No ELF LOAD segments")
    exported = set(re.findall(r"^([A-Za-z_]\w*)\s+[TW]\s", symbols, re.M))
    need(exported == {MARKER}, f"Unexpected exported code symbols: {sorted(exported)}")
    return deps, loads


def self_test():
    header = " Class: ELF64\n Machine: AArch64\n"
    dyn = f" (SONAME) [{SONAME}]\n (NEEDED) [libc.so]\n (NEEDED) [libz.so]\n"
    prog = "LOAD 0x004000 0x008000 0x008000 0x000300 0x000300 R E 0x4000"
    syms = f"{MARKER} T 8000 4\n"
    verify("arm64-v8a", header, dyn, prog, syms)
    verify("x86_64", header.replace("AArch64", MACHINE["x86_64"]), dyn, prog, syms)
    for args in [
        ("x86_64", header, dyn, prog, syms),
        ("arm64-v8a", header, dyn.replace(SONAME, "wrong.so"), prog, syms),
        ("arm64-v8a", header, dyn + " (NEEDED) [libcurl.so]\n", prog, syms),
        ("arm64-v8a", header, dyn + " (NEEDED) [libc.so.6]\n", prog, syms),
        ("arm64-v8a", header, dyn + " (RUNPATH) [/tmp]\n", prog, syms),
        ("arm64-v8a", header, dyn, prog.replace("0x4000", "0x1000"), syms),
        ("arm64-v8a", header, dyn, prog.replace("0x008000", "0x008004"), syms),
        ("arm64-v8a", header, dyn, prog, syms + "OpenPdf T 9000 24\n"),
    ]:
        try:
            verify(*args)
        except ValueError:
            continue
        raise AssertionError("Unsafe synthetic ELF metadata accepted")
    print("ABI verifier self-test passed")


def main():
    if sys.argv[1:] == ["--self-test"]:
        self_test()
        return
    abi, readelf, nm, so = sys.argv[1:]
    def metadata(tool, *args):
        return subprocess.check_output([tool, *args, so], text=True, timeout=10)
    deps, align = verify(abi, metadata(readelf, "-h"), metadata(readelf, "-d"),
                         metadata(readelf, "-lW"), metadata(nm, "-D", "--defined-only", "--format=posix"))
    print(f"{abi}: {SONAME}, allowed DT_NEEDED={sorted(deps)}, LOAD alignments={align}, sole exported code marker={MARKER}")


if __name__ == "__main__":
    main()
