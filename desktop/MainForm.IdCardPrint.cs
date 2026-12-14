namespace CamLabDesktop;

public sealed partial class MainForm
{
    private Bitmap? _idFrontSource, _idBackSource;

    private void ResetIdCardSide(bool front)
    {
        var original = front ? _idFrontSource : _idBackSource;
        if (original != null) SetIdCardSide(front, new Bitmap(original));
    }

    private void SetIdCardSide(bool front, Bitmap replacement)
    {
        if (front)
        {
            var previous = _idFrontBmp;
            _idFrontBmp = replacement;
            _pbIdFront.Image = replacement;
            previous?.Dispose();
        }
        else
        {
            var previous = _idBackBmp;
            _idBackBmp = replacement;
            _pbIdBack.Image = replacement;
            previous?.Dispose();
        }
        RefreshIdCardSheet();
    }

    private void ShowExactIdCardPrint()
    {
        var front = _idFrontBmp;
        var back = _idBackBmp;
        if (front == null || back == null)
        {
            MessageBox.Show(this, "প্রথমে সামনের ও পেছনের ছবি যোগ করুন।", "camlab");
            return;
        }
        try { IdCardPrintPdf.ValidateAspect(front.Width, front.Height); IdCardPrintPdf.ValidateAspect(back.Width, back.Height); }
        catch (ArgumentException ex) { MessageBox.Show(this, ex.Message, "camlab"); return; }

        using var dialog = new Form { Text = "camlab • ID-1 A4", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        var flow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };
        dialog.Controls.Add(flow);
        flow.Controls.Add(new Label { AutoSize = true, Text = "85.60 × 53.98 mm • A4\nActual Size (100%) দিয়ে প্রিন্ট করুন। Fit নয়।" });
        var axis = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        axis.Items.AddRange(new object[] { "ওপর–নিচ", "পাশাপাশি" });
        axis.SelectedIndex = 0;
        flow.Controls.Add(axis);
        NumericUpDown Field(string label, decimal value)
        {
            flow.Controls.Add(new Label { Text = label, AutoSize = true });
            var input = new NumericUpDown { Maximum = 100, Value = value, DecimalPlaces = 1 };
            flow.Controls.Add(input);
            return input;
        }
        var margin = Field("ন্যূনতম মার্জিন (mm)", 8);
        var gap = Field("দুই ছবির ব্যবধান (mm)", 6);
        var save = new Button { Text = "PDF সেভ", AutoSize = true };
        flow.Controls.Add(save);
        save.Click += (_, _) =>
        {
            try
            {
                bool horizontal = axis.SelectedIndex == 1;
                IdCardPrintPdf.Layout(horizontal, margin.Value, gap.Value);
                using var target = new SaveFileDialog { Filter = "PDF Files|*.pdf", FileName = "camlab_ID-1_A4_ActualSize.pdf" };
                if (target.ShowDialog(dialog) != DialogResult.OK) return;
                var f = new PassportPrintPdf.Raster(front.Width, front.Height, ReadPassportRgb(front));
                var b = new PassportPrintPdf.Raster(back.Width, back.Height, ReadPassportRgb(back));
                PublishPassportFile(target.FileName, stream => IdCardPrintPdf.Write(stream, horizontal, margin.Value, gap.Value, f, b));
                MessageBox.Show(dialog, "PDF সংরক্ষিত। A4 এবং Actual Size (100%) দিয়ে প্রিন্ট করুন।", "camlab");
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
            { MessageBox.Show(dialog, ex.Message, "camlab"); }
        };
        dialog.ShowDialog(this);
    }
}
