using System.Globalization;

namespace CamLabDesktop;

/// <summary>Page text in recognizer reading order, retaining only evidenced paragraph and line boundaries.</summary>
internal sealed record OcrLayoutPage(IReadOnlyList<IReadOnlyList<string>> Paragraphs)
{
    internal const int MaxPages = 12, MaxTextLength = 1_000_000;

    internal string ReviewText => string.Join("\n\n", Paragraphs.Select(paragraph => string.Join("\n", paragraph)));

    internal static OcrLayoutPage FromManualText(string text)
    {
        if (text.Length > MaxTextLength) throw new ArgumentException("OCR review text is too large.");
        return new(text.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.None)
            .Select(paragraph => (IReadOnlyList<string>)paragraph.Split('\n')).ToArray());
    }

    internal static OcrLayoutPage FromTesseractTsv(string tsv)
    {
        if (tsv.Length > 8 * MaxTextLength) throw new InvalidDataException("The OCR layout output is too large.");
        using var reader = new StringReader(tsv);
        string? row = reader.ReadLine();
        var paragraphs = new List<IReadOnlyList<string>>();
        List<string>? lines = null;
        var words = new List<string>();
        (int Block, int Paragraph, int Line)? previous = null;
        int textLength = 0;
        // Native GetTsvText may omit its header; the CLI tsv output includes it.
        if (row?.StartsWith("level\t", StringComparison.Ordinal) == true) row = reader.ReadLine();
        for (; row != null; row = reader.ReadLine())
        {
            if (row.Length == 0) continue;
            var columns = row.Split('\t', 12);
            if (columns.Length != 12 || !int.TryParse(columns[0], NumberStyles.None, CultureInfo.InvariantCulture, out int level))
                throw new InvalidDataException("The OCR recognizer returned an invalid layout row.");
            if (level != 5 || string.IsNullOrWhiteSpace(columns[11])) continue;
            int Coordinate(int index)
            {
                if (!int.TryParse(columns[index], NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < 1)
                    throw new InvalidDataException("The OCR recognizer returned an invalid text group.");
                return value;
            }
            var group = (Block: Coordinate(2), Paragraph: Coordinate(3), Line: Coordinate(4));
            if (group != previous)
            {
                if (words.Count > 0) { lines!.Add(string.Join(" ", words)); words.Clear(); }
                if (previous is not { } prior || group.Block != prior.Block || group.Paragraph != prior.Paragraph)
                { lines = new List<string>(); paragraphs.Add(lines); }
                previous = group;
            }
            var word = columns[11].Trim();
            textLength += word.Length + 1;
            if (textLength > MaxTextLength) throw new InvalidDataException("Recognized text is too large.");
            words.Add(word);
        }
        if (words.Count > 0) lines!.Add(string.Join(" ", words));
        return new(paragraphs);
    }
}
