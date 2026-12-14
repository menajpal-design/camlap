# Native Windows PDF note smoke test

The Windows PDF Tools action opens an offline PDF and writes a distinct copy with a native text annotation, without flattening any page or modifying the source. This is not a page-content editor. It accepts ordinary unencrypted PDFs (32 MiB/500 pages) and refuses encrypted, signed/certified and interactive form PDFs; the selected page must be unrotated. It places one note at a top corner, so notes may overlap if repeatedly added at the same location. Readers differ in how they display pop-ups and note icons.

Core dependency: [PDFsharp 6.2.4](https://www.nuget.org/packages/PdfSharp/6.2.4), exact MIT release; the upstream notice is in `desktop/licenses/PDFsharp-6.2.4.txt`. Reassess the license and behavior before any dependency upgrade. PDFsharp reserializes the copy; preserving PDF bytes applies to the source only.

From the repository root, with .NET 8 and Python/PyMuPDF:

    python desktop/tests/pdf-note/fixtures.py make /tmp/camlab-note-fixtures
    dotnet run --project desktop/tests/pdf-note/PdfNoteSmoke.csproj -- \
      /tmp/camlab-note-fixtures/{source,annotated,locked,owner-only,form,signature-field,cert-marker}.pdf
    python desktop/tests/pdf-note/fixtures.py check /tmp/camlab-note-fixtures

The certification fixture tests structural refusal, not cryptographic signature validation.

## Rotate one PDF page 90°
Use **PDF Tools → PDF পৃষ্ঠা ৯০° ঘোরান • নতুন কপি**, pick a page number, and choose clockwise or counterclockwise. The new copy updates that page's effective `/Rotate` relative to its current orientation; it does not rasterize or rotate page content itself. Unselected page rotation and the original file are untouched. PDFsharp reserializes the copy, so binary identity (or renderer-level pixel identity) is not promised for the new file. The same encrypted, signature/certification and form restrictions apply, and automatic actions, script and active-media dictionaries also cause refusal. The rotation tool refuses pages with explicit null rotation when inheritance would be ambiguous to this parser. No in-app thumbnail preview or batch rotation is included.

With a fresh fixture directory:

    python desktop/tests/pdf-note/fixtures.py make /tmp/camlab-rotate-fixtures
    dotnet run --project desktop/tests/pdf-note/PdfNoteSmoke.csproj -- --rotation /tmp/camlab-rotate-fixtures
    python desktop/tests/pdf-note/fixtures.py check-rotation /tmp/camlab-rotate-fixtures

The independent parser compares two directions on a page with an inherited 180° rotation, no-image searchable page text, byte-identical decoded page streams, crop/media boxes and existing annotations. On the unselected page rendering, only up to 1/255 channel rounding is allowed.

## Highlight a PDF region
Use **PDF Tools → PDF অঞ্চল হাইলাইট • নতুন কপি**, choose one page, and drag a rectangle on its proportional 10% grid or enter edge percentages measured from the visible crop's top-left. Without its optional native raster preview, the grid is a **geometry schematic, not a page preview**. It never infers or selects text. See the [Windows packaged preview gate](../pdf-preview/README.md). Check exact position in a PDF reader before relying on the output. The PDF contains one editable native `/Highlight` annotation with a quad and a yellow translucent appearance; it does not burn color into pixels or change the page content. It is not semantic text selection, freehand marking or redaction.

This deliberately accepts only unrotated pages with ordinary PDF units and a valid visible crop inside the media box. Existing PDF editing safety rules reject encrypted, signed/certified, forms, automatic actions, scripts and interactive media. Invalid, tiny, or out-of-page selections are refused. Source and existing destination files are never overwritten. A PDF reader that supports annotation editing can move, edit or remove the new highlight.

    python desktop/tests/pdf-note/fixtures.py make /tmp/camlab-highlight-fixtures
    dotnet run --project desktop/tests/pdf-note/PdfNoteSmoke.csproj -- --highlight /tmp/camlab-highlight-fixtures
    python desktop/tests/pdf-note/fixtures.py check-highlight /tmp/camlab-highlight-fixtures

PyMuPDF checks precise crop-relative vertices, an actual painted pixel, all decoded page streams, searchable text and the prior note. It independently edits the highlight's comment/opacity, saves, then reads the updated native object back. This test does not rely on a Windows GUI.

## Move one existing page to a new position
Use **PDF Tools → PDF পৃষ্ঠার ক্রম • নতুন কপি**, select an original page and its **final** position, inspect the full proposed list of original page numbers, then confirm and save a new file. Moving page 1 to position 3 changes [1,2,3] to [2,3,1]. No in-app page content preview or drag-to-reorder is included.

This only accepts structurally vetted, ordinary PDFs with 2–500 pages. Existing PDF encryption/signature/form/action restrictions apply. It also refuses hyperlinks, named destinations, outlines, named resource trees, structural tags, page labels, and annotations other than simple sticky notes, pop-ups, and highlights. The native page references move within the original page tree; text and annotations are not rasterized. Existing source and destination files are never overwritten.

    python desktop/tests/pdf-note/fixtures.py make /tmp/camlab-reorder-fixtures
    dotnet run --project desktop/tests/pdf-note/PdfNoteSmoke.csproj -- --reorder /tmp/camlab-reorder-fixtures
    python desktop/tests/pdf-note/fixtures.py check-reorder /tmp/camlab-reorder-fixtures

The independent test verifies both directions, decoded content streams, text spans, bookmarks/links refusals, metadata, crop and rotation, and the retained note's page reference. It also checks Poppler text order if pdftotext is available. Windows UI has not been tested by this portable command.
