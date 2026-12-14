using PdfSharp.Pdf.IO;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private async Task OpenPdfStickyNote()
    {
        using var picker = new OpenFileDialog { Filter = "PDF Files|*.pdf" };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            using var input = new FileStream(picker.FileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var document = await Task.Run(() => PdfStickyNote.OpenForCopy(input));
            using var dialog = new Form { Text = "camlab • PDF স্টিকি নোট", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.TopDown, Padding = new Padding(12) };
            dialog.Controls.Add(flow);
            flow.Controls.Add(new Label { Text = "মূল PDF অপরিবর্তিত থাকবে। নোটটি নতুন PDF কপিতে থাকবে।", AutoSize = true });
            flow.Controls.Add(new Label { Text = "পৃষ্ঠা নম্বর", AutoSize = true });
            var page = new NumericUpDown { Minimum = 1, Maximum = document.PageCount, Value = 1 };
            flow.Controls.Add(page);
            var right = new CheckBox { Text = "ওপরের ডান দিকে (বন্ধ থাকলে বাম দিকে)", Checked = true, AutoSize = true };
            flow.Controls.Add(right);
            var content = new TextBox { Multiline = true, Width = 380, Height = 105, ScrollBars = ScrollBars.Vertical, MaxLength = PdfStickyNote.MaxText };
            flow.Controls.Add(content);
            var save = new Button { Text = "নতুন PDF সেভ", AutoSize = true, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "বাতিল", AutoSize = true, DialogResult = DialogResult.Cancel };
            var buttons = new FlowLayoutPanel { AutoSize = true };
            buttons.Controls.AddRange(new Control[] { save, cancel }); flow.Controls.Add(buttons);
            save.Enabled = false;
            content.TextChanged += (_, _) => save.Enabled = !string.IsNullOrWhiteSpace(content.Text);
            dialog.AcceptButton = save; dialog.CancelButton = cancel;
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            using var destination = new SaveFileDialog { Filter = "PDF Files|*.pdf", FileName = Path.GetFileNameWithoutExtension(picker.FileName) + "_notes.pdf", OverwritePrompt = false };
            if (destination.ShowDialog(this) != DialogResult.OK) return;
            string text = content.Text;
            int number = (int)page.Value; bool placeRight = right.Checked;
            await Task.Run(() => PdfStickyNote.SaveNewCopy(document, number, text, placeRight, destination.FileName));
            MessageBox.Show(this, "স্টিকি নোটসহ নতুন PDF সংরক্ষিত।", "camlab");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or PdfReaderException or NotSupportedException or InvalidOperationException)
        { MessageBox.Show(this, ex.Message, "camlab"); }
    }
}
