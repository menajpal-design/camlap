#!/usr/bin/env python3
"""Verify essential Cam Lab release APK contents and signature (not a device test)."""
import argparse
import hashlib
import json
import subprocess
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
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
        lock = json.loads((ROOT / "models/tessdata-fast.lock.json").read_text(encoding="utf-8"))
        for name, asset_lock in lock["files"].items():
            asset = f"assets/tessdata/{name}"
            if asset not in names or archive.getinfo(asset).file_size != asset_lock["bytes"]:
                raise SystemExit(f"APK: offline OCR model {name} has unexpected length")
            if hashlib.sha256(archive.read(asset)).hexdigest() != asset_lock["sha256"]:
                raise SystemExit(f"APK: offline OCR model {name} differs from its lock")
        license_name = "assets/" + lock["licenseFile"].removeprefix("models/")
        if license_name not in names or hashlib.sha256(archive.read(license_name)).hexdigest() != lock["licenseSha256"]:
            raise SystemExit("APK: exact upstream license for the offline OCR pack missing")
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
