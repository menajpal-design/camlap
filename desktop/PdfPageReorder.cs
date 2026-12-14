using PdfSharp.Pdf;

namespace CamLabDesktop;

internal static partial class PdfStickyNote
{
    internal static void RequireReorderSupport(PdfDocument document)
    {
        var pending = new Stack<PdfItem>(document.Internals.GetAllObjects());
        var seen = new HashSet<PdfItem>(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var item))
        {
            if (item is not (PdfArray or PdfDictionary) || !seen.Add(item)) continue;
            if (seen.Count > 200_000) throw new NotSupportedException("PDF structure too large to reorder.");
            if (item is PdfArray a)
            {
                foreach (var child in a.Elements.Items)
                    if (child is PdfArray or PdfDictionary) pending.Push(child);
                continue;
            }
            var d = (PdfDictionary)item;
            if (d.Elements.ContainsKey("/Outlines") || d.Elements.ContainsKey("/Dests") ||
                d.Elements.ContainsKey("/Names") || d.Elements.ContainsKey("/Dest") ||
                d.Elements.ContainsKey("/PageLabels") || d.Elements.ContainsKey("/StructTreeRoot") ||
                d.Elements.ContainsKey("/Threads") || d.Elements.ContainsKey("/OpenAction") ||
                d.Elements.ContainsKey("/AA") || d.Elements.ContainsKey("/Rotate") && d.Elements["/Rotate"] is PdfNull ||
                d.Elements.GetName("/S") is "/GoTo" or "/GoToR" or "/GoToE" or "/URI" ||
                d.Elements.GetName("/Subtype") == "/Link")
                throw new NotSupportedException("This PDF has navigation, document structure, or ambiguous rotation that cannot safely be reordered.");
            foreach (var child in d.Elements.Values)
                if (child is PdfArray or PdfDictionary) pending.Push(child);
        }
        foreach (PdfPage page in document.Pages)
        {
            if (page.Rotate % 90 != 0) throw new NotSupportedException("A page has unsupported rotation.");
            for (int i = 0; i < page.Annotations.Count; i++)
                if (page.Annotations[i].Elements.GetName("/Subtype") is not ("/Text" or "/Popup" or "/Highlight"))
                    throw new NotSupportedException("Only simple sticky notes and highlights are supported when reordering.");
        }
    }

    internal static int[] PlannedOrder(int pageCount, int from, int to)
    {
        if (pageCount < 2 || pageCount > MaxPages || from < 1 || from > pageCount || to < 1 || to > pageCount || from == to)
            throw new ArgumentException("Choose two different positions in a PDF with 2–500 pages.");
        var order = Enumerable.Range(1, pageCount).ToList();
        order.RemoveAt(from - 1);
        order.Insert(to - 1, from);
        return order.ToArray();
    }

    internal static void SaveReorderedCopy(PdfDocument document, int from, int to, string destination)
    {
        _ = PlannedOrder(document.PageCount, from, to);
        RequireReorderSupport(document);
        // PDFsharp moves the original indirect page reference within the same /Kids array.
        // Do not import or clone pages into another document: that can break annotation ownership.
        WriteSeparateCopy(document, destination, () => document.Pages.MovePage(from - 1, to - 1));
    }
}
