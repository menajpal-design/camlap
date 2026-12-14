using System.Drawing;
using System.Windows.Forms;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private void OpenOriginalResolutionExport()
    {
        using var inputDialog = new OpenFileDialog
        {
            Title = "এডিটের জন্য মূল JPG বা PNG বেছে নিন",
            Filter = "JPG / PNG|*.jpg;*.jpeg;*.png",
            CheckFileExists = true,
            Multiselect = false
        };
        if (inputDialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var input = OriginalResolutionImageExport.Open(inputDialog.FileName);
            ShowOriginalResolutionExportDialog(input, inputDialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            MessageBox.Show(this, $"মূল ছবিটি খোলা যায়নি: {ex.Message}", "Cam Lab");
        }
    }

    private void ShowOriginalResolutionExportDialog(OriginalResolutionImageExport input, string filePath)
    {
        using var dialog = new Form
        {
            Text = "মূল রেজোলিউশনে এডিট করা কপি",
            Font = Font,
            ClientSize = new Size(590, 300),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(12),
            AutoScroll = true
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label
        {
            Text = $"{Path.GetFileName(filePath)}  ·  {input.Header.Width} × {input.Header.Height} px",
            AutoSize = false, Dock = DockStyle.Top, Height = 25, AutoEllipsis = true
        });
        layout.Controls.Add(new Label
        {
            Text = "নির্বাচিত মূল ছবিতে ফিল্টার লাগিয়ে JPG/PNG কপি সেভ হবে। " +
                   "স্ক্যান এডিটরের ক্রপ, হাতের রোটেশন বা অন্য এডিট এখানে আসে না। " +
                   "একবারে ১টি ছবি: সর্বোচ্চ ২৪ মেগাপিক্সেল ও ৩২ MiB।",
            AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 0, 0, 6)
        });
        var filterRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        filterRow.Controls.Add(new Label { Text = "ফিল্টার", AutoSize = true, Margin = new Padding(3, 7, 8, 0) });
        var mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 174, AccessibleName = "কাগজের ফিল্টার" };
        mode.Items.AddRange(new object[] { "Magic Color", "Soft White" });
        mode.SelectedIndex = 0;
        filterRow.Controls.Add(mode);
        layout.Controls.Add(filterRow);
        var adjustments = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        var brightness = new NumericUpDown { Minimum = -50, Maximum = 50, Width = 62, AccessibleName = "উজ্জ্বলতা" };
        var contrast = new NumericUpDown { Minimum = -50, Maximum = 50, Width = 62, AccessibleName = "কনট্রাস্ট" };
        adjustments.Controls.Add(new Label { Text = "উজ্জ্বলতা", AutoSize = true, Margin = new Padding(3, 7, 8, 0) });
        adjustments.Controls.Add(brightness);
        adjustments.Controls.Add(new Label { Text = "কনট্রাস্ট", AutoSize = true, Margin = new Padding(12, 7, 8, 0) });
        adjustments.Controls.Add(contrast);
        layout.Controls.Add(adjustments);
        var status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
        layout.Controls.Add(status);
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft
        };
        var save = CreateAccentButton("কপি সেভ করুন", 145);
        var cancel = CreateOutlineButton("বন্ধ করুন", 105);
        cancel.DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;

        bool processing = false;
        dialog.FormClosing += (_, e) =>
        {
            if (processing && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        };
        save.Click += async (_, _) =>
        {
            if (processing) return;
            using var outputDialog = new SaveFileDialog
            {
                Title = "নতুন এডিট করা ছবিটি সেভ করুন",
                Filter = "PNG|*.png|JPG|*.jpg",
                FileName = Path.GetFileNameWithoutExtension(filePath) + "_edited.png",
                DefaultExt = "png",
                AddExtension = true,
                OverwritePrompt = false
            };
            if (outputDialog.ShowDialog(dialog) != DialogResult.OK) return;
            var filter = mode.SelectedIndex == 1 ? FullResolutionFilter.SoftWhite : FullResolutionFilter.MagicColor;
            int brightnessValue = (int)brightness.Value, contrastValue = (int)contrast.Value;
            string destination = outputDialog.FileName;
            processing = true;
            save.Enabled = cancel.Enabled = filterRow.Enabled = adjustments.Enabled = false;
            dialog.UseWaitCursor = true;
            status.Text = "মূল রেজোলিউশনে ফিল্টার লাগিয়ে কপি তৈরি হচ্ছে…";
            FullResolutionExportResult? result = null;
            try
            {
                result = await Task.Run(() => input.SaveNew(destination, filter, brightnessValue, contrastValue));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
                InvalidDataException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
            {
                status.Text = "কপি সেভ হয়নি।";
                MessageBox.Show(dialog, $"কপি সেভ করা যায়নি: {ex.Message}", "Cam Lab");
            }
            finally
            {
                processing = false;
                save.Enabled = cancel.Enabled = filterRow.Enabled = adjustments.Enabled = true;
                dialog.UseWaitCursor = false;
            }

            if (result is { } written)
            {
                MessageBox.Show(dialog, $"{written.Width} × {written.Height} px কপি সেভ হয়েছে। মূল ফাইল অপরিবর্তিত।", "Cam Lab");
                dialog.DialogResult = DialogResult.OK;
            }
        };
        dialog.ShowDialog(this);
    }
}
