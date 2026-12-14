using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CamLabDesktop;

public sealed partial class MainForm
{
    // === 1. Passport Studio State ===
    private Bitmap? _rawPassportBmp;
    private Bitmap? _cutoutPassportBmp;
    private PortraitAnalysis? _analysis;
    private Bitmap? _singlePassportBmp;
    private Bitmap? _a4SheetBmp;
    private float _userZoom = 1.0f;
    private float _panX = 0f;
    private float _panY = 0f;
    private bool _dragging = false;
    private Point _lastDragPt;
    private bool _replaceBg;
    private Color _bgColor = Color.White;

    private float _photoMmW = 35f;
    private float _photoMmH = 45f;
    private bool _photoLandscape = false;

    private float _sheetMmW = 210f;
    private float _sheetMmH = 297f;
    private bool _sheetLandscape = false;
    private bool _suppressUiSync = false;

    private PictureBox _pbSingle = null!;
    private PictureBox _pbSheet = null!;
    private Label _lblAiStatus = null!;
    private Label _lblAttire = null!;
    private Label _lblSheetMeta = null!;
    private RadioButton _rbMale = null!;
    private RadioButton _rbFemale = null!;
    private RadioButton _rbPhotoPortrait = null!;
    private RadioButton _rbPhotoLandscape = null!;
    private NumericUpDown _numPhotoW = null!;
    private NumericUpDown _numPhotoH = null!;
    private ComboBox _cbPreset = null!;
    private ComboBox _cbSuit = null!;
    private CheckBox _chkReplaceBg = null!;
    private ComboBox _cbPaper = null!;
    private RadioButton _rbSheetPortrait = null!;
    private RadioButton _rbSheetLandscape = null!;
    private NumericUpDown _numSheetW = null!;
    private NumericUpDown _numSheetH = null!;
    private ComboBox _cbPerRow = null!;
    private ComboBox _cbRows = null!;
    private CheckBox _chkCutLines = null!;
    private CheckBox _chkBorder = null!;
    private CheckBox _chkTileLandscape = null!;
    private TrackBar _tbZoom = null!;

    private sealed record PresetItem(string Label, float WidthMm, float HeightMm);
    private readonly PresetItem[] _presets =
    {
        new("বাংলাদেশ পাসপোর্ট (৩৫ × ৪৫ মিমি)", 35f, 45f),
        new("বাংলাদেশ পাসপোর্ট লার্জ (৪০ × ৫০ মিমি)", 40f, 50f),
        new("স্ট্যাম্প / NID (২৫ × ৩০ মিমি)", 25f, 30f),
        new("আমেরিকা ভিসা (৫১ × ৫১ মিমি)", 50.8f, 50.8f),
        new("ইউরোপ / শেঞ্জেন (৩৫ × ৪৫ মিমি)", 35f, 45f),
        new("সৌদি ভিসা (৪০ × ৬০ মিমি)", 40f, 60f),
        new("Custom (নিজস্ব mm)", 35f, 45f)
    };

    // === 2. ID Card (2-Side) State ===
    private Bitmap? _idFrontBmp;
    private Bitmap? _idBackBmp;
    private Bitmap? _idSheetBmp;
    private PictureBox _pbIdFront = null!;
    private PictureBox _pbIdBack = null!;
    private PictureBox _pbIdSheet = null!;
    private Label _lblIdStatus = null!;

    // === 3. Watermark & Signature State ===
    private Bitmap? _wmRawBmp;
    private Bitmap? _wmOriginalBackupBmp;
    private Bitmap? _wmProcessedBmp;
    private PictureBox _pbWmPreview = null!;
    private TextBox _txtWmText = null!;
    private int _wmPlacement = 0; // 0=Diagonal, 1=Center, 2=Corner
    private Color _wmColor = Color.FromArgb(29, 78, 216);
    private TrackBar _tbWmOpacity = null!;
    private TrackBar _tbWmFontSize = null!;
    private Label _lblWmOpacity = null!;
    private Label _lblWmFontSize = null!;
    private ComboBox _cbWmDrawMode = null!;
    private int _wmDrawMode = 0; // 0=None, 1=Pen, 2=Highlighter, 3=Mosaic Blur
    private Color _wmDrawColor = Color.FromArgb(220, 38, 38);
    private TrackBar _tbWmBrushSize = null!;
    private Label _lblWmBrushSize = null!;
    private bool _wmIsDrawing = false;
    private Point _wmLastImgPt;
    private List<Point>? _wmLiveHighlightPts;
    private readonly SignatureInk _signature = new();
    private List<PointF>? _currentStroke;

    // === 4. OCR Text Reader State ===
    private Bitmap? _ocrSourceBmp;
    private int _ocrRequestVersion;
    private PictureBox _pbOcrPreview = null!;
    private TextBox _txtOcrResult = null!;
    private TextBox _txtOcrSearch = null!;
    private Label _lblOcrStatus = null!;

    // === 5. PDF Tools State ===
    private readonly List<Bitmap> _pdfToolPages = new();
    private Label _lblPdfToolCount = null!;
    private Label _lblPdfToolStatus = null!;
    private TrackBar _tbPdfQuality = null!;
    private Label _lblPdfQuality = null!;
    private ListBox _lstVaultFiles = null!;
    private readonly List<FileInfo> _vaultFileInfos = new();

    // =========================================================================
    // STUDIO 1: PASSPORT STUDIO & A4 PRINT
    // =========================================================================
    private void BuildPassportStudio(Panel page)
    {
        page.Padding = new Padding(10);
        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 345));

        var singleCard = CreateCard("সিঙ্গেল পাসপোর্ট প্রিভিউ (মাউস দিয়ে ড্র্যাগ করুন)");
        _lblAiStatus = new Label
        {
            Dock = DockStyle.Top,
            Height = 32,
            Text = "ছবি ইমপোর্ট করুন — মূল ব্যাকগ্রাউন্ড রাখা হবে",
            ForeColor = _teal,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter
        };
        _pbSingle = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(241, 245, 249),
            Cursor = Cursors.SizeAll
        };
        _pbSingle.MouseDown += (s, e) => { _dragging = true; _lastDragPt = e.Location; };
        _pbSingle.MouseMove += (s, e) =>
        {
            if (!_dragging || _rawPassportBmp == null) return;
            _panX += (e.X - _lastDragPt.X) * 1.5f;
            _panY += (e.Y - _lastDragPt.Y) * 1.5f;
            _lastDragPt = e.Location;
            RenderPassportAll();
        };
        _pbSingle.MouseUp += (s, e) => _dragging = false;

        _lblAttire = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 28,
            Text = "অবস্থা: ছবির জন্য অপেক্ষমান",
            ForeColor = Color.FromArgb(71, 85, 105),
            TextAlign = ContentAlignment.MiddleCenter
        };
        singleCard.Controls.Add(_pbSingle);
        singleCard.Controls.Add(_lblAiStatus);
        singleCard.Controls.Add(_lblAttire);

        var sheetCard = CreateCard("মূল পেপার সাজানো ও লাইভ প্রিভিউ (Print Ready)");
        _lblSheetMeta = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 26,
            Text = "পেজ: 210×297 mm (সোজা) • ছবি: 35×45 mm (সোজা)",
            ForeColor = Color.FromArgb(71, 85, 105),
            TextAlign = ContentAlignment.MiddleCenter
        };
        _pbSheet = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(226, 232, 240)
        };
        sheetCard.Controls.Add(_pbSheet);
        sheetCard.Controls.Add(_lblSheetMeta);

        var ctrlPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            AutoScroll = true,
            Padding = new Padding(14)
        };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false
        };

        var btnImport = CreateAccentButton("📁 ছবি ইমপোর্ট করুন", 304);
        btnImport.Click += (s, e) => ImportPassportImage();
        flow.Controls.Add(btnImport);

        var genderBox = new FlowLayoutPanel { Width = 304, AutoSize = true, Margin = new Padding(0, 8, 0, 4) };
        _rbMale = new RadioButton { Text = "👨 ছেলে", Checked = true, AutoSize = true };
        _rbFemale = new RadioButton { Text = "👩 মেয়ে", AutoSize = true };
        _rbMale.CheckedChanged += (s, e) => { if (_rbMale.Checked && _analysis != null) { _analysis.IsFemale = false; RenderPassportAll(); } };
        _rbFemale.CheckedChanged += (s, e) => { if (_rbFemale.Checked && _analysis != null) { _analysis.IsFemale = true; RenderPassportAll(); } };
        var btnRotatePhoto = CreateOutlineButton("↻ ৯০°", 68);
        btnRotatePhoto.Click += (s, e) => RotatePassportPhoto();
        var btnAutoFrame = CreateOutlineButton("✨ রিসেট", 84);
        btnAutoFrame.Click += (s, e) => { _panX = 0; _panY = 0; _userZoom = 1f; _tbZoom.Value = 100; RenderPassportAll(); };
        genderBox.Controls.AddRange(new Control[] { _rbMale, _rbFemale, btnRotatePhoto, btnAutoFrame });
        flow.Controls.Add(genderBox);

        flow.Controls.Add(CreateFieldLabel("🪪 পাসপোর্ট ছবির সাইজ (Preset & mm):"));
        _cbPreset = new ComboBox { Width = 304, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var p in _presets) _cbPreset.Items.Add(p.Label);
        _cbPreset.SelectedIndex = 0;
        _cbPreset.SelectedIndexChanged += (s, e) =>
        {
            int idx = _cbPreset.SelectedIndex;
            if (idx >= 0 && idx < _presets.Length - 1)
            {
                var pr = _presets[idx];
                _photoMmW = _photoLandscape ? Math.Max(pr.WidthMm, pr.HeightMm) : Math.Min(pr.WidthMm, pr.HeightMm);
                _photoMmH = _photoLandscape ? Math.Min(pr.WidthMm, pr.HeightMm) : Math.Max(pr.WidthMm, pr.HeightMm);
                SyncDimensionControls();
                RenderPassportAll();
            }
        };
        flow.Controls.Add(_cbPreset);

        var photoOrRow = new FlowLayoutPanel { Width = 304, AutoSize = true, Margin = new Padding(0, 4, 0, 2) };
        _rbPhotoPortrait = new RadioButton { Text = "🧍 ছবি সোজা (Portrait)", Checked = true, AutoSize = true };
        _rbPhotoLandscape = new RadioButton { Text = "🖼️ ল্যান্ডস্কিপ", AutoSize = true };
        _rbPhotoPortrait.CheckedChanged += (s, e) => { if (!_suppressUiSync && _rbPhotoPortrait.Checked) SetPhotoOrientation(false); };
        _rbPhotoLandscape.CheckedChanged += (s, e) => { if (!_suppressUiSync && _rbPhotoLandscape.Checked) SetPhotoOrientation(true); };
        photoOrRow.Controls.AddRange(new Control[] { _rbPhotoPortrait, _rbPhotoLandscape });
        flow.Controls.Add(photoOrRow);

        var photoMmRow = new FlowLayoutPanel { Width = 304, AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        _numPhotoW = new NumericUpDown { Width = 80, Minimum = 12, Maximum = 250, DecimalPlaces = 1, Value = 35 };
        _numPhotoH = new NumericUpDown { Width = 80, Minimum = 12, Maximum = 250, DecimalPlaces = 1, Value = 45 };
        var btnApplyPhotoMm = CreateOutlineButton("ছবি mm সেট", 104);
        btnApplyPhotoMm.Click += (s, e) =>
        {
            _photoMmW = (float)_numPhotoW.Value;
            _photoMmH = (float)_numPhotoH.Value;
            _photoLandscape = _photoMmW > _photoMmH;
            SyncDimensionControls();
            RenderPassportAll();
        };
        photoMmRow.Controls.AddRange(new Control[] { _numPhotoW, new Label { Text = "×", AutoSize = true, Padding = new Padding(2, 6, 2, 0) }, _numPhotoH, btnApplyPhotoMm });
        flow.Controls.Add(photoMmRow);

        flow.Controls.Add(CreateFieldLabel("👔 ফরমাল স্যুট ও পোশাক (Auto Suit):"));
        _cbSuit = new ComboBox { Width = 304, DropDownStyle = ComboBoxStyle.DropDownList };
        _cbSuit.Items.AddRange(new object[] { "কোনো স্যুট নয়", "মেনস ব্ল্যাক স্যুট ও টাই", "মেনস নেভি ব্লু স্যুট", "ওমেনস ডার্ক ব্লেজার" });
        _cbSuit.SelectedIndex = 0;
        _cbSuit.SelectedIndexChanged += (s, e) => RenderPassportAll();
        flow.Controls.Add(_cbSuit);

        flow.Controls.Add(CreateFieldLabel("🔍 জুম অ্যাডজাস্ট:"));
        _tbZoom = new TrackBar { Width = 304, Minimum = 50, Maximum = 240, Value = 100, TickFrequency = 15 };
        _tbZoom.Scroll += (s, e) => { _userZoom = _tbZoom.Value / 100f; RenderPassportAll(); };
        flow.Controls.Add(_tbZoom);

        flow.Controls.Add(CreateFieldLabel("🎨 একরঙা ব্যাকগ্রাউন্ড • মুখ ও পোশাক সুরক্ষা"));
        _passportBackdropStatus = new Label { AutoSize = true, MaximumSize = new Size(300, 0) };
        _chkReplaceBg = new CheckBox
        {
            Text = "চিহ্নিত সুরক্ষিত ব্যাকগ্রাউন্ড ব্যবহার করুন",
            Checked = _replaceBg && _cutoutPassportBmp != null,
            AutoSize = true,
            ForeColor = _teal,
            Margin = new Padding(0, 2, 0, 4)
        };
        bool syncingBackdrop = false;
        _chkReplaceBg.CheckedChanged += (_, _) =>
        {
            if (syncingBackdrop) return;
            syncingBackdrop = true;
            try
            {
                bool enable = _chkReplaceBg.Checked && (_cutoutPassportBmp != null || TryMarkPassportBackdrop());
                SetPassportBackdropEnabled(enable);
                RenderPassportAll();
            }
            finally { syncingBackdrop = false; }
        };
        flow.Controls.Add(_chkReplaceBg);
        var outline = CreateOutlineButton("মুখ, চুল ও পোশাক চিহ্নিত করুন", 304);
        outline.Click += (_, _) => { if (TryMarkPassportBackdrop()) RenderPassportAll(); };
        flow.Controls.Add(outline);
        flow.Controls.Add(_passportBackdropStatus);
        var bgFlow = new FlowLayoutPanel { Width = 304, AutoSize = true };
        void AddBgBtn(string txt, Color col)
        {
            var b = CreateOutlineButton(txt, 70);
            b.Click += (_, _) => ChangePassportBackdropColor(col);
            bgFlow.Controls.Add(b);
        }
        AddBgBtn("⬜ সাদা", Color.White);
        AddBgBtn("🟦 আকাশি", Color.FromArgb(56, 189, 248));
        AddBgBtn("🔵 নেভি", Color.FromArgb(29, 78, 216));
        var btnOrigBg = CreateOutlineButton("আসল", 68);
        btnOrigBg.Click += (_, _) => { SetPassportBackdropEnabled(false); RenderPassportAll(); };
        bgFlow.Controls.Add(btnOrigBg);
        var custom = CreateOutlineButton("নিজের রং", 112);
        custom.Click += (_, _) =>
        {
            using var colors = new ColorDialog { Color = _bgColor, FullOpen = true };
            if (colors.ShowDialog(this) == DialogResult.OK) ChangePassportBackdropColor(colors.Color);
        };
        bgFlow.Controls.Add(custom);
        flow.Controls.Add(bgFlow);
        _cbSuit.Enabled = !_replaceBg;
        _passportBackdropStatus.Text = _replaceBg ? "সুরক্ষিত আউটলাইন সক্রিয়।" : "মূল ব্যাকগ্রাউন্ড সক্রিয়।";

        flow.Controls.Add(CreateFieldLabel("📄 মূল পেপার সাইজ ও দিক (Custom Sheet):"));
        _cbPaper = new ComboBox { Width = 304, DropDownStyle = ComboBoxStyle.DropDownList };
        _cbPaper.Items.AddRange(new object[] { "A4 (210×297 mm)", "4x6 (102×152 mm)", "5x7 (127×178 mm)", "Legal (216×356 mm)", "Custom (কাস্টম পেজ mm)" });
        _cbPaper.SelectedIndex = 0;
        _cbPaper.SelectedIndexChanged += (s, e) =>
        {
            if (_suppressUiSync) return;
            float[][] papers = { new[] { 210f, 297f }, new[] { 101.6f, 152.4f }, new[] { 127f, 177.8f }, new[] { 215.9f, 355.6f } };
            int idx = _cbPaper.SelectedIndex;
            if (idx >= 0 && idx < papers.Length)
            {
                _sheetMmW = _sheetLandscape ? Math.Max(papers[idx][0], papers[idx][1]) : Math.Min(papers[idx][0], papers[idx][1]);
                _sheetMmH = _sheetLandscape ? Math.Min(papers[idx][0], papers[idx][1]) : Math.Max(papers[idx][0], papers[idx][1]);
                SyncDimensionControls();
                RenderSheetOnly();
            }
        };
        flow.Controls.Add(_cbPaper);

        var sheetOrRow = new FlowLayoutPanel { Width = 304, AutoSize = true, Margin = new Padding(0, 4, 0, 2) };
        _rbSheetPortrait = new RadioButton { Text = "📄 পেজ সোজা (Portrait)", Checked = true, AutoSize = true };
        _rbSheetLandscape = new RadioButton { Text = "📐 ল্যান্ডস্কিপ", AutoSize = true };
        _rbSheetPortrait.CheckedChanged += (s, e) => { if (!_suppressUiSync && _rbSheetPortrait.Checked) SetSheetOrientation(false); };
        _rbSheetLandscape.CheckedChanged += (s, e) => { if (!_suppressUiSync && _rbSheetLandscape.Checked) SetSheetOrientation(true); };
        sheetOrRow.Controls.AddRange(new Control[] { _rbSheetPortrait, _rbSheetLandscape });
        flow.Controls.Add(sheetOrRow);

        var sheetMmRow = new FlowLayoutPanel { Width = 304, AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        _numSheetW = new NumericUpDown { Width = 80, Minimum = 40, Maximum = 600, DecimalPlaces = 1, Value = 210 };
        _numSheetH = new NumericUpDown { Width = 80, Minimum = 40, Maximum = 600, DecimalPlaces = 1, Value = 297 };
        var btnApplySheetMm = CreateOutlineButton("পেজ mm সেট", 104);
        btnApplySheetMm.Click += (s, e) =>
        {
            _sheetMmW = (float)_numSheetW.Value;
            _sheetMmH = (float)_numSheetH.Value;
            _sheetLandscape = _sheetMmW > _sheetMmH;
            SyncDimensionControls();
            RenderSheetOnly();
        };
        sheetMmRow.Controls.AddRange(new Control[] { _numSheetW, new Label { Text = "×", AutoSize = true, Padding = new Padding(2, 6, 2, 0) }, _numSheetH, btnApplySheetMm });
        flow.Controls.Add(sheetMmRow);

        flow.Controls.Add(CreateFieldLabel("এক লাইনে কয়টা ছবি (Photos/Row):"));
        _cbPerRow = new ComboBox { Width = 304, DropDownStyle = ComboBoxStyle.DropDownList };
        _cbPerRow.Items.AddRange(new object[] { "2", "3", "4", "5", "6", "7", "8" });
        _cbPerRow.SelectedIndex = 3;
        _cbPerRow.SelectedIndexChanged += (s, e) => RenderSheetOnly();
        flow.Controls.Add(_cbPerRow);

        flow.Controls.Add(CreateFieldLabel("সারির সংখ্যা (Rows):"));
        _cbRows = new ComboBox { Width = 304, DropDownStyle = ComboBoxStyle.DropDownList };
        _cbRows.Items.AddRange(new object[] { "1 সারি", "2 সারি", "3 সারি", "4 সারি", "5 সারি", "পুরো পেপার পূর্ণ" });
        _cbRows.SelectedIndex = 1;
        _cbRows.SelectedIndexChanged += (s, e) => RenderSheetOnly();
        flow.Controls.Add(_cbRows);

        var chkRow = new FlowLayoutPanel { Width = 304, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
        _chkCutLines = new CheckBox { Text = "কাটার দাগ", Checked = true, AutoSize = true };
        _chkBorder = new CheckBox { Text = "বর্ডার", Checked = true, AutoSize = true };
        _chkCutLines.CheckedChanged += (s, e) => RenderSheetOnly();
        _chkBorder.CheckedChanged += (s, e) => RenderSheetOnly();
        chkRow.Controls.AddRange(new Control[] { _chkCutLines, _chkBorder });
        flow.Controls.Add(chkRow);

        _chkTileLandscape = new CheckBox
        {
            Text = "📐 শিটে ছবি ল্যান্ডস্কিপ (৯০° শায়িত — Portrait A4-এ ৪টি/লাইন)",
            Checked = false,
            AutoSize = false,
            Width = 304,
            Height = 36
        };
        _chkTileLandscape.CheckedChanged += (s, e) =>
        {
            if (_chkTileLandscape.Checked && _cbPerRow.SelectedIndex == 3) _cbPerRow.SelectedIndex = 2;
            else if (!_chkTileLandscape.Checked && _cbPerRow.SelectedIndex == 2) _cbPerRow.SelectedIndex = 3;
            RenderSheetOnly();
        };
        flow.Controls.Add(_chkTileLandscape);

        var exactPrint = CreateAccentButton("A4 ল্যান্ডস্কেপ • ৪ ছবি/সারি • 100% PDF", 304);
        exactPrint.Click += (_, _) => ShowExactPassportPrint();
        flow.Controls.Add(exactPrint);

        var btnPrintNow = CreateAccentButton("🖨️ সরাসরি প্রিন্ট আউট (Print A4)", 304);
        btnPrintNow.Margin = new Padding(0, 8, 0, 4);
        btnPrintNow.Click += (s, e) => PrintBitmap(_a4SheetBmp);
        flow.Controls.Add(btnPrintNow);

        var btnSaveToDocs = CreateOutlineButton("💾 ডকুমেন্ট লাইব্রেরিতে সেভ করুন", 304);
        btnSaveToDocs.Margin = new Padding(0, 2, 0, 6);
        btnSaveToDocs.Click += (s, e) =>
        {
            if (_a4SheetBmp == null) { MessageBox.Show("প্রথমে একটি ছবি ইমপোর্ট করুন!"); return; }
            if (TrySaveDocumentToVault(null, _store.BuildDefaultDocTitle("আইডি_ফটো"), null, new List<string> { "আইডি ফটো" },
                new[] { _a4SheetBmp }, new[] { 0 }, new[] { 0 }, new[] { 0 }) == null) return;
            RefreshAllDocumentViews();
            MessageBox.Show("✅ আইডি ফটো শিট camlab লাইব্রেরিতে সংরক্ষিত হয়েছে!", "camlab");
        };
        flow.Controls.Add(btnSaveToDocs);

        var exportRow = new FlowLayoutPanel { Width = 304, AutoSize = true };
        var btnPdf = CreateOutlineButton("📄 A4 PDF", 96);
        btnPdf.Click += (s, e) => SavePassportPdf();
        var btnJpg = CreateOutlineButton("🖼️ JPG", 96);
        btnJpg.Click += (s, e) => SaveImageFile(_a4SheetBmp, "camlab_Passport_Sheet.jpg", ImageFormat.Jpeg);
        var btnPng = CreateOutlineButton("💾 PNG", 96);
        btnPng.Click += (s, e) => SaveImageFile(_singlePassportBmp, "camlab_Passport_Single.png", ImageFormat.Png);
        exportRow.Controls.AddRange(new Control[] { btnPdf, btnJpg, btnPng });
        flow.Controls.Add(exportRow);

        ctrlPanel.Controls.Add(flow);

        split.Controls.Add(singleCard, 0, 0);
        split.Controls.Add(sheetCard, 1, 0);
        split.Controls.Add(ctrlPanel, 2, 0);
        page.Controls.Add(split);
    }

    private void SyncDimensionControls()
    {
        _suppressUiSync = true;
        _numPhotoW.Value = (decimal)Math.Clamp(_photoMmW, 12f, 250f);
        _numPhotoH.Value = (decimal)Math.Clamp(_photoMmH, 12f, 250f);
        _rbPhotoPortrait.Checked = !_photoLandscape;
        _rbPhotoLandscape.Checked = _photoLandscape;

        _numSheetW.Value = (decimal)Math.Clamp(_sheetMmW, 40f, 600f);
        _numSheetH.Value = (decimal)Math.Clamp(_sheetMmH, 40f, 600f);
        _rbSheetPortrait.Checked = !_sheetLandscape;
        _rbSheetLandscape.Checked = _sheetLandscape;
        _lblSheetMeta.Text = $"পেজ: {_sheetMmW:0.#}×{_sheetMmH:0.#} mm ({(_sheetLandscape ? "ল্যান্ডস্কিপ" : "সোজা")})  •  ছবি: {_photoMmW:0.#}×{_photoMmH:0.#} mm ({(_photoLandscape ? "ল্যান্ডস্কিপ" : "সোজা")})";
        _suppressUiSync = false;
    }

    private void SetPhotoOrientation(bool landscape)
    {
        float minD = Math.Min(_photoMmW, _photoMmH);
        float maxD = Math.Max(_photoMmW, _photoMmH);
        _photoLandscape = landscape;
        if (Math.Abs(minD - maxD) >= 0.5f)
        {
            _photoMmW = landscape ? maxD : minD;
            _photoMmH = landscape ? minD : maxD;
        }
        SyncDimensionControls();
        RenderPassportAll();
    }

    private void SetSheetOrientation(bool landscape)
    {
        float minD = Math.Min(_sheetMmW, _sheetMmH);
        float maxD = Math.Max(_sheetMmW, _sheetMmH);
        _sheetLandscape = landscape;
        if (Math.Abs(minD - maxD) >= 0.5f)
        {
            _sheetMmW = landscape ? maxD : minD;
            _sheetMmH = landscape ? minD : maxD;
        }
        SyncDimensionControls();
        RenderSheetOnly();
    }

    private void RotatePassportPhoto()
    {
        if (_rawPassportBmp == null) return;
        _rawPassportBmp.RotateFlip(RotateFlipType.Rotate90FlipNone);
        _analysis = NativeEngine.AnalyzePortrait(_rawPassportBmp);
        ClearPassportBackdrop();
        _panX = 0; _panY = 0;
        RenderPassportAll();
    }

    private void ImportPassportImage()
    {
        using var ofd = new OpenFileDialog { Filter = "JPG / PNG|*.jpg;*.jpeg;*.png" };
        if (ofd.ShowDialog() != DialogResult.OK) return;

        Bitmap? loaded = null;
        try
        {
            using (var input = File.OpenRead(ofd.FileName))
            {
                if (input.Length > OriginalImageHeader.MaxFileBytes)
                    throw new IOException("সর্বোচ্চ ৩২ MiB ছবি বেছে নিন।");
                OriginalImageHeader.Read(input);
            }
            loaded = NativeEngine.LoadBitmapOriented(ofd.FileName, ProtectedPassportBackdrop.MaxEdge);
            var analysis = NativeEngine.AnalyzePortrait(loaded);
            var previous = _rawPassportBmp;
            _rawPassportBmp = loaded;
            loaded = null;
            _analysis = analysis;
            ClearPassportBackdrop();
            previous?.Dispose();
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        { MessageBox.Show(this, ex.Message, "camlab"); return; }
        finally { loaded?.Dispose(); }
        _panX = 0; _panY = 0; _userZoom = 1.0f; _tbZoom.Value = 100;

        _rbFemale.Checked = _analysis.IsFemale;
        _rbMale.Checked = !_analysis.IsFemale;
        _lblAiStatus.Text = _analysis.FaceDetected ? "আনুমানিক ফ্রেম • পুরো মুখ প্রিভিউতে মিলিয়ে নিন" : "ম্যানুয়াল ফ্রেম • পুরো মুখ প্রিভিউতে মিলিয়ে নিন";
        _lblAttire.Text = "মূল পোশাক রেখে প্রিভিউ করতে কোনো স্যুট নির্বাচন করবেন না।";

        RenderPassportAll();
    }

    private void RenderPassportAll()
    {
        if (_rawPassportBmp == null || _analysis == null) return;
        int pxW = Math.Max(150, (int)Math.Round((_photoMmW / 25.4f) * 300f));
        int pxH = Math.Max(150, (int)Math.Round((_photoMmH / 25.4f) * 300f));

        var nextSingle = NativeEngine.RenderPassportPhoto(
            _rawPassportBmp, _analysis, pxW, pxH, _userZoom, _panX, _panY, _cbSuit.SelectedIndex, _bgColor, _replaceBg, _cutoutPassportBmp);
        _singlePassportBmp?.Dispose();
        _singlePassportBmp = nextSingle;
        _pbSingle.Image = _singlePassportBmp;

        RenderSheetOnly();
    }

    private void RenderSheetOnly()
    {
        if (_singlePassportBmp == null) return;
        int perRow = int.TryParse(_cbPerRow.SelectedItem?.ToString(), out int p) ? p : 5;
        int rows = _cbRows.SelectedIndex == 5 ? 0 : (_cbRows.SelectedIndex + 1);

        var nextSheet = NativeEngine.ComposePrintSheet(
            _singlePassportBmp, _photoMmW, _photoMmH, _sheetMmW, _sheetMmH, perRow, rows, _chkCutLines.Checked, _chkBorder.Checked, _chkTileLandscape.Checked);
        _a4SheetBmp?.Dispose();
        _a4SheetBmp = nextSheet;
        _pbSheet.Image = _a4SheetBmp;
    }

    private void SavePassportPdf()
    {
        if (_a4SheetBmp == null) { MessageBox.Show("প্রথমে একটি ছবি ইমপোর্ট করুন!"); return; }
        using var sfd = new SaveFileDialog { Filter = "PDF Files|*.pdf", FileName = $"camlab_Passport_{Math.Round(_sheetMmW)}x{Math.Round(_sheetMmH)}mm.pdf" };
        if (sfd.ShowDialog() != DialogResult.OK) return;

        SimplePdfWriter.SaveBitmapsAsPdf(new[] { _a4SheetBmp }, sfd.FileName, _sheetMmW, _sheetMmH, _store.Settings.PdfQuality);
        SaveCopyToVault(sfd.FileName);
        MessageBox.Show("✅ PDF সফলভাবে সংরক্ষিত হয়েছে!", "camlab");
    }

    // =========================================================================
    // STUDIO 2: ID CARD (2-SIDE A4)
    // =========================================================================
    private void BuildIdCardStudio(Panel page)
    {
        page.Padding = new Padding(10);
        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));

        var leftCol = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

        var frontCard = CreateCard("📷 সামনের দিক (Front Side)");
        var frontBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(4) };
        var btnFrontImp = CreateAccentButton("📁 সামনের ছবি", 132);
        btnFrontImp.Click += (s, e) => ImportIdCardSide(true);
        var btnFrontCrop = CreateOutlineButton("✂️ ৮-হ্যান্ডেল ক্রপ", 122);
        btnFrontCrop.Click += (s, e) => CropIdCardSide(true);
        var btnFrontRot = CreateOutlineButton("↻ ৯০°", 68);
        btnFrontRot.Click += (s, e) => { if (_idFrontBmp != null) { _idFrontBmp.RotateFlip(RotateFlipType.Rotate90FlipNone); _pbIdFront.Image = _idFrontBmp; RefreshIdCardSheet(); } };
        var btnFrontReset = CreateOutlineButton("মূল ছবি", 78);
        btnFrontReset.Click += (_, _) => ResetIdCardSide(true);
        frontBar.AutoSize = true;
        frontBar.Controls.AddRange(new Control[] { btnFrontImp, btnFrontCrop, btnFrontRot, btnFrontReset });
        _pbIdFront = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(241, 245, 249) };
        _pbIdFront.Image = _idFrontBmp;
        frontCard.Controls.Add(_pbIdFront);
        frontCard.Controls.Add(frontBar);

        var backCard = CreateCard("📷 পেছনের দিক (Back Side)");
        var backBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(4) };
        var btnBackImp = CreateAccentButton("📁 পেছনের ছবি", 132);
        btnBackImp.Click += (s, e) => ImportIdCardSide(false);
        var btnBackCrop = CreateOutlineButton("✂️ ৮-হ্যান্ডেল ক্রপ", 122);
        btnBackCrop.Click += (s, e) => CropIdCardSide(false);
        var btnBackRot = CreateOutlineButton("↻ ৯০°", 68);
        btnBackRot.Click += (s, e) => { if (_idBackBmp != null) { _idBackBmp.RotateFlip(RotateFlipType.Rotate90FlipNone); _pbIdBack.Image = _idBackBmp; RefreshIdCardSheet(); } };
        var btnBackReset = CreateOutlineButton("মূল ছবি", 78);
        btnBackReset.Click += (_, _) => ResetIdCardSide(false);
        backBar.AutoSize = true;
        backBar.Controls.AddRange(new Control[] { btnBackImp, btnBackCrop, btnBackRot, btnBackReset });
        _pbIdBack = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(241, 245, 249) };
        _pbIdBack.Image = _idBackBmp;
        backCard.Controls.Add(_pbIdBack);
        backCard.Controls.Add(backBar);

        leftCol.Controls.Add(frontCard, 0, 0);
        leftCol.Controls.Add(backCard, 0, 1);

        var rightCard = CreateCard("📄 A4 শিট প্রিভিউ (২-সাইড প্রিন্ট রেডি)");
        var rightBottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        var exactId = CreateAccentButton("ID-1 A4 • 100% PDF", 155);
        exactId.Click += (_, _) => ShowExactIdCardPrint();
        var btnIdPdf = CreateAccentButton("📄 A4 PDF সেভ", 135);
        btnIdPdf.Click += (s, e) =>
        {
            if (_idSheetBmp == null) RefreshIdCardSheet();
            if (_idSheetBmp == null) return;
            using var sfd = new SaveFileDialog { Filter = "PDF Files|*.pdf", FileName = $"camlab_IDCard_{DateTime.Now:yyyyMMdd_HHmm}.pdf" };
            if (sfd.ShowDialog() != DialogResult.OK) return;
            SimplePdfWriter.SaveBitmapsAsPdf(new[] { _idSheetBmp }, sfd.FileName, 210.0, 297.0, _store.Settings.PdfQuality);
            SaveCopyToVault(sfd.FileName);
            MessageBox.Show("✅ আইডি কার্ড A4 PDF সংরক্ষিত হয়েছে!", "camlab");
        };
        var btnIdSaveDoc = CreateOutlineButton("💾 লাইব্রেরিতে সেভ", 130);
        btnIdSaveDoc.Click += (s, e) =>
        {
            if (_idSheetBmp == null) RefreshIdCardSheet();
            if (_idSheetBmp == null) return;
            if (TrySaveDocumentToVault(null, _store.BuildDefaultDocTitle("আইডি_কার্ড"), null, new List<string> { "আইডি কার্ড" },
                new[] { _idSheetBmp }, new[] { 0 }, new[] { 0 }, new[] { 0 }) == null) return;
            RefreshAllDocumentViews();
            MessageBox.Show("✅ আইডি কার্ড camlab লাইব্রেরিতে সংরক্ষিত হয়েছে!", "camlab");
        };
        var btnIdJpg = CreateOutlineButton("🖼️ JPG", 80);
        btnIdJpg.Click += (s, e) =>
        {
            if (_idSheetBmp == null) RefreshIdCardSheet();
            SaveImageFile(_idSheetBmp, "camlab_IDCard_A4.jpg", ImageFormat.Jpeg);
        };
        var btnIdPrint = CreateOutlineButton("🖨️ প্রিন্ট", 82);
        btnIdPrint.Click += (s, e) =>
        {
            if (_idSheetBmp == null) RefreshIdCardSheet();
            PrintBitmap(_idSheetBmp);
        };
        _lblIdStatus = new Label { Text = "সামনের ও পেছনের ছবি যোগ করুন", AutoSize = true, Padding = new Padding(6, 10, 0, 0), ForeColor = _teal };
        rightBottom.Controls.AddRange(new Control[] { exactId, btnIdPdf, btnIdSaveDoc, btnIdJpg, btnIdPrint, _lblIdStatus });

        _pbIdSheet = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(226, 232, 240) };
        rightCard.Controls.Add(_pbIdSheet);
        rightCard.Controls.Add(rightBottom);

        split.Controls.Add(leftCol, 0, 0);
        split.Controls.Add(rightCard, 1, 0);
        page.Controls.Add(split);

        RefreshIdCardSheet();
    }

    private void ImportIdCardSide(bool isFront)
    {
        using var ofd = new OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
        if (ofd.ShowDialog() != DialogResult.OK) return;
        Bitmap? loaded = null;
        try
        {
            loaded = NativeEngine.LoadBitmapOriented(ofd.FileName, 1800);
            var working = new Bitmap(loaded);
            // Keep an untouched oriented copy. ID details should not be auto-enhanced or cropped.
            if (isFront) { _idFrontSource?.Dispose(); _idFrontSource = loaded; }
            else { _idBackSource?.Dispose(); _idBackSource = loaded; }
            loaded = null;
            SetIdCardSide(isFront, working);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        { MessageBox.Show(this, ex.Message, "camlab"); }
        finally { loaded?.Dispose(); }
    }

    private void CropIdCardSide(bool isFront)
    {
        Bitmap? target = isFront ? _idFrontBmp : _idBackBmp;
        if (target == null) return;
        using var dlg = new CropDialog(target, true);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.CroppedResult == null) return;
        SetIdCardSide(isFront, dlg.CroppedResult);
    }

    private void RefreshIdCardSheet()
    {
        var next = NativeEngine.ComposeIdCardSheet(_idFrontBmp, _idBackBmp);
        _idSheetBmp?.Dispose();
        _idSheetBmp = next;
        if (_pbIdSheet != null) _pbIdSheet.Image = _idSheetBmp;
        int cnt = (_idFrontBmp != null ? 1 : 0) + (_idBackBmp != null ? 1 : 0);
        if (_lblIdStatus != null) _lblIdStatus.Text = $"সেট করা হয়েছে: {cnt}/২ দিক";
    }

    // =========================================================================
    // STUDIO 3: WATERMARK, STAMP & SIGNATURE STUDIO
    // =========================================================================
    private void BuildWatermarkStudio(Panel page)
    {
        page.Padding = new Padding(10);
        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360));

        var previewCard = CreateCard("🖼️ ওয়াটারমার্ক, ডুডল, মোজাইক ব্লার ও সিগনেচার প্রিভিউ (আঁকার মোড বেছে সরাসরি ড্র্যাগ করুন)");
        _pbWmPreview = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(241, 245, 249)
        };
        _pbWmPreview.MouseDown += (s, e) =>
        {
            if (e.Button != MouseButtons.Left || _wmDrawMode == 0 || _wmRawBmp == null) return;
            if (!TryMapPictureBoxToImagePoint(_pbWmPreview, _wmRawBmp, e.Location, out Point imgPt)) return;
            _wmIsDrawing = true;
            _wmLastImgPt = imgPt;
            if (_wmDrawMode == 2)
            {
                _wmLiveHighlightPts = new List<Point> { imgPt };
                UpdateWatermarkPreview();
            }
            else
            {
                ApplyWmDirectDrawStroke(imgPt, imgPt);
                UpdateWatermarkPreview();
            }
        };
        _pbWmPreview.MouseMove += (s, e) =>
        {
            if (!_wmIsDrawing || _wmDrawMode == 0 || _wmRawBmp == null) return;
            if (!TryMapPictureBoxToImagePoint(_pbWmPreview, _wmRawBmp, e.Location, out Point imgPt)) return;
            if (_wmDrawMode == 2)
            {
                if (_wmLiveHighlightPts != null && (Math.Abs(imgPt.X - _wmLastImgPt.X) >= 2 || Math.Abs(imgPt.Y - _wmLastImgPt.Y) >= 2))
                {
                    _wmLiveHighlightPts.Add(imgPt);
                    _wmLastImgPt = imgPt;
                    UpdateWatermarkPreview();
                }
            }
            else
            {
                ApplyWmDirectDrawStroke(_wmLastImgPt, imgPt);
                _wmLastImgPt = imgPt;
                UpdateWatermarkPreview();
            }
        };
        _pbWmPreview.MouseUp += (s, e) =>
        {
            if (!_wmIsDrawing) return;
            _wmIsDrawing = false;
            if (_wmDrawMode == 2 && _wmLiveHighlightPts != null && _wmRawBmp != null)
            {
                CommitHighlighterStroke(_wmRawBmp, _wmLiveHighlightPts);
                _wmLiveHighlightPts = null;
                UpdateWatermarkPreview();
            }
        };
        previewCard.Controls.Add(_pbWmPreview);

        var ctrlPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true, Padding = new Padding(14) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };

        var btnImp = CreateAccentButton("📁 ছবি / ডকুমেন্ট ইমপোর্ট করুন", 315);
        btnImp.Click += (s, e) =>
        {
            using var ofd = new OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
            if (ofd.ShowDialog() != DialogResult.OK) return;
            using var loaded = NativeEngine.LoadBitmapOriented(ofd.FileName, 2000);
            _wmRawBmp?.Dispose();
            _wmRawBmp = EnsureArgb32(loaded);
            _wmOriginalBackupBmp?.Dispose();
            _wmOriginalBackupBmp = new Bitmap(_wmRawBmp);
            UpdateWatermarkPreview();
        };
        flow.Controls.Add(btnImp);

        flow.Controls.Add(CreateFieldLabel("🖍️ সরাসরি অঙ্কন, হাইলাইটার ও মোজাইক ব্লার:"));
        _cbWmDrawMode = new ComboBox { Width = 315, DropDownStyle = ComboBoxStyle.DropDownList };
        _cbWmDrawMode.Items.AddRange(new object[]
        {
            "কোনোটি নয়",
            "✒️ কলম",
            "🖍️ হাইলাইটার",
            "🔲 মোজাইক ব্লার (গোপন ঢাকা)"
        });
        _cbWmDrawMode.SelectedIndex = 0;
        _cbWmDrawMode.SelectedIndexChanged += (s, e) =>
        {
            _wmDrawMode = Math.Max(0, _cbWmDrawMode.SelectedIndex);
            _pbWmPreview.Cursor = _wmDrawMode == 0 ? Cursors.Default : Cursors.Cross;
        };
        flow.Controls.Add(_cbWmDrawMode);

        var drawColRow = new FlowLayoutPanel { Width = 315, AutoSize = true, Margin = new Padding(0, 4, 0, 2) };
        void AddDrawColBtn(string label, Color c)
        {
            var b = CreateOutlineButton(label, 72);
            b.Click += (s, e) => { _wmDrawColor = c; if (_wmDrawMode == 0) _cbWmDrawMode.SelectedIndex = 1; };
            drawColRow.Controls.Add(b);
        }
        AddDrawColBtn("⬛ কালো", Color.FromArgb(15, 23, 42));
        AddDrawColBtn("🔴 লাল", Color.FromArgb(220, 38, 38));
        AddDrawColBtn("🔵 নীল", Color.FromArgb(29, 78, 216));
        var btnResetDraw = CreateOutlineButton("↩️ রিসেট", 76);
        btnResetDraw.Click += (s, e) =>
        {
            if (_wmOriginalBackupBmp == null) return;
            _wmRawBmp?.Dispose();
            _wmRawBmp = new Bitmap(_wmOriginalBackupBmp);
            _wmLiveHighlightPts = null;
            UpdateWatermarkPreview();
        };
        drawColRow.Controls.Add(btnResetDraw);
        flow.Controls.Add(drawColRow);

        _lblWmBrushSize = CreateFieldLabel("ব্রাশ / মোজাইক সাইজ: 18 px");
        flow.Controls.Add(_lblWmBrushSize);
        _tbWmBrushSize = new TrackBar { Width = 315, Minimum = 8, Maximum = 52, Value = 18, TickFrequency = 6 };
        _tbWmBrushSize.Scroll += (s, e) => _lblWmBrushSize.Text = $"ব্রাশ / মোজাইক সাইজ: {_tbWmBrushSize.Value} px";
        flow.Controls.Add(_tbWmBrushSize);

        var btnAddTextBox = CreateAccentButton("🔤 টেক্সট বক্স যোগ", 315);
        btnAddTextBox.BackColor = _tealDark;
        btnAddTextBox.Margin = new Padding(0, 4, 0, 6);
        btnAddTextBox.Click += (s, e) => AddTextBoxToWatermarkImage();
        flow.Controls.Add(btnAddTextBox);

        flow.Controls.Add(CreateFieldLabel("✍️ ওয়াটারমার্কের টেক্সট:"));
        _txtWmText = new TextBox { Width = 315, Text = "CONFIDENTIAL • camlab", Font = new Font("Segoe UI", 10f) };
        _txtWmText.TextChanged += (s, e) => UpdateWatermarkPreview();
        flow.Controls.Add(_txtWmText);

        flow.Controls.Add(CreateFieldLabel("📍 অবস্থান (Placement):"));
        var placeRow = new FlowLayoutPanel { Width = 315, AutoSize = true };
        var btnDiag = CreateOutlineButton("↗ তির্যক", 98);
        btnDiag.Click += (s, e) => { _wmPlacement = 0; UpdateWatermarkPreview(); };
        var btnCenter = CreateOutlineButton("⊕ মাঝখানে", 102);
        btnCenter.Click += (s, e) => { _wmPlacement = 1; UpdateWatermarkPreview(); };
        var btnCorner = CreateOutlineButton("↘ কোণে", 98);
        btnCorner.Click += (s, e) => { _wmPlacement = 2; UpdateWatermarkPreview(); };
        placeRow.Controls.AddRange(new Control[] { btnDiag, btnCenter, btnCorner });
        flow.Controls.Add(placeRow);

        flow.Controls.Add(CreateFieldLabel("🎨 ওয়াটারমার্কের রং:"));
        var colRow = new FlowLayoutPanel { Width = 315, AutoSize = true };
        void AddWmCol(string label, Color c)
        {
            var b = CreateOutlineButton(label, 74);
            b.Click += (s, e) => { _wmColor = c; UpdateWatermarkPreview(); };
            colRow.Controls.Add(b);
        }
        AddWmCol("🔵 নীল", Color.FromArgb(29, 78, 216));
        AddWmCol("🔴 লাল", Color.FromArgb(220, 38, 38));
        AddWmCol("⬛ কালো", Color.Black);
        AddWmCol("⬜ সাদা", Color.White);
        flow.Controls.Add(colRow);

        _lblWmOpacity = CreateFieldLabel("অস্বচ্ছতা (Opacity): 45%");
        flow.Controls.Add(_lblWmOpacity);
        _tbWmOpacity = new TrackBar { Width = 315, Minimum = 10, Maximum = 100, Value = 45, TickFrequency = 10 };
        _tbWmOpacity.Scroll += (s, e) => { _lblWmOpacity.Text = $"অস্বচ্ছতা (Opacity): {_tbWmOpacity.Value}%"; UpdateWatermarkPreview(); };
        flow.Controls.Add(_tbWmOpacity);

        _lblWmFontSize = CreateFieldLabel("ফন্ট সাইজ: 32 pt");
        flow.Controls.Add(_lblWmFontSize);
        _tbWmFontSize = new TrackBar { Width = 315, Minimum = 14, Maximum = 90, Value = 32, TickFrequency = 10 };
        _tbWmFontSize.Scroll += (s, e) => { _lblWmFontSize.Text = $"ফন্ট সাইজ: {_tbWmFontSize.Value} pt"; UpdateWatermarkPreview(); };
        flow.Controls.Add(_tbWmFontSize);

        BuildSignaturePad(flow);

        flow.Controls.Add(CreateFieldLabel("💮 অফিশিয়াল সিল ও স্মার্ট ইরেজার:"));
        var stampRow = new FlowLayoutPanel { Width = 315, AutoSize = true };
        void AddStampBtn(string txt, string stampKey)
        {
            var b = CreateOutlineButton(txt, 98);
            b.Click += (s, e) =>
            {
                if (_wmRawBmp == null) { MessageBox.Show("প্রথমে ছবি ইমপোর্ট করুন!"); return; }
                var next = NativeEngine.DrawOfficialStamp(_wmRawBmp, stampKey);
                _wmRawBmp.Dispose();
                _wmRawBmp = next;
                UpdateWatermarkPreview();
            };
            stampRow.Controls.Add(b);
        }
        AddStampBtn("✅ APPROVED", "APPROVED");
        AddStampBtn("🛡️ VERIFIED", "VERIFIED");
        AddStampBtn("💳 PAID", "PAID");
        flow.Controls.Add(stampRow);

        var btnWmEraser = CreateOutlineButton("🧹 স্মার্ট ইরেজার (দাগ ও ছায়া পরিষ্কার)", 315);
        btnWmEraser.Click += (s, e) =>
        {
            if (_wmRawBmp == null) { MessageBox.Show("প্রথমে ছবি ইমপোর্ট করুন!"); return; }
            var cleaned = NativeEngine.SmartEraseClean(_wmRawBmp);
            _wmRawBmp.Dispose();
            _wmRawBmp = cleaned;
            UpdateWatermarkPreview();
        };
        flow.Controls.Add(btnWmEraser);

        var expRow = new FlowLayoutPanel { Width = 315, AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        var btnWmPdf = CreateAccentButton("📄 PDF সেভ", 102);
        btnWmPdf.Click += (s, e) =>
        {
            if (_wmProcessedBmp == null) { MessageBox.Show("প্রথমে ছবি ইমপোর্ট করুন!"); return; }
            using var sfd = new SaveFileDialog { Filter = "PDF|*.pdf", FileName = $"camlab_Watermarked_{DateTime.Now:yyyyMMdd_HHmm}.pdf" };
            if (sfd.ShowDialog() != DialogResult.OK) return;
            SimplePdfWriter.SaveBitmapsAsPdf(new[] { _wmProcessedBmp }, sfd.FileName, 210.0, 297.0, _store.Settings.PdfQuality);
            SaveCopyToVault(sfd.FileName);
            MessageBox.Show("✅ ওয়াটারমার্ক PDF সংরক্ষিত হয়েছে!", "camlab");
        };
        var btnWmJpg = CreateOutlineButton("🖼️ JPG সেভ", 102);
        btnWmJpg.Click += (s, e) => SaveImageFile(_wmProcessedBmp, "camlab_Watermarked.jpg", ImageFormat.Jpeg);
        var btnWmPrint = CreateOutlineButton("🖨️ প্রিন্ট", 96);
        btnWmPrint.Click += (s, e) => PrintBitmap(_wmProcessedBmp);
        expRow.Controls.AddRange(new Control[] { btnWmPdf, btnWmJpg, btnWmPrint });
        flow.Controls.Add(expRow);

        ctrlPanel.Controls.Add(flow);
        split.Controls.Add(previewCard, 0, 0);
        split.Controls.Add(ctrlPanel, 1, 0);
        page.Controls.Add(split);
    }

    private void LoadBitmapIntoWatermarkStudio(Bitmap bmp)
    {
        _wmRawBmp?.Dispose();
        _wmRawBmp = EnsureArgb32(bmp);
        _wmOriginalBackupBmp?.Dispose();
        _wmOriginalBackupBmp = new Bitmap(_wmRawBmp);
        _wmLiveHighlightPts = null;
        UpdateWatermarkPreview();
        NavigateTo("studio_watermark", "✍️ ওয়াটারমার্ক, ডুডল, মোজাইক ও সিগনেচার", showBack: true);
    }

    private void OpenWatermarkStudioWithDrawMode(int drawModeIndex)
    {
        if (_cbWmDrawMode != null && drawModeIndex >= 0 && drawModeIndex < _cbWmDrawMode.Items.Count)
            _cbWmDrawMode.SelectedIndex = drawModeIndex;
        NavigateTo("studio_watermark", "✍️ ওয়াটারমার্ক, ডুডল, মোজাইক ও সিগনেচার", showBack: true);
    }

    private static Bitmap EnsureArgb32(Bitmap src)
    {
        var copy = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(copy);
        g.DrawImage(src, 0, 0, src.Width, src.Height);
        return copy;
    }

    private static bool TryMapPictureBoxToImagePoint(PictureBox pb, Bitmap img, Point mousePt, out Point imgPt)
    {
        imgPt = Point.Empty;
        if (pb.ClientSize.Width <= 0 || pb.ClientSize.Height <= 0 || img.Width <= 0 || img.Height <= 0)
            return false;

        float scale = Math.Min((float)pb.ClientSize.Width / img.Width, (float)pb.ClientSize.Height / img.Height);
        if (scale <= 0f) return false;

        float dispW = img.Width * scale;
        float dispH = img.Height * scale;
        float offX = (pb.ClientSize.Width - dispW) * 0.5f;
        float offY = (pb.ClientSize.Height - dispH) * 0.5f;

        float ix = (mousePt.X - offX) / scale;
        float iy = (mousePt.Y - offY) / scale;
        if (ix < 0f || iy < 0f || ix >= img.Width || iy >= img.Height)
            return false;

        imgPt = new Point(
            Math.Clamp((int)Math.Round(ix), 0, img.Width - 1),
            Math.Clamp((int)Math.Round(iy), 0, img.Height - 1));
        return true;
    }

    private void ApplyWmDirectDrawStroke(Point from, Point to)
    {
        if (_wmRawBmp == null) return;
        float imgScale = Math.Max(0.8f, Math.Min(_wmRawBmp.Width, _wmRawBmp.Height) / 900f);

        if (_wmDrawMode == 1)
        {
            float penW = Math.Max(3f, _tbWmBrushSize.Value * 0.42f * imgScale);
            using var g = Graphics.FromImage(_wmRawBmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (from == to)
            {
                using var br = new SolidBrush(_wmDrawColor);
                g.FillEllipse(br, from.X - penW * 0.5f, from.Y - penW * 0.5f, penW, penW);
            }
            else
            {
                using var pen = new Pen(_wmDrawColor, penW)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round
                };
                g.DrawLine(pen, from, to);
            }
        }
        else if (_wmDrawMode == 3)
        {
            int radius = Math.Max(14, (int)Math.Round(_tbWmBrushSize.Value * 1.15f * imgScale));
            double dist = Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y));
            int steps = Math.Max(1, (int)Math.Ceiling(dist / 7.0));
            for (int i = 0; i <= steps; i++)
            {
                double t = steps == 0 ? 1.0 : (double)i / steps;
                int px = (int)Math.Round(from.X + (to.X - from.X) * t);
                int py = (int)Math.Round(from.Y + (to.Y - from.Y) * t);
                NativeEngine.ApplyMosaicBrush(_wmRawBmp, new Point(px, py), radius, 14);
            }
        }
    }

    private void CommitHighlighterStroke(Bitmap target, List<Point> pts)
    {
        if (pts.Count == 0) return;
        float imgScale = Math.Max(0.8f, Math.Min(target.Width, target.Height) / 900f);
        float width = Math.Max(14f, _tbWmBrushSize.Value * 1.45f * imgScale);
        using var g = Graphics.FromImage(target);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (pts.Count == 1)
        {
            using var br = new SolidBrush(Color.FromArgb(105, 250, 204, 21));
            g.FillEllipse(br, pts[0].X - width * 0.5f, pts[0].Y - width * 0.5f, width, width);
            return;
        }
        using var path = new GraphicsPath();
        path.AddLines(pts.ToArray());
        using var pen = new Pen(Color.FromArgb(105, 250, 204, 21), width)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.DrawPath(pen, path);
    }

    private void AddTextBoxToWatermarkImage()
    {
        if (_wmRawBmp == null)
        {
            MessageBox.Show("প্রথমে একটি ছবি / ডকুমেন্ট ইমপোর্ট করুন!", "camlab");
            return;
        }

        using var dlg = new Form
        {
            Text = "🔤 টেক্সট বক্স যোগ করুন",
            Size = new Size(440, 320),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            Padding = new Padding(14),
            Font = new Font("Segoe UI", 9.5f)
        };

        var lbl = new Label { Dock = DockStyle.Top, Height = 24, Text = "ডকুমেন্টে বসানোর টেক্সট লিখুন:", Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
        var txt = new TextBox { Dock = DockStyle.Top, Multiline = true, Height = 64, Font = new Font("Segoe UI", 10.5f), PlaceholderText = "যেমন: সত্যায়িত কপি / অফিস নোট" };

        var optsRow1 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 8, 0, 0), WrapContents = false };
        optsRow1.Controls.Add(new Label { Text = "রং:", AutoSize = true, Padding = new Padding(0, 5, 4, 0) });
        var cbCol = new ComboBox { Width = 110, DropDownStyle = ComboBoxStyle.DropDownList };
        cbCol.Items.AddRange(new object[] { "⬛ কালো", "🔴 লাল", "🔵 নীল", "🟢 টিল" });
        cbCol.SelectedIndex = 0;
        optsRow1.Controls.Add(cbCol);

        optsRow1.Controls.Add(new Label { Text = "সাইজ:", AutoSize = true, Padding = new Padding(12, 5, 4, 0) });
        var cbSz = new ComboBox { Width = 110, DropDownStyle = ComboBoxStyle.DropDownList };
        cbSz.Items.AddRange(new object[] { "ছোট (২৪)", "মাঝারি (৩৬)", "বড় (৫২)" });
        cbSz.SelectedIndex = 1;
        optsRow1.Controls.Add(cbSz);

        var optsRow2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(0, 6, 0, 0), WrapContents = false };
        optsRow2.Controls.Add(new Label { Text = "অবস্থান:", AutoSize = true, Padding = new Padding(0, 5, 4, 0) });
        var cbPos = new ComboBox { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
        cbPos.Items.AddRange(new object[] { "উপরে (Top)", "মাঝখানে (Center)", "নিচে (Bottom)" });
        cbPos.SelectedIndex = 1;
        optsRow2.Controls.Add(cbPos);

        var chkBg = new CheckBox { Dock = DockStyle.Top, Height = 28, Text = "সাদা ব্যাকগ্রাউন্ড ও বর্ডার বক্স রাখুন", Checked = true };

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 6, 0, 0) };
        var ok = CreateAccentButton("✓ স্ট্যাম্প করুন", 122);
        ok.DialogResult = DialogResult.OK;
        var cancel = CreateOutlineButton("বাতিল", 84);
        cancel.DialogResult = DialogResult.Cancel;
        bottom.Controls.AddRange(new Control[] { ok, cancel });

        dlg.Controls.Add(chkBg);
        dlg.Controls.Add(optsRow2);
        dlg.Controls.Add(optsRow1);
        dlg.Controls.Add(txt);
        dlg.Controls.Add(lbl);
        dlg.Controls.Add(bottom);
        dlg.AcceptButton = ok;

        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(txt.Text)) return;

        Color textCol = cbCol.SelectedIndex switch
        {
            1 => Color.FromArgb(220, 38, 38),
            2 => Color.FromArgb(29, 78, 216),
            3 => _tealDark,
            _ => Color.FromArgb(15, 23, 42)
        };
        float basePx = cbSz.SelectedIndex switch { 0 => 24f, 2 => 52f, _ => 36f };
        float imgScale = Math.Max(0.75f, Math.Min(_wmRawBmp.Width, _wmRawBmp.Height) / 900f);
        float fontPx = Math.Max(16f, basePx * imgScale);

        using var g = Graphics.FromImage(_wmRawBmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe UI", fontPx, FontStyle.Bold, GraphicsUnit.Pixel);

        float maxBoxW = _wmRawBmp.Width * 0.84f;
        SizeF measured = g.MeasureString(txt.Text.Trim(), font, (int)Math.Max(120f, maxBoxW));
        float padX = 18f * imgScale;
        float padY = 12f * imgScale;
        float boxW = Math.Min(maxBoxW, measured.Width + padX * 2f);
        float boxH = measured.Height + padY * 2f;
        float bx = (_wmRawBmp.Width - boxW) * 0.5f;
        float by = cbPos.SelectedIndex switch
        {
            0 => Math.Max(20f, _wmRawBmp.Height * 0.08f),
            2 => Math.Max(20f, _wmRawBmp.Height - boxH - _wmRawBmp.Height * 0.08f),
            _ => (_wmRawBmp.Height - boxH) * 0.5f
        };

        var boxRect = new RectangleF(bx, by, boxW, boxH);
        if (chkBg.Checked)
        {
            using var bgBrush = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
            using var borderPen = new Pen(textCol, Math.Max(2f, 2.5f * imgScale));
            g.FillRectangle(bgBrush, boxRect);
            g.DrawRectangle(borderPen, boxRect.X, boxRect.Y, boxRect.Width, boxRect.Height);
        }

        using var textBrush = new SolidBrush(textCol);
        var textRect = new RectangleF(bx + padX, by + padY, boxW - padX * 2f, boxH - padY * 2f);
        g.DrawString(txt.Text.Trim(), font, textBrush, textRect);
        UpdateWatermarkPreview();
    }

    private void UpdateWatermarkPreview()
    {
        if (_wmRawBmp == null) return;
        var next = NativeEngine.ApplyWatermarkAndSignature(
            _wmRawBmp,
            _txtWmText.Text,
            _wmPlacement,
            _wmColor,
            _tbWmOpacity.Value,
            _tbWmFontSize.Value,
            _signature.Strokes,
            Color.FromArgb(15, 23, 42));
        if (_wmLiveHighlightPts != null && _wmLiveHighlightPts.Count > 0)
            CommitHighlighterStroke(next, _wmLiveHighlightPts);
        _wmProcessedBmp?.Dispose();
        _wmProcessedBmp = next;
        _pbWmPreview.Image = _wmProcessedBmp;
    }

    // =========================================================================
    // STUDIO 4: OCR TEXT READER, WORD, EXCEL & QR
    // =========================================================================
    private void BuildOcrStudio(Panel page)
    {
        page.Padding = new Padding(10);
        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 54),
            BackColor = Color.White,
            Padding = new Padding(8, 8, 8, 8)
        };

        var btnOcrImp = CreateAccentButton("📁 ছবি ইমপোর্ট", 136);
        btnOcrImp.Click += (s, e) => ImportAndRunOcr();

        var btnOcrRun = CreateOutlineButton("🔍 OCR চালান", 112);
        btnOcrRun.Click += (s, e) => RunOcrNow();

        var btnOcrCopy = CreateAccentButton("📋 কপি", 82);
        btnOcrCopy.Click += (s, e) =>
        {
            if (string.IsNullOrWhiteSpace(_txtOcrResult.Text)) return;
            Clipboard.SetText(_txtOcrResult.Text);
            MessageBox.Show("✅ টেক্সট ক্লিপবোর্ডে কপি করা হয়েছে!", "camlab");
        };

        var btnOcrTxt = CreateOutlineButton("💾 TXT", 72);
        btnOcrTxt.Click += (s, e) =>
        {
            if (string.IsNullOrWhiteSpace(_txtOcrResult.Text)) return;
            using var sfd = new SaveFileDialog { Filter = "Text File|*.txt", FileName = $"camlab_OCR_{DateTime.Now:yyyyMMdd_HHmm}.txt" };
            if (sfd.ShowDialog() != DialogResult.OK) return;
            File.WriteAllText(sfd.FileName, _txtOcrResult.Text, Encoding.UTF8);
            SaveCopyToVault(sfd.FileName);
            MessageBox.Show("✅ TXT ফাইল সংরক্ষিত হয়েছে!", "camlab");
        };

        var btnOcrDoc = CreateOutlineButton("📝 Word", 82);
        btnOcrDoc.Click += (s, e) => SaveOcrOfficeFile(spreadsheet: false);

        var btnOcrExcel = CreateOutlineButton("📊 Excel", 82);
        btnOcrExcel.Click += (s, e) => SaveOcrOfficeFile(spreadsheet: true);

        var btnTable = CreateOutlineButton("টেবিল XLSX", 105);
        btnTable.Click += (s, e) => OpenRuledTableExport();

        var btnOcrQr = CreateOutlineButton("🏁 QR তৈরি", 90);
        btnOcrQr.Click += (s, e) =>
        {
            string txt = string.IsNullOrWhiteSpace(_txtOcrResult.Text) ? _txtOcrSearch.Text : _txtOcrResult.Text;
            if (string.IsNullOrWhiteSpace(txt)) txt = "https://camlab.app";
            var qr = NativeEngine.GenerateQrBitmap(txt, 600);
            _ocrRequestVersion++; // Do not let a previous OCR run replace current results.
            _ocrSourceBmp?.Dispose();
            _ocrSourceBmp = qr;
            _pbOcrPreview.Image = _ocrSourceBmp;
            QrHistoryStore.Add(_store.RootDir, txt.Trim());
            _lblOcrStatus.Text = "✅ QR তৈরি ও হিস্ট্রিতে সংরক্ষিত!";
            SaveImageFile(qr, $"camlab_QR_{DateTime.Now:yyyyMMdd_HHmm}.png", ImageFormat.Png);
        };

        var btnQrHistory = CreateOutlineButton("📜 QR হিস্ট্রি", 96);
        btnQrHistory.Click += (s, e) => OpenQrHistoryDialog();

        _txtOcrSearch = new TextBox { Width = 130, PlaceholderText = "টেক্সটে খুঁজুন...", Font = new Font("Segoe UI", 9.5f), Margin = new Padding(6, 5, 4, 0) };
        var btnFind = CreateOutlineButton("🔍 খুঁজুন", 74);
        btnFind.Click += (s, e) =>
        {
            string q = _txtOcrSearch.Text.Trim();
            if (string.IsNullOrEmpty(q) || string.IsNullOrEmpty(_txtOcrResult.Text)) return;
            int idx = _txtOcrResult.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                _txtOcrResult.Focus();
                _txtOcrResult.Select(idx, q.Length);
                _txtOcrResult.ScrollToCaret();
            }
            else MessageBox.Show($"\"{q}\" পাওয়া যায়নি।", "camlab");
        };

        _lblOcrStatus = new Label { Text = "অফলাইন OCR, Word, Excel ও QR", AutoSize = true, Padding = new Padding(6, 8, 0, 0), ForeColor = _teal };

        topBar.Controls.AddRange(new Control[] { btnOcrImp, btnOcrRun, btnOcrCopy, btnOcrTxt, btnOcrDoc, btnOcrExcel, btnTable, btnOcrQr, btnQrHistory, _txtOcrSearch, btnFind, _lblOcrStatus });

        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));

        var imgCard = CreateCard("🖼️ সোর্স ডকুমেন্ট / ছবি");
        _pbOcrPreview = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(241, 245, 249) };
        imgCard.Controls.Add(_pbOcrPreview);

        var txtCard = CreateCard("📝 এক্সট্র্যাক্ট করা টেক্সট (এডিট ও কপি করা যাবে)");
        _txtOcrResult = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Segoe UI", 11f),
            BackColor = Color.White
        };
        txtCard.Controls.Add(_txtOcrResult);

        split.Controls.Add(imgCard, 0, 0);
        split.Controls.Add(txtCard, 1, 0);

        page.Controls.Add(split);
        page.Controls.Add(topBar);
    }

    private void SaveOcrOfficeFile(bool spreadsheet)
    {
        string text = _txtOcrResult.Text;
        if (string.IsNullOrWhiteSpace(text)) return;

        string kind = spreadsheet ? "Excel" : "Word";
        using var dialog = new SaveFileDialog
        {
            Filter = spreadsheet ? "Excel Workbook (*.xlsx)|*.xlsx|CSV Spreadsheet (*.csv)|*.csv" : "Word Document (*.docx)|*.docx",
            DefaultExt = spreadsheet ? "xlsx" : "docx",
            FileName = $"camlab_{kind}_{DateTime.Now:yyyyMMdd_HHmm}"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        bool csv = spreadsheet && dialog.FilterIndex == 2;
        string expectedExtension = csv ? ".csv" : spreadsheet ? ".xlsx" : ".docx";
        string destination = dialog.FileName;
        if (!string.Equals(Path.GetExtension(destination), expectedExtension, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, $"সঠিক ফাইল এক্সটেনশন ব্যবহার করুন: {expectedExtension}", "camlab");
            return;
        }

        try
        {
            if (csv)
            {
                var table = new StringBuilder("Row,Text\r\n");
                int row = 1;
                foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
                {
                    // CSV is retained for compatibility; escape formula-looking text for spreadsheet readers.
                    string nonBlank = line.TrimStart();
                    string safe = nonBlank.Length > 0 && "=+-@".Contains(nonBlank[0]) ? "'" + line : line;
                    table.Append(row++).Append(",\"").Append(safe.Replace("\"", "\"\"")).Append("\"\r\n");
                }
                File.WriteAllText(destination, table.ToString(), new UTF8Encoding(true));
            }
            else if (spreadsheet) OcrOfficeExporter.SaveXlsx(destination, text);
            else OcrOfficeExporter.SaveDocx(destination, text);

            SaveCopyToVault(destination);
            MessageBox.Show(this, $"✅ {kind} ({expectedExtension}) ফাইল সংরক্ষিত হয়েছে!", "camlab");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(this, $"ফাইল সংরক্ষণ করা যায়নি: {ex.Message}", "camlab");
        }
    }

    private void LoadBitmapIntoOcrStudio(Bitmap bmp, bool autoRun = true)
    {
        _ocrSourceBmp?.Dispose();
        _ocrSourceBmp = new Bitmap(bmp);
        _pbOcrPreview.Image = _ocrSourceBmp;
        NavigateTo("studio_ocr", "🔤 টেক্সট বের করুন (OCR / Word / Excel)", showBack: true);
        if (autoRun) RunOcrNow();
    }

    private void ImportAndRunOcr()
    {
        using var ofd = new OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
        if (ofd.ShowDialog() != DialogResult.OK) return;
        _ocrSourceBmp?.Dispose();
        _ocrSourceBmp = NativeEngine.LoadBitmapOriented(ofd.FileName, 2000);
        _pbOcrPreview.Image = _ocrSourceBmp;
        RunOcrNow();
    }

    private async void RunOcrNow()
    {
        if (_ocrSourceBmp == null) { MessageBox.Show("প্রথমে একটি ছবি ইমপোর্ট করুন!"); return; }
        int request = ++_ocrRequestVersion;
        _txtOcrResult.Clear();
        _lblOcrStatus.Text = "⏳ অফলাইন OCR চলছে...";
        using var bmpCopy = new Bitmap(_ocrSourceBmp);
        string text = await Task.Run(() => NativeEngine.ExtractTextOcrOffline(bmpCopy));
        if (IsDisposed || request != _ocrRequestVersion) return;
        _txtOcrResult.Text = text;
        int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        _lblOcrStatus.Text = words > 0
            ? $"✅ OCR সম্পন্ন ({words} শব্দ)"
            : "কোনো লেখা পাওয়া যায়নি। পরিষ্কার ছবি দিয়ে আবার চেষ্টা করুন।";
    }

    private void OpenQrHistoryDialog()
    {
        using var dlg = new QrHistoryDialog(_store.RootDir);
        if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedRegenerateText))
        {
            string txt = dlg.SelectedRegenerateText;
            _txtOcrResult.Text = txt;
            var qr = NativeEngine.GenerateQrBitmap(txt, 600);
            _ocrRequestVersion++; // Do not let a previous OCR run replace current results.
            _ocrSourceBmp?.Dispose();
            _ocrSourceBmp = qr;
            _pbOcrPreview.Image = _ocrSourceBmp;
            _lblOcrStatus.Text = "✅ হিস্ট্রি থেকে QR কোড পুনরায় তৈরি হয়েছে!";
            NavigateTo("studio_ocr", "🔤 OCR ও QR স্টুডিও", showBack: true);
        }
    }

    // =========================================================================
    // STUDIO 5: PDF TOOLS & EXPORTED FILES
    // =========================================================================
    private void BuildPdfToolsStudio(Panel page)
    {
        page.Padding = new Padding(10);
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var toolsCard = CreateCard("📑 মাল্টি-ইমেজ PDF মার্জার, কম্প্রেসর ও কনভার্টার");
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12), AutoScroll = true };

        var note = CreateAccentButton("PDF স্টিকি নোট • নতুন কপি", 340);
        note.Click += async (_, _) => { note.Enabled = false; try { await OpenPdfCopyTool(rotate: false); } finally { if (!note.IsDisposed) note.Enabled = true; } };
        flow.Controls.Add(note);

        var rotate = CreateOutlineButton("PDF পৃষ্ঠা ৯০° ঘোরান • নতুন কপি", 340);
        rotate.Click += async (_, _) => { rotate.Enabled = false; try { await OpenPdfCopyTool(rotate: true); } finally { if (!rotate.IsDisposed) rotate.Enabled = true; } };
        flow.Controls.Add(rotate);

        var highlight = CreateOutlineButton("PDF অঞ্চল হাইলাইট • নতুন কপি", 340);
        highlight.Click += async (_, _) => { highlight.Enabled = false; try { await OpenPdfRegionHighlight(); } finally { if (!highlight.IsDisposed) highlight.Enabled = true; } };
        flow.Controls.Add(highlight);

        var reorder = CreateOutlineButton("PDF পৃষ্ঠার ক্রম • নতুন কপি", 340);
        reorder.Click += async (_, _) => { reorder.Enabled = false; try { await OpenPdfReorder(); } finally { if (!reorder.IsDisposed) reorder.Enabled = true; } };
        flow.Controls.Add(reorder);

        var btnAddImgs = CreateAccentButton("📂 একাধিক ছবি নির্বাচন করুন (Add Pages)", 340);
        btnAddImgs.Click += (s, e) =>
        {
            using var ofd = new OpenFileDialog { Multiselect = true, Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
            if (ofd.ShowDialog() != DialogResult.OK) return;
            foreach (string f in ofd.FileNames)
            {
                var bmp = NativeEngine.LoadBitmapOriented(f, 1800);
                _pdfToolPages.Add(bmp);
            }
            _lblPdfToolCount.Text = $"নির্বাচিত পেজ সংখ্যা: {_pdfToolPages.Count} টি";
            _lblPdfToolStatus.Text = $"✅ {ofd.FileNames.Length} টি নতুন পেজ যুক্ত হয়েছে।";
        };
        flow.Controls.Add(btnAddImgs);

        _lblPdfToolCount = new Label { Text = "নির্বাচিত পেজ সংখ্যা: 0 টি", AutoSize = true, Font = new Font("Segoe UI", 11f, FontStyle.Bold), ForeColor = _teal, Margin = new Padding(0, 12, 0, 8) };
        flow.Controls.Add(_lblPdfToolCount);

        var btnClearPages = CreateOutlineButton("🗑️ সব পেজ ক্লিয়ার করুন", 200);
        btnClearPages.Click += (s, e) =>
        {
            foreach (var b in _pdfToolPages) b.Dispose();
            _pdfToolPages.Clear();
            _lblPdfToolCount.Text = "নির্বাচিত পেজ সংখ্যা: 0 টি";
            _lblPdfToolStatus.Text = "সব পেজ সরানো হয়েছে।";
        };
        flow.Controls.Add(btnClearPages);

        flow.Controls.Add(CreateFieldLabel("📑 একত্রিত হাই-কোয়ালিটি PDF তৈরি:"));
        var btnMerge = CreateAccentButton("📑 মার্জ করে এক ফাইলে PDF সেভ করুন", 340);
        btnMerge.Click += (s, e) =>
        {
            if (_pdfToolPages.Count == 0) { MessageBox.Show("প্রথমে ছবি যোগ করুন!"); return; }
            using var sfd = new SaveFileDialog { Filter = "PDF|*.pdf", FileName = $"camlab_Merged_{DateTime.Now:yyyyMMdd_HHmm}.pdf" };
            if (sfd.ShowDialog() != DialogResult.OK) return;
            SimplePdfWriter.SaveBitmapsAsPdf(_pdfToolPages, sfd.FileName, 210.0, 297.0, 92L);
            SaveCopyToVault(sfd.FileName);
            long kb = new FileInfo(sfd.FileName).Length / 1024;
            _lblPdfToolStatus.Text = $"✅ মার্জড PDF তৈরি হয়েছে ({kb} KB)";
            MessageBox.Show($"✅ {_pdfToolPages.Count} পেজের PDF সেভ হয়েছে ({kb} KB)!", "camlab");
        };
        flow.Controls.Add(btnMerge);

        _lblPdfQuality = CreateFieldLabel("🗜️ PDF কম্প্রেশন কোয়ালিটি: 65%");
        flow.Controls.Add(_lblPdfQuality);
        _tbPdfQuality = new TrackBar { Width = 340, Minimum = 15, Maximum = 95, Value = 65, TickFrequency = 10 };
        _tbPdfQuality.Scroll += (s, e) => _lblPdfQuality.Text = $"🗜️ PDF কম্প্রেশন কোয়ালিটি: {_tbPdfQuality.Value}%";
        flow.Controls.Add(_tbPdfQuality);

        var btnCompress = CreateOutlineButton("🗜️ কম্প্রেস করে ছোট সাইজের PDF সেভ করুন", 340);
        btnCompress.Click += (s, e) =>
        {
            if (_pdfToolPages.Count == 0) { MessageBox.Show("প্রথমে ছবি যোগ করুন!"); return; }
            using var sfd = new SaveFileDialog { Filter = "PDF|*.pdf", FileName = $"camlab_Compressed_{_tbPdfQuality.Value}pct_{DateTime.Now:yyyyMMdd_HHmm}.pdf" };
            if (sfd.ShowDialog() != DialogResult.OK) return;
            SimplePdfWriter.SaveBitmapsAsPdf(_pdfToolPages, sfd.FileName, 210.0, 297.0, _tbPdfQuality.Value);
            SaveCopyToVault(sfd.FileName);
            long kb = new FileInfo(sfd.FileName).Length / 1024;
            _lblPdfToolStatus.Text = $"✅ কম্প্রেসড PDF তৈরি হয়েছে ({kb} KB • {_tbPdfQuality.Value}% গুণমান)";
            MessageBox.Show($"✅ কম্প্রেসড PDF সংরক্ষিত হয়েছে ({kb} KB)!", "camlab");
        };
        flow.Controls.Add(btnCompress);

        var extraToolsRow = new FlowLayoutPanel { Width = 340, AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
        var btnStitchTool = CreateOutlineButton("🖼️ লং ইমেজ স্টিচ", 164);
        btnStitchTool.Click += (s, e) =>
        {
            if (_pdfToolPages.Count == 0) { MessageBox.Show("প্রথমে ছবি যোগ করুন!"); return; }
            using var longImg = NativeEngine.StitchLongImage(_pdfToolPages);
            SaveImageFile(longImg, $"camlab_LongStitch_{DateTime.Now:yyyyMMdd_HHmm}.jpg", ImageFormat.Jpeg);
        };
        var btnSplitTool = CreateOutlineButton("✂️ আলাদা PDF স্প্লিট", 164);
        btnSplitTool.Click += (s, e) =>
        {
            if (_pdfToolPages.Count == 0) { MessageBox.Show("প্রথমে ছবি যোগ করুন!"); return; }
            string vault = GetExportsDir();
            for (int i = 0; i < _pdfToolPages.Count; i++)
            {
                string path = Path.Combine(vault, $"camlab_Split_P{i + 1}_{DateTime.Now:HHmmss}.pdf");
                SimplePdfWriter.SaveBitmapsAsPdf(new[] { _pdfToolPages[i] }, path, 210.0, 297.0, 90L);
            }
            RefreshVaultList();
            MessageBox.Show($"✅ {_pdfToolPages.Count}টি আলাদা PDF ফাইল সংরক্ষিত হয়েছে!", "camlab");
        };
        extraToolsRow.Controls.AddRange(new Control[] { btnStitchTool, btnSplitTool });
        flow.Controls.Add(extraToolsRow);

        var extraToolsRow2 = new FlowLayoutPanel { Width = 340, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        var btnCollageTool = CreateOutlineButton("🧩 কোলাজ A4 (২/৪ ছবি)", 164);
        btnCollageTool.Click += (s, e) =>
        {
            if (_pdfToolPages.Count == 0) { MessageBox.Show("প্রথমে ছবি যোগ করুন!"); return; }
            using var collage = NativeEngine.ComposeCollageSheet(_pdfToolPages);
            using var sfd = new SaveFileDialog { Filter = "PDF|*.pdf", FileName = $"camlab_Collage_A4_{DateTime.Now:yyyyMMdd_HHmm}.pdf" };
            if (sfd.ShowDialog() != DialogResult.OK) return;
            SimplePdfWriter.SaveBitmapsAsPdf(new[] { collage }, sfd.FileName, 210.0, 297.0, 92L);
            SaveCopyToVault(sfd.FileName);
            MessageBox.Show("✅ কোলাজ A4 PDF সংরক্ষিত হয়েছে!", "camlab");
        };
        var btnPptTool = CreateOutlineButton("📽️ PPT স্লাইড ডেক", 164);
        btnPptTool.Click += (s, e) =>
        {
            if (_pdfToolPages.Count == 0) { MessageBox.Show("প্রথমে ছবি যোগ করুন!"); return; }
            using var sfd = new SaveFileDialog { Filter = "HTML Slides|*.html", FileName = $"camlab_Slides_{DateTime.Now:yyyyMMdd_HHmm}.html" };
            if (sfd.ShowDialog() != DialogResult.OK) return;
            var sb = new StringBuilder("<!DOCTYPE html><html><head><meta charset='utf-8'><title>camlab Slides</title></head><body style='margin:0;padding:16px;background:#0F172A;font-family:Segoe UI,sans-serif;'>");
            for (int i = 0; i < _pdfToolPages.Count; i++)
            {
                using var ms = new MemoryStream();
                _pdfToolPages[i].Save(ms, ImageFormat.Jpeg);
                string b64 = Convert.ToBase64String(ms.ToArray());
                sb.Append($"<section style='margin:18px auto;max-width:920px;background:#fff;border-radius:12px;padding:18px;text-align:center;'><div style='color:#00896C;font-weight:700;margin-bottom:8px;'>Slide {i + 1} / {_pdfToolPages.Count}</div><img src='data:image/jpeg;base64,{b64}' style='max-width:100%;max-height:78vh;'/></section>");
            }
            sb.Append("</body></html>");
            File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
            SaveCopyToVault(sfd.FileName);
            MessageBox.Show("✅ PPT স্লাইড ডেক সংরক্ষিত হয়েছে!", "camlab");
        };
        extraToolsRow2.Controls.AddRange(new Control[] { btnCollageTool, btnPptTool });
        flow.Controls.Add(extraToolsRow2);

        _lblPdfToolStatus = new Label { Text = "একাধিক ছবি একসাথে একটি PDF-এ মার্জ বা কম্প্রেস করুন।", AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139), Margin = new Padding(0, 14, 0, 0) };
        flow.Controls.Add(_lblPdfToolStatus);
        toolsCard.Controls.Add(flow);

        var vaultCard = CreateCard("📁 এক্সপোর্ট করা ফাইলসমূহ (Downloads\\camlab)");
        var vaultBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(6) };
        var btnOpenSel = CreateAccentButton("📂 ফাইল খুলুন", 130);
        btnOpenSel.Click += (s, e) => OpenSelectedVaultFile();
        var btnRefreshVault = CreateOutlineButton("🔄 রিফ্রেশ", 95);
        btnRefreshVault.Click += (s, e) => RefreshVaultList();
        var btnDelVault = CreateOutlineButton("🗑️ মুছুন", 90);
        btnDelVault.Click += (s, e) => DeleteSelectedVaultFile();
        vaultBar.Controls.AddRange(new Control[] { btnOpenSel, btnRefreshVault, btnDelVault });

        _lstVaultFiles = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 10f),
            IntegralHeight = false
        };
        _lstVaultFiles.DoubleClick += (s, e) => OpenSelectedVaultFile();

        vaultCard.Controls.Add(_lstVaultFiles);
        vaultCard.Controls.Add(vaultBar);

        split.Controls.Add(toolsCard, 0, 0);
        split.Controls.Add(vaultCard, 1, 0);
        page.Controls.Add(split);
    }

    private void RefreshVaultList()
    {
        if (_lstVaultFiles == null) return;
        _lstVaultFiles.Items.Clear();
        _vaultFileInfos.Clear();
        try
        {
            var dir = new DirectoryInfo(GetExportsDir());
            var files = dir.GetFiles().OrderByDescending(f => f.LastWriteTime).Take(50).ToArray();
            foreach (var f in files)
            {
                _vaultFileInfos.Add(f);
                long kb = Math.Max(1, f.Length / 1024);
                _lstVaultFiles.Items.Add($"📄 {f.Name}   ({kb} KB • {f.LastWriteTime:dd MMM hh:mm tt})");
            }
        }
        catch { }
    }

    private void OpenSelectedVaultFile()
    {
        int idx = _lstVaultFiles.SelectedIndex;
        if (idx < 0 || idx >= _vaultFileInfos.Count) return;
        try
        {
            Process.Start(new ProcessStartInfo(_vaultFileInfos[idx].FullName) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show("ফাইল খোলা যায়নি: " + ex.Message);
        }
    }

    private void DeleteSelectedVaultFile()
    {
        int idx = _lstVaultFiles.SelectedIndex;
        if (idx < 0 || idx >= _vaultFileInfos.Count) return;
        var f = _vaultFileInfos[idx];
        if (MessageBox.Show($"{f.Name} মুছে ফেলতে চান?", "camlab", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
        {
            try { f.Delete(); } catch { }
            RefreshVaultList();
        }
    }

    private void OpenDocumentReaderDialog(List<Bitmap>? initialPages, string initialTitle)
    {
        var dlg = new Form
        {
            Text = "camlab — 📖 ডকুমেন্ট রিডার",
            Size = new Size(1060, 740),
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5f)
        };

        var pages = new List<Bitmap>();
        if (initialPages != null)
        {
            foreach (var p in initialPages) pages.Add(new Bitmap(p));
        }
        bool textMode = false;
        string loadedText = "";
        int curIdx = 0;
        int zoomPct = 100;
        int bookmarkedPage = -1;

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = Color.FromArgb(15, 23, 42),
            Padding = new Padding(8, 7, 8, 6),
            WrapContents = false
        };
        var lblTitle = new Label
        {
            Text = "📖 " + (string.IsNullOrWhiteSpace(initialTitle) ? "ডকুমেন্ট রিডার" : initialTitle),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            AutoSize = false,
            Width = 260,
            Height = 30,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var btnOpenFile = CreateAccentButton("📂 ফাইল খুলুন", 112);
        btnOpenFile.Height = 30;
        var btnDay = CreateOutlineButton("☀️ দিন", 64); btnDay.Height = 30;
        var btnSepia = CreateOutlineButton("📜 সেপিয়া", 78); btnSepia.Height = 30;
        var btnDark = CreateOutlineButton("🌙 ডার্ক", 68); btnDark.Height = 30;
        var btnZoomOut = CreateOutlineButton("−", 32); btnZoomOut.Height = 30;
        var lblZoom = new Label { Text = "100%", ForeColor = Color.White, AutoSize = false, Width = 46, Height = 30, TextAlign = ContentAlignment.MiddleCenter };
        var btnZoomIn = CreateOutlineButton("+", 32); btnZoomIn.Height = 30;
        var txtSearch = new TextBox { Width = 130, PlaceholderText = "🔍 খুঁজুন..." };
        var btnFind = CreateOutlineButton("খুঁজুন", 58); btnFind.Height = 30;
        var btnBookmark = CreateOutlineButton("🔖", 36); btnBookmark.Height = 30;
        topBar.Controls.AddRange(new Control[] { lblTitle, btnOpenFile, btnDay, btnSepia, btnDark, btnZoomOut, lblZoom, btnZoomIn, txtSearch, btnFind, btnBookmark });

        var contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true };
        var picPage = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent, Visible = false };
        var rtbText = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 11.5f),
            BackColor = Color.White,
            ForeColor = Color.FromArgb(15, 23, 42),
            Visible = false
        };
        var lblEmpty = new Label
        {
            Text = "📖 পড়ার জন্য উপরে '📂 ফাইল খুলুন' চাপুন\n(TXT, HTML, CSV, MD, JPG, PNG বা PDF)",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(100, 116, 139),
            Font = new Font("Segoe UI", 12f)
        };
        contentHost.Controls.Add(picPage);
        contentHost.Controls.Add(rtbText);
        contentHost.Controls.Add(lblEmpty);

        var botBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 46,
            BackColor = Color.FromArgb(15, 23, 42),
            Padding = new Padding(12, 7, 12, 6),
            WrapContents = false
        };
        var btnPrev = CreateOutlineButton("◀ আগের", 84); btnPrev.Height = 30;
        var lblPageInfo = new Label { Text = "পেজ 0 / 0", ForeColor = Color.White, AutoSize = false, Width = 140, Height = 30, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
        var btnNext = CreateOutlineButton("পরের ▶", 84); btnNext.Height = 30;
        var btnCopy = CreateAccentButton("📋 টেক্সট কপি", 110); btnCopy.Height = 30;
        botBar.Controls.AddRange(new Control[] { btnPrev, lblPageInfo, btnNext, btnCopy });

        void RenderReader()
        {
            lblZoom.Text = $"{zoomPct}%";
            btnBookmark.BackColor = (bookmarkedPage == curIdx && (textMode || pages.Count > 0)) ? Color.FromArgb(0, 168, 132) : Color.White;
            if (textMode)
            {
                lblEmpty.Visible = false;
                picPage.Visible = false;
                rtbText.Visible = true;
                rtbText.Text = loadedText;
                rtbText.Font = new Font("Segoe UI", Math.Max(8f, 11.5f * (zoomPct / 100f)));
                lblPageInfo.Text = "টেক্সট মোড";
            }
            else if (pages.Count > 0)
            {
                lblEmpty.Visible = false;
                rtbText.Visible = false;
                picPage.Visible = true;
                var bmp = pages[curIdx];
                picPage.Image = bmp;
                int baseW = Math.Max(420, contentHost.ClientSize.Width - 40);
                int w = (int)Math.Round(baseW * (zoomPct / 100.0));
                int h = (int)Math.Round(w * ((double)bmp.Height / Math.Max(1, bmp.Width)));
                picPage.Size = new Size(w, h);
                picPage.Location = new Point(Math.Max(16, (contentHost.ClientSize.Width - w) / 2), 16);
                lblPageInfo.Text = $"পেজ {curIdx + 1} / {pages.Count}";
            }
            else
            {
                lblEmpty.Visible = true;
                picPage.Visible = false;
                rtbText.Visible = false;
                lblPageInfo.Text = "পেজ 0 / 0";
            }
        }

        void ApplyTheme(int t)
        {
            Color bg = t == 1 ? Color.FromArgb(245, 236, 215) : (t == 2 ? Color.FromArgb(15, 23, 42) : Color.White);
            Color fg = t == 1 ? Color.FromArgb(59, 47, 47) : (t == 2 ? Color.FromArgb(241, 245, 249) : Color.FromArgb(15, 23, 42));
            contentHost.BackColor = bg;
            rtbText.BackColor = bg;
            rtbText.ForeColor = fg;
        }

        btnDay.Click += (s, e) => ApplyTheme(0);
        btnSepia.Click += (s, e) => ApplyTheme(1);
        btnDark.Click += (s, e) => ApplyTheme(2);
        btnZoomOut.Click += (s, e) => { zoomPct = Math.Max(50, zoomPct - 20); RenderReader(); };
        btnZoomIn.Click += (s, e) => { zoomPct = Math.Min(240, zoomPct + 20); RenderReader(); };
        btnPrev.Click += (s, e) => { if (!textMode && curIdx > 0) { curIdx--; RenderReader(); } };
        btnNext.Click += (s, e) => { if (!textMode && curIdx < pages.Count - 1) { curIdx++; RenderReader(); } };
        btnBookmark.Click += (s, e) =>
        {
            bookmarkedPage = bookmarkedPage == curIdx ? -1 : curIdx;
            RenderReader();
            if (bookmarkedPage >= 0) MessageBox.Show($"🔖 পেজ {curIdx + 1} বুকমার্ক করা হয়েছে!", "camlab");
        };
        btnFind.Click += (s, e) =>
        {
            if (!textMode || string.IsNullOrWhiteSpace(txtSearch.Text)) return;
            int pos = rtbText.Find(txtSearch.Text, Math.Min(rtbText.SelectionStart + rtbText.SelectionLength, rtbText.TextLength), RichTextBoxFinds.None);
            if (pos < 0) pos = rtbText.Find(txtSearch.Text, 0, RichTextBoxFinds.None);
            if (pos >= 0) { rtbText.Select(pos, txtSearch.Text.Length); rtbText.ScrollToCaret(); }
            else MessageBox.Show("কোনো মিল পাওয়া যায়নি।", "camlab");
        };
        btnCopy.Click += (s, e) =>
        {
            if (textMode && !string.IsNullOrEmpty(loadedText))
            {
                Clipboard.SetText(loadedText);
                MessageBox.Show("✅ টেক্সট কপি হয়েছে!", "camlab");
            }
            else
            {
                MessageBox.Show("ছবি থেকে টেক্সট কপি করতে OCR স্টুডিও ব্যবহার করুন।", "camlab");
            }
        };
        btnOpenFile.Click += (s, e) =>
        {
            using var ofd = new OpenFileDialog
            {
                Title = "camlab — ডকুমেন্ট রিডারে ফাইল খুলুন",
                Filter = "Supported Files|*.txt;*.md;*.csv;*.html;*.htm;*.json;*.jpg;*.jpeg;*.png;*.bmp;*.pdf|All Files|*.*"
            };
            if (ofd.ShowDialog(dlg) != DialogResult.OK) return;
            string ext = Path.GetExtension(ofd.FileName).ToLowerInvariant();
            lblTitle.Text = "📖 " + Path.GetFileName(ofd.FileName);
            if (ext == ".pdf")
            {
                try { Process.Start(new ProcessStartInfo(ofd.FileName) { UseShellExecute = true }); } catch { }
                return;
            }
            if (ext is ".jpg" or ".jpeg" or ".png" or ".bmp")
            {
                foreach (var old in pages) old.Dispose();
                pages.Clear();
                using var fs = new FileStream(ofd.FileName, FileMode.Open, FileAccess.Read);
                using var img = Image.FromStream(fs);
                pages.Add(new Bitmap(img));
                textMode = false;
                curIdx = 0;
                RenderReader();
            }
            else
            {
                string raw = File.ReadAllText(ofd.FileName);
                if (ext is ".html" or ".htm")
                    raw = System.Text.RegularExpressions.Regex.Replace(raw, "<[^>]+>", " ");
                loadedText = raw;
                textMode = true;
                curIdx = 0;
                RenderReader();
            }
        };

        dlg.Controls.Add(contentHost);
        dlg.Controls.Add(topBar);
        dlg.Controls.Add(botBar);
        dlg.Shown += (s, e) => RenderReader();
        dlg.FormClosed += (s, e) => { foreach (var p in pages) p.Dispose(); };
        dlg.ShowDialog(this);
    }
}
