# Native Windows PDF note smoke test

The Windows PDF Tools action opens an offline PDF and writes a distinct copy with a native text annotation, without flattening any page or modifying the source. This is not a page-content editor. It accepts ordinary unencrypted PDFs (32 MiB/500 pages) and refuses encrypted, signed/certified and interactive form PDFs; the selected page must be unrotated. It places one note at a top corner, so notes may overlap if repeatedly added at the same location. Readers differ in how they display pop-ups and note icons.

Core dependency: [PDFsharp 6.2.4](https://www.nuget.org/packages/PdfSharp/6.2.4), exact MIT release; the upstream notice is in `desktop/licenses/PDFsharp-6.2.4.txt`. Reassess the license and behavior before any dependency upgrade. PDFsharp reserializes the copy; preserving PDF bytes applies to the source only.

From the repository root, with .NET 8 and Python/PyMuPDF:

    python desktop/tests/pdf-note/fixtures.py make /tmp/camlab-note-fixtures
    dotnet run --project desktop/tests/pdf-note/PdfNoteSmoke.csproj -- \
      /tmp/camlab-note-fixtures/{source,annotated,locked,owner-only,form,signature-field,cert-marker}.pdf
    python desktop/tests/pdf-note/fixtures.py check /tmp/camlab-note-fixtures

The certification fixture tests structural refusal, not cryptographic signature validation.
