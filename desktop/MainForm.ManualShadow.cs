using System.Runtime.InteropServices;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private void OpenManualPaperShadow()
    {
        if (_docRawPages.Count == 0)
        { MessageBox.Show(this, "প্রথমে ডকুমেন্ট পৃষ্ঠা যোগ করুন।", "camlab"); return; }
        var original = _docRawPages[_docCurrentIndex];
        if ((long)original.Width * original.Height > ManualPaperShadow.MaxImagePixels)
        { MessageBox.Show(this, "এই টুলে সর্বোচ্চ ১২ মেগাপিক্সেলের পৃষ্ঠা ব্যবহার করুন।", "camlab"); return; }
        using var dlg = new Form { Text = "camlab • পেজের হালকা ছায়া কমান",
            Width = 900, Height = 720, MinimumSize = new Size(620, 430), StartPosition = FormStartPosition.CenterParent };
        var preview = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(30, 41, 59), Cursor = Cursors.Cross };
        var controls = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10) };
        var info = new Label { Dock = DockStyle.Top, Height = 38, Padding = new Padding(8, 5, 8, 0),
            Text = "ফিল্টার ছাড়া বর্তমান পেজ। টেনে বা % দিয়ে জায়গা বাছুন। আঙুল বা ঢাকা লেখা ফেরানো যায় না।" };
        dlg.Controls.Add(preview); dlg.Controls.Add(controls); dlg.Controls.Add(info);
        NumericUpDown Edge(string label, decimal start)
        {
            controls.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            var field = new NumericUpDown { Width = 67, DecimalPlaces = 1, Increment = .5m, Minimum = 0, Maximum = 100, Value = start };
            controls.Controls.Add(field);
            return field;
        }
        var left = Edge("বাম %", 20); var top = Edge("ওপর %", 20);
        var right = Edge("ডান %", 60); var bottom = Edge("নিচ %", 60);
        var apply = new Button { Text = "ছায়া কমান", AutoSize = true };
        var undo = new Button { Text = "Undo", AutoSize = true };
        var reset = new Button { Text = "Reset", AutoSize = true };
        var save = new Button { Text = "নতুন PNG কপি", AutoSize = true };
        controls.Controls.AddRange(new Control[] { apply, undo, reset, save });
        var status = new Label { AutoSize = true, Padding = new Padding(4, 5, 0, 0) };
        controls.Controls.Add(status);
        Bitmap? corrected = null;
        PointF? start = null;
        RectangleF FittedImage()
        {
            float scale = Math.Min(preview.ClientSize.Width / (float)original.Width, preview.ClientSize.Height / (float)original.Height);
            float w = original.Width * scale, h = original.Height * scale;
            return new((preview.Width - w) / 2, (preview.Height - h) / 2, w, h);
        }
        bool Valid() => left.Value < right.Value && top.Value < bottom.Value;
        void RefreshUi()
        {
            apply.Enabled = corrected == null && Valid();
            undo.Enabled = save.Enabled = corrected != null;
            foreach (var field in new[] { left, top, right, bottom }) field.Enabled = corrected == null;
            preview.Invalidate();
        }
        preview.Paint += (_, e) =>
        {
            var fit = FittedImage();
            if (fit.IsEmpty) return;
            e.Graphics.DrawImage(corrected ?? original, fit);
            if (corrected != null || !Valid()) return;
            using var pen = new Pen(Color.DeepSkyBlue, 2f);
            e.Graphics.DrawRectangle(pen, fit.Left + fit.Width * (float)left.Value / 100, fit.Top + fit.Height * (float)top.Value / 100,
                fit.Width * (float)(right.Value - left.Value) / 100, fit.Height * (float)(bottom.Value - top.Value) / 100);
        };
        PointF Fraction(Point p, RectangleF fit) => new(Math.Clamp((p.X - fit.Left) / fit.Width, 0f, 1f),
            Math.Clamp((p.Y - fit.Top) / fit.Height, 0f, 1f));
        void Drag(Point p)
        {
            if (start is not { } origin) return;
            var fit = FittedImage();
            if (fit.IsEmpty) return;
            var at = Fraction(p, fit);
            decimal Pct(float v) => Math.Clamp(Math.Round((decimal)v * 100, 1), 0m, 100m);
            left.Value = Pct(Math.Min(origin.X, at.X)); right.Value = Pct(Math.Max(origin.X, at.X));
            top.Value = Pct(Math.Min(origin.Y, at.Y)); bottom.Value = Pct(Math.Max(origin.Y, at.Y));
        }
        preview.MouseDown += (_, e) =>
        {
            var fit = FittedImage();
            if (e.Button != MouseButtons.Left || corrected != null || !fit.Contains(e.Location)) return;
            start = Fraction(e.Location, fit); preview.Capture = true; Drag(e.Location);
        };
        preview.MouseMove += (_, e) => Drag(e.Location);
        preview.MouseUp += (_, e) =>
        { if (e.Button == MouseButtons.Left && start != null) { Drag(e.Location); start = null; preview.Capture = false; } };
        preview.MouseCaptureChanged += (_, _) => { if (!preview.Capture) start = null; };
        preview.Resize += (_, _) => preview.Invalidate();
        foreach (var field in new[] { left, top, right, bottom }) field.ValueChanged += (_, _) => RefreshUi();
        apply.Click += (_, _) =>
        {
            var region = ManualPaperShadow.FromPercent(original.Width, original.Height, left.Value, top.Value, right.Value, bottom.Value);
            if (!ManualPaperShadow.ValidSize(region.Width, region.Height))
            { status.Text = "১৬ × ১৬ পিক্সেল থেকে ২ মেগাপিক্সেলের অংশ বাছুন।"; return; }
            try
            {
                corrected = ManualPaperShadowBitmap.CreateCopy(original, region, out int changed);
                status.Text = corrected == null ? "যথেষ্ট হালকা ধূসর কাগজ নেই। ঢাকা অংশ পূরণ করা হয়নি।" :
                    $"{changed:N0} পিক্সেল উজ্জ্বল। মূল পৃষ্ঠা অক্ষত। নতুন নির্বাচন করতে Undo করুন।";
                RefreshUi();
            }
            catch (Exception ex) when (ex is ArgumentException or ExternalException)
            { MessageBox.Show(dlg, ex.Message, "camlab"); }
        };
        void Revert()
        {
            corrected?.Dispose(); corrected = null;
            status.Text = "অপরিবর্তিত পৃষ্ঠা দেখানো হচ্ছে।"; RefreshUi();
        }
        undo.Click += (_, _) => Revert();
        reset.Click += (_, _) =>
        {
            Revert(); left.Value = top.Value = 20; right.Value = bottom.Value = 60;
        };
        save.Click += (_, _) =>
        {
            if (corrected == null) return;
            using var target = new SaveFileDialog { Filter = "PNG Files|*.png", FileName = "camlab_Paper_Shadow_Copy.png", OverwritePrompt = false };
            if (target.ShowDialog(dlg) != DialogResult.OK) return;
            try { ManualPaperShadowBitmap.SavePngNewCopy(corrected, target.FileName); status.Text = "নতুন PNG কপি সংরক্ষিত। মূল পৃষ্ঠা অক্ষত।"; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
            { MessageBox.Show(dlg, ex.Message, "camlab"); }
        };
        try { RefreshUi(); dlg.ShowDialog(this); }
        finally { corrected?.Dispose(); }
    }
}
