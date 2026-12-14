#!/usr/bin/env python3
"""Run a same-signer source-baseline update on a disposable emulator, never production data."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import runpy
import subprocess
import tempfile
import uuid

PKG = "com.camlab.studio"
HELPER = "90c00ca53c492bed166e28d587bd1e0b131b19d3be145b1e3f37f20bece300df"
SHAPES = {"MigrationAlpha": [(320, 240), (240, 400)],
          "MigrationBeta": [(400, 240), (280, 420), (450, 215)]}
DIGITS = str.maketrans("০১২৩৪৫৬৭৮৯", "0123456789")


def need(ok, error):
    if not ok:
        raise RuntimeError(error)


def fixture(title, shapes):
    kids = [4 + 2*i for i in range(len(shapes))]
    refs = " ".join(f"{i} 0 R" for i in kids)
    objs = [b"<< /Type /Catalog /Pages 2 0 R >>",
            f"<< /Type /Pages /Kids [{refs}] /Count {len(kids)} >>".encode(),
            b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"]
    for i, (w, h) in enumerate(shapes):
        objs.append((f"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] "
                     f"/Resources << /Font << /F1 3 0 R >> >> /Contents {kids[i]+1} 0 R >>").encode())
        text = f"BT /F1 14 Tf 15 {h-30} Td ({title} / page {i+1}) Tj ET\n".encode()
        objs.append(f"<< /Length {len(text)} >>\nstream\n".encode() + text + b"endstream")
    out, offsets = b"%PDF-1.4\n", []
    for i, v in enumerate(objs, 1):
        offsets.append(len(out))
        out += f"{i} 0 obj\n".encode() + v + b"\nendobj\n"
    start, n = len(out), len(objs) + 1
    out += f"xref\n0 {n}\n0000000000 65535 f \n".encode()
    out += b"".join(f"{v:010} 00000 n \n".encode() for v in offsets)
    return out + f"trailer\n<< /Size {n} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n".encode()


def jpeg_size(data):
    need(data[:2] == b"\xff\xd8", "Expected stored JPEG")
    at = 2
    while at + 4 <= len(data):
        need(data[at] == 255, "Malformed JPEG marker")
        while at < len(data) and data[at] == 255:
            at += 1
        need(at + 3 <= len(data), "Incomplete JPEG marker")
        marker, at = data[at], at + 1
        n = int.from_bytes(data[at:at+2], "big")
        need(2 <= n <= len(data)-at, "Malformed JPEG segment")
        if marker in (0xc0, 0xc1, 0xc2):
            need(n >= 8, "Truncated JPEG dimensions")
            h, w = (int.from_bytes(data[at+i:at+i+2], "big") for i in (3, 5))
            need(w and h, "Empty JPEG")
            return w, h
        if marker == 0xda:
            break
        at += n
    raise RuntimeError("JPEG size not present")


def apk_info(sdk, apk):
    tools = sdk / "build-tools/36.0.0"
    badge = subprocess.check_output([tools/"aapt2", "dump", "badging", apk], text=True, timeout=20)
    m = re.search(r"(?m)^package: name='com\.camlab\.studio' versionCode='(\d+)'", badge)
    need(m and "native-code: 'x86_64'" in badge and
         "launchable-activity: name='com.camlab.studio.MainActivity'" in badge, "Not the x86_64 diagnostic Cam Lab APK")
    cert = subprocess.check_output([tools/"apksigner", "verify", "--print-certs", apk], text=True, timeout=30)
    digests = re.findall(r"(?mi)^Signer #\d+ certificate SHA-256 digest:\s*([a-f0-9]{64})\s*$", cert)
    need(len(digests) == 1 and "CN=Cam Lab disposable update smoke only" in cert, "Wrong diagnostic signer")
    return int(m[1]), digests[0].lower()


def installed(device, code):
    dump = device.shell("dumpsys", "package", PKG)
    version = re.search(r"(?m)^\s*versionCode=(\d+)\b", dump)
    time = re.search(r"(?m)^\s*firstInstallTime=(\S+ \S+)\s*$", dump)
    uid = device.shell("run-as", PKG, "id", "-u")
    need(version and int(version[1]) == code and time and uid.isdecimal(), "Wrong installed version or app identity")
    return uid, time[1]


def snapshot(device):
    def read(path, cap):
        size = device.shell("run-as", PKG, "stat", "-c", "%s", path)
        need(size.isdecimal() and 0 < int(size) <= cap, "Unexpected synthetic store file size")
        data = subprocess.check_output([*device.cmd, "exec-out", "run-as", PKG, "cat", path], timeout=20)
        need(len(data) == int(size), "Store changed during snapshot")
        return data
    raw = read("files/camlab_docs.json", 256*1024)
    index = json.loads(raw)
    need(index.get("app") == "camlab" and index.get("version") == 1, "Unexpected index schema")
    docs = index["docs"]
    need([doc["title"] for doc in docs] == list(reversed(SHAPES)), "Unexpected old library order/titles")
    evidence = []
    for doc in docs:
        title, id = doc["title"], doc["id"]
        need(re.fullmatch(r"doc_[0-9]+_[0-9a-f]{6}", id), "Unsafe document identifier")
        need(doc["locked"] is False and doc["trashed"] is False and doc["folder"] == "" and doc["tags"] == [],
             "Unexpected untested legacy state")
        need(type(doc["created"]) is int and type(doc["updated"]) is int and 0 < doc["created"] <= doc["updated"],
             "Unexpected document timestamps")
        names = doc["pages"]
        need(len(names) == len(SHAPES[title]) == len(set(names)), "Wrong old page count")
        hashes = []
        for i,(name,(sw,sh)) in enumerate(zip(names,SHAPES[title])):
            need(re.fullmatch(r"p_" + str(i) + r"_[0-9]+\.jpg", name), "Unsafe legacy page name/order")
            data = read(f"files/docs/{id}/{name}", 8*1024*1024)
            w,h = jpeg_size(data)
            need(abs(w/h-sw/sh) < .025, f"Wrong original scan aspect/order: {title}/{i}")
            hashes.append([name, len(data), w, h, sha256(data).hexdigest()])
        evidence.append({"metadata":doc, "ordered_jpegs":hashes})
    need(len({doc["id"] for doc in docs}) == 2, "Duplicated document IDs")
    return {"index_sha256":sha256(raw).hexdigest(), "documents":evidence}


def page(device, number, total):
    def visible():
        root = device.ui()
        node = device.find(root, "tv_doc_count")
        return (root if node is not None and re.sub(r"\s+", "", node.get("text", "").translate(DIGITS))
                == f"{number}/{total}" and device.active(root,"iv_doc_preview","tv_doc_title","btn_doc_back") else None)
    return device.wait(f"editor page {number}/{total}", visible, 45)


def named(device, title):
    def visible():
        root = device.ui()
        node = device.find(root, text=title)
        return (root,node) if node is not None and device.active(root,"qa_pdf_import") else None
    return device.wait(f"actual Home title {title}", visible)


def rename(device, title):
    device.action("tv_doc_title")
    def edit():
        root = device.ui()
        node = next((n for n in root.iter("node") if n.get("package") == PKG and
                     n.get("class") == "android.widget.EditText"), None)
        return (root,node) if node is not None else None
    root,node = device.wait("legacy rename field", edit)
    device.tap_node(root,node)
    n = len(node.get("text","")) + 4
    need(n < 160, "Unexpected rename text")
    device.shell("input","keyevent","KEYCODE_MOVE_END")
    device.shell("input","keyevent",*(["KEYCODE_DEL"]*n))
    device.shell("input","text",title)
    root,node = device.wait("typed legacy title", edit)
    need(node.get("text") == title, "Synthetic title was not entered")
    ok = next((n for n in root.iter("node") if n.get("package") == PKG and
               n.get("resource-id") == "android:id/button1"), None)
    device.tap_node(root,ok)


def sha_downloads(device, files):
    for path, digest in files:
        need(device.shell("sha256sum",path).split()[0] == digest, "Downloaded synthetic PDF changed")


def exercise(device, old, new):
    files = []
    device.shell("cmd","connectivity","airplane-mode","enable")
    device.shell("svc","wifi","disable")
    device.shell("svc","data","disable")
    device.wait("offline / no default network", device.offline, 35)
    device.run("logcat","-b","all","-c")
    try:
        need("Success" in device.run("install",old,timeout=90).splitlines(), "Old install failed")
        device.installed = True
        original_identity = installed(device,70001)
        device.start()
        for title, sizes in SHAPES.items():
            data = fixture(title,sizes)
            name = f"CamLab-QA-{title}-{uuid.uuid4().hex[:8]}.pdf"
            remote = "/sdcard/Download/" + name
            files.append((remote,sha256(data).hexdigest()))
            with tempfile.TemporaryDirectory() as path:
                local = Path(path)/name
                local.write_bytes(data)
                device.shell("mkdir","-p","/sdcard/Download")
                device.run("push",local,remote)
            device.action("qa_pdf_import")
            device.select_fixture(name)
            page(device,len(sizes),len(sizes))
            rename(device,title)
            device.action("btn_doc_back")
            device.home()
            named(device,title)
        device.inspect_health()
        device.shell("am","force-stop",PKG)
        device.wait("old process stopped", lambda: not device.shell("pidof",PKG,check=False))
        before = snapshot(device)
        (device.evidence/"before.json").write_text(json.dumps(before,indent=2),encoding="utf-8")
        sha_downloads(device,files)
        device.results.append("Old UI made and saved two named synthetic documents")
        # The only transition: no uninstall, clear, re-seed or downgrade.
        need("Success" in device.run("install","-r",new,timeout=90).splitlines(), "Install -r failed")
        need(installed(device,70002)==original_identity, "App UID or firstInstallTime changed")
        need(snapshot(device)==before, "Store changed during in-place update")
        device.start()
        need(snapshot(device)==before, "Store changed during candidate cold launch")
        for title,sizes in SHAPES.items():
            root,node = named(device,title)
            device.tap_node(root,node)
            for i in range(1,len(sizes)+1):
                if i>1: device.action("btn_doc_next")
                root = page(device,i,len(sizes))
                need(device.find(root,"tv_doc_title").get("text")==title,"Wrong restored title")
            device.action("btn_doc_back")
            device.home()
        after = snapshot(device)
        (device.evidence/"after.json").write_text(json.dumps(after,indent=2),encoding="utf-8")
        need(before==after,"Legacy metadata/JPEG bytes changed after opening")
        sha_downloads(device,files)
        need(device.offline(),"Offline state lost")
        device.inspect_health()
        device.results.append("Same-signer install -r retained UID, install time, exact index, ordered JPEGs and source PDFs")
        device.results.append("Candidate reopened both documents/page sequences offline, no sampled app crash/ANR")
    finally:
        for remote,_ in files:
            device.shell("rm","-f",remote,check=False)


def main():
    p=argparse.ArgumentParser()
    p.add_argument("--self-test",action="store_true")
    p.add_argument("--disposable-emulator",action="store_true")
    p.add_argument("--serial")
    for name in ("baseline","candidate","approved-helper","evidence"):
        p.add_argument("--"+name,type=Path)
    a=p.parse_args()
    if a.self_test:
        for title,sizes in SHAPES.items():
            pdf=fixture(title,sizes)
            need(pdf.count(b"/Type /Page ")==len(sizes) and
                 int(re.search(rb"startxref\n(\d+)",pdf)[1])==pdf.index(b"xref\n"),"Bad fixture")
        need(jpeg_size(bytes.fromhex("ffd8ffc00008080014001e01"))==(30,20),"Bad JPEG size parser")
        print("Synthetic PDF xref/page and legacy JPEG parser self-test passed")
        return
    need(a.disposable_emulator and a.serial and a.baseline and a.candidate and a.approved_helper and a.evidence,
         "Supply disposable emulator and both QA APKs, SHA-pinned helper and new evidence directory")
    need(sha256(a.approved_helper.read_bytes()).hexdigest()==HELPER,"Unverified smoke helper")
    helpers=runpy.run_path(str(a.approved_helper.resolve()))
    sdk=os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT")
    need(sdk,"Official Android SDK required")
    sdk=Path(sdk)
    old,certold=apk_info(sdk,a.baseline.resolve())
    new,certnew=apk_info(sdk,a.candidate.resolve())
    need((old,new)==(70001,70002) and certold==certnew,"Not the ordered, same-signer diagnostic pair")
    for apk in (a.baseline,a.candidate): helpers["verify_x86_jni"](apk)
    device=helpers["Smoke"](a.serial,sdk/"platform-tools/adb",a.evidence)
    device.guard(a.serial,sdk/"emulator/emulator")
    a.evidence.mkdir(parents=True,exist_ok=False)
    try:
        exercise(device,a.baseline.resolve(),a.candidate.resolve())
    finally:
        device.cleanup()
    print("PASS: " + "; ".join(device.results))


if __name__=="__main__":
    main()
