using PdfSharp.Pdf.IO;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private async Task OpenPdfRegionHighlight()
    {
        using var picker = new OpenFileDialog { Filter = "PDF Files|*.pdf" };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            string sourcePath = picker.FileName;
            var snapshot = await Task.Run(() => PdfHighlightSnapshot.Capture(sourcePath, PdfStickyNote.MaxBytes));
            using var input = snapshot.OpenRead();
            using var document = await Task.Run(() => PdfStickyNote.OpenForCopy(input));
            bool previewAllowed = await Task.Run(() => PdfStickyNote.IsSelfContainedForPreview(document));
            if (IsDisposed || Disposing) return;
            using var dlg = new Form { Text = "camlab • PDF অঞ্চল হাইলাইট", Width = 740, Height = 650,
                MinimumSize = new Size(570, 450), StartPosition = FormStartPosition.CenterParent };
            var info = new Label { Dock = DockStyle.Top, Height = 56, Padding = new Padding(10, 5, 8, 0),
                Text = "PDF-এর অঞ্চল বাছুন। এটি টেক্সট নির্বাচন নয়; মূল ফাইল অক্ষত।" };
            var map = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(41, 52, 68), Cursor = Cursors.Cross };
            var flow = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
            dlg.Controls.Add(map); dlg.Controls.Add(flow); dlg.Controls.Add(info);
            NumericUpDown Field(string label, decimal max, decimal value, int decimals)
            {
                flow.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
                var control = new NumericUpDown { DecimalPlaces = decimals, Maximum = max, Width = 60 };
                control.Value = value;
                flow.Controls.Add(control);
                return control;
            }
            var page = Field("পৃষ্ঠা", document.PageCount, 1, 0);
            page.Minimum = 1;
            var left = Field("বাম %", 100, 15, 1);
            var top = Field("ওপর %", 100, 20, 1);
            var right = Field("ডান %", 100, 55, 1);
            var bottom = Field("নিচ %", 100, 25, 1);
            var save = new Button { Text = "নতুন PDF কপি", AutoSize = true, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "বাতিল", AutoSize = true, DialogResult = DialogResult.Cancel };
            var retry = new Button { Text = "প্রিভিউ আবার দেখুন", AutoSize = true };
            var status = new Label { AutoSize = true, MaximumSize = new Size(520, 0) };
            flow.Controls.AddRange(new Control[] { save, cancel, retry, status });
            dlg.CancelButton = cancel;
            PdfStickyNote.PageGeometry? geometry = null;
            Bitmap? previewImage = null;
            int requestedVersion = 0;
            bool closed = false, pumping = false;
            const string schematic = "শুধু পৃষ্ঠার ছক দেখানো হচ্ছে। PDF রিডারে মূল পৃষ্ঠা দেখে অঞ্চল বা % বাছুন।";
            void DropPreview()
            {
                var previous = previewImage;
                previewImage = null;
                previous?.Dispose();
            }
            async Task RequestPreview()
            {
                requestedVersion++;
                DropPreview();
                map.Invalidate();
                if (pumping)
                {
                    info.Text = "আগের প্রিভিউ চলছে; আপাতত পৃষ্ঠার ছক ব্যবহার করুন।";
                    return;
                }
                pumping = true;
                retry.Enabled = false;
                try
                {
                    while (!closed)
                    {
                        int version = requestedVersion;
                        if (!previewAllowed || geometry is not { } visible)
                        {
                            info.Text = schematic;
                            break;
                        }
                        int number = (int)page.Value;
                        var expected = new PdfPagePreviewBitmap.Geometry(visible, PdfStickyNote.GetHighlightMediaGeometry(document, number));
                        info.Text = "PDF প্রিভিউ তৈরি হচ্ছে। আপাতত পৃষ্ঠার ছক ব্যবহার করতে পারেন।";
                        var outcome = await PdfPagePreviewBitmap.TryRenderAsync(snapshot, number, expected);
                        if (closed || version != requestedVersion)
                        {
                            outcome.Image?.Dispose();
                            continue;
                        }
                        previewImage = outcome.Image;
                        info.Text = previewImage != null
                            ? "PDF প্রিভিউ। টেনে অঞ্চল বাছুন বা % লিখুন। এটি টেক্সট নির্বাচন নয়; মূল ফাইল অক্ষত।"
                            : outcome.Error + "\n" + schematic;
                        map.Invalidate();
                        break;
                    }
                }
                finally
                {
                    pumping = false;
                    if (!closed) retry.Enabled = previewAllowed && geometry != null;
                }
            }
            PointF? start = null;
            PdfStickyNote.RegionPercent Area() => new(left.Value, top.Value, right.Value, bottom.Value);
            void RefreshRegion()
            {
                geometry = null;
                save.Enabled = false;
                try
                {
                    var crop = PdfStickyNote.GetHighlightPageGeometry(document, (int)page.Value);
                    geometry = crop;
                    var bounds = PdfStickyNote.MapHighlightRegion(crop, Area());
                    status.Text = $"পৃষ্ঠা {crop.Width:0.#} × {crop.Height:0.#} pt • অঞ্চল {bounds.Width:0.#} × {bounds.Height:0.#} pt";
                    save.Enabled = true;
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { status.Text = ex.Message; }
                map.Invalidate();
            }
            RectangleF MapBounds()
            {
                if (geometry is not { } g || map.ClientSize.Width < 30 || map.ClientSize.Height < 30) return RectangleF.Empty;
                float s = (float)Math.Min((map.ClientSize.Width - 24) / g.Width, (map.ClientSize.Height - 24) / g.Height);
                float w = (float)g.Width * s, h = (float)g.Height * s;
                return new((map.ClientSize.Width - w) / 2, (map.ClientSize.Height - h) / 2, w, h);
            }
            map.Paint += (_, e) =>
            {
                var fit = MapBounds();
                if (fit.IsEmpty) return;
                if (previewImage != null) e.Graphics.DrawImage(previewImage, fit);
                else
                {
                    e.Graphics.FillRectangle(Brushes.White, fit);
                    using var grid = new Pen(Color.Gainsboro);
                    for (int i = 1; i < 10; i++)
                    {
                        float x = fit.Left + fit.Width * i / 10, y = fit.Top + fit.Height * i / 10;
                        e.Graphics.DrawLine(grid, x, fit.Top, x, fit.Bottom);
                        e.Graphics.DrawLine(grid, fit.Left, y, fit.Right, y);
                    }
                }
                if (left.Value < right.Value && top.Value < bottom.Value)
                {
                    using var marker = new SolidBrush(Color.FromArgb(100, Color.Gold));
                    e.Graphics.FillRectangle(marker, fit.Left + fit.Width * (float)left.Value / 100, fit.Top + fit.Height * (float)top.Value / 100,
                        fit.Width * (float)(right.Value - left.Value) / 100, fit.Height * (float)(bottom.Value - top.Value) / 100);
                }
            };
            PointF Fraction(Point xy, RectangleF viewport) => new(Math.Clamp((xy.X - viewport.Left) / viewport.Width, 0, 1),
                Math.Clamp((xy.Y - viewport.Top) / viewport.Height, 0, 1));
            void Track(Point xy)
            {
                var fit = MapBounds();
                if (start is not { } origin || fit.IsEmpty) return;
                var tip = Fraction(xy, fit);
                decimal Pct(float value) => Math.Round((decimal)value * 100, 1);
                left.Value = Pct(Math.Min(origin.X, tip.X)); right.Value = Pct(Math.Max(origin.X, tip.X));
                top.Value = Pct(Math.Min(origin.Y, tip.Y)); bottom.Value = Pct(Math.Max(origin.Y, tip.Y));
            }
            map.MouseDown += (_, e) =>
            {
                var fit = MapBounds();
                if (e.Button != MouseButtons.Left || !fit.Contains(e.Location)) return;
                start = Fraction(e.Location, fit); map.Capture = true; Track(e.Location);
            };
            map.MouseMove += (_, e) => Track(e.Location);
            map.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) { Track(e.Location); start = null; map.Capture = false; } };
            map.MouseCaptureChanged += (_, _) => { if (!map.Capture) start = null; };
            map.Resize += (_, _) => map.Invalidate();
            foreach (var control in new[] { left, top, right, bottom }) control.ValueChanged += (_, _) => RefreshRegion();
            page.ValueChanged += async (_, _) => { start = null; RefreshRegion(); await RequestPreview(); };
            retry.Click += async (_, _) => await RequestPreview();
            dlg.Shown += async (_, _) => await RequestPreview();
            dlg.FormClosed += (_, _) => { closed = true; requestedVersion++; DropPreview(); };
            RefreshRegion();
            var answer = dlg.ShowDialog(this);
            // Modal hide and native completion can race; stale canvases never receive old pixels.
            closed = true;
            requestedVersion++;
            DropPreview();
            if (answer != DialogResult.OK) return;
            using var destination = new SaveFileDialog { Filter = "PDF Files|*.pdf",
                FileName = Path.GetFileNameWithoutExtension(picker.FileName) + "_highlight.pdf", OverwritePrompt = false };
            if (destination.ShowDialog(this) != DialogResult.OK) return;
            int number = (int)page.Value;
            var region = Area();
            string path = destination.FileName;
            if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                throw new IOException("মূল PDF-এর বদলে নতুন ফাইলের নাম দিন।");
            await Task.Run(() => PdfStickyNote.SaveHighlightCopy(document, number, region, path));
            if (!IsDisposed && !Disposing) MessageBox.Show(this, "সম্পাদনাযোগ্য হাইলাইটসহ নতুন PDF সংরক্ষিত।", "camlab");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or PdfReaderException
            or NotSupportedException or InvalidOperationException)
        { if (!IsDisposed && !Disposing) MessageBox.Show(this, ex.Message, "camlab"); }
    }
}
