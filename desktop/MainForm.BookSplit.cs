using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private void OpenBookSpread()
    {
        using var picker = new OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            using var spread = NativeEngine.LoadBitmapOriented(picker.FileName, 3200);
            PreviewBookSplit(spread);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or ExternalException or UnauthorizedAccessException)
        { MessageBox.Show(this, ex.Message, "camlab"); }
    }

    private void PreviewBookSplit(Bitmap spread, int? editorIndex = null)
    {
        if (spread.Width < 2 || spread.Height < 2 || (long)spread.Width * spread.Height > 24_000_000)
        { MessageBox.Show(this, "বইয়ের ছবির সীমা ২৪ মেগাপিক্সেল।", "camlab"); return; }
        using var dialog = new Form { Text = "camlab • বুক স্প্লিট", Width = 900, Height = 720,
            StartPosition = FormStartPosition.CenterParent, MinimumSize = new Size(520, 420) };
        var controls = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
        var preview = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(35, 39, 46) };
        dialog.Controls.Add(preview);
        dialog.Controls.Add(controls);
        controls.Controls.Add(new Label { AutoSize = true, Text = "উপর/নিচের গাটার (%)" });
        NumericUpDown Endpoint() => new() { Minimum = 10, Maximum = 90, DecimalPlaces = 1, Increment = .5m, Value = 50, Width = 67 };
        var top = Endpoint();
        var bottom = Endpoint();
        controls.Controls.Add(top);
        controls.Controls.Add(bottom);
        var reverse = new CheckBox { Text = "ডান পাতা আগে", AutoSize = true };
        controls.Controls.Add(reverse);
        var auto = new Button { Text = "গাটার প্রস্তাব", AutoSize = true };
        controls.Controls.Add(auto);
        var save = new Button { Text = "নতুন ২-পেজ PDF", AutoSize = true };
        controls.Controls.Add(save);
        controls.Controls.Add(new Label { AutoSize = true, Text = "লাল রেখা ভাগ দেখায়। মূল ছবি বদলাবে না। বাঁক সোজা করা হয় না।" });
        preview.Paint += (_, e) =>
        {
            if (preview.ClientSize.Width < 1 || preview.ClientSize.Height < 1) return;
            float scale = Math.Min(preview.ClientSize.Width / (float)spread.Width, preview.ClientSize.Height / (float)spread.Height);
            var r = new RectangleF((preview.Width - spread.Width * scale) / 2, (preview.Height - spread.Height * scale) / 2,
                spread.Width * scale, spread.Height * scale);
            e.Graphics.DrawImage(spread, r);
            using var pen = new Pen(Color.Red, 2);
            e.Graphics.DrawLine(pen, r.X + r.Width * (float)top.Value / 100, r.Top,
                r.X + r.Width * (float)bottom.Value / 100, r.Bottom);
        };
        preview.Resize += (_, _) => preview.Invalidate();
        top.ValueChanged += (_, _) => preview.Invalidate();
        bottom.ValueChanged += (_, _) => preview.Invalidate();
        auto.Click += (_, _) =>
        {
            int h = Math.Clamp((int)Math.Round(240.0 * spread.Height / spread.Width), 30, 320);
            using var sample = new Bitmap(spread, 240, h);
            byte[] gray = new byte[240 * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < 240; x++)
            {
                var pixel = sample.GetPixel(x, y);
                gray[y * 240 + x] = (byte)((299 * pixel.R + 587 * pixel.G + 114 * pixel.B) / 1000);
            }
            var suggested = BookSpreadSplit.SuggestVerticalGutter(240, h, gray);
            if (suggested is decimal pct) top.Value = bottom.Value = pct;
            else MessageBox.Show(dialog, "নির্ভরযোগ্য সোজা গাটার পাওয়া যায়নি। উপর ও নিচের বিভাজন নিজে ঠিক করুন।", "camlab");
        };
        save.Click += (_, _) =>
        {
            try
            {
                using var target = new SaveFileDialog { Filter = "PDF Files|*.pdf", FileName = "camlab_Book_Pages.pdf" };
                if (target.ShowDialog(dialog) != DialogResult.OK) return;
                var split = new BookSpreadSplit(spread.Width, spread.Height, top.Value, bottom.Value);
                using var left = new Bitmap(split.FirstWidth, split.Height, PixelFormat.Format32bppArgb);
                using var right = new Bitmap(split.SecondWidth, split.Height, PixelFormat.Format32bppArgb);
                CopyBookSpread(spread, left, right, split);
                PublishPassportFile(target.FileName, stream => SimplePdfWriter.WriteBitmapsAsPdf(
                    reverse.Checked ? new[] { right, left } : new[] { left, right }, stream, 210, 297, _store.Settings.PdfQuality));
                MessageBox.Show(dialog, "নতুন ২-পেজ PDF সংরক্ষিত। মূল ছবি অপরিবর্তিত।", "camlab");
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or ExternalException or UnauthorizedAccessException)
            { MessageBox.Show(dialog, ex.Message, "camlab"); }
        };
        if (editorIndex is int index)
        {
            var add = new Button { Text = "মূল রেখে ২ পেজ যোগ", AutoSize = true };
            controls.Controls.Add(add);
            add.Click += (_, _) =>
            {
                try
                {
                    var split = new BookSpreadSplit(spread.Width, spread.Height, top.Value, bottom.Value);
                    using var left = new Bitmap(split.FirstWidth, split.Height, PixelFormat.Format32bppArgb);
                    using var right = new Bitmap(split.SecondWidth, split.Height, PixelFormat.Format32bppArgb);
                    CopyBookSpread(spread, left, right, split);
                    AddBookPages(index, reverse.Checked ? right : left, reverse.Checked ? left : right);
                    dialog.Close();
                }
                catch (Exception ex) when (ex is ArgumentException or ExternalException or InvalidOperationException)
                { MessageBox.Show(dialog, ex.Message, "camlab"); }
            };
        }
        dialog.ShowDialog(this);
    }

    private void AddBookPages(int index, Bitmap first, Bitmap second)
    {
        Bitmap? rawFirst = null, rawSecond = null, renderedFirst = null, renderedSecond = null;
        try
        {
            int mode = _docPageFilters[index], brightness = _docPageBrightness[index], contrast = _docPageContrast[index];
            rawFirst = new Bitmap(first); rawSecond = new Bitmap(second);
            renderedFirst = NativeEngine.ApplyDocFilterWithAdjust(rawFirst, mode, brightness, contrast);
            renderedSecond = NativeEngine.ApplyDocFilterWithAdjust(rawSecond, mode, brightness, contrast);
            int count = _docRawPages.Count + 2;
            _docRawPages.EnsureCapacity(count); _docFilteredPages.EnsureCapacity(count);
            _docPageFilters.EnsureCapacity(count); _docPageBrightness.EnsureCapacity(count); _docPageContrast.EnsureCapacity(count);
            _docRawPages.Insert(index + 1, rawFirst); _docRawPages.Insert(index + 2, rawSecond);
            _docFilteredPages.Insert(index + 1, renderedFirst); _docFilteredPages.Insert(index + 2, renderedSecond);
            for (int i = index + 1; i <= index + 2; i++)
            {
                _docPageFilters.Insert(i, mode); _docPageBrightness.Insert(i, brightness); _docPageContrast.Insert(i, contrast);
            }
            rawFirst = rawSecond = renderedFirst = renderedSecond = null;
            _docCurrentIndex = index + 1;
            RefreshDocEditorUi();
        }
        finally
        { rawFirst?.Dispose(); rawSecond?.Dispose(); renderedFirst?.Dispose(); renderedSecond?.Dispose(); }
    }

    private static void CopyBookSpread(Bitmap source, Bitmap left, Bitmap right, BookSpreadSplit split)
    {
        // Draw into a 32-bit buffer so indexed and 24-bit imported formats are also supported.
        using var normalized = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(normalized))
        { g.Clear(Color.White); g.DrawImageUnscaled(source, 0, 0); }
        var src = normalized.LockBits(new Rectangle(0, 0, source.Width, source.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var a = left.LockBits(new Rectangle(0, 0, left.Width, left.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                var b = right.LockBits(new Rectangle(0, 0, right.Width, right.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    byte[] row = new byte[source.Width * 4], first = new byte[left.Width * 4], second = new byte[right.Width * 4];
                    for (int y = 0; y < split.Height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(src.Scan0, y * src.Stride), row, 0, row.Length);
                        split.PartitionRow(y, row, first, second, 4);
                        Marshal.Copy(first, 0, IntPtr.Add(a.Scan0, y * a.Stride), first.Length);
                        Marshal.Copy(second, 0, IntPtr.Add(b.Scan0, y * b.Stride), second.Length);
                    }
                }
                finally { right.UnlockBits(b); }
            }
            finally { left.UnlockBits(a); }
        }
        finally { normalized.UnlockBits(src); }
    }
}
