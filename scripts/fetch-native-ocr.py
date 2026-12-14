#!/usr/bin/env python3
"""Install exactly the versioned OCR weights used both by QA and native packaging."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import re
import tempfile
import time
from urllib.request import urlopen

ROOT = Path(__file__).resolve().parents[1]
LOCK = ROOT / "models/tessdata-fast.lock.json"


def fingerprint(path):
    digest = hashlib.sha256()
    size = 0
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(65536), b""):
            size += len(chunk)
            digest.update(chunk)
    return size, digest.hexdigest()


def install(destination, size, expected, open_source):
    if destination.is_file() and destination.stat().st_size == size:
        if fingerprint(destination) == (size, expected):
            return
    temp = None
    try:
        digest = hashlib.sha256()
        read = 0
        with tempfile.NamedTemporaryFile(dir=destination.parent, prefix="ocr-", suffix=".partial", delete=False) as out:
            temp = Path(out.name)
            with open_source() as source:
                while chunk := source.read(65536):
                    read += len(chunk)
                    if read > size:
                        raise ValueError("unexpected OCR file length")
                    out.write(chunk)
                    digest.update(chunk)
        if (read, digest.hexdigest()) != (size, expected):
            raise ValueError("unexpected OCR file SHA-256 or length")
        temp.replace(destination)
        temp = None
    finally:
        if temp is not None:
            temp.unlink(missing_ok=True)


def smoke():
    genuine = b"known OCR test bytes"
    digest = hashlib.sha256(genuine).hexdigest()
    with tempfile.TemporaryDirectory() as temp:
        target = Path(temp) / "ocr-fixture"
        target.write_bytes(b"existing unusable download")
        for data in (genuine[:-1], genuine + b"x", b"x" * len(genuine)):
            try:
                install(target, len(genuine), digest, lambda: io.BytesIO(data))
            except ValueError:
                pass
            else:
                raise AssertionError("corrupt file was accepted")
            assert target.read_bytes() == b"existing unusable download"
            assert list(target.parent.iterdir()) == [target]
        install(target, len(genuine), digest, lambda: io.BytesIO(genuine))
        assert target.read_bytes() == genuine

        def unexpected_download():
            raise AssertionError("verified file should not be downloaded again")

        install(target, len(genuine), digest, unexpected_download)
    print("Native OCR integrity test passed: invalid sizes and hashes refused, valid cached asset retained.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--destination", type=Path, default=ROOT / "models/tessdata")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    if args.self_test:
        smoke()
        return
    lock = json.loads(LOCK.read_text(encoding="utf-8"))
    if lock["repository"] != "tesseract-ocr/tessdata_fast" or not re.fullmatch("[0-9a-f]{40}", lock["revision"]):
        raise ValueError("unexpected OCR repository or revision")
    if fingerprint(ROOT / lock["licenseFile"])[1] != lock["licenseSha256"]:
        raise ValueError("bundled OCR model license differs from the known upstream bytes")
    args.destination.mkdir(parents=True, exist_ok=True)
    if set(lock["files"]) != {"ben.traineddata", "eng.traineddata"}:
        raise ValueError("unexpected OCR model filenames")
    for name, info in lock["files"].items():
        url = f'https://raw.githubusercontent.com/{lock["repository"]}/{lock["revision"]}/{name}'
        for attempt in range(3):
            try:
                install(args.destination / name, info["bytes"], info["sha256"], lambda: urlopen(url, timeout=40))
                print(f'Ready: {name} ({info["bytes"]} bytes; SHA-256 verified)')
                break
            except (OSError, ValueError):
                if attempt == 2:
                    raise
                time.sleep(2 ** attempt)


if __name__ == "__main__":
    main()
