using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CamLabDesktop;

/// <summary>
/// Custom-drawn interactive 8-handle perspective crop control (4 corners + 4 edge midpoints)
/// with live circular magnifier loupe while dragging.
/// </summary>
public sealed class CropControl : Control
{
    private Bitmap? _source;
    private readonly PointF[] _quad =
    {
        new(0.05f, 0.05f),
        new(0.95f, 0.05f),
        new(0.95f, 0.95f),
        new(0.05f, 0.95f)
    };

    // 0..3 = TL, TR, BR, BL; 4..7 = Top, Right, Bottom, Left midpoints; -1 = none
    private int _activeHandle = -1;
    private PointF _lastDragNorm;
    private RectangleF _imgRect;
    private bool _isFullMode;

    private static readonly Color AccentGreen = Color.FromArgb(16, 185, 129); // #10B981
    private static readonly Color PrimaryTeal = Color.FromArgb(0, 168, 132);  // #00A884

    public bool IsFullMode => _isFullMode;

    public CropControl()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(15, 23, 42);
    }

    public void SetImage(Bitmap src, bool autoDetect = true)
    {
        _source?.Dispose();
        _source = new Bitmap(src);
        if (autoDetect)
        {
            SetAutoQuad();
        }
        else
        {
            SetFullQuad();
        }
    }

    public void SetAutoQuad()
    {
        if (_source == null) return;
        var detected = NativeEngine.DetectDocumentQuad(_source);
        for (int i = 0; i < 4; i++) _quad[i] = detected[i];
        _isFullMode = false;
        Invalidate();
    }

    public void SetFullQuad()
    {
        _quad[0] = new PointF(0f, 0f);
        _quad[1] = new PointF(1f, 0f);
        _quad[2] = new PointF(1f, 1f);
        _quad[3] = new PointF(0f, 1f);
        _isFullMode = true;
        Invalidate();
    }

    public void ToggleFullAuto()
    {
        if (_isFullMode) SetAutoQuad();
        else SetFullQuad();
    }

    public void Rotate90()
    {
        if (_source == null) return;
        _source.RotateFlip(RotateFlipType.Rotate90FlipNone);
        // Rotate quad points 90 degrees clockwise in normalized space: (x, y) -> (1 - y, x)
        var old = (PointF[])_quad.Clone();
        // After 90 deg CW: old BL -> new TL, old TL -> new TR, old TR -> new BR, old BR -> new BL
        _quad[0] = new PointF(1f - old[3].Y, old[3].X);
        _quad[1] = new PointF(1f - old[0].Y, old[0].X);
        _quad[2] = new PointF(1f - old[1].Y, old[1].X);
        _quad[3] = new PointF(1f - old[2].Y, old[2].X);
        Invalidate();
    }

    public Bitmap? ApplyPerspectiveCrop()
    {
        if (_source == null) return null;
        return NativeEngine.PerspectiveWarp(_source, _quad);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _source?.Dispose();
            _source = null;
        }
        base.Dispose(disposing);
    }

    private void ComputeImageRect()
    {
        if (_source == null || Width <= 20 || Height <= 20)
        {
            _imgRect = RectangleF.Empty;
            return;
        }
        const float pad = 26f;
        float availW = Math.Max(10f, Width - pad * 2f);
        float availH = Math.Max(10f, Height - pad * 2f);
        float scale = Math.Min(availW / _source.Width, availH / _source.Height);
        float dw = _source.Width * scale;
        float dh = _source.Height * scale;
        _imgRect = new RectangleF((Width - dw) / 2f, (Height - dh) / 2f, dw, dh);
    }

    private PointF NormToScreen(PointF n) =>
        new(_imgRect.Left + n.X * _imgRect.Width, _imgRect.Top + n.Y * _imgRect.Height);

    private PointF ScreenToNorm(Point p)
    {
        if (_imgRect.Width <= 1f || _imgRect.Height <= 1f) return new PointF(0.5f, 0.5f);
        float nx = Math.Clamp((p.X - _imgRect.Left) / _imgRect.Width, 0f, 1f);
        float ny = Math.Clamp((p.Y - _imgRect.Top) / _imgRect.Height, 0f, 1f);
        return new PointF(nx, ny);
    }

    private PointF[] GetAllHandleScreenPoints()
    {
        var pts = new PointF[8];
        for (int i = 0; i < 4; i++) pts[i] = NormToScreen(_quad[i]);
        pts[4] = Mid(pts[0], pts[1]); // Top edge
        pts[5] = Mid(pts[1], pts[2]); // Right edge
        pts[6] = Mid(pts[2], pts[3]); // Bottom edge
        pts[7] = Mid(pts[3], pts[0]); // Left edge
        return pts;
    }

    private static PointF Mid(PointF a, PointF b) => new((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f);

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        ComputeImageRect();
        if (_source == null || _imgRect.IsEmpty) return;

        g.DrawImage(_source, _imgRect);

        var handles = GetAllHandleScreenPoints();
        var quadPts = new[] { handles[0], handles[1], handles[2], handles[3] };

        // Darken outside of crop quad
        using (var maskPath = new GraphicsPath(FillMode.Alternate))
        {
            maskPath.AddRectangle(_imgRect);
            maskPath.AddPolygon(quadPts);
            using var shadeBrush = new SolidBrush(Color.FromArgb(135, 15, 23, 42));
            g.FillPath(shadeBrush, maskPath);
        }

        // Rule-of-thirds interior guide lines
        using (var gridPen = new Pen(Color.FromArgb(90, 255, 255, 255), 1f) { DashStyle = DashStyle.Dash })
        {
            for (int k = 1; k <= 2; k++)
            {
                float t = k / 3f;
                PointF top = Lerp(quadPts[0], quadPts[1], t);
                PointF bot = Lerp(quadPts[3], quadPts[2], t);
                PointF left = Lerp(quadPts[0], quadPts[3], t);
                PointF right = Lerp(quadPts[1], quadPts[2], t);
                g.DrawLine(gridPen, top, bot);
                g.DrawLine(gridPen, left, right);
            }
        }

        // Quad perimeter
        using (var borderPen = new Pen(AccentGreen, 2.5f))
        {
            g.DrawPolygon(borderPen, quadPts);
        }

        // Draw 4 corner circular handles
        for (int i = 0; i < 4; i++)
        {
            float r = _activeHandle == i ? 11f : 9f;
            var p = handles[i];
            using var fill = new SolidBrush(_activeHandle == i ? PrimaryTeal : Color.White);
            using var ring = new Pen(AccentGreen, 2.5f);
            g.FillEllipse(fill, p.X - r, p.Y - r, r * 2f, r * 2f);
            g.DrawEllipse(ring, p.X - r, p.Y - r, r * 2f, r * 2f);
        }

        // Draw 4 edge midpoint pill/diamond handles
        for (int i = 4; i < 8; i++)
        {
            float r = _activeHandle == i ? 8f : 6.5f;
            var p = handles[i];
            using var fill = new SolidBrush(_activeHandle == i ? PrimaryTeal : Color.FromArgb(240, 255, 255, 255));
            using var ring = new Pen(AccentGreen, 2f);
            g.FillRectangle(fill, p.X - r, p.Y - r, r * 2f, r * 2f);
            g.DrawRectangle(ring, p.X - r, p.Y - r, r * 2f, r * 2f);
        }

        // Magnifier loupe while dragging a handle
        if (_activeHandle >= 0 && _activeHandle < 8)
        {
            DrawMagnifierLoupe(g, handles[_activeHandle]);
        }
    }

    private void DrawMagnifierLoupe(Graphics g, PointF handleScreenPt)
    {
        if (_source == null || _imgRect.Width <= 1f || _imgRect.Height <= 1f) return;

        const float loupeSize = 116f;
        const float margin = 16f;
        bool placeRight = handleScreenPt.X < Width * 0.5f;
        float lx = placeRight ? (Width - loupeSize - margin) : margin;
        float ly = margin;
        var loupeRect = new RectangleF(lx, ly, loupeSize, loupeSize);

        float normX = Math.Clamp((handleScreenPt.X - _imgRect.Left) / _imgRect.Width, 0f, 1f);
        float normY = Math.Clamp((handleScreenPt.Y - _imgRect.Top) / _imgRect.Height, 0f, 1f);

        float srcCx = normX * _source.Width;
        float srcCy = normY * _source.Height;
        float cropSpan = Math.Max(40f, Math.Min(_source.Width, _source.Height) * 0.14f);
        var srcRect = new RectangleF(srcCx - cropSpan * 0.5f, srcCy - cropSpan * 0.5f, cropSpan, cropSpan);

        var state = g.Save();
        using (var clip = new GraphicsPath())
        {
            clip.AddEllipse(loupeRect);
            g.SetClip(clip);
            g.Clear(Color.FromArgb(15, 23, 42));
            g.DrawImage(_source, loupeRect, srcRect, GraphicsUnit.Pixel);

            // Crosshair inside loupe
            float cx = lx + loupeSize * 0.5f;
            float cy = ly + loupeSize * 0.5f;
            using var crossPen = new Pen(AccentGreen, 1.8f);
            g.DrawLine(crossPen, cx - 14f, cy, cx + 14f, cy);
            g.DrawLine(crossPen, cx, cy - 14f, cx, cy + 14f);
        }
        g.Restore(state);

        using var ringPen = new Pen(AccentGreen, 3f);
        g.DrawEllipse(ringPen, loupeRect);
    }

    private static PointF Lerp(PointF a, PointF b, float t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _source == null) return;
        ComputeImageRect();
        var handles = GetAllHandleScreenPoints();

        int best = -1;
        float bestDist = 24f;
        for (int i = 0; i < 8; i++)
        {
            float dx = e.X - handles[i].X;
            float dy = e.Y - handles[i].Y;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = i;
            }
        }

        _activeHandle = best;
        _lastDragNorm = ScreenToNorm(e.Location);
        if (_activeHandle >= 0)
        {
            _isFullMode = false;
            Capture = true;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_source == null) return;

        if (_activeHandle < 0)
        {
            ComputeImageRect();
            var handles = GetAllHandleScreenPoints();
            bool near = false;
            for (int i = 0; i < 8; i++)
            {
                float dx = e.X - handles[i].X;
                float dy = e.Y - handles[i].Y;
                if (dx * dx + dy * dy <= 22f * 22f) { near = true; break; }
            }
            Cursor = near ? Cursors.SizeAll : Cursors.Default;
            return;
        }

        var curNorm = ScreenToNorm(e.Location);
        if (_activeHandle < 4)
        {
            _quad[_activeHandle] = curNorm;
        }
        else
        {
            float dnx = curNorm.X - _lastDragNorm.X;
            float dny = curNorm.Y - _lastDragNorm.Y;
            int idxA = _activeHandle - 4;
            int idxB = (idxA + 1) % 4;
            _quad[idxA] = new PointF(Math.Clamp(_quad[idxA].X + dnx, 0f, 1f), Math.Clamp(_quad[idxA].Y + dny, 0f, 1f));
            _quad[idxB] = new PointF(Math.Clamp(_quad[idxB].X + dnx, 0f, 1f), Math.Clamp(_quad[idxB].Y + dny, 0f, 1f));
        }

        _lastDragNorm = curNorm;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_activeHandle >= 0)
        {
            _activeHandle = -1;
            Capture = false;
            Invalidate();
        }
    }
}

/// <summary>
/// Modal dialog hosting the 8-handle CropControl with Rotate, Full/Auto toggle, Cancel, and Apply buttons.
/// </summary>
public sealed class CropDialog : Form
{
    private readonly CropControl _cropCtrl;
    private readonly Button _btnToggleFull;

    public Bitmap? CroppedResult { get; private set; }

    public CropDialog(Bitmap source, bool autoDetect = true)
    {
        Text = "camlab — ৮-হ্যান্ডেল স্মার্ট ক্রপ ও পার্সপেক্টিভ কারেকশন";
        Size = new Size(980, 720);
        MinimumSize = new Size(760, 560);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(15, 23, 42);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9.5f);

        var topHint = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Text = "✂️ ৪টি কোণা বা ৪টি ধারের হ্যান্ডেল টেনে ডকুমেন্টের চারপাশ ঠিক করুন (ড্র্যাগ করার সময় ম্যাগনিফায়ার দেখা যাবে)",
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Color.FromArgb(30, 41, 59),
            ForeColor = Color.FromArgb(203, 213, 225),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };

        _cropCtrl = new CropControl { Dock = DockStyle.Fill };
        _cropCtrl.SetImage(source, autoDetect);

        var bottomBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 62,
            BackColor = Color.FromArgb(30, 41, 59),
            Padding = new Padding(16, 12, 16, 10),
            FlowDirection = FlowDirection.LeftToRight
        };

        var btnRotate = MakeDarkBtn("⟲ ঘোরান (৯০°)", 135, Color.FromArgb(51, 65, 85));
        btnRotate.Click += (s, e) => _cropCtrl.Rotate90();

        _btnToggleFull = MakeDarkBtn(autoDetect ? "⛶ সম্পূর্ণ ফ্রেম" : "✨ অটো ডিটেক্ট", 155, Color.FromArgb(51, 65, 85));
        _btnToggleFull.Click += (s, e) =>
        {
            _cropCtrl.ToggleFullAuto();
            _btnToggleFull.Text = _cropCtrl.IsFullMode ? "✨ অটো ডিটেক্ট" : "⛶ সম্পূর্ণ ফ্রেম";
        };

        var btnCancel = MakeDarkBtn("✕ বাতিল", 110, Color.FromArgb(71, 85, 105));
        btnCancel.Click += (s, e) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var btnApply = MakeDarkBtn("✓ ক্রপ প্রয়োগ করুন", 175, Color.FromArgb(0, 168, 132));
        btnApply.Click += (s, e) =>
        {
            CroppedResult = _cropCtrl.ApplyPerspectiveCrop();
            DialogResult = DialogResult.OK;
            Close();
        };

        bottomBar.Controls.AddRange(new Control[] { btnRotate, _btnToggleFull, btnCancel, btnApply });

        Controls.Add(_cropCtrl);
        Controls.Add(topHint);
        Controls.Add(bottomBar);
    }

    private static Button MakeDarkBtn(string text, int width, Color bg)
    {
        var btn = new Button
        {
            Text = text,
            Width = width,
            Height = 38,
            BackColor = bg,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 10, 0)
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }
}
