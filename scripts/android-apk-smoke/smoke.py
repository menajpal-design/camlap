#!/usr/bin/env python3
"""Cold APK/UI smoke for a freshly booted disposable Android emulator only."""
import argparse
from pathlib import Path
import os
import re
import subprocess
import tempfile
import time
import uuid
import zipfile
import xml.etree.ElementTree as ET

PKG = "com.camlab.studio"
ACT = f"{PKG}/.MainActivity"
DOCS = {"com.google.android.documentsui", "com.android.documentsui"}
BANG_DIGITS = str.maketrans("০১২৩৪৫৬৭৮৯", "0123456789")


def require(condition, reason):
    if not condition:
        raise RuntimeError(reason)


# Expected bundled native engine pieces at baseline. Presence cannot prove initialization.
X86_JNI = {
    "libc++_shared.so", "libjpeg.so", "libleptonica.so", "libtesseract.so",
    "libonnxruntime.so", "libonnxruntime4j_jni.so", "libopencv_java4.so",
    "libface_detector_v2_jni.so", "libimage_processing_util_jni.so", "libmlkit_google_ocr_pipeline.so",
    "libxeno_native.so", "libbarhopper_v3.so",
}


def verify_x86_jni(apk):
    with zipfile.ZipFile(apk) as archive:
        for name in sorted(X86_JNI):
            entry = f"lib/x86_64/{name}"
            require(entry in archive.namelist(), f"Required x86_64 native component missing: {name}")
            with archive.open(entry) as stream:
                elf = stream.read(20)
            require(len(elf) == 20 and elf[:6] == b"\x7fELF\x02\x01" and
                    int.from_bytes(elf[18:20], "little") == 62,
                    f"Incorrect ELF architecture at {entry}")
    return sorted(X86_JNI)


def page_is_one(text):
    return re.fullmatch(r"\s*1\s*/\s*1\s*", text.translate(BANG_DIGITS)) is not None


def center(bounds):
    coords = re.fullmatch(r"\[(\d+),(\d+)\]\[(\d+),(\d+)\]", bounds)
    if coords is None:
        return None
    left, top, right, bottom = map(int, coords.groups())
    return ((left+right)//2, (top+bottom)//2) if right > left and bottom > top else None


def crash_event(log):
    pkg = re.escape(PKG)
    for line in log.splitlines():
        if re.search(rf"(?:Process:\s*|ANR in\s*|>>>\s*){pkg}(?=[:\s,>]|$)", line):
            return line
        if re.search(r"\bam_(?:crash|anr|native_crash)\s*:", line) and re.search(
                rf"(?:^|[\[,\s]){pkg}(?=[:,\s\]]|$)", line):
            return line
    return None


def pdf_fixture():
    """Small, valid, searchable single page; no links, apps, forms or private data."""
    stream = b"BT /F1 22 Tf 32 240 Td (Cam Lab offline QA fixture) Tj ET\n"
    objs = [
        b"<< /Type /Catalog /Pages 2 0 R >>",
        b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 320 260] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        b"<< /Length " + str(len(stream)).encode() + b" >>\nstream\n" + stream + b"endstream",
    ]
    output = b"%PDF-1.4\n"
    offsets = []
    for idx, obj in enumerate(objs, 1):
        offsets.append(len(output))
        output += f"{idx} 0 obj\n".encode() + obj + b"\nendobj\n"
    xref = len(output)
    output += b"xref\n0 6\n0000000000 65535 f \n"
    output += b"".join(f"{offset:010d} 00000 n \n".encode() for offset in offsets)
    output += f"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n".encode()
    return output


class Smoke:
    def __init__(self, serial, adb, evidence):
        self.cmd = [str(adb), "-s", serial]
        self.evidence = evidence
        self.remote = "/data/local/tmp/camlab-smoke-" + uuid.uuid4().hex + ".xml"
        self.installed = False
        self.fixture_remote = None
        self.last = None
        self.results = []

    def run(self, *argv, timeout=15, check=True):
        result = subprocess.run([*self.cmd, *map(str, argv)], capture_output=True,
                                text=True, timeout=timeout)
        if check and result.returncode:
            safe_cmd = " ".join(map(str, argv[:3]))
            raise RuntimeError(f"ADB {safe_cmd} failed ({result.returncode}): {result.stderr.strip()}")
        return result.stdout.strip()

    def shell(self, *args, **kwargs):
        return self.run("shell", *args, **kwargs)

    def guard(self, serial, emulator):
        require(re.fullmatch(r"emulator-\d+", serial), "Requires an emulator serial")
        require(os.access("/dev/kvm", os.R_OK | os.W_OK), "KVM inaccessible")
        subprocess.run([str(emulator), "-accel-check"], check=True, timeout=10, capture_output=True)
        require(self.shell("getprop", "ro.kernel.qemu") == "1", "Not an Android emulator")
        require(self.shell("getprop", "ro.build.version.sdk") == "35", "Require Android API 35")
        require(self.shell("getprop", "ro.product.cpu.abi") == "x86_64", "Require x86_64")
        require(self.shell("getprop", "sys.boot_completed") == "1", "Emulator not booted")
        existing = self.shell("pm", "list", "packages", "-u", PKG)
        require("package:" + PKG not in existing.splitlines(), "Cam Lab already present; do not alter it")

    def offline(self):
        connectivity = self.shell("dumpsys", "connectivity")
        return (self.shell("settings", "get", "global", "airplane_mode_on") == "1" and
                re.search(r"(?m)^\s*Active default network:\s*none\s*$", connectivity) is not None)

    def wait(self, description, callback, seconds=30):
        end = time.monotonic() + seconds
        last_error = ""
        while time.monotonic() < end:
            try:
                answer = callback()
                if answer:
                    return answer
            except (ET.ParseError, subprocess.TimeoutExpired, RuntimeError) as error:
                last_error = str(error)
            time.sleep(.4)
        raise RuntimeError(f"Timed out: {description}" + (f" ({last_error})" if last_error else ""))

    def ui(self):
        # Remove prior XML so a timed-out or failed dump cannot give a stale passing hierarchy.
        self.shell("rm", "-f", self.remote)
        status = self.shell("uiautomator", "dump", self.remote, timeout=12)
        require("ERROR" not in status.upper(), status)
        value = self.run("exec-out", "cat", self.remote)
        self.last = ET.fromstring(value)
        return self.last

    @staticmethod
    def find(root, id=None, pkg=PKG, text=None):
        for node in root.iter("node"):
            if pkg and node.get("package") != pkg:
                continue
            if id and node.get("resource-id") != f"{pkg}:id/{id}":
                continue
            if text is not None and node.get("text") != text:
                continue
            if center(node.get("bounds", "")):
                return node
        return None

    def active(self, root, *ids):
        return all(self.find(root, id) is not None for id in ids)

    def appear(self, *ids):
        def ready():
            root = self.ui()
            return root if self.active(root, *ids) else None
        return self.wait("/".join(ids), ready)

    def tap_node(self, root, selected):
        require(selected is not None, "No named control")
        parents = {child: parent for parent in root.iter() for child in parent}
        tap = selected
        while tap is not None and tap.get("clickable") != "true":
            tap = parents.get(tap)
        require(tap is not None and tap.get("enabled") == "true" and
                tap.get("package") == selected.get("package"), "Named control not clickable/enabled")
        point = center(tap.get("bounds", ""))
        require(point is not None, "Named control has invalid bounds")
        self.shell("input", "tap", *point)

    def action(self, id):
        root = self.appear(id)
        self.tap_node(root, self.find(root, id))

    def home(self):
        def visible():
            root = self.ui()
            brand = any(n.get("package") == PKG and
                        ((n.get("text", "").casefold() == "cam lab") or
                         (n.get("content-desc", "").casefold() == "camlab")) for n in root.iter("node"))
            return root if brand and self.active(root, "btn_nav_home", "btn_nav_files", "btn_nav_tools",
                                                "qa_pdf_import") else None
        return self.wait("Cam Lab brand and Home quick controls", visible)

    def picker(self):
        def visible():
            root = self.ui()
            return root if any(n.get("package") in DOCS for n in root.iter("node")) else None
        return self.wait("Android DocumentsUI picker", visible)

    def select_fixture(self, fixture):
        def locate(root, name):
            for package in sorted(DOCS):
                node = self.find(root, pkg=package, text=name)
                if node is not None:
                    return node
            return None

        root = self.picker()
        found = locate(root, fixture)
        if found is None:
            # Android DocumentsUI commonly labels the drawer through an accessibility description.
            # This fallback is explicit for the supported en-US emulator image.
            drawer = next((n for n in root.iter("node") if n.get("package") in DOCS and
                           n.get("content-desc") in {"Show roots", "Open navigation drawer"}), None)
            self.tap_node(root, drawer)
            def downloads():
                current = self.ui()
                node = locate(current, "Downloads")
                return (current, node) if node is not None else None
            root, target = self.wait("Downloads root (en-US emulator)", downloads)
            self.tap_node(root, target)
            def shown():
                current = self.ui()
                node = locate(current, fixture)
                return (current, node) if node is not None else None
            root, found = self.wait("exact synthetic PDF filename", shown)
        self.tap_node(root, found)

    def start(self):
        output = self.shell("am", "start", "-W", "-a", "android.intent.action.MAIN",
                            "-c", "android.intent.category.LAUNCHER", "-n", ACT, timeout=35)
        require(re.search(r"(?mi)^Status:\s*ok\s*$", output), output)
        self.home()
        pid = self.shell("pidof", PKG)
        require(re.fullmatch(r"\d+(?:\s+\d+)*", pid), "Cam Lab process missing on its Home screen")
        return pid

    def inspect_health(self):
        log = self.run("logcat", "-d", "-b", "crash", "-b", "events", "-b", "system", "-v", "brief", timeout=20)
        fault = crash_event(log)
        require(fault is None, f"Cam Lab crash/ANR logged: {fault}")
        # Final app health is asserted alongside ownership of its rendered hierarchy.
        require(bool(self.shell("pidof", PKG, check=False)), "Cam Lab no longer running")

    def execute(self, apk, synthetic):
        self.shell("cmd", "connectivity", "airplane-mode", "enable")
        self.shell("svc", "wifi", "disable")
        self.shell("svc", "data", "disable")
        self.wait("airplane enabled, no active default network", self.offline, 35)
        self.run("logcat", "-b", "all", "-c")
        result = self.run("install", apk, timeout=90)
        require("Success" in result.splitlines(), "APK install did not report Success")
        self.installed = True
        self.shell("am", "force-stop", PKG)
        first_pid = self.start()
        self.results.append("offline real APK cold launch: branded Home and owned controls visible")

        self.action("btn_nav_files")
        self.appear("tv_files_active_title", "btn_nav_home")
        self.action("btn_nav_tools")
        self.appear("tools_groups_container", "btn_nav_home")
        self.action("btn_nav_home")
        self.home()
        self.results.append("Files and Tools nav work and return to Home")

        if synthetic:
            fixture = "CamLab-QA-" + uuid.uuid4().hex[:10] + ".pdf"
            self.fixture_remote = "/sdcard/Download/" + fixture
            with tempfile.TemporaryDirectory() as local:
                file = Path(local) / fixture
                file.write_bytes(pdf_fixture())
                self.shell("mkdir", "-p", "/sdcard/Download")
                self.run("push", file, self.fixture_remote)
        self.action("qa_pdf_import")
        self.picker()
        title = None
        if synthetic:
            self.select_fixture(fixture)
            def loaded():
                root = self.ui()
                count = self.find(root, "tv_doc_count")
                return root if count is not None and page_is_one(count.get("text", "")) and self.active(
                    root, "iv_doc_preview", "btn_doc_back", "tv_doc_title", "btn_doc_save_store") else None
            root = self.wait("one-page imported PDF editor", loaded, 45)
            title = self.find(root, "tv_doc_title").get("text", "")
            require(bool(title.strip()), "No title for imported document")
        else:
            self.shell("input", "keyevent", "KEYCODE_BACK")
            self.appear("btn_doc_back", "btn_doc_autocrop", "btn_doc_rotate", "tv_doc_empty")
        self.action("btn_doc_back")
        self.home()
        self.results.append("real PDF picker -> editor -> named Back passage" +
                            (" with one imported synthetic page" if synthetic else " (picker canceled)"))

        self.shell("am", "force-stop", PKG)
        self.wait("first app process stopped", lambda: not self.shell("pidof", PKG, check=False))
        self.start()
        self.results.append(f"force-stop and second offline Home launch (first PID {first_pid})")
        if title:
            def persisted():
                screen = self.ui()
                node = self.find(screen, text=title)
                return (screen, node) if node is not None else None
            root, entry = self.wait("saved synthetic document by title after process restart", persisted)
            self.tap_node(root, entry)
            self.wait("saved document reopened with same one page", loaded)
            self.action("btn_doc_back")
            self.home()
            self.results.append("synthetic import saved by editor Back and reopens after cold launch")
        require(self.offline(), "Offline state lost during smoke")
        self.inspect_health()
        self.results.append("no Cam Lab crash/ANR evidence in sampled buffers")

    def cleanup(self):
        try:
            if self.last is not None:
                (self.evidence / "last-ui.xml").write_text(ET.tostring(self.last, encoding="unicode"), encoding="utf-8")
            (self.evidence / "steps.txt").write_text("\n".join(self.results) + "\n", encoding="utf-8")
            # Logs are local disposable emulator evidence, never uploaded automatically.
            logs = self.run("logcat", "-d", "-b", "crash", "-b", "events", "-v", "brief", timeout=15, check=False)
            (self.evidence / "crash-events.txt").write_text(logs, encoding="utf-8")
        finally:
            self.shell("rm", "-f", self.remote, check=False)
            if self.fixture_remote:
                self.shell("rm", "-f", self.fixture_remote, check=False)
            if self.installed:
                self.run("uninstall", PKG)


def self_test():
    require(center("[2,4][12,24]") == (7,14), "Bounds parse")
    require(center("[0,0][0,4]") is None, "Hidden bounds accepted")
    require(page_is_one("১/১") and page_is_one("1 / 1") and not page_is_one("0/0"), "Page count locales")
    for bad in ("E AndroidRuntime: Process: com.camlab.studio, PID: 232",
                "E ActivityManager: ANR in com.camlab.studio",
                "I am_anr: [0,901,com.camlab.studio,not responding]",
                "F DEBUG: >>> com.camlab.studio <<<"):
        require(crash_event(bad), "Crash marker missed")
    require(not crash_event("E AndroidRuntime: Process: com.camlab.studio.other, PID: 232"), "Other package matched")
    data = pdf_fixture()
    start = int(re.search(rb"startxref\n(\d+)", data)[1])
    rows = data[start:].splitlines()[3:8]
    require(len(rows) == 5 and all(data[int(row[:10]):].startswith(f"{i} 0 obj".encode())
                                   for i, row in enumerate(rows, 1)), "Synthetic PDF offsets")
    print("Smoke selector, locale, crash parser and synthetic PDF self-test passed")


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--self-test", action="store_true")
    p.add_argument("--disposable-emulator", action="store_true")
    p.add_argument("--serial")
    p.add_argument("--apk", type=Path)
    p.add_argument("--evidence", type=Path)
    scenario = p.add_mutually_exclusive_group()
    scenario.add_argument("--synthetic-import", action="store_true")
    scenario.add_argument("--whitening", action="store_true")
    args = p.parse_args()
    if args.self_test:
        self_test()
        return
    require(args.disposable_emulator and args.serial and args.apk and args.evidence,
            "Specify --disposable-emulator, --serial, --apk and a new --evidence directory")
    require(args.apk.is_file(), "Supply a regular APK file")
    sdk = os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT")
    require(sdk, "Set official ANDROID_HOME or ANDROID_SDK_ROOT")
    adb = Path(sdk) / "platform-tools/adb"
    emulator = Path(sdk) / "emulator/emulator"
    aapt = Path(sdk) / "build-tools/36.0.0/aapt2"
    require(adb.is_file() and emulator.is_file() and aapt.is_file(), "Official SDK adb/emulator/aapt2 unavailable")
    badging = subprocess.check_output([str(aapt), "dump", "badging", str(args.apk.resolve())],
                                     text=True, timeout=15)
    require(re.search(r"(?m)^package: name='com\.camlab\.studio'", badging)
            and re.search(r"(?m)^launchable-activity: name='com\.camlab\.studio\.MainActivity'", badging),
            "APK is not the regular Cam Lab application/launcher")
    native = re.search(r"(?m)^native-code:\s*(.+)$", badging)
    require(native is not None and "'x86_64'" in native[1],
            "APK lacks direct x86_64 native code: use the isolated QA debug ABI override; no translation assumed")
    libraries = verify_x86_jni(args.apk)
    print("APK verified x86_64 JNI entries: " + ", ".join(libraries), flush=True)
    test_class = Smoke
    if args.whitening:
        from whitening import brightness_qa_class
        test_class = brightness_qa_class(Smoke)
    test = test_class(args.serial, adb, args.evidence)
    test.guard(args.serial, emulator)
    args.evidence.mkdir(parents=True, exist_ok=False)
    try:
        test.execute(args.apk.resolve(), args.synthetic_import)
    finally:
        test.cleanup()
    print("PASS: " + "; ".join(test.results))


if __name__ == "__main__":
    main()
