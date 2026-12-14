#!/bin/sh
set -eu
cd "$(dirname "$0")/../../.."
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
javac -d "$tmp" android/app/src/main/java/com/camlab/studio/LegacyBackupWriter.java \
    android/tests/host/LegacyBackupWriterSmoke.java
archive="$(java -cp "$tmp" com.camlab.studio.LegacyBackupWriterSmoke "$tmp")"
python3 - "$archive" <<'PY'
import base64, json, sys
from pathlib import Path
path = Path(sys.argv[1])
root = json.loads(path.read_text(encoding="utf-8"))
assert (root["version"], root["app"], root["exportedAt"], root["folders"]) == (1, "camlab", 123, ["কাগজ"])
[doc] = root["docs"]
assert doc["id"] == "doc_1" and doc["title"] == "বাংলা ‘কপি’"
assert doc["locked"] and doc["trashed"] and doc["folder"] == root["folders"][0]
assert doc["pages"] == ["first.jpg", "second.jpg"]
assert [base64.b64decode(p, validate=True) for p in doc["pageDataB64"]] == [
    (path.parent.parent / "inputs" / filename).read_bytes() for filename in doc["pages"]]
print("Legacy v1 backup: ordered exact bytes, Bengali metadata, no partial output, existing archive preserved")
PY
