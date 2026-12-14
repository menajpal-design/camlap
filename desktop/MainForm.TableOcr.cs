using System.Drawing;
using System.Windows.Forms;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private void OpenRuledTableExport()
    {
        using var inputDialog = new OpenFileDialog
        {
            Title = "সোজা রেখাযুক্ত ছাপা টেবিলের JPG বা PNG বেছে নিন",
            Filter = "JPG / PNG|*.jpg;*.jpeg;*.png",
            CheckFileExists = true,
            Multiselect = false
        };
        if (inputDialog.ShowDialog(this) != DialogResult.OK) return;
        string input = inputDialog.FileName;

        using var dialog = new Form
        {
            Text = "অফলাইন ছাপা টেবিল → Excel",
            Font = Font,
            ClientSize = new Size(785, 505),
            MinimumSize = new Size(610, 330),
            StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var guide = new Label
        {
            Text = "চারপাশ ও ভেতরের প্রতিটি রেখা স্পষ্ট এমন একটি সোজা ছাপা টেবিল ক্রপ করে দিন। " +
                   "রেখাহীন, বাঁকা বা জোড়া সেল সমর্থিত নয়। বাংলা ও ইংরেজি লেখা অফলাইনে পড়বে।",
            Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 8)
        };
        layout.Controls.Add(guide, 0, 0);
        var status = new Label { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 4, 0, 6) };
        void WrapLabels()
        {
            var width = new Size(Math.Max(100, dialog.ClientSize.Width - 38), 0);
            guide.MaximumSize = status.MaximumSize = width;
        }
        WrapLabels();
        dialog.Resize += (_, _) => WrapLabels();
        layout.Controls.Add(status, 0, 1);
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToOrderColumns = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells, RowHeadersWidth = 53,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells,
            DefaultCellStyle = new DataGridViewCellStyle { WrapMode = DataGridViewTriState.True },
            EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
            AccessibleName = "OCR থেকে পাওয়া টেবিলের সেল"
        };
        layout.Controls.Add(grid, 0, 2);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft };
        var close = CreateOutlineButton("বন্ধ করুন", 100);
        var save = CreateAccentButton("নতুন XLSX সেভ", 150);
        close.DialogResult = DialogResult.Cancel;
        save.Enabled = false;
        actions.Controls.Add(save);
        actions.Controls.Add(close);
        layout.Controls.Add(actions, 0, 3);
        dialog.Controls.Add(layout);
        dialog.CancelButton = close;
        bool busy = false;
        dialog.FormClosing += (_, e) =>
        {
            if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        };
        dialog.Shown += async (_, _) =>
        {
            status.Text = "গ্রিড যাচাই করে প্রতিটি সেলের লেখা আলাদাভাবে পড়া হচ্ছে…";
            dialog.UseWaitCursor = busy = true;
            close.Enabled = false;
            try
            {
                var result = await Task.Run(() => OfflineTableOcr.Recognize(input));
                for (int c = 0; c < result[0].Length; c++)
                    grid.Columns.Add($"column{c}", ((char)('A' + c)).ToString());
                for (int r = 0; r < result.Length; r++)
                {
                    int index = grid.Rows.Add(result[r].Cast<object>().ToArray());
                    grid.Rows[index].HeaderCell.Value = (r + 1).ToString();
                }
                status.Text = $"{result.Length} সারি × {result[0].Length} কলাম পড়া হয়েছে। ভুল থাকলে সেলে ঠিক করে সেভ করুন।";
                save.Enabled = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
                or System.Runtime.InteropServices.ExternalException or InvalidOperationException or Tesseract.TesseractException
                or DllNotFoundException or TypeInitializationException or OutOfMemoryException)
            {
                status.Text = ex.Message + " সাধারণ লেখা এক্সপোর্ট করতে OCR স্টুডিও → Excel ব্যবহার করুন।";
            }
            finally
            {
                dialog.UseWaitCursor = busy = false;
                close.Enabled = true;
            }
        };

        save.Click += (_, _) =>
        {
            if (!grid.EndEdit()) return;
            using var output = new SaveFileDialog
            {
                Title = "নতুন Excel ফাইল সেভ করুন",
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                DefaultExt = "xlsx",
                AddExtension = true,
                OverwritePrompt = false,
                FileName = Path.GetFileNameWithoutExtension(input) + "_table.xlsx"
            };
            if (output.ShowDialog(dialog) != DialogResult.OK) return;
            try
            {
                if (!Path.GetExtension(output.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("নতুন ফাইলের শেষে .xlsx ব্যবহার করুন।");
                if (File.Exists(output.FileName) || Directory.Exists(output.FileName))
                    throw new IOException("আগের ফাইল বদলানো হবে না। নতুন নাম দিন।");
                IReadOnlyList<string>[] rows = grid.Rows.Cast<DataGridViewRow>()
                    .Select(r => r.Cells.Cast<DataGridViewCell>().Select(cell => cell.Value?.ToString() ?? "").ToArray()).ToArray();
                OcrOfficeExporter.SaveTableXlsx(output.FileName, rows);
                status.Text = "নতুন এডিটযোগ্য XLSX সেভ হয়েছে। মূল ছবি অপরিবর্তিত।";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                MessageBox.Show(dialog, $"Excel সেভ করা যায়নি: {ex.Message}", "Cam Lab");
            }
        };
        dialog.ShowDialog(this);
    }
}
