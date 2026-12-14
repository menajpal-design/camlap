namespace CamLabDesktop;

public sealed partial class MainForm
{
    private void PickScanBatch(bool append, bool openCropFirst)
    {
        using var picker = new OpenFileDialog
        {
            Title = "camlab • স্ক্যানের জন্য ছবি নির্বাচন",
            Multiselect = true, Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp"
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        string[] files = picker.FileNames;
        if (files.Length > ScanBatchQueue.MaxInputs)
        { MessageBox.Show(this, "এক ব্যাচে সর্বোচ্চ ২৪টি ছবি বেছে নিন।", "camlab"); return; }
        bool reviewSingle = openCropFirst && files.Length == 1;
        bool autoCrop = _store.Settings.AutoCrop && !reviewSingle;
        int filter = _store.Settings.DefaultFilter;
        using var dialog = new Form { Text = "camlab • ব্যাচ স্ক্যান", StartPosition = FormStartPosition.CenterParent,
            Width = 590, Height = 420, MinimizeBox = false };
        var status = new Label { Dock = DockStyle.Top, Height = 44, Padding = new Padding(8), Text = "ছবি প্রস্তুত হচ্ছে…" };
        var bar = new ProgressBar { Dock = DockStyle.Top, Height = 20, Minimum = 0, Maximum = files.Length };
        var errors = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 45, Padding = new Padding(8) };
        var accept = new Button { Text = append ? "প্রস্তুত পৃষ্ঠা যোগ করুন" : "প্রস্তুত পৃষ্ঠা দিয়ে নতুন ডকুমেন্ট", AutoSize = true, Enabled = false, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "বাতিল", AutoSize = true };
        buttons.Controls.AddRange(new Control[] { accept, cancel });
        dialog.Controls.Add(errors); dialog.Controls.Add(bar); dialog.Controls.Add(status); dialog.Controls.Add(buttons);
        using var stop = new CancellationTokenSource();
        bool running = true;
        ScanBatchQueue.Result<ScanBatchBitmap>? prepared = null;
        void RequestStop()
        {
            stop.Cancel();
            status.Text = "বর্তমান কাজ শেষ হলে পুরো ব্যাচ বাতিল হবে। আগের ডকুমেন্ট বদলাবে না।";
            cancel.Enabled = false;
        }
        cancel.Click += (_, _) => { if (running) RequestStop(); else { dialog.DialogResult = DialogResult.Cancel; dialog.Close(); } };
        dialog.FormClosing += (_, args) =>
        {
            if (!running) return;
            args.Cancel = true;
            RequestStop();
        };
        dialog.Shown += async (_, _) =>
        {
            try
            {
                var progress = new Progress<int>(n =>
                {
                    if (dialog.IsDisposed || !running || stop.IsCancellationRequested) return;
                    bar.Value = n; status.Text = $"পরীক্ষা করা হয়েছে {n}/{files.Length} ছবি…";
                });
                prepared = await Task.Run(() => ScanBatchQueue.Run(files,
                    path => ScanBatchBitmap.Process(path, filter, autoCrop),
                    page => page.RetainedBytes, progress, stop.Token));
                if (stop.IsCancellationRequested)
                { prepared.Dispose(); prepared = null; return; }
                bar.Value = files.Length;
                status.Text = $"প্রস্তুত: {prepared.Pages.Count} • ডুপ্লিকেট পথ: {prepared.Duplicates} • ব্যর্থ: {prepared.Failures.Count}";
                foreach (var issue in prepared.Failures)
                    errors.Items.Add($"{issue.Position}. {issue.Name}: {issue.Reason}");
                accept.Enabled = prepared.Pages.Count > 0;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                // Batch is kept off the editor; a surprising decode/filter error cannot leave partial state.
                prepared?.Dispose(); prepared = null;
                status.Text = "ব্যাচ প্রস্তুত করা যায়নি। আগের ডকুমেন্ট অপরিবর্তিত।";
                errors.Items.Add(ex.Message);
            }
            finally
            {
                running = false;
                if (stop.IsCancellationRequested) { dialog.DialogResult = DialogResult.Cancel; dialog.Close(); }
                else cancel.Enabled = true;
            }
        };
        var answer = dialog.ShowDialog(this);
        using var batch = prepared;
        if (answer != DialogResult.OK || batch == null || batch.Pages.Count == 0 || IsDisposed || Disposing) return;
        int total = (append ? _docRawPages.Count : 0) + batch.Pages.Count;
        // Allocate all editor-list capacity before altering the existing editor.
        _docRawPages.EnsureCapacity(total); _docFilteredPages.EnsureCapacity(total);
        _docPageFilters.EnsureCapacity(total); _docPageBrightness.EnsureCapacity(total); _docPageContrast.EnsureCapacity(total);
        if (!append)
        {
            ClearDocEditorState();
            _txtDocTitle.Text = _store.BuildDefaultDocTitle();
            PopulateDocFolderCombo(null); _cbDocTag.SelectedIndex = 0;
        }
        int firstAdded = _docRawPages.Count;
        foreach (var page in batch.Pages)
        {
            _docRawPages.Add(page.Raw); _docFilteredPages.Add(page.Filtered);
            _docPageFilters.Add(filter); _docPageBrightness.Add(0); _docPageContrast.Add(0);
        }
        batch.Pages.Clear(); // editor now owns both bitmaps
        _docCurrentIndex = firstAdded;
        if (!append) NavigateTo("doc_detail", "📷 ডকুমেন্ট স্ক্যান ও এডিটর", showBack: true);
        RefreshDocEditorUi();
        if (reviewSingle) OpenCropDialogForCurrentPage();
    }
}
