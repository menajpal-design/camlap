#!/usr/bin/env python3
"""Real Passport Studio -> create document -> independent saved-image check."""
import hashlib
from pathlib import Path
import random
import re
import sys
import time
import tempfile

from PIL import Image, ImageStat
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "android-apk-smoke"))
import smoke as base

PKG, DOCS, require = base.PKG, base.DOCS, base.require
EXPORT = "btn_pp_save_single"
TITLE = "একক ছবি সেভ"
READY = "ফাইল প্রস্তুত"
FILENAME = re.compile(r"camlab_Passport_[0-9]+\.(png|jpg)\Z")


def fixture(path):
    # No face, no personal data. Separate color bands prove this is not a blank
    # image or new background. Bounded noise makes lossless PNG exceed 1 KiB.
    r = random.Random(146198)
    pixels = []
    for y in range(720):
        for x in range(540):
            a, b, c = (r.randrange(65) for _ in range(3))
            pixels.append((155+a, 25+b, 22+c) if y < 360 else (24+a, 32+b, 154+c))
    im = Image.new("RGB", (540, 720))
    im.putdata(pixels)
    im.save(path)


def inspect_image(path, fmt, dpi, w, h, cap, exact):
    count = path.stat().st_size
    require(1024 < count <= cap * 1024 and count == exact, "Disk bytes differ from measured/capped bytes")
    with Image.open(path) as im:
        require(im.format == fmt and im.size == (w, h), "Wrong encoded format or dimensions")
        require(Image.MIME.get(im.format) == ("image/png" if fmt == "PNG" else "image/jpeg"),
                "Wrong decoded MIME")
        stored_dpi = im.info.get("dpi")
        require(stored_dpi and all(abs(v-dpi) < .03 for v in stored_dpi), "Missing/wrong real image density")
        im.load()
        for y, dominant, other in ((h//4, 0, 2), (3*h//4, 2, 0)):
            rgb = im.convert("RGB")
            means = ImageStat.Stat(rgb.crop((w//4, y-5, 3*w//4, y+5))).mean
            require(means[dominant] - means[other] > 70, "Original synthetic color bands not preserved")
    return count


class Passport(base.Smoke):
    def node(self, text, pkg=PKG):
        def match():
            root = self.ui()
            n = self.find(root, pkg=pkg, text=text)
            return (root, n) if n is not None else None
        return self.wait(text, match)

    def click_text(self, text, pkg=PKG):
        root, n = self.node(text, pkg)
        self.tap_node(root, n)

    def seek(self, id, forward=True):
        for _ in range(13):
            root = self.ui()
            node = self.find(root, id)
            if node is not None:
                return root, node
            scroll = next((n for n in root.iter("node") if n.get("package") == PKG
                           and n.get("class") == "android.widget.ScrollView"), None)
            require(scroll is not None, "Passport scroll area not visible")
            box = tuple(map(int, re.findall(r"\d+", scroll.get("bounds", ""))))
            require(len(box) == 4 and box[3]-box[1] > 100, "Unexpected Passport viewport")
            x = box[0] + (box[2]-box[0])//8
            top, bottom = box[1] + (box[3]-box[1])//5, box[3] - (box[3]-box[1])//5
            self.shell("input", "swipe", x, bottom if forward else top, x, top if forward else bottom, 430)
        raise RuntimeError("Passport control not found by bounded scroll: " + id)

    def enabled_export(self):
        self.seek(EXPORT)
        def ready():
            root = self.ui()
            node = self.find(root, EXPORT)
            return (root, node) if node is not None and node.get("enabled") == "true" else None
        return self.wait("enabled single export (native portrait analyzed and rendered)", ready, 60)

    def import_photo(self, name):
        self.action("btn_pp_gallery")
        picker = self.wait("Android image picker", lambda: self._external_picker())
        pkg, root = picker
        if pkg not in DOCS:
            # API35 can redirect GET_CONTENT to the system Photo Picker. Browse
            # through its overflow to the real Downloads DocumentsProvider.
            browse = self.find(root, pkg=pkg, text="Browse")
            if browse is None:
                overflow = next((n for n in root.iter("node") if n.get("package") == pkg
                                 and n.get("content-desc") in {"More options", "Show more options"}), None)
                self.tap_node(root, overflow)
                root, browse = self.node("Browse", pkg)
            self.tap_node(root, browse)
        self.select_fixture(name)

    def _external_picker(self):
        root = self.ui()
        for pkg in (*sorted(DOCS), "com.google.android.providers.media.module",
                    "com.android.providers.media.module"):
            if any(n.get("package") == pkg and base.center(n.get("bounds", "")) for n in root.iter("node")):
                return pkg, root
        return None

    def type_field(self, node, value):
        self.shell("input", "tap", *base.center(node.get("bounds", "")))
        old = node.get("text", "")
        if old.isdecimal():
            self.shell("input", "keyevent", "KEYCODE_MOVE_END", *("KEYCODE_DEL",)*len(old))
        self.shell("input", "text", str(value))

    def configure(self, fmt, dpi, cap):
        root, node = self.enabled_export()
        self.tap_node(root, node)
        root, _ = self.node(TITLE)
        if fmt == "JPEG":
            spinner = next((n for n in root.iter("node") if n.get("package") == PKG
                            and n.get("content-desc") == "ছবির ফরম্যাট"), None)
            self.tap_node(root, spinner)
            self.click_text("JPEG")
        # Change KiB first to avoid the focus/keyboard moving the second field.
        for index, value in ((1, cap), (0, dpi)):
            root, _ = self.node(TITLE)
            edits = [n for n in root.iter("node") if n.get("package") == PKG
                     and n.get("class") == "android.widget.EditText" and base.center(n.get("bounds", ""))]
            require(len(edits) == 2, "Expected DPI then KiB fields")
            self.type_field(edits[index], value)
            if re.search(r"mInputShown=true|mIsInputViewShown=true", self.shell("dumpsys", "input_method")):
                self.shell("input", "keyevent", "KEYCODE_BACK")
        root, _ = self.node(TITLE)
        values = [n.get("text", "") for n in root.iter("node")
                  if n.get("package") == PKG and n.get("class") == "android.widget.EditText"]
        require(values == [str(dpi), str(cap)], "DPI/cap entry not verified: " + repr(values))
        self.click_text("পরীক্ষা করুন")

    def downloads(self):
        return self.shell("ls", "-1", "/sdcard/Download").splitlines()

    def reject_cap(self):
        before = self.downloads()
        self.configure("PNG", 300, 1)
        # Do not depend on Toast rendering in UIAutomator. The tested input
        # previously produced a >1 KiB PNG at exactly the same DPI and framing.
        until = time.monotonic() + 7
        recovered = False
        while time.monotonic() < until:
            root = self.ui()
            require(not any(n.get("package") in DOCS for n in root.iter("node"))
                    and self.find(root, text=READY) is None, "Unsatisfiable PNG cap reached a destination/result")
            save = self.find(root, EXPORT)
            recovered |= save is not None and save.get("enabled") == "true"
        require(recovered and before == self.downloads(), "Cap refusal did not recover or changed storage")

    def save(self, fmt, dpi, cap):
        self.configure(fmt, dpi, cap)
        root, _ = self.node(READY)
        details = next((n.get("text", "") for n in root.iter("node")
                        if n.get("package") == PKG and n.get("text", "").startswith(fmt + " · ")), "")
        result = re.fullmatch(rf"{fmt} · (\d+) × (\d+) px · {dpi} DPI\s+([\d,]+) bytes \([\d.]+ KiB\)", details)
        require(result is not None, "Missing measured output details")
        w, h, exact = int(result[1]), int(result[2]), int(result[3].replace(",", ""))
        require((w, h) == (int(dpi*1.48+.5), int(dpi*1.98+.5)), "Wrong fixed-preset pixel dimensions")
        self.click_text("ফাইল সেভ করুন")
        root = self.picker()
        drawer = next((n for n in root.iter("node") if n.get("package") in DOCS
                       and n.get("content-desc") in {"Show roots", "Open navigation drawer"}), None)
        if drawer is not None:
            self.tap_node(root, drawer)
            def downloads_entry():
                listing = self.ui()
                for pkg in sorted(DOCS):
                    node = self.find(listing, pkg=pkg, text="Downloads")
                    if node is not None:
                        return listing, node
                return None
            listing, node = self.wait("SAF Downloads destination", downloads_entry)
            self.tap_node(listing, node)
            root = self.picker()
        named = [n.get("text", "") for n in root.iter("node") if n.get("package") in DOCS
                 and n.get("class") == "android.widget.EditText" and FILENAME.fullmatch(n.get("text", ""))]
        require(len(named) == 1 and named[0].endswith(".png" if fmt == "PNG" else ".jpg"),
                "SAF filename/extension does not match format")
        filename = named[0]
        self.saved.append(filename)
        save = next((n for n in root.iter("node") if n.get("package") in DOCS
                     and (n.get("resource-id","").endswith(":id/action_menu_save")
                          or n.get("text","").casefold() == "save")), None)
        self.tap_node(root, save)
        dest = "/sdcard/Download/" + filename
        self.wait("new SAF file in Downloads with verified bytes",
                  lambda: self.shell("stat", "-c", "%s", dest, check=False) == str(exact), 45)
        self.enabled_export()
        local = self.evidence / filename
        self.run("pull", dest, local)
        count = inspect_image(local, fmt, dpi, w, h, cap, exact)
        self.results.append(f"{fmt} saved and decoded: {w}x{h}, {dpi} DPI, {count} bytes <= {cap} KiB")

    def last_size(self):
        s = self.shell("run-as", PKG, "ls", "shared_prefs/id_photo_size.xml", check=False)
        if not s:
            return None
        data = self.run("exec-out", "run-as", PKG, "cat", "shared_prefs/id_photo_size.xml")
        require(data.startswith("<?xml") and "<map" in data, "Invalid Last Size preference read")
        return data

    def execute(self, apk, _):
        self.saved = []
        self.shell("cmd", "connectivity", "airplane-mode", "enable")
        self.shell("svc", "wifi", "disable")
        self.shell("svc", "data", "disable")
        self.wait("no active default network", self.offline, 35)
        self.run("logcat", "-b", "all", "-c")
        installed = self.run("install", apk, timeout=90)
        require("Success" in installed.splitlines(), "Diagnostic APK install failed")
        self.installed = True
        self.start()
        file = self.evidence / "CamLab-QA-color-bands.png"
        fixture(file)
        sha = hashlib.sha256(file.read_bytes()).hexdigest()
        self.fixture_remote = "/sdcard/Download/" + file.name
        self.shell("mkdir", "-p", "/sdcard/Download")
        self.run("push", file, self.fixture_remote)
        self.action("qa_id_photo")
        self.appear("btn_pp_gallery", "btn_pp_back")
        self.import_photo(file.name)
        root, node = self.seek("btn_pp_four_a4")
        self.tap_node(root, node)
        root, summary = self.seek("tv_sheet_summary")
        before = summary.get("text", "")
        require("297" in before and "210" in before, "Expected A4 landscape summary")
        preference = self.last_size()
        self.save("PNG", 300, 2048)
        self.reject_cap()
        self.results.append("unsatisfiable 1 KiB PNG: no result or DocumentsUI; controls restored")
        self.save("JPEG", 150, 128)
        _, summary = self.seek("tv_sheet_summary", forward=False)
        require(summary.get("text", "") == before and self.last_size() == preference,
                "A4 settings or Last Size changed")
        after = self.shell("sha256sum", self.fixture_remote).split()
        require(after and after[0] == sha, "Synthetic source changed")
        require(self.offline(), "Lost enforced offline state")
        self.inspect_health()
        self.results.append("source SHA, A4 summary and Last Size preference unchanged; offline/no crash")

    def cleanup(self):
        for name in getattr(self, "saved", []):
            self.shell("rm", "-f", "/sdcard/Download/" + name, check=False)
        super().cleanup()


if __name__ == "__main__":
    if sys.argv[1:] == ["--self-test"]:
        base.self_test()
        with tempfile.TemporaryDirectory() as d:
            p = Path(d) / "bands.png"
            fixture(p)
            for fmt, dpi in (("PNG", 300), ("JPEG", 150)):
                w, h = int(dpi*1.48+.5), int(dpi*1.98+.5)
                with Image.open(p) as source:
                    output = Path(d) / ("output." + fmt.lower())
                    source.resize((w, h)).save(output, format=fmt, dpi=(dpi, dpi))
                exact = output.stat().st_size
                inspect_image(output, fmt, dpi, w, h, 2048, exact)
                for bad_dpi, cap, bad_bytes in ((dpi+1, 2048, exact), (dpi, 1, exact),
                                                (dpi, 2048, exact+1)):
                    try:
                        inspect_image(output, fmt, bad_dpi, w, h, cap, bad_bytes)
                    except RuntimeError:
                        pass
                    else:
                        raise AssertionError("Artifact validator failed closed-check")
        print("Synthetic artifact validator accepts correct files and rejects DPI, cap and byte mismatches")
    else:
        base.Smoke = Passport
        base.main()
