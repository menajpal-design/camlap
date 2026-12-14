using CamLabDesktop;

static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
const int w = 240, h = 140;
byte[] spread = Enumerable.Repeat((byte)245, w * h).ToArray();
// Synthetic bound spread: rough printed rows, bright facing paper, off-center spine shadow.
for (int y = 0; y < h; y++)
for (int x = 0; x < w; x++)
{
    if (x is >= 96 and <= 102) spread[y * w + x] = 60;
    else if (y % 13 < 3 && ((x > 10 && x < 89) || (x > 113 && x < 227)) && x % 8 < 6)
        spread[y * w + x] = 25;
}
Check(Math.Abs(BookSpreadSplit.SuggestVerticalGutter(w, h, spread)!.Value - 41.25m) < 1, "Off-center gutter not found");
var split = new BookSpreadSplit(w, h, 41.25m, 56.25m);
Check(split.Cut(0) == 99 && split.Cut(h - 1) == 135, "Editable endpoints not mapped");
for (int y = 0; y < h; y++)
{
    ReadOnlySpan<byte> row = spread.AsSpan(y * w, w);
    byte[] left = new byte[split.FirstWidth], right = new byte[split.SecondWidth];
    split.PartitionRow(y, row, left, right, 1);
    int cut = split.Cut(y), count = w - cut;
    Check(left.AsSpan(0, cut).SequenceEqual(row[..cut]) && right.AsSpan(right.Length - count).SequenceEqual(row[cut..]),
        "Pixels were modified, omitted, or assigned out of order");
    Check(left.Skip(cut).All(x => x == 255) && right.Take(right.Length - count).All(x => x == 255), "Padding not white");
}
Array.Fill(spread, (byte)245);
for (int y = 0; y < h; y++)
    for (int x = 0; x < w; x++)
        if (x is >= 96 and <= 102 or >= 149 and <= 155) spread[y * w + x] = 60;
Check(BookSpreadSplit.SuggestVerticalGutter(w, h, spread) == null, "Ambiguous double gutter accepted");
Array.Fill(spread, (byte)245);
Check(BookSpreadSplit.SuggestVerticalGutter(w, h, spread) == null, "Blank input invented a gutter");
Console.WriteLine("Book spread: evidenced off-center gutter, ambiguous/blank rejection, slanted pixel partition.");
