namespace CamLabDesktop;

public sealed partial class MainForm
{
    private bool _passportSingleExportBusy;

    private void ExportSinglePassport()
    {
        if (_passportSingleExportBusy)
        { MessageBox.Show(this, "আগের ছবির যাচাই এখনও চলছে।", "camlab"); return; }
        var source = _originalPassport;
        var raw = _rawPassportBmp;
        var analysis = _analysis;
        if (source == null || raw == null || analysis == null || _singlePassportBmp == null)
        { MessageBox.Show(this, "প্রথমে একটি ছবি ইমপোর্ট করুন।", "camlab"); return; }
        using var dialog = new Form { Text = "camlab • একক পাসপোর্ট ছবি", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false,
            FlowDirection = FlowDirection.TopDown, Padding = new Padding(12) };
        dialog.Controls.Add(flow);
        flow.Controls.Add(new Label { AutoSize = true, Text = $"বর্তমান ক্রপ {_photoMmW:0.###} × {_photoMmH:0.###} mm • A4 সেটিং বদলাবে না।" });
        var format = new ComboBox { Width = 190, DropDownStyle = ComboBoxStyle.DropDownList };
        format.Items.AddRange(new object[] { "PNG (Lossless)", "JPEG" });
        format.SelectedIndex = 0;
        flow.Controls.Add(format);
        var settings = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var dpi = new NumericUpDown { Minimum = 72, Maximum = 600, Value = 300, Width = 70 };
        var constrain = new CheckBox { Text = "সর্বোচ্চ KiB", AutoSize = true };
        var cap = new NumericUpDown { Minimum = 1, Maximum = 32768, Value = 100, Enabled = false, Width = 78 };
        settings.Controls.AddRange(new Control[] { new Label { Text = "DPI", AutoSize = true }, dpi, constrain, cap });
        flow.Controls.Add(settings);
        var status = new Label { AutoSize = true, MaximumSize = new Size(440, 0) };
        flow.Controls.Add(status);
        var sample = new PictureBox { Width = 245, Height = 155, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Gainsboro, Visible = false };
        flow.Controls.Add(sample);
        void ClearSample()
        {
            var old = sample.Image; sample.Image = null; sample.Visible = false; old?.Dispose();
        }
        var buttons = new FlowLayoutPanel { AutoSize = true };
        var prepare = new Button { AutoSize = true, Text = "মাপ ও ফাইল যাচাই" };
        var save = new Button { AutoSize = true, Text = "নতুন কপি সেভ", Enabled = false };
        buttons.Controls.AddRange(new Control[] { prepare, save });
        flow.Controls.Add(buttons);
        PassportSingleExport.Prepared? result = null;
        bool busy = false;
        void Clear()
        {
            result = null; save.Enabled = false; ClearSample();
            cap.Enabled = constrain.Checked && !busy;
            status.Text = "ফল যাচাই করে ঠিক কত বাইট হবে দেখুন।";
        }
        foreach (var field in new[] { dpi, cap }) field.ValueChanged += (_, _) => Clear();
        constrain.CheckedChanged += (_, _) => Clear();
        format.SelectedIndexChanged += (_, _) => Clear();
        Clear();
        prepare.Click += async (_, _) =>
        {
            Clear();
            busy = _passportSingleExportBusy = true; format.Enabled = settings.Enabled = prepare.Enabled = false;
            status.Text = "মূল ছবি থেকে নতুন কপি তৈরি হচ্ছে…";
            try
            {
                int density = (int)dpi.Value;
                bool jpeg = format.SelectedIndex == 1;
                int? limit = constrain.Checked ? (int)cap.Value : null;
                var size = PassportSingleDensity.Dimensions((decimal)_photoMmW, (decimal)_photoMmH, density);
                int turns = _passportQuarterTurns, pw = raw.Width, ph = raw.Height;
                int previewW = _singlePassportBmp.Width, previewH = _singlePassportBmp.Height;
                float zoom = _userZoom, panX = _panX, panY = _panY;
                int suit = _cbSuit.SelectedIndex;
                Color color = _bgColor;
                using var mask = _replaceBg && _cutoutPassportBmp != null ? (Bitmap)_cutoutPassportBmp.Clone() : null;
                var prepared = await Task.Run(() => PassportSingleExport.RenderAndEncode(source, turns, pw, ph, analysis,
                    zoom, panX, panY, suit, color, mask, previewW, previewH, size.Width, size.Height, density, jpeg, limit));
                if (dialog.IsDisposed || !dialog.Visible) return;
                using var bytes = new MemoryStream(prepared.Bytes, writable: false);
                using var decoded = Image.FromStream(bytes);
                float factor = Math.Min(sample.Width / (float)decoded.Width, sample.Height / (float)decoded.Height);
                sample.Image = new Bitmap(decoded, Math.Max(1, (int)Math.Round(decoded.Width * factor)), Math.Max(1, (int)Math.Round(decoded.Height * factor)));
                sample.Visible = true;
                result = prepared;
                status.Text = $"{prepared.Width} × {prepared.Height} px • {prepared.Dpi} DPI • {prepared.Bytes.Length:N0} বাইট ({prepared.Bytes.Length / 1024d:0.###} KiB)" +
                    (prepared.Quality.HasValue ? $" • JPEG quality {prepared.Quality.Value}" : "") +
                    (prepared.Upsampled ? "\nএই মাপের জন্য মূল ক্রপের পিক্সেল বড় হয়েছে; নতুন ডিটেইল যোগ হয়নি।" : "");
                save.Enabled = true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
            { if (!dialog.IsDisposed && dialog.Visible) status.Text = ex.Message; }
            finally
            {
                busy = _passportSingleExportBusy = false;
                if (!dialog.IsDisposed && dialog.Visible)
                { format.Enabled = settings.Enabled = prepare.Enabled = true; cap.Enabled = constrain.Checked; }
            }
        };
        save.Click += (_, _) =>
        {
            if (result is not { } prepared) return;
            using var target = new SaveFileDialog
            {
                Filter = prepared.Jpeg ? "JPEG|*.jpg;*.jpeg" : "PNG|*.png",
                DefaultExt = prepared.Jpeg ? "jpg" : "png", OverwritePrompt = false,
                FileName = $"camlab_Passport_{prepared.Dpi}dpi"
            };
            if (target.ShowDialog(dialog) != DialogResult.OK) return;
            try
            {
                PassportSingleExport.SaveNew(prepared, target.FileName, source.Path);
                MessageBox.Show(dialog, $"নতুন ছবি সেভ হয়েছে: {prepared.Bytes.Length:N0} বাইট।", "camlab");
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            { MessageBox.Show(dialog, ex.Message, "camlab"); }
        };
        try { dialog.ShowDialog(this); }
        finally { ClearSample(); }
    }
}
