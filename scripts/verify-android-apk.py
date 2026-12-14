#!/usr/bin/env python3
"""Verify essential Cam Lab release APK contents and signature (not a device test)."""
import argparse
import subprocess
import zipfile
from pathlib import Path

EXPECTED_PACKAGE = "com.camlab.studio"
REQUIRED_ABIS = ("arm64-v8a", "armeabi-v7a")


def verify(apk: Path, build_tools: Path) -> None:
    with zipfile.ZipFile(apk) as archive:
        broken = archive.testzip()
        if broken:
            raise SystemExit(f"APK: corrupt ZIP member {broken}")
        names = set(archive.namelist())
        if "classes.dex" not in names or "AndroidManifest.xml" not in names:
            raise SystemExit("APK: app code or manifest missing")
        for lang in ("ben", "eng"):
            asset = f"assets/tessdata/{lang}.traineddata"
            if asset not in names or archive.getinfo(asset).file_size < 500_000:
                raise SystemExit(f"APK: offline OCR model {lang} missing or truncated")
        for abi in REQUIRED_ABIS:
            if not any(name.startswith(f"lib/{abi}/") and name.endswith(".so") for name in names):
                raise SystemExit(f"APK: native runtime for {abi} missing")
    badging = subprocess.check_output([build_tools / "aapt2", "dump", "badging", apk], text=True)
    if f"package: name='{EXPECTED_PACKAGE}'" not in badging:
        raise SystemExit(f"APK: expected application ID {EXPECTED_PACKAGE}")
    if "launchable-activity: name=" not in badging:
        raise SystemExit("APK: no launchable activity")
    subprocess.run([build_tools / "apksigner", "verify", "--min-sdk-version", "24", apk], check=True)
    print("APK verified: application ID, launch activity, signature, ARM runtimes and Bengali/English OCR assets.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    parser.add_argument("build_tools", type=Path)
    args = parser.parse_args()
    verify(args.apk, args.build_tools)
