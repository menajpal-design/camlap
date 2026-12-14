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
MEDIA_PICKERS = {"com.google.android.providers.media.module", "com.android.providers.media.module",
                 "com.google.android.providers.media", "com.android.providers.media"}
MEDIA_IMAGES = "content://media/external/images/media"
FIXTURE = "CamLab-QA-color-bands.png"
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


def photo_nodes(root, package):
    """API35 legacy icon_thumbnail or modern accessibility Media item."""
    visible = [n for n in root.iter("node") if n.get("package") == package
               and base.center(n.get("bounds", ""))]
    legacy = [n for n in visible if n.get("resource-id") == package + ":id/icon_thumbnail"]
    if legacy:
        return legacy
    return [n for n in visible if
            re.fullmatch(r"(?:Media item|Photo|Image)((?::|,)?\s.*)?", n.get("content-desc", ""),
                         re.IGNORECASE)]


def documents_action(root, predicate):
    """Resolve exact DocumentsUI labels/IDs to unique enabled, same-package actions."""
    parents = {child: parent for parent in root.iter() for child in parent}
    matches = set()
    for node in root.iter("node"):
        pkg = node.get("package")
        if pkg not in DOCS or not predicate(node) or not base.center(node.get("bounds", "")):
            continue
        # Never fall through a disabled control, into a different package or
        # up to an entire window. A wrapper and its text may match one action.
        current = node
        for _ in range(4):
            if current is None or current.get("package") != pkg or current.get("enabled") != "true":
                break
            if current.get("clickable") == "true":
                if base.center(current.get("bounds", "")):
                    matches.add(current)
                break
            current = parents.get(current)
    require(len(matches) <= 1, "Ambiguous enabled DocumentsUI action")
    return next(iter(matches), None)


def exact_label(node, text):
    return node.get("text") == text or node.get("content-desc") == text


def saf_footer(root, filename):
    """Only a DocumentsUI window showing this exact fresh filename may save."""
    visible = [n for n in root.iter("node") if n.get("package") in DOCS
               and base.center(n.get("bounds", ""))]
    entries = [n for n in visible if n.get("class") == "android.widget.EditText"
               and n.get("text") == filename]
    info = [f"exact-filename-visible={len(entries) == 1}"]
    # AOSP SaveFragment uses android.R.id.button1, not the toolbar menu.
    # Allow that framework ID only on a Button in the same DocumentsUI package
    # as the verified exact-name EditText, never in a different dialog/package.
    if len(entries) != 1:
        return None, info
    package = entries[0].get("package")
    info.append(f"filename-focused={entries[0].get('focused') == 'true'}")
    def stable(node):
        resource = node.get("resource-id", "")
        return (node.get("package") == package and
                (resource in {f"{package}:id/action_menu_save", f"{package}:id/button_save",
                              f"{package}:id/save_button"}
                 or (resource == "android:id/button1" and node.get("class") == "android.widget.Button")))
    def label(node):
        return node.get("package") == package and any(
            node.get(k, "").casefold() == "save" for k in ("text", "content-desc"))
    for node in [n for n in visible if stable(n) or label(n) or n.get("class") == "android.widget.Button"][:8]:
        rid = node.get("resource-id", "")
        if not re.fullmatch(r"[A-Za-z0-9_.]+:id/[A-Za-z0-9_]{1,70}", rid):
            rid = "<no-id>"
        info.append(f"{rid} enabled={node.get('enabled') == 'true'} "
                    f"clickable={node.get('clickable') == 'true'} save-label={label(node)}")
    action = documents_action(root, stable)
    if action is None:
        action = documents_action(root, label)
    return action, info


def spinner_popup_point(root):
    """A native Spinner ListView owns enables/row item clicks, not text1."""
    def bounds(n):
        return tuple(map(int, re.findall(r"\d+", n.get("bounds", ""))))
    targets = []
    for popup in root.iter("node"):
        if (popup.get("package") != PKG or popup.get("class") != "android.widget.ListView"
                or popup.get("enabled") != "true" or not base.center(popup.get("bounds", ""))):
            continue
        rows = [n for n in popup.iter("node") if n.get("package") == PKG
                and n.get("resource-id") == "android:id/text1" and n.get("enabled") == "true"
                and base.center(n.get("bounds", ""))]
        # Do not tap any generic JPEG text or unrelated list. The app's actual
        # format spinner has exactly these two rows, in this fixed order.
        if [n.get("text") for n in rows] != ["PNG", "JPEG"]:
            continue
        box, row = bounds(popup), bounds(rows[1])
        if (len(box) == len(row) == 4 and box[0] <= row[0] < row[2] <= box[2]
                and box[1] <= row[1] < row[3] <= box[3]):
            targets.append(base.center(rows[1].get("bounds", "")))
    require(len(targets) <= 1, "Ambiguous native format dropdown")
    return targets[0] if targets else None


def jpeg_selected(root):
    spinners = [n for n in root.iter("node") if n.get("package") == PKG
                and n.get("content-desc") == "ছবির ফরম্যাট" and base.center(n.get("bounds", ""))]
    return len(spinners) == 1 and any(n.get("package") == PKG and n.get("text") == "JPEG"
                                       for n in spinners[0].iter("node"))


def picker_outline(root):
    allowed = DOCS | MEDIA_PICKERS | {PKG, "com.android.systemui", "android"}
    safe_text = {"Photos", "Albums", "Browse", "Downloads", "Save", "More options",
                 "Media item", "Photo", "Image", "No photos or videos", "No photos",
                 TITLE, READY, "PNG", "JPEG", "পরীক্ষা করুন", "ফাইল সেভ করুন", FIXTURE}
    lines = []
    if root is None:
        return lines
    for n in root.iter("node"):
        package = n.get("package", "")
        if package not in allowed or not base.center(n.get("bounds", "")):
            continue
        resource = n.get("resource-id", "")
        if not re.fullmatch(r"[A-Za-z0-9_.]+:id/[A-Za-z0-9_]{1,70}", resource):
            resource = ""
        values = [n.get(x, "") for x in ("text", "content-desc")]
        shown = [v for v in values if v in safe_text]
        if resource or shown:
            lines.append(f"{package} {resource} {' / '.join(shown)}")
        if len(lines) >= 30:
            break
    return lines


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

    def publish_fixture(self):
        # No resolver flags or app bypass. Request Android's ordinary scan of
        # this synthetic file; wait for the sole image to be actually indexed.
        path = "/storage/emulated/0/Download/" + FIXTURE
        require(self.fixture_remote == "/sdcard/Download/" + FIXTURE, "Unexpected scan path")
        self.shell("am", "broadcast", "-a", "android.intent.action.MEDIA_SCANNER_SCAN_FILE",
                   "-d", "file://" + path)
        def indexed():
            listing = self.shell("content", "query", "--uri", MEDIA_IMAGES, "--projection",
                                 "_id:_display_name:mime_type:is_pending:relative_path")
            rows = [line for line in listing.splitlines() if line.startswith("Row: ")]
            require(len(rows) <= 1, "Refuse image picker when other indexed photos exist")
            if len(rows) != 1:
                return None
            row = rows[0]
            require(f"_display_name={FIXTURE}," in row and "mime_type=image/png," in row
                    and "is_pending=0," in row and "relative_path=Download/" in row,
                    "Indexed image is not the exact published synthetic fixture")
            return True
        self.wait("MediaStore published sole synthetic PNG in Download/", indexed, 40)
        self.results.append("MediaStore indexed exactly the synthetic PNG")

    def import_photo(self, name):
        self.action("btn_pp_gallery")
        def external_picker():
            root = self.ui()
            for pkg in (*sorted(DOCS), *sorted(MEDIA_PICKERS)):
                if any(n.get("package") == pkg and base.center(n.get("bounds", ""))
                       for n in root.iter("node")):
                    return pkg, root
            return None

        pkg, _ = self.wait("Android image picker", external_picker)
        if pkg in DOCS:
            root = self.picker()
            if documents_action(root, lambda n: exact_label(n, name)) is None:
                root = self.open_downloads(root)
            def fixture_action():
                current = self.ui()
                node = documents_action(current, lambda n: exact_label(n, name))
                return (current, node) if node is not None else None
            root, selected = self.wait("actionable row for exact synthetic filename", fixture_action)
            self.tap_node(root, selected)
        else:
            # GET_CONTENT is commonly routed to Photo Picker on API35.
            # Select the sole previously verified MediaStore image from Photos;
            # do not assume any Browse overflow menu exists.
            def only_photo():
                root = self.ui()
                thumbs = photo_nodes(root, pkg)
                require(len(thumbs) <= 1, "Ambiguous Photo Picker thumbnail")
                return (root, thumbs[0]) if thumbs else None
            root, image = self.wait("sole synthetic Photo Picker thumbnail", only_photo, 40)
            self.tap_node(root, image)
        self.appear("btn_pp_gallery", "btn_pp_back")
        self.results.append("real app Gallery -> Android image picker -> selected sole fixture")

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
            point = self.wait("exact PNG/JPEG native Spinner popup rows",
                              lambda: spinner_popup_point(self.ui()))
            self.shell("input", "tap", *point)
            self.wait("format spinner collapsed with JPEG selected", lambda: jpeg_selected(self.ui()))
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

    def open_downloads(self, root, creating=False):
        # CREATE_DOCUMENT often starts in Downloads with our single source
        # visible. Do not open its row or the drawer in that case; Save below
        # must still create the named artifact in the physical Download folder.
        if creating and any(n.get("package") in DOCS and n.get("resource-id", "") == "android:id/title"
                            and exact_label(n, FIXTURE) for n in root.iter("node")) and any(
                n.get("package") in DOCS and n.get("class") == "android.widget.EditText"
                and FILENAME.fullmatch(n.get("text", "")) for n in root.iter("node")):
            return root
        drawer = documents_action(root, lambda n: n.get("content-desc") in
                                  {"Show roots", "Open navigation drawer"})
        if drawer is None:
            return root
        self.tap_node(root, drawer)
        def downloads_entry():
            listing = self.ui()
            node = documents_action(listing, lambda n: exact_label(n, "Downloads"))
            return (listing, node) if node is not None else None
        listing, node = self.wait("enabled SAF Downloads destination row", downloads_entry)
        self.tap_node(listing, node)
        return self.picker()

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
        root = self.open_downloads(self.picker(), creating=True)
        named = [n.get("text", "") for n in root.iter("node") if n.get("package") in DOCS
                 and n.get("class") == "android.widget.EditText" and FILENAME.fullmatch(n.get("text", ""))]
        require(len(named) == 1 and named[0].endswith(".png" if fmt == "PNG" else ".jpg"),
                "SAF filename/extension does not match format")
        filename = named[0]
        self.saved.append(filename)
        self.saf_footer_info = ["waiting for provider footer"]
        ime_handled = False
        def save_action():
            nonlocal ime_handled
            current = self.ui()
            node, self.saf_footer_info = saf_footer(current, filename)
            if node is not None:
                return current, node
            # A soft keyboard can cover the footer. BACK is allowed only with
            # the exact focused filename and Android reporting a shown IME.
            if not ime_handled and "filename-focused=True" in self.saf_footer_info:
                if re.search(r"mInputShown=true|mIsInputViewShown=true", self.shell("dumpsys", "input_method")):
                    self.shell("input", "keyevent", "KEYCODE_BACK")
                    ime_handled = True
            return None
        root, save = self.wait("enabled SAF Save with exact generated filename", save_action)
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
        file = self.evidence / FIXTURE
        fixture(file)
        sha = hashlib.sha256(file.read_bytes()).hexdigest()
        self.fixture_remote = "/sdcard/Download/" + file.name
        self.shell("mkdir", "-p", "/sdcard/Download")
        self.run("push", file, self.fixture_remote)
        self.publish_fixture()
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
        # Emit only allowlisted labels and bounded resource IDs on failed runs;
        # do not echo timestamps, filenames, raw dumps or screen images.
        if sys.exc_info()[0] is not None:
            print("Completed QA gates: " + "; ".join(self.results), file=sys.stderr, flush=True)
            if hasattr(self, "saf_footer_info"):
                print("SAF footer flags: " + "; ".join(self.saf_footer_info), file=sys.stderr, flush=True)
            print("Bounded synthetic UI outline:\n" + "\n".join(picker_outline(self.last)),
                  file=sys.stderr, flush=True)
        self.last = None  # The shared helper otherwise writes the full raw hierarchy.
        super().cleanup()


if __name__ == "__main__":
    if sys.argv[1:] == ["--self-test"]:
        base.self_test()
        import xml.etree.ElementTree as ET
        pkg = "com.android.providers.media.module"
        root = ET.fromstring(f"""<hierarchy>
          <node package="{pkg}" resource-id="{pkg}:id/icon_thumbnail" bounds="[1,1][42,42]"/>
          <node package="{pkg}" content-desc="Photo, 10:11 PM" bounds="[2,2][30,30]"/>
          <node package="{pkg}" text="DO NOT LOG" bounds="[2,2][30,30]"/>
        </hierarchy>""")
        require(len(photo_nodes(root, pkg)) == 1 and photo_nodes(root, pkg)[0].get("resource-id"),
                "Legacy selector must avoid double selection")
        root.remove(root[0])
        require(len(photo_nodes(root, pkg)) == 1, "Modern photo semantics absent")
        require(not picker_outline(root), "Unallowlisted UI text leaked")
        docs = "com.android.documentsui"
        listing = ET.fromstring(f"""<hierarchy>
          <node package="{docs}" enabled="false" clickable="false" resource-id="{docs}:id/action_menu_save"
                text="Save" bounds="[1,1][42,42]"/>
          <node package="{docs}" enabled="true" clickable="true" bounds="[2,2][80,80]">
            <node package="{docs}" enabled="true" clickable="false" text="{FIXTURE}" bounds="[3,3][30,30]"/>
            <node package="{docs}" enabled="true" clickable="false" content-desc="{FIXTURE}" bounds="[31,3][60,30]"/>
          </node>
          <node package="{docs}" enabled="true" clickable="true" bounds="[2,90][80,170]">
            <node package="{docs}" enabled="true" clickable="false" text="Save" bounds="[3,91][30,130]"/>
          </node>
        </hierarchy>""")
        require(documents_action(listing, lambda n: exact_label(n, FIXTURE)) is listing[1],
                "Exact non-clickable filenames must resolve to their enabled row")
        require(documents_action(listing, lambda n: exact_label(n, "Save")) is listing[2],
                "Disabled Save must not shadow the enabled Save wrapper")
        listing[1].set("package", "android")
        require(documents_action(listing, lambda n: exact_label(n, FIXTURE)) is None,
                "Must not follow action into another package")
        synthetic_name = "camlab_Passport_1234.png"
        footer = ET.fromstring(f"""<hierarchy>
          <node package="{docs}" class="android.widget.EditText" focused="true"
                text="{synthetic_name}" enabled="true" bounds="[1,1][120,40]"/>
          <node package="{docs}" class="android.widget.Button" resource-id="android:id/button1"
                text="সংরক্ষণ" clickable="true" enabled="true" bounds="[130,1][180,42]"/>
          <node package="android" class="android.widget.Button" resource-id="android:id/button1"
                text="SAVE" clickable="true" enabled="true" bounds="[2,2][80,80]"/>
        </hierarchy>""")
        require(saf_footer(footer, synthetic_name)[0] is footer[1], "Scoped framework Save button not selected")
        require(saf_footer(footer, "wrong.png")[0] is None, "Save allowed without exact filename")
        require(synthetic_name not in " ".join(saf_footer(footer, synthetic_name)[1]),
                "Exact filenames must not leak into footer flags")
        footer[1].set("resource-id", "")
        footer[1].set("text", "SAVE")
        require(saf_footer(footer, synthetic_name)[0] is footer[1], "Uppercase Save label not selected")
        footer[1].set("enabled", "false")
        require(saf_footer(footer, synthetic_name)[0] is None, "Disabled/cross-package Save selected")
        popup = ET.fromstring(f"""<hierarchy>
          <node package="{PKG}" class="android.widget.ListView" enabled="true" bounds="[0,0][200,200]">
            <node package="{PKG}" resource-id="android:id/text1" text="PNG" enabled="true"
                  clickable="false" bounds="[0,0][199,100]"/>
            <node package="{PKG}" resource-id="android:id/text1" text="JPEG" enabled="true"
                  clickable="false" bounds="[0,100][199,200]"/>
          </node>
        </hierarchy>""")
        require(spinner_popup_point(popup) == (99,150), "Native nonclickable row did not resolve")
        popup[0][1].set("enabled", "false")
        require(spinner_popup_point(popup) is None, "Disabled format row resolved")
        popup[0][1].set("enabled", "true")
        popup[0][1].set("bounds", "[0,100][199,201]")
        require(spinner_popup_point(popup) is None, "Out-of-popup JPEG row resolved")
        selected = ET.fromstring(f"""<hierarchy>
          <node package="{PKG}" content-desc="ছবির ফরম্যাট" bounds="[0,0][200,200]">
            <node package="{PKG}" text="JPEG"/>
          </node>
        </hierarchy>""")
        require(jpeg_selected(selected) and not jpeg_selected(popup), "Collapsed selection must be proven")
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
