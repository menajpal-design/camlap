using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CamLabDesktop;

// =============================================================================
// SHARED DIALOG STYLE HELPERS
// =============================================================================
internal static class DialogUi
{
    public static readonly Color Teal = Color.FromArgb(0, 168, 132);
    public static readonly Color TealDark = Color.FromArgb(0, 137, 108);
    public static readonly Color AccentGreen = Color.FromArgb(16, 185, 129);
    public static readonly Color Danger = Color.FromArgb(239, 68, 68);
    public static readonly Color TextDark = Color.FromArgb(15, 23, 42);
    public static readonly Color TextDim = Color.FromArgb(100, 116, 139);
    public static readonly Color BgSoft = Color.FromArgb(245, 247, 250);

    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static Button MakeAccentBtn(string text, int width, int height = 36)
    {
        var btn = new Button
        {
            Text = text,
            Width = width,
            Height = height,
            BackColor = Teal,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    public static Button MakeOutlineBtn(string text, int width, int height = 34)
    {
        var btn = new Button
        {
            Text = text,
            Width = width,
            Height = height,
            BackColor = Color.FromArgb(241, 245, 249),
            ForeColor = TextDark,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }

    public static Button MakeDangerBtn(string text, int width, int height = 34)
    {
        var btn = new Button
        {
            Text = text,
            Width = width,
            Height = height,
            BackColor = Danger,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }
}

// =============================================================================
// MODULE 5: RECEIPT / INVOICE EXPENSE TRACKER
// =============================================================================
public sealed class ReceiptEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Date { get; set; } = DateTime.Now.ToString("yyyy-MM-dd");
    public string Merchant { get; set; } = "";
    public double Amount { get; set; }
    public string Notes { get; set; } = "";
}

public sealed class ReceiptTrackerDialog : Form
{
    private readonly string _receiptsPath;
    private readonly Action<string>? _onExportedFile;
    private List<ReceiptEntry> _entries = new();

    private readonly TextBox _txtDate;
    private readonly TextBox _txtMerchant;
    private readonly TextBox _txtAmount;
    private readonly TextBox _txtNotes;
    private readonly Label _lblStatus;
    private readonly Label _lblTotal;
    private readonly PictureBox _pbPreview;
    private readonly ListView _lvReceipts;
    private Bitmap? _previewBmp;

    public ReceiptTrackerDialog(string vaultRootDir, Action<string>? onExportedFile = null)
    {
        _receiptsPath = Path.Combine(vaultRootDir, "receipts.json");
        _onExportedFile = onExportedFile;

        Text = "camlab — 🧾 রসিদ ও খরচ ট্র্যাকার";
        Size = new Size(980, 680);
        MinimumSize = new Size(820, 560);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DialogUi.BgSoft;
        Font = new Font("Segoe UI", 9.5f);

        // Top action bar
        var topBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 56,
            BackColor = Color.White,
            Padding = new Padding(12, 9, 12, 8)
        };

        var topLeft = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = 580,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };

        var btnScanReceipt = DialogUi.MakeAccentBtn("📷 রসিদ স্ক্যান / ছবি (অটো OCR)", 225);
        btnScanReceipt.Click += async (s, e) => await ImportAndParseReceiptAsync();

        var btnExportCsv = DialogUi.MakeOutlineBtn("📊 Excel (.csv) এক্সপোর্ট", 168);
        btnExportCsv.Margin = new Padding(8, 1, 0, 0);
        btnExportCsv.Click += (s, e) => ExportReceiptsCsv();

        var btnClearAll = DialogUi.MakeOutlineBtn("🧹 সব মুছুন", 104);
        btnClearAll.Margin = new Padding(8, 1, 0, 0);
        btnClearAll.Click += (s, e) =>
        {
            if (_entries.Count == 0) return;
            if (MessageBox.Show("সব সংরক্ষিত রসিদ মুছে ফেলবেন?", "camlab", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            _entries.Clear();
            SaveEntries();
            RefreshList();
        };

        topLeft.Controls.AddRange(new Control[] { btnScanReceipt, btnExportCsv, btnClearAll });

        _lblTotal = new Label
        {
            Dock = DockStyle.Right,
            Width = 340,
            Text = "মোট খরচ: ৳ 0.00 (0টি)",
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            ForeColor = DialogUi.TealDark,
            TextAlign = ContentAlignment.MiddleRight
        };

        topBar.Controls.Add(topLeft);
        topBar.Controls.Add(_lblTotal);

        // Middle entry editor card
        var entryCard = new GroupBox
        {
            Text = "📝 নতুন রসিদ / খরচের বিবরণ (অটো OCR বা ম্যানুয়াল এন্ট্রি)",
            Dock = DockStyle.Top,
            Height = 200,
            BackColor = Color.White,
            ForeColor = DialogUi.TextDark,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Padding = new Padding(10)
        };

        var entryLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        entryLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 74));
        entryLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));

        var fieldsPanel = new Panel { Dock = DockStyle.Fill };

        var row1 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, WrapContents = false };
        row1.Controls.Add(new Label { Text = "তারিখ:", Width = 92, Padding = new Padding(0, 6, 0, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        _txtDate = new TextBox { Width = 140, Text = DateTime.Now.ToString("yyyy-MM-dd"), Font = new Font("Segoe UI", 9.5f) };
        row1.Controls.Add(_txtDate);
        row1.Controls.Add(new Label { Text = "পরিমাণ (৳):", Width = 86, Padding = new Padding(12, 6, 0, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        _txtAmount = new TextBox { Width = 140, PlaceholderText = "0.00", Font = new Font("Segoe UI", 9.5f) };
        row1.Controls.Add(_txtAmount);

        var row2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, WrapContents = false };
        row2.Controls.Add(new Label { Text = "দোকান/শিরোনাম:", Width = 104, Padding = new Padding(0, 6, 0, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        _txtMerchant = new TextBox { Width = 365, PlaceholderText = "যেমন: সুপার শপ / ফার্মেসি / অফিস বিল", Font = new Font("Segoe UI", 9.5f) };
        row2.Controls.Add(_txtMerchant);

        var row3 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, WrapContents = false };
        row3.Controls.Add(new Label { Text = "নোট (ঐচ্ছিক):", Width = 104, Padding = new Padding(0, 6, 0, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        _txtNotes = new TextBox { Width = 365, PlaceholderText = "অতিরিক্ত তথ্য বা ইনভয়েস নম্বর", Font = new Font("Segoe UI", 9.5f) };
        row3.Controls.Add(_txtNotes);

        var row4 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(0, 4, 0, 0), WrapContents = false };
        var btnAdd = DialogUi.MakeAccentBtn("➕ রসিদ সংরক্ষণ করুন", 175, 34);
        btnAdd.Click += (s, e) => AddCurrentEntry();
        var btnDelSel = DialogUi.MakeDangerBtn("🗑️ নির্বাচিত মুছুন", 132, 34);
        btnDelSel.Margin = new Padding(8, 0, 0, 0);
        btnDelSel.Click += (s, e) => DeleteSelectedEntry();
        _lblStatus = new Label
        {
            Text = "রসিদের ছবি ইমপোর্ট করুন অথবা হাতে লিখুন।",
            AutoSize = true,
            ForeColor = DialogUi.TextDim,
            Font = new Font("Segoe UI", 8.5f),
            Padding = new Padding(10, 9, 0, 0)
        };
        row4.Controls.AddRange(new Control[] { btnAdd, btnDelSel, _lblStatus });

        fieldsPanel.Controls.Add(row4);
        fieldsPanel.Controls.Add(row3);
        fieldsPanel.Controls.Add(row2);
        fieldsPanel.Controls.Add(row1);

        _pbPreview = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(241, 245, 249),
            BorderStyle = BorderStyle.FixedSingle
        };

        entryLayout.Controls.Add(fieldsPanel, 0, 0);
        entryLayout.Controls.Add(_pbPreview, 1, 0);
        entryCard.Controls.Add(entryLayout);

        // Receipt ListView
        var listCard = new GroupBox
        {
            Text = "📋 সংরক্ষিত রসিদ ও খরচের খাতা",
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            ForeColor = DialogUi.TextDark,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Padding = new Padding(8)
        };

        _lvReceipts = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            Font = new Font("Segoe UI", 9.5f),
            BorderStyle = BorderStyle.FixedSingle
        };
        _lvReceipts.Columns.Add("তারিখ", 130);
        _lvReceipts.Columns.Add("দোকান / শিরোনাম", 310);
        _lvReceipts.Columns.Add("খরচ (৳)", 140, HorizontalAlignment.Right);
        _lvReceipts.Columns.Add("নোট", 300);
        listCard.Controls.Add(_lvReceipts);

        var bodyHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        bodyHost.Controls.Add(listCard);
        bodyHost.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
        bodyHost.Controls.Add(entryCard);

        Controls.Add(bodyHost);
        Controls.Add(topBar);

        LoadEntries();
        RefreshList();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _previewBmp?.Dispose();
            _previewBmp = null;
        }
        base.Dispose(disposing);
    }

    private async Task ImportAndParseReceiptAsync()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "camlab — রসিদ বা ইনভয়েসের ছবি নির্বাচন করুন",
            Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        var loaded = NativeEngine.LoadBitmapOriented(ofd.FileName, 1800);
        _previewBmp?.Dispose();
        _previewBmp = loaded;
        _pbPreview.Image = _previewBmp;
        _lblStatus.Text = "⏳ রসিদ থেকে অফলাইন OCR চলছে...";

        var bmpCopy = new Bitmap(loaded);
        string ocrText = await Task.Run(() =>
        {
            try { return NativeEngine.ExtractTextOcrOffline(bmpCopy); }
            finally { bmpCopy.Dispose(); }
        });

        if (IsDisposed) return;

        var (date, merchant, amount) = ParseReceiptText(ocrText);
        _txtDate.Text = date;
        _txtMerchant.Text = merchant;
        _txtAmount.Text = amount > 0 ? amount.ToString("0.00", CultureInfo.InvariantCulture) : "";
        _txtNotes.Text = Path.GetFileNameWithoutExtension(ofd.FileName);
        _lblStatus.Text = amount > 0
            ? $"✅ অটো-পার্স সম্পন্ন (৳ {amount:0.00}) — যাচাই করে সংরক্ষণ করুন!"
            : "ℹ️ ছবি লোড হয়েছে — টাকার পরিমাণ যাচাই করে সংরক্ষণ করুন।";
    }

    public static (string Date, string Merchant, double Amount) ParseReceiptText(string rawText)
    {
        string normalized = NormalizeBengaliDigits(rawText ?? "");
        string date = DateTime.Now.ToString("yyyy-MM-dd");
        string merchant = "সাধারণ রসিদ";
        double amount = 0.0;

        if (string.IsNullOrWhiteSpace(normalized))
            return (date, merchant, amount);

        // Parse date
        var dateMatch = Regex.Match(
            normalized,
            @"(\d{4}[-/]\d{1,2}[-/]\d{1,2})|(\d{1,2}[-/.]\d{1,2}[-/.]\d{2,4})|(\d{1,2}\s+(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*[\s,]+\d{2,4})",
            RegexOptions.IgnoreCase);
        if (dateMatch.Success)
            date = dateMatch.Value.Trim();

        // Parse merchant from first meaningful line
        var lines = normalized.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.Length < 3) continue;
            if (trimmed.StartsWith("[ডকুমেন্ট")) continue;
            if (Regex.IsMatch(trimmed, @"^[\d\s\-/:.,৳$]+$")) continue;
            merchant = trimmed.Length > 60 ? trimmed[..60] : trimmed;
            break;
        }

        // Priority 1: keyword-matched total lines
        var kwMatches = Regex.Matches(
            normalized,
            @"(?:Grand\s*Total|Net\s*Total|Total\s*Amount|Total|Payable|Amount|Subtotal|মোট|সর্বমোট|টাকা|BDT|Tk\.?|৳|\$)\s*[:=\-]?\s*(?:BDT|Tk\.?|৳|\$)?\s*(\d{1,3}(?:,\d{3})*(?:\.\d{1,2})?|\d+(?:\.\d{1,2})?)",
            RegexOptions.IgnoreCase);
        foreach (Match m in kwMatches)
        {
            if (m.Groups.Count < 2) continue;
            string numStr = m.Groups[1].Value.Replace(",", "");
            if (double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) && val > amount && val < 10_000_000)
            {
                amount = val;
            }
        }

        // Priority 2: fallback to largest plausible currency figure
        if (amount <= 0)
        {
            var numMatches = Regex.Matches(normalized, @"\b(\d{1,3}(?:,\d{3})*\.\d{2}|\d{1,6}(?:\.\d{1,2})?)\b");
            foreach (Match m in numMatches)
            {
                string raw = m.Groups[1].Value.Replace(",", "");
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double val)) continue;
                // Skip common 4-digit years like 2024..2030 when no decimals
                if (!raw.Contains('.') && val >= 1990 && val <= 2099) continue;
                if (val > amount && val < 10_000_000) amount = val;
            }
        }

        return (date, merchant, amount);
    }

    private static string NormalizeBengaliDigits(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            sb.Append(c is >= '০' and <= '৯' ? (char)('0' + (c - '০')) : c);
        }
        return sb.ToString();
    }

    private void AddCurrentEntry()
    {
        string merchant = _txtMerchant.Text.Trim();
        if (string.IsNullOrWhiteSpace(merchant))
            merchant = "সাধারণ রসিদ";

        string amtText = NormalizeBengaliDigits(_txtAmount.Text).Replace(",", "").Replace("৳", "").Trim();
        if (!double.TryParse(amtText, NumberStyles.Float, CultureInfo.InvariantCulture, out double amt) || amt < 0)
        {
            MessageBox.Show("সঠিক টাকার পরিমাণ লিখুন (যেমন: 450 বা 1250.50)।", "camlab", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var entry = new ReceiptEntry
        {
            Date = string.IsNullOrWhiteSpace(_txtDate.Text) ? DateTime.Now.ToString("yyyy-MM-dd") : _txtDate.Text.Trim(),
            Merchant = merchant,
            Amount = amt,
            Notes = _txtNotes.Text.Trim()
        };

        _entries.Insert(0, entry);
        SaveEntries();
        RefreshList();

        _txtMerchant.Clear();
        _txtAmount.Clear();
        _txtNotes.Clear();
        _lblStatus.Text = $"✅ \"{entry.Merchant}\" (৳ {entry.Amount:0.00}) সংরক্ষিত হয়েছে!";
    }

    private void DeleteSelectedEntry()
    {
        if (_lvReceipts.SelectedItems.Count == 0)
        {
            MessageBox.Show("মুছতে চাইলে তালিকা থেকে একটি রসিদ সিলেক্ট করুন।", "camlab");
            return;
        }
        if (_lvReceipts.SelectedItems[0].Tag is not ReceiptEntry entry) return;
        _entries.Remove(entry);
        SaveEntries();
        RefreshList();
    }

    private void ExportReceiptsCsv()
    {
        if (_entries.Count == 0)
        {
            MessageBox.Show("এক্সপোর্ট করার মতো কোনো রসিদ নেই।", "camlab");
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = "Excel CSV|*.csv",
            FileName = $"camlab_Expenses_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        var sb = new StringBuilder("\uFEFFDate,Merchant,Amount_BDT,Notes\r\n");
        double total = 0;
        foreach (var e in _entries)
        {
            total += e.Amount;
            sb.Append('"').Append(e.Date.Replace("\"", "\"\"")).Append("\",")
              .Append('"').Append(e.Merchant.Replace("\"", "\"\"")).Append("\",")
              .Append(e.Amount.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
              .Append('"').Append(e.Notes.Replace("\"", "\"\"")).AppendLine("\"");
        }
        sb.Append("\"TOTAL\",\"মোট খরচ\",").Append(total.ToString("0.00", CultureInfo.InvariantCulture)).AppendLine(",\"camlab\"");

        File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
        _onExportedFile?.Invoke(sfd.FileName);
        MessageBox.Show($"✅ {_entries.Count}টি রসিদ Excel (.csv) হিসেবে সংরক্ষিত হয়েছে!", "camlab");
    }

    private void LoadEntries()
    {
        try
        {
            if (File.Exists(_receiptsPath))
            {
                string json = File.ReadAllText(_receiptsPath);
                _entries = JsonSerializer.Deserialize<List<ReceiptEntry>>(json, DialogUi.JsonOpts) ?? new();
            }
        }
        catch
        {
            _entries = new();
        }
    }

    private void SaveEntries()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_receiptsPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_receiptsPath, JsonSerializer.Serialize(_entries, DialogUi.JsonOpts));
        }
        catch { }
    }

    private void RefreshList()
    {
        _lvReceipts.BeginUpdate();
        _lvReceipts.Items.Clear();
        double total = 0;
        foreach (var e in _entries)
        {
            total += e.Amount;
            var item = new ListViewItem(e.Date) { Tag = e };
            item.SubItems.Add(e.Merchant);
            item.SubItems.Add($"৳ {e.Amount:N2}");
            item.SubItems.Add(e.Notes);
            _lvReceipts.Items.Add(item);
        }
        _lvReceipts.EndUpdate();
        _lblTotal.Text = $"মোট খরচ: ৳ {total:N2} ({_entries.Count}টি রসিদ)";
    }
}

// =============================================================================
// MODULE 6: INTERACTIVE OBJECT COUNTER DIALOG
// =============================================================================
public sealed class ObjectCounterCanvas : Control
{
    private Bitmap? _image;
    private readonly List<PointF> _pins = new(); // normalized [0..1]
    private RectangleF _imgRect;
    private CocoObjectDetector.Hit[] _detections = Array.Empty<CocoObjectDetector.Hit>();

    public event Action<int>? CountChanged;
    public int PinCount => _pins.Count;
    public bool HasImage => _image != null;

    public ObjectCounterCanvas()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(15, 23, 42);
        Cursor = Cursors.Cross;
    }

    public void SetImage(Bitmap src)
    {
        _image?.Dispose();
        _image = new Bitmap(src);
        _pins.Clear();
        _detections = Array.Empty<CocoObjectDetector.Hit>();
        CountChanged?.Invoke(0);
        Invalidate();
    }

    internal (byte[] Pixels, int Width, int Height) PrepareDetectorImage()
    {
        if (_image == null) throw new InvalidOperationException("No image is open.");
        double scale = Math.Min(1d, (double)CocoObjectDetector.MaxSide / Math.Max(_image.Width, _image.Height));
        int width = Math.Max(1, (int)Math.Round(_image.Width * scale));
        int height = Math.Max(1, (int)Math.Round(_image.Height * scale));
        using var resized = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(resized))
        {
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_image, new Rectangle(0, 0, width, height));
        }
        return (MainForm.ReadPassportRgb(resized), width, height);
    }

    internal void SetDetections(CocoObjectDetector.Hit[] hits)
    {
        _detections = hits;
        _pins.Clear();
        _pins.AddRange(hits.Select(box => new PointF((box.X1 + box.X2) / 2, (box.Y1 + box.Y2) / 2)));
        CountChanged?.Invoke(_pins.Count);
        Invalidate();
    }

    private void DrawDetectionBoxes(Graphics g, RectangleF imageRect)
    {
        if (_detections.Length == 0) return;
        using var pen = new Pen(DialogUi.AccentGreen, 2f);
        foreach (var d in _detections)
            g.DrawRectangle(pen, imageRect.Left + d.X1 * imageRect.Width, imageRect.Top + d.Y1 * imageRect.Height,
                (d.X2 - d.X1) * imageRect.Width, (d.Y2 - d.Y1) * imageRect.Height);
    }

    public void UndoLastPin()
    {
        if (_pins.Count == 0) return;
        _pins.RemoveAt(_pins.Count - 1);
        _detections = Array.Empty<CocoObjectDetector.Hit>();
        CountChanged?.Invoke(_pins.Count);
        Invalidate();
    }

    public void ClearPins()
    {
        _pins.Clear();
        _detections = Array.Empty<CocoObjectDetector.Hit>();
        CountChanged?.Invoke(0);
        Invalidate();
    }

    public Bitmap? RenderAnnotatedBitmap()
    {
        if (_image == null) return null;
        var result = new Bitmap(_image.Width, _image.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(result);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawImage(_image, 0, 0, _image.Width, _image.Height);
        DrawDetectionBoxes(g, new RectangleF(0, 0, result.Width, result.Height));

        float radius = Math.Clamp(Math.Min(_image.Width, _image.Height) * 0.022f, 12f, 28f);
        using var fillBrush = new SolidBrush(DialogUi.AccentGreen);
        using var borderPen = new Pen(Color.White, Math.Max(2f, radius * 0.14f));
        using var textBrush = new SolidBrush(Color.White);
        using var font = new Font("Segoe UI", Math.Max(9f, radius * 0.72f), FontStyle.Bold);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        for (int i = 0; i < _pins.Count; i++)
        {
            float cx = _pins[i].X * _image.Width;
            float cy = _pins[i].Y * _image.Height;
            var rect = new RectangleF(cx - radius, cy - radius, radius * 2f, radius * 2f);
            g.FillEllipse(fillBrush, rect);
            g.DrawEllipse(borderPen, rect);
            g.DrawString((i + 1).ToString(CultureInfo.InvariantCulture), font, textBrush, rect, sf);
        }

        // Footer count badge
        string badge = $"মোট গণনা: {_pins.Count} টি  •  camlab";
        using var bFont = new Font("Segoe UI", Math.Max(12f, radius * 0.85f), FontStyle.Bold);
        SizeF bSize = g.MeasureString(badge, bFont);
        var bRect = new RectangleF(18f, result.Height - bSize.Height - 28f, bSize.Width + 24f, bSize.Height + 12f);
        using var bgBadge = new SolidBrush(Color.FromArgb(210, 15, 23, 42));
        g.FillRectangle(bgBadge, bRect);
        g.DrawString(badge, bFont, textBrush, bRect.X + 12f, bRect.Y + 6f);

        return result;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _image?.Dispose();
            _image = null;
        }
        base.Dispose(disposing);
    }

    private void ComputeImageRect()
    {
        if (_image == null || Width <= 20 || Height <= 20)
        {
            _imgRect = RectangleF.Empty;
            return;
        }
        const float pad = 16f;
        float availW = Math.Max(10f, Width - pad * 2f);
        float availH = Math.Max(10f, Height - pad * 2f);
        float scale = Math.Min(availW / _image.Width, availH / _image.Height);
        float dw = _image.Width * scale;
        float dh = _image.Height * scale;
        _imgRect = new RectangleF((Width - dw) / 2f, (Height - dh) / 2f, dw, dh);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        ComputeImageRect();
        if (_image == null || _imgRect.IsEmpty)
        {
            using var f = new Font("Segoe UI", 12f, FontStyle.Bold);
            using var b = new SolidBrush(Color.FromArgb(148, 163, 184));
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("🔢 ছবি লোড করুন — AI কাউন্ট বা ক্লিক করে সবুজ পিন (1, 2, 3...) বসান", f, b, ClientRectangle, sf);
            return;
        }

        g.DrawImage(_image, _imgRect);
        DrawDetectionBoxes(g, _imgRect);

        const float r = 13f;
        using var pinFill = new SolidBrush(DialogUi.AccentGreen);
        using var pinRing = new Pen(Color.White, 2.2f);
        using var numFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        using var whiteBrush = new SolidBrush(Color.White);
        using var sfPin = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        for (int i = 0; i < _pins.Count; i++)
        {
            float sx = _imgRect.Left + _pins[i].X * _imgRect.Width;
            float sy = _imgRect.Top + _pins[i].Y * _imgRect.Height;
            var rect = new RectangleF(sx - r, sy - r, r * 2f, r * 2f);
            g.FillEllipse(pinFill, rect);
            g.DrawEllipse(pinRing, rect);
            g.DrawString((i + 1).ToString(CultureInfo.InvariantCulture), numFont, whiteBrush, rect, sfPin);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_image == null || _imgRect.IsEmpty) return;

        if (e.Button == MouseButtons.Right)
        {
            int hitIdx = -1;
            float bestDist = 20f;
            for (int i = 0; i < _pins.Count; i++)
            {
                float sx = _imgRect.Left + _pins[i].X * _imgRect.Width;
                float sy = _imgRect.Top + _pins[i].Y * _imgRect.Height;
                float dist = (float)Math.Sqrt((e.X - sx) * (e.X - sx) + (e.Y - sy) * (e.Y - sy));
                if (dist < bestDist)
                {
                    bestDist = dist;
                    hitIdx = i;
                }
            }
            if (hitIdx >= 0)
            {
                _pins.RemoveAt(hitIdx);
                _detections = Array.Empty<CocoObjectDetector.Hit>();
                CountChanged?.Invoke(_pins.Count);
                Invalidate();
            }
            return;
        }

        if (e.Button == MouseButtons.Left)
        {
            if (!_imgRect.Contains(e.X, e.Y)) return;
            float nx = Math.Clamp((e.X - _imgRect.Left) / _imgRect.Width, 0f, 1f);
            float ny = Math.Clamp((e.Y - _imgRect.Top) / _imgRect.Height, 0f, 1f);
            _pins.Add(new PointF(nx, ny));
            _detections = Array.Empty<CocoObjectDetector.Hit>();
            CountChanged?.Invoke(_pins.Count);
            Invalidate();
        }
    }
}

public sealed class ObjectCounterDialog : Form
{
    private readonly ObjectCounterCanvas _canvas;
    private readonly Label _lblCount;
    private readonly Action<string>? _onExportedFile;
    private string? _modelPath;

    public ObjectCounterDialog(Action<string>? onExportedFile = null, Bitmap? initialImage = null)
    {
        _onExportedFile = onExportedFile;

        Text = "camlab — 🔢 ইন্টার‍্যাক্টিভ অবজেক্ট কাউন্টার";
        Size = new Size(1020, 720);
        MinimumSize = new Size(800, 560);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(15, 23, 42);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9.5f);

        var topPanel = new Panel { Dock = DockStyle.Top, Height = 70 };
        var topHint = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            BackColor = Color.FromArgb(30, 41, 59),
            ForeColor = Color.FromArgb(203, 213, 225),
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "বাম ক্লিক: পিন যোগ • ডান ক্লিক: পিন মুছুন • AI শুধু নির্বাচিত ক্যাটাগরি গুনবে; ফল মিলিয়ে নিন।"
        };

        var modelTools = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(8, 0, 0, 0) };
        var model = DialogUi.MakeOutlineBtn("লোকাল ONNX মডেল…", 175, 27);
        var classes = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
        classes.Items.AddRange(CocoObjectDetector.Categories.Cast<object>().ToArray());
        classes.SelectedIndex = 0;
        var confidence = new NumericUpDown { Minimum = 30, Maximum = 90, Value = 50, Increment = 5, Width = 50 };
        var confidenceLabel = new Label { Text = "স্কোর %", AutoSize = true, Padding = new Padding(3, 5, 0, 0) };
        var status = new Label { Text = "AI মডেল ঐচ্ছিক; ম্যানুয়াল গণনা সব সময় চলে।", AutoSize = true, Padding = new Padding(6, 5, 0, 0) };
        modelTools.Controls.AddRange(new Control[] { model, classes, confidenceLabel, confidence, status });
        topPanel.Controls.Add(topHint); topPanel.Controls.Add(modelTools);
        bool ChooseModel()
        {
            using var picker = new OpenFileDialog { Filter = "ONNX Models|*.onnx", FileName = CocoObjectDetector.ModelFile,
                Title = "ONNX Model Zoo — SSD-MobileNetV1 (opset 12)" };
            if (picker.ShowDialog(this) != DialogResult.OK) return false;
            _modelPath = picker.FileName;
            status.Text = "মডেল নির্বাচিত; AI চালালে ফাইল যাচাই হবে।";
            return true;
        }
        model.Click += (_, _) => ChooseModel();
        _canvas = new ObjectCounterCanvas { Dock = DockStyle.Fill };

        var bottomBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 60,
            BackColor = Color.FromArgb(30, 41, 59),
            Padding = new Padding(12, 10, 12, 10)
        };

        var leftFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = 720,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };

        var btnLoad = DialogUi.MakeAccentBtn("📁 ছবি লোড করুন", 142, 38);
        btnLoad.Click += (s, e) =>
        {
            using var ofd = new OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
            if (ofd.ShowDialog(this) != DialogResult.OK) return;
            using var loaded = NativeEngine.LoadBitmapOriented(ofd.FileName, 2000);
            _canvas.SetImage(loaded);
        };

        var btnAuto = DialogUi.MakeAccentBtn("AI কাউন্ট", 132, 38);
        btnAuto.BackColor = DialogUi.AccentGreen;
        btnAuto.Margin = new Padding(8, 0, 0, 0);
        btnAuto.Click += async (_, _) =>
        {
            if (!_canvas.HasImage) { MessageBox.Show(this, "প্রথমে একটি ছবি লোড করুন।", "camlab"); return; }
            if (_modelPath == null && !ChooseModel()) return;
            if (classes.SelectedItem is not CocoObjectDetector.Category category) return;
            if (_canvas.PinCount > 0 && MessageBox.Show(this, "AI ফল বর্তমান পিনগুলো বদলাবে। চালাবেন?", "camlab",
                MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            topPanel.Enabled = bottomBar.Enabled = _canvas.Enabled = false;
            status.Text = "অফলাইনে বিশ্লেষণ চলছে…";
            try
            {
                var input = _canvas.PrepareDetectorImage();
                string path = _modelPath!;
                float threshold = (float)confidence.Value / 100;
                var hits = await Task.Run(() => CocoObjectDetector.Detect(path, input.Pixels, input.Width, input.Height, category.Id, threshold));
                if (IsDisposed || Disposing) return;
                if (hits.Length > 0) _canvas.SetDetections(hits);
                status.Text = hits.Length == 0 ? $"AI: {category.Label} ০ (আগের পিন অপরিবর্তিত)।" : $"AI: {category.Label} {hits.Length} • মিলিয়ে নিন।";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                or Microsoft.ML.OnnxRuntime.OnnxRuntimeException or System.Runtime.InteropServices.ExternalException or TypeInitializationException)
            {
                if (!IsDisposed && !Disposing)
                {
                    status.Text = "AI চালানো যায়নি; আগের পিন অপরিবর্তিত।";
                    MessageBox.Show(this, ex.Message, "camlab");
                }
            }
            finally { if (!IsDisposed && !Disposing) topPanel.Enabled = bottomBar.Enabled = _canvas.Enabled = true; }
        };

        var btnUndo = DialogUi.MakeOutlineBtn("↩️ আনডু", 90, 38);
        btnUndo.Margin = new Padding(8, 0, 0, 0);
        btnUndo.Click += (s, e) => _canvas.UndoLastPin();

        var btnClear = DialogUi.MakeOutlineBtn("🧹 ক্লিয়ার", 90, 38);
        btnClear.Margin = new Padding(8, 0, 0, 0);
        btnClear.Click += (s, e) => _canvas.ClearPins();

        var btnSave = DialogUi.MakeAccentBtn("💾 JPG সেভ করুন", 140, 38);
        btnSave.BackColor = Color.FromArgb(37, 99, 235);
        btnSave.Margin = new Padding(8, 0, 0, 0);
        btnSave.Click += (s, e) => SaveAnnotatedJpg();

        leftFlow.Controls.AddRange(new Control[] { btnLoad, btnAuto, btnUndo, btnClear, btnSave });

        _lblCount = new Label
        {
            Dock = DockStyle.Right,
            Width = 230,
            Text = "মোট গণনা: 0 টি",
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            ForeColor = DialogUi.AccentGreen,
            TextAlign = ContentAlignment.MiddleRight
        };

        _canvas.CountChanged += count => _lblCount.Text = $"মোট গণনা: {count} টি";

        bottomBar.Controls.Add(leftFlow);
        bottomBar.Controls.Add(_lblCount);

        Controls.Add(_canvas);
        Controls.Add(topPanel);
        Controls.Add(bottomBar);

        if (initialImage != null)
            _canvas.SetImage(initialImage);
    }

    private void SaveAnnotatedJpg()
    {
        using var annotated = _canvas.RenderAnnotatedBitmap();
        if (annotated == null)
        {
            MessageBox.Show("প্রথমে একটি ছবি লোড করুন!", "camlab");
            return;
        }
        using var sfd = new SaveFileDialog
        {
            Filter = "JPEG Image|*.jpg",
            FileName = $"camlab_Count_{_canvas.PinCount}_{DateTime.Now:yyyyMMdd_HHmm}.jpg"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        ImageCodecInfo jpgCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var encParams = new EncoderParameters(1);
        encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
        string temp = Path.Combine(Path.GetDirectoryName(sfd.FileName)!, ".camlab-object-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                annotated.Save(stream, jpgCodec, encParams);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, sfd.FileName, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        { MessageBox.Show(this, "নতুন ফাইলের নাম ব্যবহার করুন। " + ex.Message, "camlab"); return; }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        _onExportedFile?.Invoke(sfd.FileName);
        MessageBox.Show($"✅ গণনাকৃত ছবি ({_canvas.PinCount}টি পিন) সংরক্ষিত হয়েছে!", "camlab");
    }
}

// =============================================================================
// MODULE 7: QR HISTORY STORE & DIALOG
// =============================================================================
public sealed class QrHistoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public static class QrHistoryStore
{
    private static string GetFilePath(string vaultRootDir) => Path.Combine(vaultRootDir, "qr_history.json");

    public static List<QrHistoryEntry> Load(string vaultRootDir)
    {
        try
        {
            string path = GetFilePath(vaultRootDir);
            if (!File.Exists(path)) return new List<QrHistoryEntry>();
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<List<QrHistoryEntry>>(json, DialogUi.JsonOpts) ?? new List<QrHistoryEntry>();
        }
        catch
        {
            return new List<QrHistoryEntry>();
        }
    }

    public static void Save(string vaultRootDir, List<QrHistoryEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(vaultRootDir);
            File.WriteAllText(GetFilePath(vaultRootDir), JsonSerializer.Serialize(entries, DialogUi.JsonOpts));
        }
        catch { }
    }

    public static void Add(string vaultRootDir, string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return;
        string trimmed = content.Trim();
        var list = Load(vaultRootDir);
        list.RemoveAll(x => string.Equals(x.Content, trimmed, StringComparison.Ordinal));
        list.Insert(0, new QrHistoryEntry { Content = trimmed, CreatedAt = DateTime.Now });
        if (list.Count > 100) list.RemoveRange(100, list.Count - 100);
        Save(vaultRootDir, list);
    }

    public static void Clear(string vaultRootDir)
    {
        Save(vaultRootDir, new List<QrHistoryEntry>());
    }
}

public sealed class QrHistoryDialog : Form
{
    private readonly string _vaultRootDir;
    private readonly ListView _lvHistory;
    private List<QrHistoryEntry> _items = new();

    public string? SelectedRegenerateText { get; private set; }

    public QrHistoryDialog(string vaultRootDir)
    {
        _vaultRootDir = vaultRootDir;

        Text = "camlab — 📜 QR কোড হিস্ট্রি";
        Size = new Size(760, 520);
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DialogUi.BgSoft;
        Font = new Font("Segoe UI", 9.5f);

        _lvHistory = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            Font = new Font("Segoe UI", 9.5f),
            BackColor = Color.White
        };
        _lvHistory.Columns.Add("তারিখ ও সময়", 165);
        _lvHistory.Columns.Add("QR টেক্সট / লিংক", 540);
        _lvHistory.DoubleClick += (s, e) => TriggerRegenerate();

        var bottomBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 56,
            BackColor = Color.White,
            Padding = new Padding(12, 10, 12, 8)
        };

        var btnCopy = DialogUi.MakeAccentBtn("📋 কপি", 96, 34);
        btnCopy.Click += (s, e) =>
        {
            var sel = GetSelected();
            if (sel == null) return;
            Clipboard.SetText(sel.Content);
            MessageBox.Show("✅ QR টেক্সট ক্লিপবোর্ডে কপি হয়েছে!", "camlab");
        };

        var btnRegen = DialogUi.MakeAccentBtn("🏁 পুনরায় QR তৈরি", 150, 34);
        btnRegen.BackColor = DialogUi.TealDark;
        btnRegen.Margin = new Padding(8, 0, 0, 0);
        btnRegen.Click += (s, e) => TriggerRegenerate();

        var btnOpenUrl = DialogUi.MakeOutlineBtn("🌐 লিংক খুলুন", 112, 34);
        btnOpenUrl.Margin = new Padding(8, 0, 0, 0);
        btnOpenUrl.Click += (s, e) =>
        {
            var sel = GetSelected();
            if (sel == null) return;
            if (Uri.TryCreate(sel.Content, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
            }
            else
            {
                MessageBox.Show("এটি কোনো ওয়েব লিংক (http/https) নয়।", "camlab");
            }
        };

        var btnDel = DialogUi.MakeOutlineBtn("🗑️ মুছুন", 88, 34);
        btnDel.Margin = new Padding(8, 0, 0, 0);
        btnDel.Click += (s, e) =>
        {
            var sel = GetSelected();
            if (sel == null) return;
            _items.Remove(sel);
            QrHistoryStore.Save(_vaultRootDir, _items);
            RefreshList();
        };

        var btnClear = DialogUi.MakeDangerBtn("🧹 সব মুছুন", 104, 34);
        btnClear.Margin = new Padding(8, 0, 0, 0);
        btnClear.Click += (s, e) =>
        {
            if (_items.Count == 0) return;
            if (MessageBox.Show("সব QR হিস্ট্রি মুছে ফেলবেন?", "camlab", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            _items.Clear();
            QrHistoryStore.Clear(_vaultRootDir);
            RefreshList();
        };

        bottomBar.Controls.AddRange(new Control[] { btnCopy, btnRegen, btnOpenUrl, btnDel, btnClear });

        var padHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        padHost.Controls.Add(_lvHistory);

        Controls.Add(padHost);
        Controls.Add(bottomBar);

        _items = QrHistoryStore.Load(_vaultRootDir);
        RefreshList();
    }

    private QrHistoryEntry? GetSelected()
    {
        if (_lvHistory.SelectedItems.Count == 0) return null;
        return _lvHistory.SelectedItems[0].Tag as QrHistoryEntry;
    }

    private void TriggerRegenerate()
    {
        var sel = GetSelected();
        if (sel == null) return;
        SelectedRegenerateText = sel.Content;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void RefreshList()
    {
        _lvHistory.BeginUpdate();
        _lvHistory.Items.Clear();
        foreach (var entry in _items)
        {
            var item = new ListViewItem(entry.CreatedAt.ToString("dd MMM yyyy, hh:mm tt")) { Tag = entry };
            item.SubItems.Add(entry.Content.Replace("\r\n", " ").Replace("\n", " "));
            _lvHistory.Items.Add(item);
        }
        _lvHistory.EndUpdate();
    }
}

// =============================================================================
// MODULE 8: TEXT / HTML -> A4 PDF DIALOG
// =============================================================================
public sealed class TextToPdfDialog : Form
{
    private readonly int _pdfQuality;
    private readonly Action<string>? _onExportedFile;
    private readonly Func<string, List<Bitmap>, bool>? _onSaveToLibrary;

    private readonly TextBox _txtTitle;
    private readonly ComboBox _cbFontSize;
    private readonly CheckBox _chkStripHtml;
    private readonly TextBox _txtBody;

    public TextToPdfDialog(
        string docPrefix,
        int pdfQuality = 85,
        Action<string>? onExportedFile = null,
        Func<string, List<Bitmap>, bool>? onSaveToLibrary = null)
    {
        _pdfQuality = Math.Clamp(pdfQuality, 30, 100);
        _onExportedFile = onExportedFile;
        _onSaveToLibrary = onSaveToLibrary;

        string prefix = string.IsNullOrWhiteSpace(docPrefix) ? "camlab_" : docPrefix.Trim();

        Text = "camlab — 🌐 টেক্সট / HTML → A4 PDF কনভার্টার";
        Size = new Size(860, 640);
        MinimumSize = new Size(700, 500);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DialogUi.BgSoft;
        Font = new Font("Segoe UI", 9.5f);

        var topPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 88,
            BackColor = Color.White,
            Padding = new Padding(12, 8, 12, 8),
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false
        };

        var row1 = new FlowLayoutPanel { Width = 810, Height = 34, WrapContents = false };
        row1.Controls.Add(new Label { Text = "শিরোনাম:", Width = 68, Padding = new Padding(0, 6, 0, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        _txtTitle = new TextBox { Width = 290, Text = $"{prefix}Note_{DateTime.Now:yyyyMMdd_HHmm}", Font = new Font("Segoe UI", 9.5f) };
        row1.Controls.Add(_txtTitle);

        row1.Controls.Add(new Label { Text = "ফন্ট:", Width = 44, Padding = new Padding(10, 6, 0, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        _cbFontSize = new ComboBox { Width = 92, DropDownStyle = ComboBoxStyle.DropDownList };
        _cbFontSize.Items.AddRange(new object[] { "11 pt", "13 pt", "15 pt", "18 pt" });
        _cbFontSize.SelectedIndex = 1;
        row1.Controls.Add(_cbFontSize);

        var btnLoadFile = DialogUi.MakeOutlineBtn("📂 TXT / HTML লোড", 148, 28);
        btnLoadFile.Margin = new Padding(12, 0, 0, 0);
        btnLoadFile.Click += (s, e) => LoadTextOrHtmlFile();
        row1.Controls.Add(btnLoadFile);

        var row2 = new FlowLayoutPanel { Width = 810, Height = 30, WrapContents = false };
        _chkStripHtml = new CheckBox
        {
            Text = "🌐 HTML ট্যাগ থাকলে স্বয়ংক্রিয়ভাবে পরিষ্কার টেক্সটে রূপান্তর করুন",
            Checked = true,
            AutoSize = true,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = DialogUi.TealDark
        };
        row2.Controls.Add(_chkStripHtml);

        topPanel.Controls.Add(row1);
        topPanel.Controls.Add(row2);

        _txtBody = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            AcceptsTab = true,
            Font = new Font("Segoe UI", 11f),
            BackColor = Color.White,
            PlaceholderText = "এখানে বাংলা বা ইংরেজি নোট, চিঠি, অথবা HTML পেস্ট করুন..."
        };

        var bodyPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        bodyPad.Controls.Add(_txtBody);

        var bottomBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 56,
            BackColor = Color.White,
            Padding = new Padding(12, 10, 12, 8),
            FlowDirection = FlowDirection.RightToLeft
        };

        var btnClose = DialogUi.MakeOutlineBtn("বন্ধ করুন", 96, 36);
        btnClose.Margin = new Padding(8, 0, 0, 0);
        btnClose.Click += (s, e) => Close();

        var btnExportPdf = DialogUi.MakeAccentBtn("📄 A4 PDF এক্সপোর্ট করুন", 190, 36);
        btnExportPdf.Margin = new Padding(8, 0, 0, 0);
        btnExportPdf.Click += (s, e) => ExportAsPdf();

        bottomBar.Controls.Add(btnClose);
        bottomBar.Controls.Add(btnExportPdf);

        if (_onSaveToLibrary != null)
        {
            var btnSaveLib = DialogUi.MakeOutlineBtn("💾 camlab ভল্টে সেভ করুন", 175, 36);
            btnSaveLib.Click += (s, e) => SaveToLibrary();
            bottomBar.Controls.Add(btnSaveLib);
        }

        Controls.Add(bodyPad);
        Controls.Add(topPanel);
        Controls.Add(bottomBar);
    }

    private void LoadTextOrHtmlFile()
    {
        using var ofd = new OpenFileDialog { Filter = "Text / HTML|*.txt;*.html;*.htm;*.md;*.csv|All Files|*.*" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _txtBody.Text = File.ReadAllText(ofd.FileName, Encoding.UTF8);
            string baseName = Path.GetFileNameWithoutExtension(ofd.FileName);
            if (!string.IsNullOrWhiteSpace(baseName)) _txtTitle.Text = baseName;
        }
        catch (Exception ex)
        {
            MessageBox.Show("ফাইল পড়া যায়নি: " + ex.Message, "camlab");
        }
    }

    private string PrepareContentText()
    {
        string raw = _txtBody.Text;
        if (!_chkStripHtml.Checked) return raw;
        if (!raw.Contains('<') || !raw.Contains('>')) return raw;

        string s = Regex.Replace(raw, @"<(script|style)[^>]*>[\s\S]*?</\1>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"</(p|div|li|tr|h[1-6]|section|article)>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<[^>]+>", "");
        s = WebUtility.HtmlDecode(s);
        return s.Trim();
    }

    private float GetSelectedFontPx() => _cbFontSize.SelectedIndex switch
    {
        0 => 20f,
        2 => 28f,
        3 => 34f,
        _ => 24f
    };

    private List<Bitmap> RenderTextToA4Pages()
    {
        const int pageW = 1240;
        const int pageH = 1754;
        const float marginX = 88f;
        const float topMargin = 84f;
        const float bottomMargin = 96f;
        float contentW = pageW - marginX * 2f;

        string title = string.IsNullOrWhiteSpace(_txtTitle.Text) ? "camlab Document" : _txtTitle.Text.Trim();
        string text = PrepareContentText();
        float bodyFontSize = GetSelectedFontPx();

        var wrappedLines = new List<string>();
        using (var measureBmp = new Bitmap(16, 16))
        using (var mg = Graphics.FromImage(measureBmp))
        using (var bodyFont = new Font("Segoe UI", bodyFontSize, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            string[] paragraphs = text.Replace("\r\n", "\n").Split('\n');
            foreach (string para in paragraphs)
            {
                if (string.IsNullOrEmpty(para))
                {
                    wrappedLines.Add("");
                    continue;
                }

                string[] words = para.Split(' ');
                var cur = new StringBuilder();
                foreach (string word in words)
                {
                    string candidate = cur.Length == 0 ? word : cur + " " + word;
                    if (mg.MeasureString(candidate, bodyFont).Width <= contentW)
                    {
                        cur.Clear();
                        cur.Append(candidate);
                    }
                    else
                    {
                        if (cur.Length > 0)
                        {
                            wrappedLines.Add(cur.ToString());
                            cur.Clear();
                        }

                        // Handle single long token wider than contentW
                        if (mg.MeasureString(word, bodyFont).Width > contentW)
                        {
                            var chunk = new StringBuilder();
                            foreach (char ch in word)
                            {
                                string test = chunk.ToString() + ch;
                                if (chunk.Length > 0 && mg.MeasureString(test, bodyFont).Width > contentW)
                                {
                                    wrappedLines.Add(chunk.ToString());
                                    chunk.Clear();
                                }
                                chunk.Append(ch);
                            }
                            cur.Append(chunk);
                        }
                        else
                        {
                            cur.Append(word);
                        }
                    }
                }
                if (cur.Length > 0) wrappedLines.Add(cur.ToString());
            }
        }

        if (wrappedLines.Count == 0) wrappedLines.Add("");

        float lineH = bodyFontSize * 1.55f;
        float firstPageHeaderH = 110f;
        int linesFirstPage = Math.Max(1, (int)Math.Floor((pageH - topMargin - bottomMargin - firstPageHeaderH) / lineH));
        int linesOtherPage = Math.Max(1, (int)Math.Floor((pageH - topMargin - bottomMargin) / lineH));

        var pageSlices = new List<(int Start, int Count)>();
        int idx = 0;
        while (idx < wrappedLines.Count)
        {
            int cap = pageSlices.Count == 0 ? linesFirstPage : linesOtherPage;
            int take = Math.Min(cap, wrappedLines.Count - idx);
            pageSlices.Add((idx, take));
            idx += take;
        }

        var pages = new List<Bitmap>(pageSlices.Count);
        using var bFont = new Font("Segoe UI", bodyFontSize, FontStyle.Regular, GraphicsUnit.Pixel);
        using var tFont = new Font("Segoe UI", 34f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var subFont = new Font("Segoe UI", 18f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var titleBrush = new SolidBrush(DialogUi.TealDark);
        using var bodyBrush = new SolidBrush(DialogUi.TextDark);
        using var dimBrush = new SolidBrush(DialogUi.TextDim);
        using var rulePen = new Pen(DialogUi.Teal, 3f);

        for (int p = 0; p < pageSlices.Count; p++)
        {
            var bmp = new Bitmap(pageW, pageH, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.White);

            float y = topMargin;
            if (p == 0)
            {
                g.DrawString(title, tFont, titleBrush, new RectangleF(marginX, y, contentW, 52f));
                y += 54f;
                g.DrawString($"তৈরি: {DateTime.Now:dd MMM yyyy, hh:mm tt}  •  camlab", subFont, dimBrush, marginX, y);
                y += 32f;
                g.DrawLine(rulePen, marginX, y, pageW - marginX, y);
                y += 24f;
            }

            var slice = pageSlices[p];
            for (int k = 0; k < slice.Count; k++)
            {
                string line = wrappedLines[slice.Start + k];
                if (!string.IsNullOrEmpty(line))
                    g.DrawString(line, bFont, bodyBrush, marginX, y);
                y += lineH;
            }

            string footer = $"পৃষ্ঠা {p + 1} / {pageSlices.Count}  •  camlab Desktop Studio";
            SizeF fSize = g.MeasureString(footer, subFont);
            g.DrawString(footer, subFont, dimBrush, (pageW - fSize.Width) * 0.5f, pageH - 58f);

            pages.Add(bmp);
        }

        return pages;
    }

    private void ExportAsPdf()
    {
        if (string.IsNullOrWhiteSpace(_txtBody.Text))
        {
            MessageBox.Show("প্রথমে কিছু টেক্সট বা HTML লিখুন / পেস্ট করুন!", "camlab");
            return;
        }

        string safeName = string.IsNullOrWhiteSpace(_txtTitle.Text) ? $"camlab_Note_{DateTime.Now:yyyyMMdd_HHmm}" : _txtTitle.Text.Trim();
        foreach (char c in Path.GetInvalidFileNameChars()) safeName = safeName.Replace(c, '_');

        using var sfd = new SaveFileDialog { Filter = "PDF Files|*.pdf", FileName = $"{safeName}.pdf" };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        var pages = RenderTextToA4Pages();
        try
        {
            SimplePdfWriter.SaveBitmapsAsPdf(pages, sfd.FileName, 210.0, 297.0, _pdfQuality);
            _onExportedFile?.Invoke(sfd.FileName);
            MessageBox.Show($"✅ {pages.Count} পৃষ্ঠার A4 PDF সফলভাবে সংরক্ষিত হয়েছে!", "camlab");
        }
        finally
        {
            foreach (var b in pages) b.Dispose();
        }
    }

    private void SaveToLibrary()
    {
        if (_onSaveToLibrary == null) return;
        if (string.IsNullOrWhiteSpace(_txtBody.Text))
        {
            MessageBox.Show("প্রথমে কিছু টেক্সট বা HTML লিখুন / পেস্ট করুন!", "camlab");
            return;
        }
        string title = string.IsNullOrWhiteSpace(_txtTitle.Text) ? $"camlab_Note_{DateTime.Now:yyyyMMdd_HHmm}" : _txtTitle.Text.Trim();
        var pages = RenderTextToA4Pages();
        try
        {
            if (!_onSaveToLibrary(title, pages)) return;
            MessageBox.Show($"✅ \"{title}\" ({pages.Count} পৃষ্ঠা) camlab ভল্টে সংরক্ষিত হয়েছে!", "camlab");
        }
        finally
        {
            foreach (var b in pages) b.Dispose();
        }
    }
}
