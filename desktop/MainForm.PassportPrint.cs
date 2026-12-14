using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private void ShowExactPassportPrint()
    {
        var raw = _rawPassportBmp;
        var analysis = _analysis;
        if (raw == null || analysis == null) { MessageBox.Show(this, "প্রথমে একটি ছবি ইমপোর্ট করুন।", "camlab"); return; }
        string lastPath = Path.Combine(Path.GetDirectoryName(_store.SettingsPath)!, "passport-print-layout.json");
        var preset = new PassportPrintPdf.Settings();
        var last = preset;
        try
        {
            if (File.Exists(lastPath) && new FileInfo(lastPath).Length <= 4096)
            {
                var saved = JsonSerializer.Deserialize<PassportPrintPdf.Settings>(File.ReadAllText(lastPath));
                if (saved != null) { PassportPrintPdf.Calculate(saved); last = saved; }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }

        using var dlg = new Form
        {
            Text = "camlab • পাসপোর্ট প্রিন্ট A4", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false
        };
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(14), Dock = DockStyle.Fill };
        dlg.Controls.Add(flow);
        flow.Controls.Add(new Label { Text = "A4 ল্যান্ডস্কেপ • প্রতি সারিতে ৪টি সোজা ছবি\nPDF প্রিন্ট: A4 এবং Actual Size (100%), Fit নয়।", AutoSize = true });
        NumericUpDown Field(string label, decimal min, decimal max, int places)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            row.Controls.Add(new Label { Text = label, Width = 180, TextAlign = ContentAlignment.MiddleLeft });
            var input = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = places, Width = 88, Increment = places == 0 ? 1m : .1m };
            row.Controls.Add(input);
            flow.Controls.Add(row);
            return input;
        }
        var w = Field("ছবির প্রস্থ (mm)", 12, 250, 3);
        var h = Field("ছবির উচ্চতা (mm)", 12, 250, 3);
        var mx = Field("বাম/ডান মার্জিন (mm)", 0, 148, 1);
        var my = Field("ওপর/নিচ মার্জিন (mm)", 0, 104, 1);
        var rows = Field("সারি", 1, 8, 0);
        var marks = new CheckBox { Text = "কাটার দাগ", AutoSize = true };
        flow.Controls.Add(marks);
        void Apply(PassportPrintPdf.Settings s)
        {
            w.Value = s.Width; h.Value = s.Height;
            mx.Value = s.HorizontalMargin; my.Value = s.VerticalMargin;
            rows.Value = s.Rows; marks.Checked = s.CutMarks;
        }
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        Button Button(string label, Action action)
        {
            var button = new Button { Text = label, AutoSize = true };
            button.Click += (_, _) => action();
            buttons.Controls.Add(button);
            return button;
        }
        Button("১.৪৮ × ১.৯৮ inch", () => { w.Value = preset.Width; h.Value = preset.Height; });
        Button("Last Size", () => Apply(last));
        var status = new Label { AutoSize = true, MaximumSize = new Size(365, 0) };
        var save = Button("PDF সেভ", () =>
        {
            try
            {
                var selected = Read();
                var sheet = PassportPrintPdf.Calculate(selected);
                using var target = new SaveFileDialog { Filter = "PDF Files|*.pdf", FileName = "camlab_Passport_A4_ActualSize.pdf" };
                if (target.ShowDialog(dlg) != DialogResult.OK) return;
                int Size(decimal mm) => (int)Math.Round(mm * 300m / 25.4m);
                using var portrait = NativeEngine.RenderPassportPhoto(raw, analysis, Size(selected.Width), Size(selected.Height),
                    _userZoom, _panX, _panY, _cbSuit.SelectedIndex, _bgColor, _replaceBg, _cutoutPassportBmp);
                var rgb = ReadPassportRgb(portrait);
                PublishPassportFile(target.FileName, stream => PassportPrintPdf.Write(stream, sheet, portrait.Width, portrait.Height, rgb));
                last = selected;
                try { PublishPassportFile(lastPath, stream => JsonSerializer.Serialize(stream, selected)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show(dlg, "PDF সংরক্ষিত। Last Size ডিস্কে সংরক্ষণ করা যায়নি।", "camlab");
                    return;
                }
                MessageBox.Show(dlg, "PDF সংরক্ষিত। A4-এ Actual Size (100%) দিয়ে প্রিন্ট করুন।", "camlab");
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or ExternalException)
            { MessageBox.Show(dlg, ex.Message, "camlab"); }
        });
        flow.Controls.Add(buttons);
        flow.Controls.Add(status);
        PassportPrintPdf.Settings Read() => new(w.Value, h.Value, mx.Value, my.Value, (int)rows.Value, marks.Checked);
        void UpdateStatus()
        {
            try { status.Text = $"{PassportPrintPdf.Calculate(Read()).Tiles.Length} ছবি • ২৯৭ × ২১০ mm"; save.Enabled = true; }
            catch (ArgumentException ex) { status.Text = ex.Message; save.Enabled = false; }
        }
        Apply(last);
        foreach (var input in new[] { w, h, mx, my, rows }) input.ValueChanged += (_, _) => UpdateStatus();
        marks.CheckedChanged += (_, _) => UpdateStatus();
        UpdateStatus();
        dlg.ShowDialog(this);
    }

    private static void PublishPassportFile(string path, Action<Stream> write)
    {
        string temp = Path.Combine(Path.GetDirectoryName(path)!, ".camlab-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { write(stream); stream.Flush(flushToDisk: true); }
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static byte[] ReadPassportRgb(Bitmap photo)
    {
        using var rgb = photo.Clone(new Rectangle(0, 0, photo.Width, photo.Height), PixelFormat.Format24bppRgb);
        var bits = rgb.LockBits(new Rectangle(0, 0, rgb.Width, rgb.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var output = new byte[checked(rgb.Width * rgb.Height * 3)];
            var bgr = new byte[rgb.Width * 3];
            for (int y = 0; y < rgb.Height; y++)
            {
                Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), bgr, 0, bgr.Length);
                for (int x = 0, i = y * bgr.Length; x < bgr.Length; x += 3, i += 3)
                { output[i] = bgr[x + 2]; output[i + 1] = bgr[x + 1]; output[i + 2] = bgr[x]; }
            }
            return output;
        }
        finally { rgb.UnlockBits(bits); }
    }
}
