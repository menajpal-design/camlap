using System.Drawing.Imaging;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private bool _layoutDocxActive;

    private async Task OpenLayoutDocx()
    {
        int count = _docFilteredPages.Count;
        if (_layoutDocxActive || count == 0) return;
        using var source = new Form { Text = "camlab • OCR Word", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        var options = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.TopDown, Padding = new Padding(12), Dock = DockStyle.Fill };
        source.Controls.Add(options);
        options.Controls.Add(new Label { AutoSize = true, Text = "বাংলা + English • সর্বোচ্চ ১২ পৃষ্ঠা।\nWord-এ পৃষ্ঠা, প্যারাগ্রাফ ও লাইন থাকবে; কলাম, ফন্ট বা ছবি পুনর্গঠন হবে না।" });
        options.Controls.Add(new Label { AutoSize = true, Text = "শুরুর পৃষ্ঠা" });
        var from = new NumericUpDown { Minimum = 1, Maximum = count, Value = _docCurrentIndex + 1 };
        options.Controls.Add(from);
        options.Controls.Add(new Label { AutoSize = true, Text = "শেষ পৃষ্ঠা" });
        var to = new NumericUpDown { Minimum = 1, Maximum = count, Value = Math.Min(count, _docCurrentIndex + OcrLayoutPage.MaxPages) };
        options.Controls.Add(to);
        var begin = new Button { Text = "OCR পর্যালোচনা", DialogResult = DialogResult.OK, AutoSize = true };
        options.Controls.Add(begin);
        source.AcceptButton = begin;
        void UpdateRange() => begin.Enabled = to.Value >= from.Value && to.Value - from.Value < OcrLayoutPage.MaxPages;
        from.ValueChanged += (_, _) => UpdateRange();
        to.ValueChanged += (_, _) => UpdateRange();
        if (source.ShowDialog(this) != DialogResult.OK) return;
        int first = (int)from.Value, last = (int)to.Value;
        _layoutDocxActive = true;
        var snapshots = new List<Bitmap>();
        try
        {
            var selected = _docFilteredPages.Skip(first - 1).Take(last - first + 1).ToArray();
            // Copy only selected editor pages before crossing to the worker. Bound total resident bitmap memory.
            if (selected.Sum(p => (long)p.Width * p.Height) > 32_000_000)
                throw new ArgumentException("কম পৃষ্ঠা বেছে নিন (প্রতি ব্যাচে সর্বোচ্চ ৩২ মেগাপিক্সেল)।");
            foreach (var image in selected) snapshots.Add(new Bitmap(image));
            var result = await Task.Run(() => ExtractLayoutPages(snapshots));
            foreach (var image in snapshots) image.Dispose();
            snapshots.Clear();
            if (!IsDisposed && !Disposing) ReviewLayoutDocx(result, first);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or Tesseract.TesseractException or TypeInitializationException or DllNotFoundException or System.Runtime.InteropServices.ExternalException)
        {
            if (!IsDisposed && !Disposing) MessageBox.Show(this, ex.Message, "camlab");
        }
        finally
        {
            foreach (var image in snapshots) image.Dispose();
            _layoutDocxActive = false;
        }
    }

    private static OcrLayoutPage[] ExtractLayoutPages(IReadOnlyList<Bitmap> images)
    {
        string? dir = NativeEngine.EnsureOfflineTessDataDir();
        if (dir == null || !File.Exists(Path.Combine(dir, "ben.traineddata")) || !File.Exists(Path.Combine(dir, "eng.traineddata")))
            throw new InvalidOperationException("এই টুলের জন্য অফলাইন বাংলা এবং English OCR মডেল দুটিই দরকার।");
        using var engine = new Tesseract.TesseractEngine(dir, "ben+eng", Tesseract.EngineMode.LstmOnly);
        var result = new List<OcrLayoutPage>();
        foreach (var image in images)
        {
            using var png = new MemoryStream();
            image.Save(png, ImageFormat.Png);
            using var pix = Tesseract.Pix.LoadFromMemory(png.ToArray());
            using var page = engine.Process(pix, Tesseract.PageSegMode.Auto);
            result.Add(OcrLayoutPage.FromTesseractTsv(page.GetTsvText(0)));
        }
        return result.ToArray();
    }

    private void ReviewLayoutDocx(OcrLayoutPage[] pages, int firstPage)
    {
        using var dlg = new Form { Text = "camlab • OCR Word পর্যালোচনা", Width = 720, Height = 560,
            StartPosition = FormStartPosition.CenterParent, MinimumSize = new Size(500, 350) };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8) };
        var current = new ComboBox { Width = 105, DropDownStyle = ComboBoxStyle.DropDownList };
        for (int i = 0; i < pages.Length; i++) current.Items.Add($"পৃষ্ঠা {firstPage + i}");
        var review = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical,
            Font = new Font("Segoe UI", 11f), MaxLength = OcrLayoutPage.MaxTextLength };
        var save = new Button { Text = "নতুন Word কপি", AutoSize = true };
        bar.Controls.AddRange(new Control[] { current, save, new Label { AutoSize = true, Text = "খালি লাইন = নতুন প্যারাগ্রাফ।" } });
        dlg.Controls.Add(review);
        dlg.Controls.Add(bar);
        int loaded = -1;
        void CommitReview()
        {
            if (loaded < 0) return;
            string text = review.Text.ReplaceLineEndings("\n");
            if (text != pages[loaded].ReviewText) pages[loaded] = OcrLayoutPage.FromManualText(text);
        }
        current.SelectedIndexChanged += (_, _) =>
        {
            CommitReview();
            loaded = current.SelectedIndex;
            review.Text = pages[loaded].ReviewText.ReplaceLineEndings(Environment.NewLine);
        };
        current.SelectedIndex = 0;
        save.Click += (_, _) =>
        {
            try
            {
                CommitReview();
                if (!pages.Any(page => !string.IsNullOrWhiteSpace(page.ReviewText)))
                { MessageBox.Show(dlg, "কোনো লেখা পাওয়া যায়নি।", "camlab"); return; }
                if (pages.Any(page => string.IsNullOrWhiteSpace(page.ReviewText)) &&
                    MessageBox.Show(dlg, "কিছু পাতায় লেখা পাওয়া যায়নি। ওই পাতাগুলো খালি রেখেই Word সেভ করবেন?", "camlab",
                        MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                using var target = new SaveFileDialog { Filter = "Word Files|*.docx", DefaultExt = "docx",
                    AddExtension = true, FileName = "camlab_OCR_Word.docx", OverwritePrompt = false };
                if (target.ShowDialog(dlg) != DialogResult.OK) return;
                if (!string.Equals(Path.GetExtension(target.FileName), ".docx", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("ফাইলের শেষ অংশ .docx হতে হবে।");
                OcrOfficeExporter.SaveLayoutDocx(target.FileName, pages);
                MessageBox.Show(dlg, "এডিটেবল Word কপি সংরক্ষিত। মূল ডকুমেন্ট অপরিবর্তিত।", "camlab");
                dlg.Close();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { MessageBox.Show(dlg, ex.Message, "camlab"); }
        };
        dlg.ShowDialog(this);
    }
}
