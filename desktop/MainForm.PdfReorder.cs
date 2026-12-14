using PdfSharp.Pdf.IO;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private async Task OpenPdfReorder()
    {
        using var picker = new OpenFileDialog { Filter = "PDF Files|*.pdf" };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            string path = picker.FileName;
            var snapshot = await Task.Run(() => PdfHighlightSnapshot.Capture(path, PdfStickyNote.MaxBytes));
            using var stream = snapshot.OpenRead();
            using var document = await Task.Run(() =>
            {
                var doc = PdfStickyNote.OpenForCopy(stream);
                try { PdfStickyNote.RequireReorderSupport(doc); return doc; }
                catch { doc.Dispose(); throw; }
            });
            if (Disposing || IsDisposed) return;
            if (document.PageCount < 2) throw new ArgumentException("কমপক্ষে ২ পৃষ্ঠার PDF বেছে নিন।");
            using var dialog = new Form { Text = "camlab • PDF পৃষ্ঠার ক্রম", Width = 530, Height = 530,
                StartPosition = FormStartPosition.CenterParent, MinimumSize = new Size(480, 430) };
            var order = new ListBox { Dock = DockStyle.Fill };
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 66, Padding = new Padding(8) };
            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(8) };
            dialog.Controls.Add(order); dialog.Controls.Add(top); dialog.Controls.Add(footer);
            top.Controls.Add(new Label { Text = "মূল পৃষ্ঠা নম্বর → নতুন চূড়ান্ত অবস্থান। অন্য পৃষ্ঠার আপেক্ষিক ক্রম একই থাকবে।", AutoSize = true });
            top.SetFlowBreak(top.Controls[0], true);
            var from = new NumericUpDown { Minimum = 1, Maximum = document.PageCount, Value = 1, Width = 65 };
            var to = new NumericUpDown { Minimum = 1, Maximum = document.PageCount, Value = 2, Width = 65 };
            top.Controls.AddRange(new Control[] { new Label { Text = "মূল পৃষ্ঠা", AutoSize = true }, from,
                new Label { Text = "নতুন অবস্থান", AutoSize = true }, to });
            var confirmed = new CheckBox { Text = "এই ক্রম নিশ্চিত", AutoSize = true };
            var save = new Button { Text = "নতুন PDF কপি", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "বাতিল", DialogResult = DialogResult.Cancel, AutoSize = true };
            footer.Controls.AddRange(new Control[] { confirmed, save, cancel });
            dialog.CancelButton = cancel;
            void RefreshOrder()
            {
                confirmed.Checked = false;
                confirmed.Enabled = from.Value != to.Value;
                save.Enabled = false;
                order.Items.Clear();
                int count = document.PageCount;
                int[] result = from.Value == to.Value ? Enumerable.Range(1, count).ToArray() :
                    PdfStickyNote.PlannedOrder(count, (int)from.Value, (int)to.Value);
                order.Items.AddRange(result.Select((old, i) => (object)$"{i + 1} ← মূল পৃষ্ঠা {old}").ToArray());
                order.SelectedIndex = (int)to.Value - 1;
            }
            confirmed.CheckedChanged += (_, _) => save.Enabled = confirmed.Checked && from.Value != to.Value;
            from.ValueChanged += (_, _) => RefreshOrder(); to.ValueChanged += (_, _) => RefreshOrder();
            RefreshOrder();
            if (dialog.ShowDialog(this) != DialogResult.OK || !confirmed.Checked) return;
            using var target = new SaveFileDialog { Filter = "PDF Files|*.pdf", FileName = Path.GetFileNameWithoutExtension(path) + "_reordered.pdf", OverwritePrompt = false };
            if (target.ShowDialog(this) != DialogResult.OK) return;
            string destination = target.FileName;
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
                throw new IOException("মূল PDF-এর বদলে নতুন ফাইলের নাম দিন।");
            int first = (int)from.Value, last = (int)to.Value;
            await Task.Run(() => PdfStickyNote.SaveReorderedCopy(document, first, last, destination));
            if (!Disposing && !IsDisposed) MessageBox.Show(this, "নতুন ক্রমে PDF কপি সেভ হয়েছে।", "camlab");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or
            PdfReaderException or NotSupportedException or InvalidOperationException)
        { if (!Disposing && !IsDisposed) MessageBox.Show(this, ex.Message, "camlab"); }
    }
}
