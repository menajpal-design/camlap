using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace CamLabDesktop;

/// <summary>Writes editable Office Open XML files from recognized text; no Office installation or server.</summary>
internal static class OcrOfficeExporter
{
    private static readonly XNamespace PackageTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace PackageRels = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Excel = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    internal static void SaveDocx(string outputPath, string text) =>
        SaveLayoutDocx(outputPath, new[] { OcrLayoutPage.FromManualText(text) });

    internal static void SaveLayoutDocx(string outputPath, IReadOnlyList<OcrLayoutPage> pages)
    {
        if (pages.Count is < 1 or > OcrLayoutPage.MaxPages ||
            pages.Sum(p => (long)p.ReviewText.Length) > OcrLayoutPage.MaxTextLength ||
            !pages.Any(p => !string.IsNullOrWhiteSpace(p.ReviewText)))
            throw new ArgumentException("Choose 1–12 pages with some recognized text (maximum 1,000,000 characters).");
        SavePackage(outputPath, archive =>
        {
            AddManifest(archive, ("/word/document.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"));
            AddRelationships(archive, "_rels/.rels", ("rId1", "officeDocument", "word/document.xml"));
            var document = new XElement(Word + "body");
            for (int page = 0; page < pages.Count; page++)
            {
                var paragraphs = pages[page].Paragraphs;
                if (paragraphs.Count == 0) paragraphs = new[] { Array.Empty<string>() };
                for (int p = 0; p < paragraphs.Count; p++)
                {
                    var paragraph = new XElement(Word + "p");
                    if (page > 0 && p == 0)
                        paragraph.Add(new XElement(Word + "pPr", new XElement(Word + "pageBreakBefore")));
                    var run = new XElement(Word + "r");
                    foreach (string rawLine in paragraphs[p].SelectMany(GetLines))
                    {
                        if (run.HasElements) run.Add(new XElement(Word + "br"));
                        string[] segments = rawLine.Split('\t');
                        for (int i = 0; i < segments.Length; i++)
                        {
                            if (i > 0) run.Add(new XElement(Word + "tab"));
                            run.Add(PreservedText(Word + "t", segments[i]));
                        }
                    }
                    paragraph.Add(run);
                    document.Add(paragraph);
                }
            }
            AddPart(archive, "word/document.xml", new XElement(Word + "document", document));
        }, overwrite: false);
    }

    internal static void SaveXlsx(string outputPath, string text)
    {
        var lines = GetLines(text);
        if (lines.Length > 1_048_575 || lines.Any(line => line.Length > 32_767))
            throw new ArgumentException("Excel supports 1,048,576 rows and 32,767 characters per cell. Use Word or TXT for larger text.");
        var values = new[] { "Row", "Text" }.Concat(lines).Distinct(StringComparer.Ordinal).ToArray();
        var stringIndexes = values.Select((value, index) => (value, index))
            .ToDictionary(item => item.value, item => item.index, StringComparer.Ordinal);
        XElement TextCell(string reference, string value) =>
            new(Excel + "c", new XAttribute("r", reference), new XAttribute("t", "s"),
                new XElement(Excel + "v", stringIndexes[value]));

        SavePackage(outputPath, archive =>
        {
            AddManifest(archive,
                ("/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"),
                ("/xl/worksheets/sheet1.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"),
                ("/xl/sharedStrings.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"));
            AddRelationships(archive, "_rels/.rels", ("rId1", "officeDocument", "xl/workbook.xml"));
            AddRelationships(archive, "xl/_rels/workbook.xml.rels", ("rId1", "worksheet", "worksheets/sheet1.xml"),
                ("rId2", "sharedStrings", "sharedStrings.xml"));
            // Shared strings store recognized content as literal text, never as a formula.
            AddPart(archive, "xl/sharedStrings.xml", new XElement(Excel + "sst",
                new XAttribute("count", lines.Length + 2), new XAttribute("uniqueCount", values.Length),
                values.Select(value => new XElement(Excel + "si", PreservedText(Excel + "t", EscapeSpreadsheetText(value))))));
            AddPart(archive, "xl/workbook.xml", new XElement(Excel + "workbook",
                new XElement(Excel + "sheets", new XElement(Excel + "sheet",
                    new XAttribute("name", "OCR Text"), new XAttribute("sheetId", 1),
                    new XAttribute(XNamespace.Get(OfficeRel.TrimEnd('/')) + "id", "rId1")))));
            AddPart(archive, "xl/worksheets/sheet1.xml", new XElement(Excel + "worksheet",
                new XElement(Excel + "cols",
                    new XElement(Excel + "col", new XAttribute("min", 2), new XAttribute("max", 2),
                        new XAttribute("width", 65), new XAttribute("customWidth", 1))),
                new XElement(Excel + "sheetData",
                    new XElement(Excel + "row", new XAttribute("r", 1), TextCell("A1", "Row"), TextCell("B1", "Text")),
                    lines.Select((line, index) =>
                    {
                        string row = (index + 2).ToString(CultureInfo.InvariantCulture);
                        return new XElement(Excel + "row", new XAttribute("r", row),
                            new XElement(Excel + "c", new XAttribute("r", $"A{row}"),
                                new XElement(Excel + "v", index + 1)),
                            TextCell($"B{row}", line));
                    }))));
        });
    }

    /// <summary>Writes actual recognized grid positions, without synthetic row numbers or formula cells.</summary>
    internal static void SaveTableXlsx(string outputPath, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (rows.Count < 2 || rows.Count > 24 || rows[0].Count < 2 || rows[0].Count > 16 ||
            rows.Count * rows[0].Count > RuledTableGrid.MaxCells ||
            rows.Any(row => row.Count != rows[0].Count))
            throw new ArgumentException("টেবিলের সারি ও কলাম একই গ্রিডে থাকতে হবে।");

        int columns = rows[0].Count;
        var strings = new List<string>();
        var cache = new Dictionary<string, int>(StringComparer.Ordinal);
        bool anyText = false;
        var xmlRows = new List<XElement>();
        for (int r = 0; r < rows.Count; r++)
        {
            string rowNumber = (r + 1).ToString(CultureInfo.InvariantCulture);
            var xmlRow = new XElement(Excel + "row", new XAttribute("r", rowNumber));
            for (int c = 0; c < columns; c++)
            {
                string value = string.Join("\n", GetLines(rows[r][c] ?? ""));
                if (value.Length > 32_767) throw new ArgumentException("একটি Excel সেলের লেখা ৩২,৭৬৭ অক্ষরের বেশি হতে পারবে না।");
                anyText |= !string.IsNullOrWhiteSpace(value);
                if (!cache.TryGetValue(value, out int index))
                {
                    index = strings.Count;
                    cache.Add(value, index);
                    strings.Add(value);
                }
                xmlRow.Add(new XElement(Excel + "c", new XAttribute("r", $"{(char)('A' + c)}{rowNumber}"),
                    new XAttribute("t", "s"), new XElement(Excel + "v", index)));
            }
            xmlRows.Add(xmlRow);
        }
        if (!anyText) throw new ArgumentException("খালি স্বীকৃতি থেকে টেবিল এক্সপোর্ট করা যাবে না।");

        SavePackage(outputPath, archive =>
        {
            AddManifest(archive,
                ("/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"),
                ("/xl/worksheets/sheet1.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"),
                ("/xl/sharedStrings.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"));
            AddRelationships(archive, "_rels/.rels", ("rId1", "officeDocument", "xl/workbook.xml"));
            AddRelationships(archive, "xl/_rels/workbook.xml.rels", ("rId1", "worksheet", "worksheets/sheet1.xml"),
                ("rId2", "sharedStrings", "sharedStrings.xml"));
            AddPart(archive, "xl/sharedStrings.xml", new XElement(Excel + "sst",
                new XAttribute("count", rows.Count * columns), new XAttribute("uniqueCount", strings.Count),
                strings.Select(value => new XElement(Excel + "si", PreservedText(Excel + "t", EscapeSpreadsheetText(value))))));
            AddPart(archive, "xl/workbook.xml", new XElement(Excel + "workbook",
                new XElement(Excel + "sheets", new XElement(Excel + "sheet",
                    new XAttribute("name", "OCR Table"), new XAttribute("sheetId", 1),
                    new XAttribute(XNamespace.Get(OfficeRel.TrimEnd('/')) + "id", "rId1")))));
            string corner = ((char)('A' + columns - 1)).ToString() + rows.Count.ToString(CultureInfo.InvariantCulture);
            AddPart(archive, "xl/worksheets/sheet1.xml", new XElement(Excel + "worksheet",
                new XElement(Excel + "dimension", new XAttribute("ref", "A1:" + corner)),
                new XElement(Excel + "cols", new XElement(Excel + "col",
                    new XAttribute("min", 1), new XAttribute("max", columns),
                    new XAttribute("width", 24), new XAttribute("customWidth", 1))),
                new XElement(Excel + "sheetData", xmlRows)));
        }, overwrite: false);
    }

    // SpreadsheetML reserves _xHHHH_ (including the encoded underscore) even inside plain strings.
    private static string EscapeSpreadsheetText(string value) =>
        System.Text.RegularExpressions.Regex.Replace(value, "_(?=x[0-9a-fA-F]{4}_)", "_x005F_");

    private static XElement PreservedText(XName name, string value) =>
        new(name, new XAttribute(XNamespace.Xml + "space", "preserve"), value);

    private static string[] GetLines(string text)
    {
        var cleanText = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
            if (rune.Value > 0xFFFF || XmlConvert.IsXmlChar((char)rune.Value))
                cleanText.Append(rune.ToString());
        return cleanText.ToString().ReplaceLineEndings("\n").Split('\n');
    }

    private static void AddManifest(ZipArchive archive, params (string PartName, string ContentType)[] parts) =>
        AddPart(archive, "[Content_Types].xml", new XElement(PackageTypes + "Types",
            new XElement(PackageTypes + "Default", new XAttribute("Extension", "rels"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(PackageTypes + "Default", new XAttribute("Extension", "xml"),
                new XAttribute("ContentType", "application/xml")),
            parts.Select(part => new XElement(PackageTypes + "Override",
                new XAttribute("PartName", part.PartName), new XAttribute("ContentType", part.ContentType)))));

    private static void AddRelationships(ZipArchive archive, string path, params (string Id, string Type, string Target)[] relationships) =>
        AddPart(archive, path, new XElement(PackageRels + "Relationships",
            relationships.Select(r => new XElement(PackageRels + "Relationship",
                new XAttribute("Id", r.Id), new XAttribute("Type", OfficeRel + r.Type), new XAttribute("Target", r.Target)))));

    private static void AddPart(ZipArchive archive, string name, XElement document)
    {
        using var stream = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
        document.Save(stream, SaveOptions.DisableFormatting);
    }

    private static void SavePackage(string outputPath, Action<ZipArchive> write, bool overwrite = true)
    {
        string dest = Path.GetFullPath(outputPath);
        string tmp = Path.Combine(Path.GetDirectoryName(dest)!, $".camlab-{Guid.NewGuid():N}.tmp");
        bool ownsTemp = false;
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
            {
                ownsTemp = true;
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                    write(archive);
                stream.Flush(flushToDisk: true);
            }
            File.Move(tmp, dest, overwrite);
        }
        finally
        {
            if (ownsTemp)
            {
                try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
