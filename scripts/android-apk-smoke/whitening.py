"""Synthetic visual and persistence witnesses for the real offline Android editor."""
import hashlib
import io
import json
import re
import subprocess
import tempfile
import uuid
from pathlib import Path

from PIL import Image

from smoke import PKG, Smoke, page_is_one, require

W, H = 320, 420
POINTS = {
    "shadow_paper": (.15, .43), "light_paper": (.81, .40),
    "ink": (.45, .51), "red_stamp": (.74, .72),
}


def fixture():
    # Regions are large enough for JPEG/screen antialiasing; shaded paper has no
    # outside desk edge. Page contains dark ink and a saturated stamp, no real data.
    stream = (b".83 .83 .83 rg 0 0 320 420 re f\n"
              b".627 .627 .627 rg 0 0 175 420 re f\n"
              b".10 .10 .10 rg 45 201 220 9 re f 45 240 154 4 re f\n"
              b".68 .09 .13 rg 218 101 46 36 re f\n"
              b"BT /F1 20 Tf 42 339 Td (Offline editor QA) Tj ET\n")
    objects = [
        b"<< /Type /Catalog /Pages 2 0 R >>",
        b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 320 420] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
        b"<< /Length " + str(len(stream)).encode() + b" >>\nstream\n" + stream + b"endstream",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
    ]
    data = b"%PDF-1.4\n"
    offsets = []
    for i, obj in enumerate(objects, 1):
        offsets.append(len(data))
        data += str(i).encode() + b" 0 obj\n" + obj + b"\nendobj\n"
    xref = len(data)
    data += b"xref\n0 6\n0000000000 65535 f \n"
    data += b"".join(f"{start:010} 00000 n \n".encode() for start in offsets)
    return data + f"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n".encode()


def sample(image, bounds):
    x0, y0, x1, y1 = bounds
    scale = min((x1 - x0) / W, (y1 - y0) / H)
    x0 = (x0 + x1 - W * scale) / 2
    y0 = (y0 + y1 - H * scale) / 2
    data = image.load()
    result = {}
    for name, (fx, fy) in POINTS.items():
        x, y = round(x0 + fx * W * scale), round(y0 + fy * H * scale)
        values = [data[a, b] for a in range(x - 2, x + 3) for b in range(y - 2, y + 3)]
        result[name] = tuple(sorted(v[c] for v in values)[12] for c in range(3))
    return result


def original(values):
    return all(151 <= c <= 168 for c in values["shadow_paper"]) and all(
        200 <= c <= 221 for c in values["light_paper"])


def white(values):
    stamp = values["red_stamp"]
    return (min(values["shadow_paper"]) >= 220 and min(values["light_paper"]) >= 230
            and max(values["ink"]) <= 58 and stamp[0] >= 128
            and stamp[0] - max(stamp[1:]) >= 90)


def brightness_qa_class(base=Smoke):
    class WhiteningSmoke(base):
        def read(self, *args):
            try:
                return subprocess.check_output([*self.cmd, "exec-out", *args], timeout=20)
            except subprocess.CalledProcessError as exc:
                raise RuntimeError(f"Could not read QA witness ({exc.returncode})") from exc

        def paper(self, test, label):
            def snapshot():
                root = self.ui()
                node = self.find(root, "iv_doc_preview")
                save = self.find(root, "btn_doc_save_store")
                cnt = self.find(root, "tv_doc_count")
                if node is None or save is None or save.get("enabled") != "true":
                    return None
                caption = self.find(root, "tv_doc_editor_caption")
                compact_single = caption is not None and caption.get("text", "").endswith("১/১")
                if (cnt is None or not page_is_one(cnt.get("text", ""))) and not compact_single:
                    return None
                pos = re.fullmatch(r"\[(\d+),(\d+)\]\[(\d+),(\d+)\]", node.get("bounds", ""))
                require(pos is not None, "Editor preview has no valid coordinates")
                bounds = tuple(map(int, pos.groups()))
                require(bounds[2]-bounds[0] >= 180 and bounds[3]-bounds[1] >= 160, f"Editor preview is too small: {bounds}")
                with Image.open(io.BytesIO(self.read("screencap", "-p"))) as raw:
                    img = raw.convert("RGB")
                measured = sample(img, bounds)
                if test(measured):
                    return {"preview_bounds": bounds, **measured}
                raise RuntimeError(f"{label} not present: {measured}")
            return self.wait(label, snapshot, 35)

        def saved(self, title):
            index = json.loads(self.read("run-as", PKG, "cat", "files/camlab_docs.json"))
            docs = index["docs"]
            require(len(docs) == 1 and docs[0]["title"] == title, "Unexpected library title/count")
            record = docs[0]
            require(len(record["pages"]) == 1 and re.fullmatch(r"doc_\d+_[0-9a-f]{6}", record["id"]),
                    "Unsafe document path or wrong page count")
            name = record["pages"][0]
            require(re.fullmatch(r"p_0_[0-9a-f-]+\.jpg", name), "Unexpected app JPEG path")
            path = f"files/docs/{record['id']}/{name}"
            count = self.shell("run-as", PKG, "stat", "-c", "%s", path)
            require(count.isdecimal() and 0 < int(count) < 8 * 1024 * 1024, "Unexpected saved page byte count")
            with Image.open(io.BytesIO(self.read("run-as", PKG, "cat", path))) as img:
                require(img.format == "JPEG" and abs(img.width / img.height - W / H) < .02, "Wrong saved page geometry")
                result = sample(img.convert("RGB"), (0, 0, img.width, img.height))
            require(white(result), f"Saved JPEG lost whitening/text/stamp: {result}")
            return result

        def execute(self, apk, _synthetic):
            self.shell("wm", "size", "720x960")
            self.shell("wm", "density", "320")
            try:
                self.shell("cmd", "connectivity", "airplane-mode", "enable")
                self.shell("svc", "wifi", "disable")
                self.shell("svc", "data", "disable")
                self.wait("no active connection", self.offline, 35)
                self.run("logcat", "-b", "all", "-c")
                require("Success" in self.run("install", apk, timeout=90).splitlines(), "APK install failed")
                self.installed = True
                self.start()
                name = "CamLab-Whitening-QA-" + uuid.uuid4().hex[:10] + ".pdf"
                self.fixture_remote = "/sdcard/Download/" + name
                original_bytes = fixture()
                with tempfile.TemporaryDirectory() as local:
                    local_path = Path(local) / name
                    local_path.write_bytes(original_bytes)
                    self.shell("mkdir", "-p", "/sdcard/Download")
                    self.run("push", local_path, self.fixture_remote)
                self.action("qa_pdf_import")
                self.select_fixture(name)
                screen = self.appear("iv_doc_preview", "tv_doc_title", "btn_doc_filters")
                title = self.find(screen, "tv_doc_title").get("text", "")
                require(bool(title), "Imported editor title missing")
                self.action("btn_doc_filters")
                self.action("btn_filter_orig")
                before = self.paper(original, "original grey paper after tapping No filter")
                self.action("btn_filter_magic")
                bright = self.paper(white, "paper whitening while ink and stamp remain")
                self.action("btn_filter_orig")
                again = self.paper(original, "No filter restores original on current editor session")
                require(again == before, f"Original did not restore exactly on screen: {again} != {before}")
                self.action("btn_filter_magic")
                self.paper(white, "paper whitening reapplied before save")
                editing = self.ui()
                require(self.find(editing, "btn_doc_add_page") is None, "Short single-page tray should leave preview room")
                self.action("btn_doc_filters")
                self.appear("btn_doc_add_page", "btn_doc_grid_toggle", "tv_doc_count")
                self.paper(white, "closing filters restores the page tray without reverting the edit")
                self.action("btn_doc_save_store")
                saved = self.wait("whitened page JPEG committed", lambda: self.saved(title), 35)
                self.action("btn_doc_back")
                self.home()
                self.shell("am", "force-stop", PKG)
                self.start()
                def entry():
                    current = self.ui()
                    node = self.find(current, text=title)
                    return (current, node) if node is not None else None
                screen, node = self.wait("saved title visible after offline process restart", entry)
                self.tap_node(screen, node)
                reopened = self.paper(white, "saved whitened paper reopened after restart")
                source_copy = self.read("cat", self.fixture_remote)
                require(source_copy == original_bytes, "Source Downloads PDF was changed")
                require(self.offline(), "Offline state was lost")
                self.inspect_health()
                evidence = {"before": before, "whitened": bright, "saved": saved, "reopened": reopened,
                            "source_sha256": hashlib.sha256(source_copy).hexdigest(), "viewport_override_dp": [360, 480]}
                (self.evidence / "whitening.json").write_text(json.dumps(evidence, indent=2))
                print(json.dumps(evidence), flush=True)
                self.results.append("360×480 dp offline editor: visible No filter / White Paper / Save; paper lightened, ink and red stamp preserved, original preview restored, whitened JPEG saved and reopened, input PDF unchanged")
            finally:
                self.shell("wm", "size", "reset", check=False)
                self.shell("wm", "density", "reset", check=False)

    return WhiteningSmoke
