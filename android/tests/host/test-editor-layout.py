"""Static Android editor wiring and layout checks, not device/TalkBack tests."""
from pathlib import Path
import re
import xml.etree.ElementTree as ET

android = Path(__file__).resolve().parents[2]
root = ET.parse(android / "app/src/main/res/layout/activity_doc_scanner.xml").getroot()
source = (android / "app/src/main/java/com/camlab/studio/DocScannerActivity.java").read_text()
prefix = "{http://schemas.android.com/apk/res/android}"
nodes = {node.get(prefix + "id", "").removeprefix("@+id/"): node for node in root.iter()
         if node.get(prefix + "id")}
parents = {child: parent for parent in root.iter() for child in parent}
actions = """
btn_doc_back btn_doc_more btn_doc_save_store btn_doc_prev btn_doc_next btn_doc_grid_toggle
btn_doc_add_page btn_filter_orig btn_filter_auto btn_filter_magic btn_filter_gray btn_filter_bw
btn_filter_bw2 btn_filter_light btn_adjust_reset btn_doc_erase_hw btn_doc_moire btn_doc_hd_restore
btn_doc_book_split btn_doc_rotation_undo btn_doc_rotation_redo btn_doc_compare_source btn_doc_eraser
btn_doc_sign btn_doc_ocr btn_doc_del_page btn_doc_autocrop btn_doc_rotate btn_doc_filters
btn_doc_adjust btn_doc_more_tools btn_doc_cancel_import btn_doc_share btn_doc_export
""".split()
for action in actions:
    node = nodes[action]
    assert re.search(r"\bR\.id\." + action + r"\b", source), f"{action} not wired"
    assert node.get(prefix + "text") or node.get(prefix + "contentDescription"), f"{action} unlabeled"
    assert int(node.get(prefix + "layout_height", "48dp").removesuffix("dp")) >= 48 if node.get(prefix + "layout_height", "").endswith("dp") else True
strip = parents[nodes["doc_page_strip_scroll"]]
assert parents[nodes["btn_doc_prev"]] is strip and parents[nodes["btn_doc_next"]] is strip
assert parents[nodes["iv_doc_preview"]] is nodes["doc_viewer_panel"]
assert nodes["iv_doc_preview"].get(prefix + "layout_marginStart") == "8dp"
assert nodes["iv_doc_preview"].get(prefix + "scaleType") == "fitCenter"
assert nodes["doc_filter_panel"].get(prefix + "visibility") == "gone"
assert nodes["doc_more_tools"].get(prefix + "scrollbars") == "horizontal"
assert nodes["btn_doc_more_tools"].get(prefix + "drawableTop") == "@drawable/ic_editor_toolbox"
assert nodes["doc_editor_status"].get(prefix + "accessibilityLiveRegion") == "polite"
print(f"Editor layout: {len(actions)} existing actions wired and labeled; navigation outside preview")
