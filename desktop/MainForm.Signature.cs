using System.Drawing.Drawing2D;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    private void BuildSignaturePad(FlowLayoutPanel flow)
    {
        flow.Controls.Add(CreateFieldLabel("✒️ সিগনেচার আঁকুন (মূল ছবি অপরিবর্তিত থাকে):"));
        var pad = new PictureBox { Width = 315, Height = 110, BackColor = Color.FromArgb(248, 250, 252),
            BorderStyle = BorderStyle.FixedSingle, Cursor = Cursors.Cross };
        _currentStroke = null;
        flow.Controls.Add(pad);
        var row = new FlowLayoutPanel { Width = 315, AutoSize = true };
        var undo = CreateOutlineButton("Undo", 72);
        var redo = CreateOutlineButton("Redo", 72);
        var clear = CreateOutlineButton("মুছুন", 72);
        var export = CreateOutlineButton("Transparent PNG", 150);
        row.Controls.AddRange(new Control[] { undo, redo, clear, export });
        flow.Controls.Add(row);
        void RefreshPad()
        {
            undo.Enabled = _signature.CanUndo;
            redo.Enabled = _signature.CanRedo;
            clear.Enabled = export.Enabled = _signature.Strokes.Length > 0;
            pad.Invalidate();
        }
        void Changed() { RefreshPad(); UpdateWatermarkPreview(); }
        undo.Click += (_, _) => { _signature.Undo(); Changed(); };
        redo.Click += (_, _) => { _signature.Redo(); Changed(); };
        clear.Click += (_, _) => { _signature.Clear(); Changed(); };
        export.Click += (_, _) =>
        {
            using var target = new SaveFileDialog { Filter = "PNG Files|*.png", FileName = "camlab_Signature_Transparent.png" };
            if (target.ShowDialog(this) != DialogResult.OK) return;
            try { PublishPassportFile(target.FileName, _signature.WriteTransparentPng); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { MessageBox.Show(this, ex.Message, "camlab"); }
        };
        PointF Normalize(Point point) => new(Math.Clamp(point.X / (float)Math.Max(1, pad.ClientSize.Width - 1), 0, 1),
            Math.Clamp(point.Y / (float)Math.Max(1, pad.ClientSize.Height - 1), 0, 1));
        pad.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (_signature.Strokes.Length >= SignatureInk.MaxStrokes)
            { MessageBox.Show(this, "৬৪টি স্ট্রোকের সীমা। Undo বা মুছুন।", "camlab"); return; }
            _currentStroke = new List<PointF> { Normalize(e.Location) };
            pad.Capture = true; pad.Invalidate();
        };
        void AddPoint(Point position)
        {
            if (_currentStroke == null || _currentStroke.Count >= SignatureInk.MaxStrokePoints) return;
            var p = Normalize(position);
            if (p != _currentStroke[^1]) _currentStroke.Add(p);
        }
        pad.MouseMove += (_, e) => { if (_currentStroke != null) { AddPoint(e.Location); pad.Invalidate(); } };
        pad.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || _currentStroke == null) return;
            AddPoint(e.Location);
            var stroke = _currentStroke;
            _currentStroke = null;
            pad.Capture = false;
            if (!_signature.Add(stroke)) MessageBox.Show(this, "সিগনেচার অনেক বড়। কিছু স্ট্রোক Undo করুন।", "camlab");
            Changed();
        };
        pad.MouseCaptureChanged += (_, _) =>
        {
            if (pad.Capture || _currentStroke == null) return;
            _currentStroke = null; pad.Invalidate();
        };
        pad.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(15, 23, 42), 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var fill = new SolidBrush(pen.Color);
            void PaintStroke(IEnumerable<PointF> points)
            {
                var pts = points.Select(p => new PointF(p.X * (pad.ClientSize.Width - 1), p.Y * (pad.ClientSize.Height - 1))).ToArray();
                if (pts.Length > 1) e.Graphics.DrawLines(pen, pts);
                else if (pts.Length == 1) e.Graphics.FillEllipse(fill, pts[0].X - 1.25f, pts[0].Y - 1.25f, 2.5f, 2.5f);
            }
            foreach (var stroke in _signature.Strokes) PaintStroke(stroke);
            if (_currentStroke != null) PaintStroke(_currentStroke);
        };
        RefreshPad();
    }
}
