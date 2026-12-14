using System.Runtime.InteropServices;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private Label _passportBackdropStatus = null!;

    private void SetPassportBackdropEnabled(bool enabled)
    {
        _replaceBg = enabled && _cutoutPassportBmp != null;
        if (_replaceBg) _cbSuit.SelectedIndex = 0;
        _cbSuit.Enabled = !_replaceBg;
        if (_chkReplaceBg.Checked != _replaceBg) _chkReplaceBg.Checked = _replaceBg;
        _passportBackdropStatus.Text = _replaceBg
            ? "সুরক্ষিত আউটলাইন সক্রিয়। মুখ ও পোশাকের চারপাশের প্রিভিউ যাচাই করুন।"
            : "মূল ব্যাকগ্রাউন্ড সক্রিয়। বদলাতে পুরো মানুষটির চারপাশ চিহ্নিত করুন।";
    }

    private void ClearPassportBackdrop()
    {
        var previous = _cutoutPassportBmp;
        _cutoutPassportBmp = null;
        SetPassportBackdropEnabled(false);
        previous?.Dispose();
    }

    private bool TryMarkPassportBackdrop()
    {
        var source = _rawPassportBmp;
        if (source == null)
        { MessageBox.Show(this, "প্রথমে একটি ছবি ইমপোর্ট করুন।", "camlab"); return false; }
        using var dlg = new Form { Text = "camlab • পাসপোর্ট ব্যাকগ্রাউন্ড", Width = 820, Height = 740,
            MinimumSize = new Size(600, 480), StartPosition = FormStartPosition.CenterParent };
        var preview = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(30, 41, 59), Cursor = Cursors.Cross };
        var top = new Label { Dock = DockStyle.Top, Height = 52, Padding = new Padding(10, 8, 10, 0),
            Text = "মাথা, চুল এবং সব পোশাকের একটু বাইরে ক্রমে ক্লিক করুন। আউটলাইনের ভিতর অপরিবর্তিত থাকবে।\n"
                + "ওপরে ফাঁকা একরঙা দেয়াল দরকার। লাইন যেন একে অপরকে না কাটে।" };
        var controls = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(8) };
        var points = new List<Point>();
        var undo = new Button { Text = "Undo point", AutoSize = true };
        var reset = new Button { Text = "আউটলাইন মুছুন", AutoSize = true };
        var apply = new Button { Text = "আউটলাইন ব্যবহার করুন", AutoSize = true };
        var cancel = new Button { Text = "বাতিল", DialogResult = DialogResult.Cancel, AutoSize = true };
        controls.Controls.AddRange(new Control[] { undo, reset, apply, cancel });
        dlg.Controls.Add(preview); dlg.Controls.Add(top); dlg.Controls.Add(controls);
        dlg.CancelButton = cancel;
        RectangleF ImageBounds()
        {
            float scale = Math.Min(preview.ClientSize.Width / (float)source.Width, preview.ClientSize.Height / (float)source.Height);
            float w = source.Width * scale, h = source.Height * scale;
            return new((preview.ClientSize.Width - w) / 2, (preview.ClientSize.Height - h) / 2, w, h);
        }
        void RefreshPreview()
        {
            undo.Enabled = reset.Enabled = points.Count > 0;
            apply.Enabled = points.Count >= 3;
            preview.Invalidate();
        }
        preview.Paint += (_, e) =>
        {
            var box = ImageBounds();
            if (box.IsEmpty) return;
            e.Graphics.DrawImage(source, box);
            if (points.Count == 0) return;
            PointF[] scaled = points.Select(p => new PointF(box.Left + box.Width * p.X / source.Width,
                box.Top + box.Height * p.Y / source.Height)).ToArray();
            using var pen = new Pen(Color.DeepSkyBlue, 2);
            using var dots = new SolidBrush(Color.White);
            if (scaled.Length >= 3) e.Graphics.DrawPolygon(pen, scaled);
            else if (scaled.Length == 2) e.Graphics.DrawLines(pen, scaled);
            foreach (var p in scaled) e.Graphics.FillEllipse(dots, p.X - 3, p.Y - 3, 6, 6);
        };
        preview.Resize += (_, _) => preview.Invalidate();
        preview.MouseClick += (_, e) =>
        {
            var box = ImageBounds();
            if (e.Button != MouseButtons.Left || !box.Contains(e.Location) || points.Count >= ProtectedPassportBackdrop.MaxPoints) return;
            var point = new Point(Math.Clamp((int)((e.X - box.Left) * source.Width / box.Width), 0, source.Width - 1),
                Math.Clamp((int)((e.Y - box.Top) * source.Height / box.Height), 0, source.Height - 1));
            if (points.Count == 0 || point != points[^1]) points.Add(point);
            RefreshPreview();
        };
        undo.Click += (_, _) => { if (points.Count > 0) points.RemoveAt(points.Count - 1); RefreshPreview(); };
        reset.Click += (_, _) => { points.Clear(); RefreshPreview(); };
        Bitmap? result = null;
        apply.Click += (_, _) =>
        {
            try
            {
                result = ProtectedPassportBackdropBitmap.Create(source, points, out _);
                if (result == null)
                {
                    MessageBox.Show(dlg, "নির্ভরযোগ্য একরঙা ব্যাকগ্রাউন্ড পাওয়া যায়নি, অথবা আউটলাইন যথেষ্ট নয়। ছবিতে কোনো পরিবর্তন হয়নি।", "camlab");
                    return;
                }
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex) when (ex is ArgumentException or ExternalException)
            { MessageBox.Show(dlg, ex.Message, "camlab"); }
        };
        RefreshPreview();
        if (dlg.ShowDialog(this) != DialogResult.OK || result == null) { result?.Dispose(); return false; }
        var previous = _cutoutPassportBmp;
        _cutoutPassportBmp = result;
        SetPassportBackdropEnabled(true);
        previous?.Dispose();
        return true;
    }

    private void ChangePassportBackdropColor(Color color)
    {
        _bgColor = color;
        if (_cutoutPassportBmp != null || TryMarkPassportBackdrop()) SetPassportBackdropEnabled(true);
        RenderPassportAll();
    }
}
