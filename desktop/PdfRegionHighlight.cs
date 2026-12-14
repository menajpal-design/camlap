using System.Globalization;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Annotations;

namespace CamLabDesktop;

internal static partial class PdfStickyNote
{
    internal readonly record struct PageGeometry(double X1, double Y1, double X2, double Y2)
    {
        internal double Width => X2 - X1;
        internal double Height => Y2 - Y1;
    }

    internal readonly record struct RegionPercent(decimal Left, decimal Top, decimal Right, decimal Bottom);

    internal static PageGeometry GetHighlightPageGeometry(PdfDocument document, int pageNumber)
    {
        if (pageNumber < 1 || pageNumber > document.PageCount)
            throw new ArgumentOutOfRangeException(nameof(pageNumber));
        var page = document.Pages[pageNumber - 1];
        if (page.Elements["/Rotate"] is PdfNull || page.Rotate % 360 != 0 ||
            page.Elements.ContainsKey("/UserUnit") || page.Elements["/CropBox"] is PdfNull)
            throw new NotSupportedException("Region highlights currently require an unrotated standard-unit page with an unambiguous crop box.");
        var media = page.MediaBoxReadOnly;
        var crop = page.EffectiveCropBoxReadOnly;
        var m = new PageGeometry(media.X1, media.Y1, media.X2, media.Y2);
        var c = new PageGeometry(crop.X1, crop.Y1, crop.X2, crop.Y2);
        static bool Supported(PageGeometry box) => new[] { box.X1, box.X2, box.Y1, box.Y2 }.All(x => double.IsFinite(x) && Math.Abs(x) <= 14400) &&
            box.Width is >= 72 and <= 14400 && box.Height is >= 72 and <= 14400;
        if (!Supported(m) || !Supported(c) || c.X1 < m.X1 || c.Y1 < m.Y1 || c.X2 > m.X2 || c.Y2 > m.Y2)
            throw new NotSupportedException("Unsupported page bounds. The visible crop must be inside the physical page.");
        return c;
    }

    internal static bool IsSelfContainedForPreview(PdfDocument document)
    {
        // Native preview reads only this already-vetted byte snapshot. Reject references
        // which could cause an OS renderer to look for content outside that snapshot.
        var pending = new Stack<PdfItem>(document.Internals.GetAllObjects());
        var seen = new HashSet<PdfItem>(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var item))
        {
            if (item is not (PdfDictionary or PdfArray) || !seen.Add(item)) continue;
            if (seen.Count > 200_000) return false;
            if (item is PdfArray array)
            {
                foreach (var child in array.Elements.Items)
                    if (child is PdfDictionary or PdfArray) pending.Push(child);
                continue;
            }
            var dictionary = (PdfDictionary)item;
            if (dictionary.Elements.GetName("/Type") == "/Filespec" ||
                dictionary.Elements.GetName("/S") is "/URI" or "/GoToR" or "/GoToE" ||
                dictionary.Elements.ContainsKey("/EF") || dictionary.Elements.ContainsKey("/Ref") ||
                dictionary.Elements.ContainsKey("/OPI") || dictionary.Elements.ContainsKey("/FFilter") ||
                dictionary.Elements.ContainsKey("/FDecodeParms") ||
                (dictionary.Stream != null && dictionary.Elements.ContainsKey("/F")))
                return false;
            foreach (var child in dictionary.Elements.Values)
                if (child is PdfDictionary or PdfArray) pending.Push(child);
        }
        return true;
    }

    internal static PageGeometry GetHighlightMediaGeometry(PdfDocument document, int pageNumber)
    {
        var media = document.Pages[pageNumber - 1].MediaBoxReadOnly;
        return new(media.X1, media.Y1, media.X2, media.Y2);
    }

    internal static PageGeometry MapHighlightRegion(PageGeometry crop, RegionPercent region)
    {
        if (region.Left < 0 || region.Top < 0 || region.Right > 100 || region.Bottom > 100 ||
            region.Left >= region.Right || region.Top >= region.Bottom)
            throw new ArgumentException("Select a rectangle within the visible page (0–100%).");
        // WinForms and viewer percentages are top-left based. PDF user space is bottom-left.
        var box = new PageGeometry(crop.X1 + crop.Width * (double)region.Left / 100,
            crop.Y2 - crop.Height * (double)region.Bottom / 100,
            crop.X1 + crop.Width * (double)region.Right / 100,
            crop.Y2 - crop.Height * (double)region.Top / 100);
        if (box.Width < 3 || box.Height < 3) throw new ArgumentException("Choose an area of at least 3 × 3 PDF points.");
        return box;
    }

    internal static void SaveHighlightCopy(PdfDocument document, int pageNumber, RegionPercent region, string destination)
    {
        var box = MapHighlightRegion(GetHighlightPageGeometry(document, pageNumber), region);
        WriteSeparateCopy(document, destination, () =>
        {
            var annotation = new NativeHighlight(document)
            {
                Title = "camlab",
                Color = XColor.FromArgb(255, 224, 32),
                Opacity = .36,
                Flags = PdfAnnotationFlags.Print,
                Rectangle = new PdfRectangle(new XPoint(box.X1, box.Y1), new XPoint(box.X2, box.Y2))
            };
            PdfArray Numbers(params double[] values) => new(document, values.Select(x => (PdfItem)new PdfReal(x)).ToArray());
            // Adobe-compatible quad order: top-left, top-right, bottom-left, bottom-right.
            annotation.Elements["/QuadPoints"] = Numbers(box.X1, box.Y2, box.X2, box.Y2, box.X1, box.Y1, box.X2, box.Y1);
            var state = new PdfDictionary(document);
            state.Elements.SetName("/Type", "/ExtGState");
            state.Elements.SetName("/BM", "/Multiply");
            state.Elements.SetReal("/ca", .36);
            var ext = new PdfDictionary(document);
            ext.Elements["/HL"] = state;
            var resources = new PdfDictionary(document);
            resources.Elements["/ExtGState"] = ext;
            var form = new PdfDictionary(document);
            form.Elements.SetName("/Type", "/XObject");
            form.Elements.SetName("/Subtype", "/Form");
            form.Elements.SetInteger("/FormType", 1);
            form.Elements["/BBox"] = Numbers(0, 0, box.Width, box.Height);
            form.Elements["/Resources"] = resources;
            form.CreateStream(Encoding.ASCII.GetBytes(string.Format(CultureInfo.InvariantCulture,
                "q /HL gs 1 0.878431 0.125490 rg 0 0 {0:0.######} {1:0.######} re f Q\n", box.Width, box.Height)));
            document.Internals.AddObject(form);
            var appearance = new PdfDictionary(document);
            appearance.Elements["/N"] = form.Reference!;
            annotation.Elements["/AP"] = appearance;
            document.Pages[pageNumber - 1].Annotations.Add(annotation);
        });
    }

    private sealed class NativeHighlight : PdfAnnotation
    {
        internal NativeHighlight(PdfDocument document) : base(document) => Elements.SetName("/Subtype", "/Highlight");
    }
}
