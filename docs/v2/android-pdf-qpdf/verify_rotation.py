"""Host-only qpdf native PDF experiment. This is not Android/instrumentation evidence."""
from hashlib import sha256
from io import BytesIO
import re
from tempfile import TemporaryDirectory
from pathlib import Path

import fitz
import pikepdf
import pypdf

LIMIT=12*1024*1024
OUTPUT_LIMIT=24*1024*1024

def rotate(source, page_index, angle):
    if angle not in (90,-90) or len(source)>LIMIT or len(source)<8:
        raise ValueError("invalid limits")
    # QPDF parser recovery is explicitly disabled. A raw byte scan is not an adequate type check.
    with pikepdf.Pdf.open(BytesIO(source), attempt_recovery=False, suppress_warnings=True) as doc:
        if doc.is_encrypted or not 0 <= page_index < len(doc.pages) <= 200 or len(doc.objects)>30000:
            raise ValueError("encrypted, page or object limit")
        if any(k in doc.Root for k in ("/Perms","/AcroForm","/Collection")):
            raise ValueError("signed, interactive or portfolio")
        pending=list(doc.objects)
        seen=set()
        visited=0
        while pending:
            visited+=1
            if visited>200000 or len(pending)>200000:
                raise ValueError("object walk limit")
            node=pending.pop()
            if isinstance(node,(pikepdf.Dictionary,pikepdf.Array,pikepdf.Stream)) and node.is_indirect:
                if node.objgen in seen:
                    continue
                seen.add(node.objgen)
            if isinstance(node,(pikepdf.Dictionary,pikepdf.Stream)):
                d = node.stream_dict if isinstance(node,pikepdf.Stream) else node
                if (str(d.get("/Type","")) in ("/Sig","/DocTimeStamp") or "/ByteRange" in d
                        or str(d.get("/FT","")) == "/Sig" or str(d.get("/Subtype","")) == "/Widget"
                        or "/XFA" in d or "/JS" in d or str(d.get("/S","")) in ("/JavaScript","/Launch")):
                    raise ValueError("signed, interactive or active")
                pending.extend(d.values())
            elif isinstance(node,pikepdf.Array):
                pending.extend(node)
        if doc.get_warnings():
            raise ValueError("parser warning")
        doc.pages[page_index].rotate(angle, relative=True)
        buffer=BytesIO()
        doc.save(buffer)
        if doc.get_warnings() or not 0<len(buffer.getbuffer())<=OUTPUT_LIMIT:
            raise ValueError("save warning or output limit")
        return buffer.getvalue()

def fixtures():
    with fitz.open() as source:
        for i in range(3):
            page=source.new_page(width=300,height=500)
            page.insert_text((30,55),f"Searchable source page {i+1} / DEMO-{i+1}")
        source[1].add_text_annot((70,100),"Existing note")
        original=source.tobytes()
    with pikepdf.Pdf.open(BytesIO(original)) as pdf:
        # Page 1 and 2 inherit 90°; page 3 has its own 180°.
        pdf.Root.Pages.Rotate=90
        for i in (0,1):
            if "/Rotate" in pdf.pages[i].obj: del pdf.pages[i].obj["/Rotate"]
        pdf.pages[2].obj.Rotate=180
        buffer=BytesIO()
        pdf.save(buffer)
        original=buffer.getvalue()
    digest=sha256(original).digest()
    orig=pypdf.PdfReader(BytesIO(original))
    assert [p.rotation for p in orig.pages]==[90,90,180]
    for delta, expected in ((90,[90,180,180]),(-90,[90,0,180])):
        edited=rotate(original,1,delta)
        with fitz.open(stream=original) as a, fitz.open(stream=edited) as b:
            assert [p.rotation for p in b]==expected
            assert [p.get_text() for p in a]==[p.get_text() for p in b]
            assert b[1].first_annot.info["content"]=="Existing note"
        after=pypdf.PdfReader(BytesIO(edited))
        assert [p.get_contents().get_data() for p in orig.pages]==[p.get_contents().get_data() for p in after.pages]
        assert [tuple(p.mediabox) for p in orig.pages]==[tuple(p.mediabox) for p in after.pages]
        assert sha256(original).digest()==digest
    examples={}
    for kind in ("form","perms","signature-dict","widget","javascript","encrypted","empty-password-encrypted"):
        with pikepdf.Pdf.open(BytesIO(original)) as pdf:
            if kind=="form": pdf.Root.AcroForm=pikepdf.Dictionary()
            if kind=="perms": pdf.Root.Perms=pikepdf.Dictionary()
            if kind=="signature-dict":
                pdf.pages[0].obj.CamLabMarker=pikepdf.Dictionary(Nested=pikepdf.Array([
                    pikepdf.Dictionary(Type=pikepdf.Name("/Sig"))]))
            if kind=="widget":
                pdf.pages[0].obj.Annots=pikepdf.Array([pikepdf.Dictionary(Subtype=pikepdf.Name("/Widget"))])
            if kind=="javascript": pdf.Root.OpenAction=pikepdf.Dictionary(S=pikepdf.Name("/JavaScript"),JS="test")
            out=BytesIO()
            if "encrypted" in kind:
                pdf.save(out,encryption=pikepdf.Encryption(owner="demo-owner",user="" if kind.startswith("empty") else "demo-user",R=6))
            else:
                pdf.save(out)
            examples[kind]=out.getvalue()
    examples["broken-xref"]=re.sub(rb"startxref\s+\d+",b"startxref\n1",original)
    examples["truncated"]=original[:len(original)//2]
    examples["oversize"]=original+b" "*(LIMIT+1)
    for kind, sample in examples.items():
        try:
            rotate(sample,1,90)
        except (ValueError,pikepdf.PdfError,pikepdf.PasswordError):
            continue
        raise AssertionError(f"Unsafe accepted: {kind}")
    print(f"pikepdf {pikepdf.__version__}, qpdf {pikepdf.__libqpdf_version__}: ±90° native, inherited and unaffected rotation, exact text/streams/MediaBox/note, source SHA, refused {len(examples)} guard fixtures")

if __name__=="__main__":
    fixtures()
