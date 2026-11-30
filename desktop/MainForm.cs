using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace CamLabDesktop;

public sealed partial class MainForm : Form
{
    // Brand tokens
    private readonly Color _teal = Color.FromArgb(0, 168, 132);       // #00A884
    private readonly Color _tealDark = Color.FromArgb(0, 137, 108);   // #00896C
    private readonly Color _accentGreen = Color.FromArgb(16, 185, 129); // #10B981
    private readonly Color _danger = Color.FromArgb(239, 68, 68);     // #EF4444

    private Color _bgColorTheme = Color.FromArgb(245, 247, 250);      // #F5F7FA
    private Color _surfaceColor = Color.White;
    private Color _textDark = Color.FromArgb(15, 23, 42);             // #0F172A
    private Color _textDim = Color.FromArgb(100, 116, 139);           // #64748B
    private Color _borderSoft = Color.FromArgb(226, 232, 240);

    private readonly DocumentStore _store = new();
    private Image? _logoImage;

    // Shell controls
    private Panel _sidebarPanel = null!;
    private Panel _topBarPanel = null!;
    private Panel _contentHost = null!;
    private Button _btnBack = null!;
    private Label _lblScreenTitle = null!;
    private TextBox _txtGlobalSearch = null!;
    private Label _lblSidebarStorage = null!;

    private Button _navHome = null!;
    private Button _navFiles = null!;
    private Button _navScan = null!;
    private Button _navTools = null!;
    private Button _navMe = null!;

    private readonly Dictionary<string, Panel> _views = new();
    private string _currentViewKey = "home";
    private string _previousNavKey = "home";

    // === Home View State ===
    private ListView _lvHomeDocs = null!;
    private ImageList _imgListHome = null!;
    private Panel _homeEmptyPanel = null!;
    private ComboBox _cbHomeSort = null!;
    private Button _btnHomeViewToggle = null!;
    private CheckBox _chkHomeSelectMode = null!;
    private FlowLayoutPanel _homeBatchBar = null!;
    private bool _homeGridMode = true;

    // === Files View State ===
    private ListBox _lstFileNav = null!;
    private ListView _lvFilesDocs = null!;
    private ImageList _imgListFiles = null!;
    private Label _lblFilesHeader = null!;
    private FlowLayoutPanel _trashBar = null!;
    private readonly List<(string Kind, string Key, string Label)> _fileNavEntries = new();
    private string _activeFileFilterKind = "all"; // all, folder, tag, trash
    private string _activeFileFilterKey = "";

    // === Document Detail & Enhance View State ===
    private string? _editingDocId;
    private readonly List<Bitmap> _docRawPages = new();
    private readonly List<Bitmap> _docFilteredPages = new();
    private readonly List<int> _docPageFilters = new();
    private readonly List<int> _docPageBrightness = new();
    private readonly List<int> _docPageContrast = new();
    private int _docCurrentIndex = 0;
    private bool _suppressEnhanceEvents = false;

    private TextBox _txtDocTitle = null!;
    private ComboBox _cbDocFolder = null!;
    private ComboBox _cbDocTag = null!;
    private Label _lblDocCount = null!;
    private FlowLayoutPanel _flpPageThumbs = null!;
    private PictureBox _pbDocPreview = null!;
    private readonly Button[] _filterButtons = new Button[7];
    private TrackBar _tbBrightness = null!;
    private TrackBar _tbContrast = null!;
    private Label _lblBrightnessVal = null!;
    private Label _lblContrastVal = null!;

    private static readonly string[] FilterNames =
    {
        "আসল", "অটো", "ম্যাজিক", "গ্রে", "B&W", "B&W2", "উজ্জ্বল"
    };

    // === Me View State ===
    private TextBox _txtProfileName = null!;
    private Label _lblStorageInfo = null!;
    private ProgressBar _pbStorage = null!;
    private ComboBox _cbSetFilter = null!;
    private CheckBox _chkSetAutoCrop = null!;
    private ComboBox _cbSetPdfSize = null!;
    private TrackBar _tbSetPdfQuality = null!;
    private Label _lblSetPdfQuality = null!;
    private CheckBox _chkSetDarkMode = null!;

    public MainForm()
    {
        Text = "camlab — ডকুমেন্ট স্ক্যানার, PDF ও পাসপোর্ট স্টুডিও";
        Size = new Size(1340, 860);
        MinimumSize = new Size(1060, 700);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);

        LoadEmbeddedIcons();
        ApplyThemePalette(_store.Settings.DarkMode);
        BuildShell();
        BuildAllViews();
        ApplyThemeToControls();
        RefreshAllDocumentViews();
        RefreshVaultList();
        NavigateTo("home", "হোম", showBack: false);
    }

    private static string GetExportsDir()
    {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "camlab");
        if (!Directory.Exists(downloads)) Directory.CreateDirectory(downloads);
        return downloads;
    }

    private void SaveCopyToVault(string srcFilePath)
    {
        try
        {
            string dest = Path.Combine(GetExportsDir(), Path.GetFileName(srcFilePath));
            if (!string.Equals(Path.GetFullPath(srcFilePath), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(srcFilePath, dest, true);
            }
            RefreshVaultList();
        }
        catch { }
    }

    private void LoadEmbeddedIcons()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var icoStream = asm.GetManifestResourceStream("CamLabDesktop.camlab.ico");
            if (icoStream != null) Icon = new Icon(icoStream);
            using var pngStream = asm.GetManifestResourceStream("CamLabDesktop.camlab_icon.png");
            if (pngStream != null) _logoImage = Image.FromStream(pngStream);
        }
        catch { }
    }

    private void ApplyThemePalette(bool dark)
    {
        if (dark)
        {
            _bgColorTheme = Color.FromArgb(15, 23, 42);
            _surfaceColor = Color.FromArgb(30, 41, 59);
            _textDark = Color.FromArgb(241, 245, 249);
            _textDim = Color.FromArgb(148, 163, 184);
            _borderSoft = Color.FromArgb(51, 65, 85);
        }
        else
        {
            _bgColorTheme = Color.FromArgb(245, 247, 250);
            _surfaceColor = Color.White;
            _textDark = Color.FromArgb(15, 23, 42);
            _textDim = Color.FromArgb(100, 116, 139);
            _borderSoft = Color.FromArgb(226, 232, 240);
        }
        BackColor = _bgColorTheme;
        ForeColor = _textDark;
    }

    private void ApplyThemeToControls()
    {
        BackColor = _bgColorTheme;
        if (_sidebarPanel != null) _sidebarPanel.BackColor = _surfaceColor;
        if (_topBarPanel != null) _topBarPanel.BackColor = _surfaceColor;
        if (_contentHost != null) _contentHost.BackColor = _bgColorTheme;
        if (_lblScreenTitle != null) _lblScreenTitle.ForeColor = _textDark;
        if (_lblSidebarStorage != null) _lblSidebarStorage.ForeColor = _textDim;

        foreach (var v in _views.Values)
        {
            v.BackColor = _bgColorTheme;
        }
        HighlightNavButton(_currentViewKey);
    }

    // =========================================================================
    // NAVIGATION SHELL (LEFT SIDEBAR + TOP BAR + CONTENT HOST)
    // =========================================================================
    private void BuildShell()
    {
        _sidebarPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = 220,
            BackColor = _surfaceColor,
            Padding = new Padding(12, 14, 12, 14)
        };

        var brandPanel = new Panel { Dock = DockStyle.Top, Height = 58 };
        var pbLogo = new PictureBox
        {
            Size = new Size(38, 38),
            Location = new Point(4, 6),
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = _logoImage
        };
        var lblBrand = new Label
        {
            Text = "camlab",
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            ForeColor = _teal,
            AutoSize = true,
            Location = new Point(48, 3)
        };
        var lblBrandSub = new Label
        {
            Text = "ডকুমেন্ট স্টুডিও",
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = _textDim,
            AutoSize = true,
            Location = new Point(50, 31)
        };
        brandPanel.Controls.AddRange(new Control[] { pbLogo, lblBrand, lblBrandSub });

        var navStack = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(0, 12, 0, 0)
        };

        _navHome = CreateSidebarNavButton("🏠  হোম");
        _navHome.Click += (s, e) => NavigateTo("home", "হোম", showBack: false);

        _navFiles = CreateSidebarNavButton("📁  ফাইল");
        _navFiles.Click += (s, e) => { RefreshFilesNav(); RefreshFilesList(); NavigateTo("files", "ফাইল ও ফোল্ডার", showBack: false); };

        _navScan = new Button
        {
            Text = "📷  স্মার্ট স্ক্যান",
            Width = 194,
            Height = 46,
            BackColor = _teal,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 8, 0, 8),
            TextAlign = ContentAlignment.MiddleCenter
        };
        _navScan.FlatAppearance.BorderSize = 0;
        _navScan.Click += (s, e) => StartSmartScanFlow();

        _navTools = CreateSidebarNavButton("🧰  টুলস");
        _navTools.Click += (s, e) => NavigateTo("tools", "সব টুলস", showBack: false);

        _navMe = CreateSidebarNavButton("👤  আমি");
        _navMe.Click += (s, e) => { RefreshMeView(); NavigateTo("me", "আমি ও সেটিংস", showBack: false); };

        navStack.Controls.AddRange(new Control[] { _navHome, _navFiles, _navScan, _navTools, _navMe });

        _lblSidebarStorage = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            Text = "ভল্ট: 0 ডকুমেন্ট",
            ForeColor = _textDim,
            Font = new Font("Segoe UI", 8.5f),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _sidebarPanel.Controls.Add(navStack);
        _sidebarPanel.Controls.Add(brandPanel);
        _sidebarPanel.Controls.Add(_lblSidebarStorage);

        // Top Bar
        _topBarPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 58,
            BackColor = _surfaceColor,
            Padding = new Padding(16, 10, 16, 10)
        };

        _btnBack = CreateOutlineButton("← পেছনে", 88);
        _btnBack.Location = new Point(14, 12);
        _btnBack.Visible = false;
        _btnBack.Click += (s, e) => NavigateBack();

        _lblScreenTitle = new Label
        {
            Text = "হোম",
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            ForeColor = _textDark,
            AutoSize = true,
            Location = new Point(16, 15)
        };

        var rightTopFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 420,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 2, 0, 0)
        };

        var btnOpenVaultDir = CreateOutlineButton("📂 ভল্ট ফোল্ডার", 122);
        btnOpenVaultDir.Click += (s, e) =>
        {
            try { Process.Start("explorer.exe", _store.RootDir); } catch { }
        };

        _txtGlobalSearch = new TextBox
        {
            Width = 260,
            PlaceholderText = "🔍 ডকুমেন্ট খুঁজুন...",
            Font = new Font("Segoe UI", 10f),
            Margin = new Padding(0, 4, 10, 0)
        };
        _txtGlobalSearch.TextChanged += (s, e) =>
        {
            if (_currentViewKey == "home") RefreshHomeDocs();
            else if (_currentViewKey == "files") RefreshFilesList();
        };

        rightTopFlow.Controls.Add(btnOpenVaultDir);
        rightTopFlow.Controls.Add(_txtGlobalSearch);

        _topBarPanel.Controls.Add(_btnBack);
        _topBarPanel.Controls.Add(_lblScreenTitle);
        _topBarPanel.Controls.Add(rightTopFlow);

        _contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = _bgColorTheme
        };

        var mainRight = new Panel { Dock = DockStyle.Fill };
        mainRight.Controls.Add(_contentHost);
        mainRight.Controls.Add(_topBarPanel);

        Controls.Add(mainRight);
        Controls.Add(_sidebarPanel);
    }

    private Button CreateSidebarNavButton(string text)
    {
        var btn = new Button
        {
            Text = text,
            Width = 194,
            Height = 42,
            BackColor = Color.Transparent,
            ForeColor = _textDark,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 0, 0, 0),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 2, 0, 2)
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private void BuildAllViews()
    {
        Panel MakeView(string key)
        {
            var p = new Panel { Dock = DockStyle.Fill, BackColor = _bgColorTheme, Visible = false };
            _views[key] = p;
            _contentHost.Controls.Add(p);
            return p;
        }

        BuildHomeView(MakeView("home"));
        BuildFilesView(MakeView("files"));
        BuildDocDetailView(MakeView("doc_detail"));
        BuildToolsView(MakeView("tools"));
        BuildMeView(MakeView("me"));

        // Existing 5 rich studio sub-views
        BuildPassportStudio(MakeView("studio_passport"));
        BuildIdCardStudio(MakeView("studio_idcard"));
        BuildWatermarkStudio(MakeView("studio_watermark"));
        BuildOcrStudio(MakeView("studio_ocr"));
        BuildPdfToolsStudio(MakeView("studio_pdftools"));
    }

    private void NavigateTo(string key, string title, bool showBack)
    {
        if (!_views.ContainsKey(key)) return;

        if (!showBack) _previousNavKey = key;
        _currentViewKey = key;

        foreach (var kv in _views)
        {
            kv.Value.Visible = kv.Key == key;
            if (kv.Key == key) kv.Value.BringToFront();
        }

        _btnBack.Visible = showBack;
        _lblScreenTitle.Text = title;
        _lblScreenTitle.Location = new Point(showBack ? 112 : 16, 15);
        HighlightNavButton(key);
    }

    private void NavigateBack()
    {
        string target = string.IsNullOrEmpty(_previousNavKey) ? "home" : _previousNavKey;
        string title = target switch
        {
            "files" => "ফাইল ও ফোল্ডার",
            "tools" => "সব টুলস",
            "me" => "আমি ও সেটিংস",
            _ => "হোম"
        };
        RefreshAllDocumentViews();
        NavigateTo(target, title, showBack: false);
    }

    private void HighlightNavButton(string key)
    {
        Color inactiveBg = _surfaceColor;
        Color activeBg = _store.Settings.DarkMode ? Color.FromArgb(15, 76, 65) : Color.FromArgb(224, 247, 241);

        void StyleBtn(Button b, bool active)
        {
            if (b == null) return;
            b.BackColor = active ? activeBg : inactiveBg;
            b.ForeColor = active ? _teal : _textDark;
        }

        StyleBtn(_navHome, key == "home");
        StyleBtn(_navFiles, key == "files");
        StyleBtn(_navTools, key == "tools" || key.StartsWith("studio_"));
        StyleBtn(_navMe, key == "me");
    }

    // =========================================================================
    // VIEW 1: HOME (§2)
    // =========================================================================
    private void BuildHomeView(Panel host)
    {
        host.Padding = new Padding(16, 12, 16, 12);

        // Quick Actions Row (8 items)
        var qaContainer = new Panel
        {
            Dock = DockStyle.Top,
            Height = 114,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 0, 0, 8)
        };
        var qaFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true
        };

        void AddQuickAction(string emoji, string label, Color badgeColor, Action onClick)
        {
            var btn = new Button
            {
                Text = $"{emoji}\n{label}",
                Width = 118,
                Height = 88,
                BackColor = _surfaceColor,
                ForeColor = _textDark,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 4, 10, 4),
                TextAlign = ContentAlignment.MiddleCenter
            };
            btn.FlatAppearance.BorderColor = badgeColor;
            btn.FlatAppearance.BorderSize = 1;
            btn.Click += (s, e) => onClick();
            qaFlow.Controls.Add(btn);
        }

        AddQuickAction("📷", "স্মার্ট স্ক্যান", _teal, () => StartSmartScanFlow());
        AddQuickAction("🖼️", "ছবি ইমপোর্ট", Color.FromArgb(59, 130, 246), () => ImportImagesToNewDoc(openCropFirst: true));
        AddQuickAction("📄", "PDF ইমপোর্ট", Color.FromArgb(239, 68, 68), () => ImportExternalPdfToVault());
        AddQuickAction("💳", "আইডি কার্ড", Color.FromArgb(16, 185, 129), () => NavigateTo("studio_idcard", "💳 আইডি কার্ড (২-সাইড A4)", showBack: true));
        AddQuickAction("🪪", "আইডি ফটো", Color.FromArgb(139, 92, 246), () => NavigateTo("studio_passport", "🪪 পাসপোর্ট / আইডি ফটো স্টুডিও", showBack: true));
        AddQuickAction("🔤", "টেক্সট বের (OCR)", Color.FromArgb(245, 158, 11), () => NavigateTo("studio_ocr", "🔤 টেক্সট বের করুন (OCR)", showBack: true));
        AddQuickAction("📑", "PDF টুলস", Color.FromArgb(236, 72, 153), () => NavigateTo("studio_pdftools", "📑 PDF টুলস ও ফাইল", showBack: true));
        AddQuickAction("🧰", "সব টুলস", _textDim, () => NavigateTo("tools", "সব টুলস", showBack: false));

        qaContainer.Controls.Add(qaFlow);

        // Recent Documents Header Bar
        var secHeader = new Panel { Dock = DockStyle.Top, Height = 44 };
        var lblRecent = new Label
        {
            Text = "সাম্প্রতিক ডকুমেন্ট",
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = _textDark,
            AutoSize = true,
            Location = new Point(2, 10)
        };

        var secRight = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 430,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 4, 0, 0)
        };

        _chkHomeSelectMode = new CheckBox
        {
            Text = "☑ নির্বাচন",
            AutoSize = true,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Padding = new Padding(6, 4, 0, 0)
        };
        _chkHomeSelectMode.CheckedChanged += (s, e) =>
        {
            _lvHomeDocs.CheckBoxes = _chkHomeSelectMode.Checked;
            _homeBatchBar.Visible = _chkHomeSelectMode.Checked;
        };

        _btnHomeViewToggle = CreateOutlineButton("📋 লিস্ট", 86);
        _btnHomeViewToggle.Height = 30;
        _btnHomeViewToggle.Click += (s, e) =>
        {
            _homeGridMode = !_homeGridMode;
            _lvHomeDocs.View = _homeGridMode ? View.LargeIcon : View.Details;
            _btnHomeViewToggle.Text = _homeGridMode ? "📋 লিস্ট" : "🔲 গ্রিড";
        };

        _cbHomeSort = new ComboBox
        {
            Width = 135,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 3, 8, 0)
        };
        _cbHomeSort.Items.AddRange(new object[] { "নতুন আগে", "পুরনো আগে", "নাম (A-Z)", "নাম (Z-A)" });
        _cbHomeSort.SelectedIndex = 0;
        _cbHomeSort.SelectedIndexChanged += (s, e) => RefreshHomeDocs();

        secRight.Controls.Add(_chkHomeSelectMode);
        secRight.Controls.Add(_btnHomeViewToggle);
        secRight.Controls.Add(_cbHomeSort);

        secHeader.Controls.Add(lblRecent);
        secHeader.Controls.Add(secRight);

        // Batch Selection Bottom Bar
        _homeBatchBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            BackColor = Color.FromArgb(224, 247, 241),
            Padding = new Padding(10, 7, 10, 7),
            Visible = false
        };
        var btnBatchMerge = CreateAccentButton("📑 মার্জ PDF এক্সপোর্ট", 160);
        btnBatchMerge.Click += (s, e) => BatchMergeSelectedHomeDocs();
        var btnBatchMove = CreateOutlineButton("📁 ফোল্ডারে সরান", 130);
        btnBatchMove.Click += (s, e) => BatchMoveSelectedHomeDocs();
        var btnBatchTrash = CreateDangerButton("🗑️ ট্র্যাশে পাঠান", 130);
        btnBatchTrash.Click += (s, e) => BatchTrashSelectedHomeDocs();
        _homeBatchBar.Controls.AddRange(new Control[] { btnBatchMerge, btnBatchMove, btnBatchTrash });

        // Document ListView
        _imgListHome = new ImageList { ImageSize = new Size(124, 158), ColorDepth = ColorDepth.Depth32Bit };
        _lvHomeDocs = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.LargeIcon,
            LargeImageList = _imgListHome,
            FullRowSelect = true,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5f),
            ContextMenuStrip = CreateDocContextMenu(() => GetSelectedDocFromListView(_lvHomeDocs), isTrash: false)
        };
        _lvHomeDocs.Columns.Add("ডকুমেন্টের নাম", 320);
        _lvHomeDocs.Columns.Add("পেজ", 80);
        _lvHomeDocs.Columns.Add("ট্যাগ", 140);
        _lvHomeDocs.Columns.Add("তারিখ", 160);
        _lvHomeDocs.ItemActivate += (s, e) =>
        {
            var doc = GetSelectedDocFromListView(_lvHomeDocs);
            if (doc != null) OpenDocumentInDetail(doc);
        };

        // Empty State Panel
        _homeEmptyPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Visible = false };
        var lblEmpty = new Label
        {
            Dock = DockStyle.Fill,
            Text = "📷\n\nকোনো ডকুমেন্ট এখনো সংরক্ষিত নেই\nবাম পাশের \"স্মার্ট স্ক্যান\" বা \"ছবি ইমপোর্ট\" বাটনে ক্লিক করে প্রথম ডকুমেন্ট তৈরি করুন",
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            ForeColor = _textDim,
            TextAlign = ContentAlignment.MiddleCenter
        };
        _homeEmptyPanel.Controls.Add(lblEmpty);

        var listContainer = new Panel { Dock = DockStyle.Fill };
        listContainer.Controls.Add(_lvHomeDocs);
        listContainer.Controls.Add(_homeEmptyPanel);

        host.Controls.Add(listContainer);
        host.Controls.Add(_homeBatchBar);
        host.Controls.Add(secHeader);
        host.Controls.Add(qaContainer);
    }

    private ContextMenuStrip CreateDocContextMenu(Func<DocRecord?> getDoc, bool isTrash)
    {
        var menu = new ContextMenuStrip();
        if (!isTrash)
        {
            menu.Items.Add("📂 খুলুন ও এডিট করুন", null, (s, e) => { var d = getDoc(); if (d != null) OpenDocumentInDetail(d); });
            menu.Items.Add("✏️ রিনেম করুন", null, (s, e) =>
            {
                var d = getDoc();
                if (d == null) return;
                string? name = PromptInputDialog("ডকুমেন্ট রিনেম", "নতুন নাম লিখুন:", d.Title);
                if (!string.IsNullOrWhiteSpace(name)) { _store.RenameDocument(d.Id, name); RefreshAllDocumentViews(); }
            });
            menu.Items.Add("📁 ফোল্ডারে সরান", null, (s, e) =>
            {
                var d = getDoc();
                if (d != null) PromptMoveDocToFolder(d);
            });
            menu.Items.Add("📄 PDF এক্সপোর্ট করুন", null, (s, e) =>
            {
                var d = getDoc();
                if (d != null) ExportDocRecordAsPdf(d);
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("🗑️ ট্র্যাশে পাঠান", null, (s, e) =>
            {
                var d = getDoc();
                if (d == null) return;
                _store.MoveToTrash(d.Id);
                RefreshAllDocumentViews();
            });
        }
        else
        {
            menu.Items.Add("♻️ রিস্টোর করুন", null, (s, e) =>
            {
                var d = getDoc();
                if (d == null) return;
                _store.RestoreFromTrash(d.Id);
                RefreshAllDocumentViews();
            });
            menu.Items.Add("❌ স্থায়ীভাবে মুছুন", null, (s, e) =>
            {
                var d = getDoc();
                if (d == null) return;
                if (MessageBox.Show($"\"{d.Title}\" স্থায়ীভাবে মুছে ফেলতে চান?", "camlab", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                {
                    _store.DeletePermanently(d.Id);
                    RefreshAllDocumentViews();
                }
            });
        }
        return menu;
    }

    private static DocRecord? GetSelectedDocFromListView(ListView lv)
    {
        if (lv.SelectedItems.Count == 0) return null;
        return lv.SelectedItems[0].Tag as DocRecord;
    }

    private void RefreshAllDocumentViews()
    {
        RefreshHomeDocs();
        RefreshFilesNav();
        RefreshFilesList();
        RefreshStorageBadges();
    }

    private void RefreshStorageBadges()
    {
        var stats = _store.GetStorageStats();
        if (_lblSidebarStorage != null)
            _lblSidebarStorage.Text = $"ভল্ট: {stats.ActiveDocs} ডকুমেন্ট • {stats.TotalMb:0.0} MB";
    }

    private void RefreshHomeDocs()
    {
        if (_lvHomeDocs == null) return;
        string q = _txtGlobalSearch?.Text?.Trim() ?? "";
        IEnumerable<DocRecord> query = _store.Index.Documents.Where(d => !d.IsTrashed);
        if (!string.IsNullOrEmpty(q))
            query = query.Where(d => d.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || d.Tags.Any(t => t.Contains(q, StringComparison.OrdinalIgnoreCase)));

        query = (_cbHomeSort?.SelectedIndex ?? 0) switch
        {
            1 => query.OrderBy(d => d.UpdatedAt),
            2 => query.OrderBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase),
            3 => query.OrderByDescending(d => d.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => query.OrderByDescending(d => d.UpdatedAt)
        };

        var docs = query.ToList();
        PopulateDocListView(_lvHomeDocs, _imgListHome, docs);
        _homeEmptyPanel.Visible = docs.Count == 0;
        _lvHomeDocs.Visible = docs.Count > 0;
    }

    private void PopulateDocListView(ListView lv, ImageList imgList, List<DocRecord> docs)
    {
        lv.BeginUpdate();
        lv.Items.Clear();
        imgList.Images.Clear();

        for (int i = 0; i < docs.Count; i++)
        {
            var doc = docs[i];
            Bitmap? thumb = _store.LoadDocumentThumbnail(doc, imgList.ImageSize.Width, imgList.ImageSize.Height);
            if (thumb == null)
            {
                thumb = CreatePlaceholderThumb(imgList.ImageSize.Width, imgList.ImageSize.Height);
            }
            imgList.Images.Add(doc.Id, thumb);
            thumb.Dispose();

            string tagStr = doc.Tags.Count > 0 ? string.Join(", ", doc.Tags) : "সাধারণ";
            string label = $"{doc.Title}\n({doc.Pages.Count} পেজ)";
            var item = new ListViewItem(lv.View == View.Details ? doc.Title : label, doc.Id)
            {
                Tag = doc
            };
            item.SubItems.Add($"{doc.Pages.Count} পেজ");
            item.SubItems.Add(tagStr);
            item.SubItems.Add(doc.UpdatedAt.ToString("dd MMM yyyy, hh:mm tt"));
            lv.Items.Add(item);
        }
        lv.EndUpdate();
    }

    private Bitmap CreatePlaceholderThumb(int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(241, 245, 249));
        using var f = new Font("Segoe UI", 24f);
        using var b = new SolidBrush(_teal);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("📄", f, b, new RectangleF(0, 0, w, h), sf);
        return bmp;
    }

    private void BatchMergeSelectedHomeDocs()
    {
        var checkedDocs = _lvHomeDocs.CheckedItems.Cast<ListViewItem>().Select(i => i.Tag as DocRecord).Where(d => d != null).Cast<DocRecord>().ToList();
        if (checkedDocs.Count == 0) { MessageBox.Show("অন্তত একটি ডকুমেন্ট সিলেক্ট করুন।"); return; }

        var allPages = new List<Bitmap>();
        try
        {
            foreach (var doc in checkedDocs)
            {
                var raws = _store.LoadDocumentRawPages(doc);
                for (int i = 0; i < raws.Count; i++)
                {
                    var p = i < doc.Pages.Count ? doc.Pages[i] : new DocPageRecord();
                    allPages.Add(NativeEngine.ApplyDocFilterWithAdjust(raws[i], p.FilterMode, p.Brightness, p.Contrast));
                    raws[i].Dispose();
                }
            }
            if (allPages.Count == 0) return;
            using var sfd = new SaveFileDialog { Filter = "PDF|*.pdf", FileName = $"camlab_Merged_{DateTime.Now:yyyyMMdd_HHmm}.pdf" };
            if (sfd.ShowDialog() != DialogResult.OK) return;
            var (pw, ph) = GetConfiguredPdfPageMm();
            SimplePdfWriter.SaveBitmapsAsPdf(allPages, sfd.FileName, pw, ph, _store.Settings.PdfQuality);
            SaveCopyToVault(sfd.FileName);
            MessageBox.Show($"✅ {checkedDocs.Count}টি ডকুমেন্ট ({allPages.Count} পেজ) একত্রিত PDF সেভ হয়েছে!", "camlab");
        }
        finally
        {
            foreach (var b in allPages) b.Dispose();
        }
    }

    private void BatchMoveSelectedHomeDocs()
    {
        var checkedDocs = _lvHomeDocs.CheckedItems.Cast<ListViewItem>().Select(i => i.Tag as DocRecord).Where(d => d != null).Cast<DocRecord>().ToList();
        if (checkedDocs.Count == 0) { MessageBox.Show("অন্তত একটি ডকুমেন্ট সিলেক্ট করুন।"); return; }
        string? folderId = PromptPickFolderId();
        if (folderId == "__CANCEL__") return;
        foreach (var d in checkedDocs) _store.MoveDocumentToFolder(d.Id, folderId);
        RefreshAllDocumentViews();
    }

    private void BatchTrashSelectedHomeDocs()
    {
        var checkedDocs = _lvHomeDocs.CheckedItems.Cast<ListViewItem>().Select(i => i.Tag as DocRecord).Where(d => d != null).Cast<DocRecord>().ToList();
        if (checkedDocs.Count == 0) { MessageBox.Show("অন্তত একটি ডকুমেন্ট সিলেক্ট করুন।"); return; }
        foreach (var d in checkedDocs) _store.MoveToTrash(d.Id);
        RefreshAllDocumentViews();
    }

    // =========================================================================
    // VIEW 2: FILES, FOLDERS, TAGS & TRASH (§3)
    // =========================================================================
    private void BuildFilesView(Panel host)
    {
        host.Padding = new Padding(14);
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            SplitterDistance = 240,
            FixedPanel = FixedPanel.Panel1
        };

        var leftPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(10) };
        var btnNewFolder = CreateAccentButton("➕ নতুন ফোল্ডার", 210);
        btnNewFolder.Dock = DockStyle.Top;
        btnNewFolder.Click += (s, e) =>
        {
            string? name = PromptInputDialog("নতুন ফোল্ডার", "ফোল্ডারের নাম লিখুন:", "");
            if (!string.IsNullOrWhiteSpace(name))
            {
                _store.CreateFolder(name);
                RefreshFilesNav();
            }
        };

        _lstFileNav = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ItemHeight = 32,
            DrawMode = DrawMode.Normal
        };
        _lstFileNav.SelectedIndexChanged += (s, e) =>
        {
            int idx = _lstFileNav.SelectedIndex;
            if (idx < 0 || idx >= _fileNavEntries.Count) return;
            var entry = _fileNavEntries[idx];
            if (entry.Kind == "sep") return;
            _activeFileFilterKind = entry.Kind;
            _activeFileFilterKey = entry.Key;
            RefreshFilesList();
        };

        leftPanel.Controls.Add(_lstFileNav);
        leftPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        leftPanel.Controls.Add(btnNewFolder);

        var rightPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 0, 0) };
        _lblFilesHeader = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Text = "📄 সকল ডকুমেন্ট",
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = _textDark,
            TextAlign = ContentAlignment.MiddleLeft
        };

        _trashBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            Visible = false,
            Padding = new Padding(0, 4, 0, 4)
        };
        var btnRestore = CreateAccentButton("♻️ রিস্টোর করুন", 135);
        btnRestore.Click += (s, e) =>
        {
            var d = GetSelectedDocFromListView(_lvFilesDocs);
            if (d == null) { MessageBox.Show("ট্র্যাশ থেকে একটি ডকুমেন্ট সিলেক্ট করুন।"); return; }
            _store.RestoreFromTrash(d.Id);
            RefreshAllDocumentViews();
        };
        var btnPermDel = CreateDangerButton("❌ স্থায়ীভাবে মুছুন", 145);
        btnPermDel.Click += (s, e) =>
        {
            var d = GetSelectedDocFromListView(_lvFilesDocs);
            if (d == null) { MessageBox.Show("ট্র্যাশ থেকে একটি ডকুমেন্ট সিলেক্ট করুন।"); return; }
            if (MessageBox.Show($"\"{d.Title}\" স্থায়ীভাবে মুছে ফেলবেন?", "camlab", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                _store.DeletePermanently(d.Id);
                RefreshAllDocumentViews();
            }
        };
        var btnEmptyTrash = CreateOutlineButton("🧹 ট্র্যাশ খালি করুন", 145);
        btnEmptyTrash.Click += (s, e) =>
        {
            if (MessageBox.Show("ট্র্যাশের সব ডকুমেন্ট স্থায়ীভাবে মুছে ফেলবেন?", "camlab", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                _store.EmptyTrash();
                RefreshAllDocumentViews();
            }
        };
        _trashBar.Controls.AddRange(new Control[] { btnRestore, btnPermDel, btnEmptyTrash });

        _imgListFiles = new ImageList { ImageSize = new Size(124, 158), ColorDepth = ColorDepth.Depth32Bit };
        _lvFilesDocs = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.LargeIcon,
            LargeImageList = _imgListFiles,
            FullRowSelect = true,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5f)
        };
        _lvFilesDocs.Columns.Add("নাম", 300);
        _lvFilesDocs.Columns.Add("পেজ", 80);
        _lvFilesDocs.Columns.Add("ট্যাগ", 140);
        _lvFilesDocs.Columns.Add("তারিখ", 160);
        _lvFilesDocs.ItemActivate += (s, e) =>
        {
            var d = GetSelectedDocFromListView(_lvFilesDocs);
            if (d != null && !d.IsTrashed) OpenDocumentInDetail(d);
        };

        rightPanel.Controls.Add(_lvFilesDocs);
        rightPanel.Controls.Add(_trashBar);
        rightPanel.Controls.Add(_lblFilesHeader);

        split.Panel1.Controls.Add(leftPanel);
        split.Panel2.Controls.Add(rightPanel);
        host.Controls.Add(split);
    }

    private void RefreshFilesNav()
    {
        if (_lstFileNav == null) return;
        _fileNavEntries.Clear();
        _lstFileNav.Items.Clear();

        int activeCount = _store.Index.Documents.Count(d => !d.IsTrashed);
        int trashCount = _store.Index.Documents.Count(d => d.IsTrashed);

        _fileNavEntries.Add(("all", "", $"📄 সকল ডকুমেন্ট ({activeCount})"));
        foreach (var f in _store.Index.Folders)
        {
            int c = _store.Index.Documents.Count(d => !d.IsTrashed && d.FolderId == f.Id);
            _fileNavEntries.Add(("folder", f.Id, $"📁 {f.Name} ({c})"));
        }

        _fileNavEntries.Add(("sep", "", "── ট্যাগসমূহ ──"));
        foreach (var t in DocumentStore.BuiltInTags)
        {
            int c = _store.Index.Documents.Count(d => !d.IsTrashed && d.Tags.Contains(t));
            _fileNavEntries.Add(("tag", t, $"🏷️ {t} ({c})"));
        }

        _fileNavEntries.Add(("sep", "", "────────────"));
        _fileNavEntries.Add(("trash", "", $"🗑️ ট্র্যাশ ({trashCount})"));

        foreach (var e in _fileNavEntries) _lstFileNav.Items.Add(e.Label);
    }

    private void RefreshFilesList()
    {
        if (_lvFilesDocs == null) return;
        string q = _txtGlobalSearch?.Text?.Trim() ?? "";
        bool isTrash = _activeFileFilterKind == "trash";

        IEnumerable<DocRecord> docs = _store.Index.Documents;
        if (isTrash)
        {
            docs = docs.Where(d => d.IsTrashed);
            _lblFilesHeader.Text = "🗑️ ট্র্যাশ (রিস্টোর বা স্থায়ীভাবে মুছুন)";
        }
        else if (_activeFileFilterKind == "folder")
        {
            docs = docs.Where(d => !d.IsTrashed && d.FolderId == _activeFileFilterKey);
            string fName = _store.Index.Folders.FirstOrDefault(f => f.Id == _activeFileFilterKey)?.Name ?? "ফোল্ডার";
            _lblFilesHeader.Text = $"📁 {fName}";
        }
        else if (_activeFileFilterKind == "tag")
        {
            docs = docs.Where(d => !d.IsTrashed && d.Tags.Contains(_activeFileFilterKey));
            _lblFilesHeader.Text = $"🏷️ ট্যাগ: {_activeFileFilterKey}";
        }
        else
        {
            docs = docs.Where(d => !d.IsTrashed);
            _lblFilesHeader.Text = "📄 সকল ডকুমেন্ট";
        }

        if (!string.IsNullOrEmpty(q))
            docs = docs.Where(d => d.Title.Contains(q, StringComparison.OrdinalIgnoreCase));

        _trashBar.Visible = isTrash;
        _lvFilesDocs.ContextMenuStrip = CreateDocContextMenu(() => GetSelectedDocFromListView(_lvFilesDocs), isTrash);
        PopulateDocListView(_lvFilesDocs, _imgListFiles, docs.OrderByDescending(d => d.UpdatedAt).ToList());
    }

    // =========================================================================
    // VIEW 3: DOCUMENT SCAN / DETAIL & ENHANCE (§5, §6, §7)
    // =========================================================================
    private void BuildDocDetailView(Panel host)
    {
        host.Padding = new Padding(10);

        // Top metadata bar
        var metaBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 48,
            BackColor = Color.White,
            Padding = new Padding(10, 8, 10, 6)
        };

        metaBar.Controls.Add(new Label { Text = "শিরোনাম:", AutoSize = true, Padding = new Padding(0, 6, 4, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        _txtDocTitle = new TextBox { Width = 230, Font = new Font("Segoe UI", 10f), Text = "নতুন ডকুমেন্ট" };
        metaBar.Controls.Add(_txtDocTitle);

        metaBar.Controls.Add(new Label { Text = "ফোল্ডার:", AutoSize = true, Padding = new Padding(10, 6, 4, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        _cbDocFolder = new ComboBox { Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
        metaBar.Controls.Add(_cbDocFolder);

        metaBar.Controls.Add(new Label { Text = "ট্যাগ:", AutoSize = true, Padding = new Padding(10, 6, 4, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        _cbDocTag = new ComboBox { Width = 120, DropDownStyle = ComboBoxStyle.DropDownList };
        _cbDocTag.Items.Add("কোনো ট্যাগ নয়");
        foreach (var t in DocumentStore.BuiltInTags) _cbDocTag.Items.Add(t);
        _cbDocTag.SelectedIndex = 0;
        metaBar.Controls.Add(_cbDocTag);

        var btnMovePrev = CreateOutlineButton("◀", 38);
        btnMovePrev.Height = 30;
        btnMovePrev.Click += (s, e) => ReorderCurrentDocPage(-1);
        var btnMoveNext = CreateOutlineButton("▶", 38);
        btnMoveNext.Height = 30;
        btnMoveNext.Click += (s, e) => ReorderCurrentDocPage(+1);
        var btnDelPage = CreateOutlineButton("🗑️ পেজ মুছুন", 102);
        btnDelPage.Height = 30;
        btnDelPage.Click += (s, e) => DeleteCurrentDocPage();

        _lblDocCount = new Label { Text = "0 পেজ", AutoSize = true, Padding = new Padding(10, 6, 0, 0), ForeColor = _teal, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };

        metaBar.Controls.AddRange(new Control[] { btnMovePrev, btnMoveNext, btnDelPage, _lblDocCount });

        // Bottom Action Toolbar (§7)
        var bottomBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 56,
            BackColor = Color.White,
            Padding = new Padding(10, 9, 10, 8)
        };

        var btnExportPdf = CreateAccentButton("📤 PDF এক্সপোর্ট", 136);
        btnExportPdf.Click += (s, e) => SaveCurrentDocAsPdf();

        var btnAddPage = CreateOutlineButton("➕ পেজ যোগ", 104);
        btnAddPage.Click += (s, e) => AddPagesToCurrentDoc();

        var btnSignSeal = CreateOutlineButton("✍️ সিগনেচার/সিল", 132);
        btnSignSeal.Click += (s, e) =>
        {
            if (_docFilteredPages.Count == 0) { MessageBox.Show("প্রথমে একটি পেজ যোগ করুন!"); return; }
            LoadBitmapIntoWatermarkStudio(_docFilteredPages[_docCurrentIndex]);
        };

        var btnOcrWord = CreateOutlineButton("🔤 OCR/Word/Excel", 142);
        btnOcrWord.Click += (s, e) =>
        {
            if (_docFilteredPages.Count == 0) { MessageBox.Show("প্রথমে একটি পেজ যোগ করুন!"); return; }
            LoadBitmapIntoOcrStudio(_docFilteredPages[_docCurrentIndex], autoRun: true);
        };

        var btnLongImg = CreateOutlineButton("🖼️ লং ইমেজ", 104);
        btnLongImg.Click += (s, e) =>
        {
            if (_docFilteredPages.Count == 0) { MessageBox.Show("প্রথমে একটি পেজ যোগ করুন!"); return; }
            using var stitched = NativeEngine.StitchLongImage(_docFilteredPages);
            SaveImageFile(stitched, $"camlab_LongImage_{DateTime.Now:yyyyMMdd_HHmm}.jpg", ImageFormat.Jpeg);
        };

        var btnPrint = CreateOutlineButton("🖨️ প্রিন্ট", 88);
        btnPrint.Click += (s, e) => PrintBitmap(_docFilteredPages.Count > 0 ? _docFilteredPages[_docCurrentIndex] : null);

        var btnSaveDoc = CreateAccentButton("💾 ডকুমেন্ট সেভ", 134);
        btnSaveDoc.BackColor = _tealDark;
        btnSaveDoc.Click += (s, e) => SaveCurrentDocToStore(showConfirmation: true);

        bottomBar.Controls.AddRange(new Control[] { btnExportPdf, btnAddPage, btnSignSeal, btnOcrWord, btnLongImg, btnPrint, btnSaveDoc });

        // Center 3-column workspace: Thumbnails | Preview | Enhance Controls
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 138));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 290));

        // Left: Page Thumbnails Strip
        var thumbPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(6) };
        var lblPagesHdr = new Label { Dock = DockStyle.Top, Height = 24, Text = "পেজ তালিকা", Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = _textDim, TextAlign = ContentAlignment.MiddleCenter };
        _flpPageThumbs = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true
        };
        thumbPanel.Controls.Add(_flpPageThumbs);
        thumbPanel.Controls.Add(lblPagesHdr);

        // Center: Large Preview
        _pbDocPreview = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(226, 232, 240)
        };

        // Right: Crop + 7 Filters + Brightness/Contrast + Tools
        var enhancePanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true, Padding = new Padding(12) };
        var enhFlow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };

        var btnCrop8 = CreateAccentButton("✂️ ৮-হ্যান্ডেল ক্রপ (Perspective)", 252);
        btnCrop8.Height = 40;
        btnCrop8.Click += (s, e) => OpenCropDialogForCurrentPage();
        enhFlow.Controls.Add(btnCrop8);

        var quickEditRow = new FlowLayoutPanel { Width = 256, AutoSize = true, Margin = new Padding(0, 6, 0, 4) };
        var btnAutoCrop = CreateOutlineButton("✨ অটো ক্রপ", 122);
        btnAutoCrop.Click += (s, e) => AutoCropCurrentDoc();
        var btnRot = CreateOutlineButton("↻ ঘোরান ৯০°", 122);
        btnRot.Click += (s, e) => RotateCurrentDoc();
        var btnBookSplit = CreateOutlineButton("📖 বুক স্প্লিট", 122);
        btnBookSplit.Click += (s, e) => SplitBookCurrentDoc();
        var btnEraser = CreateOutlineButton("🧹 ইরেজার", 122);
        btnEraser.Click += (s, e) => SmartEraseCurrentDoc();
        quickEditRow.Controls.AddRange(new Control[] { btnAutoCrop, btnRot, btnBookSplit, btnEraser });
        enhFlow.Controls.Add(quickEditRow);

        enhFlow.Controls.Add(CreateFieldLabel("🎨 ফিল্টার নির্বাচন (৭টি মোড):"));
        var filterFlow = new FlowLayoutPanel { Width = 256, AutoSize = true };
        for (int i = 0; i < 7; i++)
        {
            int mode = i;
            var fb = CreateOutlineButton(FilterNames[i], 80);
            fb.Height = 32;
            fb.Margin = new Padding(0, 0, 4, 4);
            fb.Click += (s, e) => ApplyFilterToCurrentPage(mode);
            _filterButtons[i] = fb;
            filterFlow.Controls.Add(fb);
        }
        enhFlow.Controls.Add(filterFlow);

        _lblBrightnessVal = CreateFieldLabel("☀️ উজ্জ্বলতা (Brightness): 0");
        enhFlow.Controls.Add(_lblBrightnessVal);
        _tbBrightness = new TrackBar { Width = 252, Minimum = -50, Maximum = 50, Value = 0, TickFrequency = 10 };
        _tbBrightness.Scroll += (s, e) => OnBrightnessContrastChanged();
        enhFlow.Controls.Add(_tbBrightness);

        _lblContrastVal = CreateFieldLabel("◐ কন্ট্রাস্ট (Contrast): 0");
        enhFlow.Controls.Add(_lblContrastVal);
        _tbContrast = new TrackBar { Width = 252, Minimum = -50, Maximum = 50, Value = 0, TickFrequency = 10 };
        _tbContrast.Scroll += (s, e) => OnBrightnessContrastChanged();
        enhFlow.Controls.Add(_tbContrast);

        var btnResetAdj = CreateOutlineButton("↺ উজ্জ্বলতা/কন্ট্রাস্ট রিসেট", 252);
        btnResetAdj.Click += (s, e) =>
        {
            if (_docRawPages.Count == 0) return;
            _docPageBrightness[_docCurrentIndex] = 0;
            _docPageContrast[_docCurrentIndex] = 0;
            SyncEnhanceControlsForCurrentPage();
            ReprocessCurrentDocPage();
        };
        enhFlow.Controls.Add(btnResetAdj);

        enhancePanel.Controls.Add(enhFlow);

        body.Controls.Add(thumbPanel, 0, 0);
        body.Controls.Add(_pbDocPreview, 1, 0);
        body.Controls.Add(enhancePanel, 2, 0);

        host.Controls.Add(body);
        host.Controls.Add(metaBar);
        host.Controls.Add(bottomBar);
    }

    private void ClearDocEditorState()
    {
        foreach (var b in _docRawPages) b.Dispose();
        foreach (var b in _docFilteredPages) b.Dispose();
        _docRawPages.Clear();
        _docFilteredPages.Clear();
        _docPageFilters.Clear();
        _docPageBrightness.Clear();
        _docPageContrast.Clear();
        _docCurrentIndex = 0;
        _editingDocId = null;
    }

    private void PopulateDocFolderCombo(string? selectedFolderId)
    {
        _cbDocFolder.Items.Clear();
        _cbDocFolder.Items.Add("(মূল ফোল্ডার)");
        int selIdx = 0;
        for (int i = 0; i < _store.Index.Folders.Count; i++)
        {
            _cbDocFolder.Items.Add(_store.Index.Folders[i].Name);
            if (_store.Index.Folders[i].Id == selectedFolderId) selIdx = i + 1;
        }
        _cbDocFolder.SelectedIndex = selIdx;
    }

    private void StartSmartScanFlow()
    {
        ImportImagesToNewDoc(openCropFirst: true);
    }

    private void ImportImagesToNewDoc(bool openCropFirst)
    {
        using var ofd = new OpenFileDialog
        {
            Title = "camlab — স্ক্যান / ইমপোর্ট করার জন্য ছবি নির্বাচন করুন",
            Multiselect = true,
            Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp"
        };
        if (ofd.ShowDialog() != DialogResult.OK) return;

        ClearDocEditorState();
        _txtDocTitle.Text = $"camlab_{DateTime.Now:yyyyMMdd_HHmm}";
        PopulateDocFolderCombo(null);
        _cbDocTag.SelectedIndex = 0;

        int defFilter = _store.Settings.DefaultFilter;
        foreach (string f in ofd.FileNames)
        {
            var raw = NativeEngine.LoadBitmapOriented(f, 1800);
            if (_store.Settings.AutoCrop && !openCropFirst)
            {
                var cropped = NativeEngine.AutoCropDocument(raw);
                raw.Dispose();
                raw = cropped;
            }
            _docRawPages.Add(raw);
            _docPageFilters.Add(defFilter);
            _docPageBrightness.Add(0);
            _docPageContrast.Add(0);
            _docFilteredPages.Add(NativeEngine.ApplyDocFilterWithAdjust(raw, defFilter, 0, 0));
        }

        _docCurrentIndex = 0;
        NavigateTo("doc_detail", "📷 ডকুমেন্ট স্ক্যান ও এডিটর", showBack: true);
        RefreshDocEditorUi();

        if (openCropFirst && _docRawPages.Count > 0)
        {
            for (int i = 0; i < _docRawPages.Count; i++)
            {
                _docCurrentIndex = i;
                RefreshDocEditorUi();
                using var dlg = new CropDialog(_docRawPages[i], autoDetect: true);
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.CroppedResult != null)
                {
                    _docRawPages[i].Dispose();
                    _docRawPages[i] = dlg.CroppedResult;
                    ReprocessCurrentDocPage();
                }
                else
                {
                    break;
                }
            }
            _docCurrentIndex = 0;
            RefreshDocEditorUi();
        }
    }

    private void OpenDocumentInDetail(DocRecord doc)
    {
        ClearDocEditorState();
        _editingDocId = doc.Id;
        _txtDocTitle.Text = doc.Title;
        PopulateDocFolderCombo(doc.FolderId);

        int tagIdx = 0;
        if (doc.Tags.Count > 0)
        {
            int found = Array.IndexOf(DocumentStore.BuiltInTags, doc.Tags[0]);
            if (found >= 0) tagIdx = found + 1;
        }
        _cbDocTag.SelectedIndex = tagIdx;

        var raws = _store.LoadDocumentRawPages(doc);
        for (int i = 0; i < raws.Count; i++)
        {
            var meta = i < doc.Pages.Count ? doc.Pages[i] : new DocPageRecord { FilterMode = _store.Settings.DefaultFilter };
            _docRawPages.Add(raws[i]);
            _docPageFilters.Add(meta.FilterMode);
            _docPageBrightness.Add(meta.Brightness);
            _docPageContrast.Add(meta.Contrast);
            _docFilteredPages.Add(NativeEngine.ApplyDocFilterWithAdjust(raws[i], meta.FilterMode, meta.Brightness, meta.Contrast));
        }

        _docCurrentIndex = 0;
        NavigateTo("doc_detail", $"📄 {doc.Title}", showBack: true);
        RefreshDocEditorUi();
    }

    private void AddPagesToCurrentDoc()
    {
        using var ofd = new OpenFileDialog { Multiselect = true, Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
        if (ofd.ShowDialog() != DialogResult.OK) return;

        int defFilter = _store.Settings.DefaultFilter;
        foreach (string f in ofd.FileNames)
        {
            var raw = NativeEngine.LoadBitmapOriented(f, 1800);
            if (_store.Settings.AutoCrop)
            {
                var cropped = NativeEngine.AutoCropDocument(raw);
                raw.Dispose();
                raw = cropped;
            }
            _docRawPages.Add(raw);
            _docPageFilters.Add(defFilter);
            _docPageBrightness.Add(0);
            _docPageContrast.Add(0);
            _docFilteredPages.Add(NativeEngine.ApplyDocFilterWithAdjust(raw, defFilter, 0, 0));
            _docCurrentIndex = _docRawPages.Count - 1;
        }
        RefreshDocEditorUi();
    }

    private void OpenCropDialogForCurrentPage()
    {
        if (_docRawPages.Count == 0) return;
        using var dlg = new CropDialog(_docRawPages[_docCurrentIndex], autoDetect: true);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.CroppedResult == null) return;

        _docRawPages[_docCurrentIndex].Dispose();
        _docRawPages[_docCurrentIndex] = dlg.CroppedResult;
        ReprocessCurrentDocPage();
    }

    private void AutoCropCurrentDoc()
    {
        if (_docRawPages.Count == 0) return;
        var cropped = NativeEngine.AutoCropDocument(_docRawPages[_docCurrentIndex]);
        _docRawPages[_docCurrentIndex].Dispose();
        _docRawPages[_docCurrentIndex] = cropped;
        ReprocessCurrentDocPage();
    }

    private void RotateCurrentDoc()
    {
        if (_docRawPages.Count == 0) return;
        _docRawPages[_docCurrentIndex].RotateFlip(RotateFlipType.Rotate90FlipNone);
        ReprocessCurrentDocPage();
    }

    private void SplitBookCurrentDoc()
    {
        if (_docRawPages.Count == 0) { MessageBox.Show("আগে একটি বইয়ের পেজ যোগ করুন!"); return; }
        var halves = NativeEngine.SplitBookPages(_docRawPages[_docCurrentIndex]);
        if (halves.Length == 2)
        {
            int fm = _docPageFilters[_docCurrentIndex];
            int br = _docPageBrightness[_docCurrentIndex];
            int ct = _docPageContrast[_docCurrentIndex];

            _docRawPages[_docCurrentIndex].Dispose();
            _docFilteredPages[_docCurrentIndex].Dispose();
            _docRawPages[_docCurrentIndex] = halves[0];
            _docFilteredPages[_docCurrentIndex] = NativeEngine.ApplyDocFilterWithAdjust(halves[0], fm, br, ct);

            _docRawPages.Insert(_docCurrentIndex + 1, halves[1]);
            _docPageFilters.Insert(_docCurrentIndex + 1, fm);
            _docPageBrightness.Insert(_docCurrentIndex + 1, br);
            _docPageContrast.Insert(_docCurrentIndex + 1, ct);
            _docFilteredPages.Insert(_docCurrentIndex + 1, NativeEngine.ApplyDocFilterWithAdjust(halves[1], fm, br, ct));

            RefreshDocEditorUi();
            MessageBox.Show("📖 বইয়ের বাম ও ডান পেজ ২ ভাগে আলাদা করা হয়েছে!", "camlab");
        }
    }

    private void SmartEraseCurrentDoc()
    {
        if (_docRawPages.Count == 0) return;
        var cleaned = NativeEngine.SmartEraseClean(_docRawPages[_docCurrentIndex]);
        _docRawPages[_docCurrentIndex].Dispose();
        _docRawPages[_docCurrentIndex] = cleaned;
        ReprocessCurrentDocPage();
    }

    private void ApplyFilterToCurrentPage(int mode)
    {
        if (_docRawPages.Count == 0) return;
        _docPageFilters[_docCurrentIndex] = mode;
        HighlightActiveFilterButton(mode);
        ReprocessCurrentDocPage();
    }

    private void OnBrightnessContrastChanged()
    {
        if (_suppressEnhanceEvents || _docRawPages.Count == 0) return;
        _docPageBrightness[_docCurrentIndex] = _tbBrightness.Value;
        _docPageContrast[_docCurrentIndex] = _tbContrast.Value;
        _lblBrightnessVal.Text = $"☀️ উজ্জ্বলতা (Brightness): {_tbBrightness.Value}";
        _lblContrastVal.Text = $"◐ কন্ট্রাস্ট (Contrast): {_tbContrast.Value}";
        ReprocessCurrentDocPage();
    }

    private void ReprocessCurrentDocPage()
    {
        if (_docRawPages.Count == 0) return;
        int idx = _docCurrentIndex;
        var next = NativeEngine.ApplyDocFilterWithAdjust(_docRawPages[idx], _docPageFilters[idx], _docPageBrightness[idx], _docPageContrast[idx]);
        _docFilteredPages[idx].Dispose();
        _docFilteredPages[idx] = next;
        RefreshDocEditorUi();
    }

    private void ReorderCurrentDocPage(int delta)
    {
        int newIdx = _docCurrentIndex + delta;
        if (_docRawPages.Count < 2 || newIdx < 0 || newIdx >= _docRawPages.Count) return;

        (_docRawPages[_docCurrentIndex], _docRawPages[newIdx]) = (_docRawPages[newIdx], _docRawPages[_docCurrentIndex]);
        (_docFilteredPages[_docCurrentIndex], _docFilteredPages[newIdx]) = (_docFilteredPages[newIdx], _docFilteredPages[_docCurrentIndex]);
        (_docPageFilters[_docCurrentIndex], _docPageFilters[newIdx]) = (_docPageFilters[newIdx], _docPageFilters[_docCurrentIndex]);
        (_docPageBrightness[_docCurrentIndex], _docPageBrightness[newIdx]) = (_docPageBrightness[newIdx], _docPageBrightness[_docCurrentIndex]);
        (_docPageContrast[_docCurrentIndex], _docPageContrast[newIdx]) = (_docPageContrast[newIdx], _docPageContrast[_docCurrentIndex]);

        _docCurrentIndex = newIdx;
        RefreshDocEditorUi();
    }

    private void DeleteCurrentDocPage()
    {
        if (_docRawPages.Count == 0) return;
        _docRawPages[_docCurrentIndex].Dispose();
        _docFilteredPages[_docCurrentIndex].Dispose();
        _docRawPages.RemoveAt(_docCurrentIndex);
        _docFilteredPages.RemoveAt(_docCurrentIndex);
        _docPageFilters.RemoveAt(_docCurrentIndex);
        _docPageBrightness.RemoveAt(_docCurrentIndex);
        _docPageContrast.RemoveAt(_docCurrentIndex);
        if (_docCurrentIndex >= _docRawPages.Count) _docCurrentIndex = Math.Max(0, _docRawPages.Count - 1);
        RefreshDocEditorUi();
    }

    private void SyncEnhanceControlsForCurrentPage()
    {
        if (_docRawPages.Count == 0) return;
        _suppressEnhanceEvents = true;
        int mode = _docPageFilters[_docCurrentIndex];
        int br = _docPageBrightness[_docCurrentIndex];
        int ct = _docPageContrast[_docCurrentIndex];
        _tbBrightness.Value = Math.Clamp(br, -50, 50);
        _tbContrast.Value = Math.Clamp(ct, -50, 50);
        _lblBrightnessVal.Text = $"☀️ উজ্জ্বলতা (Brightness): {br}";
        _lblContrastVal.Text = $"◐ কন্ট্রাস্ট (Contrast): {ct}";
        HighlightActiveFilterButton(mode);
        _suppressEnhanceEvents = false;
    }

    private void HighlightActiveFilterButton(int activeMode)
    {
        for (int i = 0; i < _filterButtons.Length; i++)
        {
            if (_filterButtons[i] == null) continue;
            bool act = i == activeMode;
            _filterButtons[i].BackColor = act ? _teal : Color.FromArgb(241, 245, 249);
            _filterButtons[i].ForeColor = act ? Color.White : Color.FromArgb(15, 23, 42);
        }
    }

    private void RefreshDocEditorUi()
    {
        if (_docFilteredPages.Count == 0)
        {
            _lblDocCount.Text = "0 পেজ";
            _pbDocPreview.Image = null;
            _flpPageThumbs.Controls.Clear();
            return;
        }

        _docCurrentIndex = Math.Clamp(_docCurrentIndex, 0, _docFilteredPages.Count - 1);
        _lblDocCount.Text = $"পেজ {_docCurrentIndex + 1} / {_docFilteredPages.Count}";
        _pbDocPreview.Image = _docFilteredPages[_docCurrentIndex];
        SyncEnhanceControlsForCurrentPage();

        // Rebuild thumbnail strip
        _flpPageThumbs.SuspendLayout();
        foreach (Control c in _flpPageThumbs.Controls)
        {
            foreach (Control child in c.Controls)
            {
                if (child is PictureBox oldPb && oldPb.Image != null)
                {
                    oldPb.Image.Dispose();
                    oldPb.Image = null;
                }
            }
            c.Dispose();
        }
        _flpPageThumbs.Controls.Clear();

        for (int i = 0; i < _docFilteredPages.Count; i++)
        {
            int idx = i;
            var card = new Panel
            {
                Width = 104,
                Height = 132,
                BackColor = idx == _docCurrentIndex ? _teal : Color.FromArgb(241, 245, 249),
                Padding = new Padding(3),
                Margin = new Padding(4, 4, 4, 6),
                Cursor = Cursors.Hand
            };
            var pb = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = new Bitmap(_docFilteredPages[i], new Size(92, 104)),
                BackColor = Color.White,
                Cursor = Cursors.Hand
            };
            var lbl = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 20,
                Text = $"পেজ {i + 1}",
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                ForeColor = idx == _docCurrentIndex ? Color.White : Color.FromArgb(15, 23, 42)
            };
            EventHandler selectHandler = (s, e) => { _docCurrentIndex = idx; RefreshDocEditorUi(); };
            card.Click += selectHandler;
            pb.Click += selectHandler;
            lbl.Click += selectHandler;
            card.Controls.Add(pb);
            card.Controls.Add(lbl);
            _flpPageThumbs.Controls.Add(card);
        }
        _flpPageThumbs.ResumeLayout();
    }

    private void SaveCurrentDocToStore(bool showConfirmation)
    {
        if (_docRawPages.Count == 0) { MessageBox.Show("সেভ করার মতো কোনো পেজ নেই!"); return; }

        string? folderId = null;
        if (_cbDocFolder.SelectedIndex > 0 && (_cbDocFolder.SelectedIndex - 1) < _store.Index.Folders.Count)
            folderId = _store.Index.Folders[_cbDocFolder.SelectedIndex - 1].Id;

        var tags = new List<string>();
        if (_cbDocTag.SelectedIndex > 0 && (_cbDocTag.SelectedIndex - 1) < DocumentStore.BuiltInTags.Length)
            tags.Add(DocumentStore.BuiltInTags[_cbDocTag.SelectedIndex - 1]);

        var saved = _store.SaveDocument(
            _editingDocId,
            _txtDocTitle.Text,
            folderId,
            tags,
            _docRawPages,
            _docPageFilters,
            _docPageBrightness,
            _docPageContrast);

        _editingDocId = saved.Id;
        _lblScreenTitle.Text = $"📄 {saved.Title}";
        RefreshAllDocumentViews();

        if (showConfirmation)
            MessageBox.Show($"✅ \"{saved.Title}\" ({saved.Pages.Count} পেজ) ভল্টে সংরক্ষিত হয়েছে!", "camlab");
    }

    private void SaveCurrentDocAsPdf()
    {
        if (_docFilteredPages.Count == 0) { MessageBox.Show("প্রথমে ডকুমেন্ট ছবি যোগ করুন!"); return; }
        string safeName = SanitizeFileName(_txtDocTitle.Text);
        using var sfd = new SaveFileDialog { Filter = "PDF Files|*.pdf", FileName = $"{safeName}.pdf" };
        if (sfd.ShowDialog() != DialogResult.OK) return;

        var (pw, ph) = GetConfiguredPdfPageMm();
        SimplePdfWriter.SaveBitmapsAsPdf(_docFilteredPages, sfd.FileName, pw, ph, _store.Settings.PdfQuality);
        SaveCopyToVault(sfd.FileName);
        MessageBox.Show("✅ PDF সফলভাবে এক্সপোর্ট হয়েছে!", "camlab");
    }

    private void ExportDocRecordAsPdf(DocRecord doc)
    {
        var raws = _store.LoadDocumentRawPages(doc);
        if (raws.Count == 0) { MessageBox.Show("এই ডকুমেন্টে কোনো পেজ পাওয়া যায়নি।"); return; }

        var processed = new List<Bitmap>();
        try
        {
            for (int i = 0; i < raws.Count; i++)
            {
                var meta = i < doc.Pages.Count ? doc.Pages[i] : new DocPageRecord();
                processed.Add(NativeEngine.ApplyDocFilterWithAdjust(raws[i], meta.FilterMode, meta.Brightness, meta.Contrast));
                raws[i].Dispose();
            }

            using var sfd = new SaveFileDialog { Filter = "PDF Files|*.pdf", FileName = $"{SanitizeFileName(doc.Title)}.pdf" };
            if (sfd.ShowDialog() != DialogResult.OK) return;
            var (pw, ph) = GetConfiguredPdfPageMm();
            SimplePdfWriter.SaveBitmapsAsPdf(processed, sfd.FileName, pw, ph, _store.Settings.PdfQuality);
            SaveCopyToVault(sfd.FileName);
            MessageBox.Show("✅ PDF সফলভাবে এক্সপোর্ট হয়েছে!", "camlab");
        }
        finally
        {
            foreach (var b in processed) b.Dispose();
        }
    }

    private void ImportExternalPdfToVault()
    {
        using var ofd = new OpenFileDialog { Title = "PDF ফাইল ইমপোর্ট করুন", Filter = "PDF Files|*.pdf" };
        if (ofd.ShowDialog() != DialogResult.OK) return;
        SaveCopyToVault(ofd.FileName);
        MessageBox.Show($"✅ \"{Path.GetFileName(ofd.FileName)}\" camlab এক্সপোর্ট ভল্টে সংরক্ষিত হয়েছে!\nPDF টুলস ভিউ থেকে ফাইলটি খুলতে পারবেন।", "camlab");
        NavigateTo("studio_pdftools", "📑 PDF টুলস ও ফাইলসমূহ", showBack: true);
    }

    // =========================================================================
    // VIEW 4: TOOLS GROUPED TILE GRID (§8)
    // =========================================================================
    private void BuildToolsView(Panel host)
    {
        host.Padding = new Padding(18, 12, 18, 16);
        var scroll = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true
        };

        void AddGroup(string title, (string Emoji, string Label, Action Click)[] tiles)
        {
            var grpLbl = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                ForeColor = _teal,
                AutoSize = true,
                Margin = new Padding(2, 12, 0, 6)
            };
            scroll.Controls.Add(grpLbl);

            var row = new FlowLayoutPanel
            {
                Width = 980,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true
            };
            foreach (var t in tiles)
            {
                var btn = new Button
                {
                    Text = $"{t.Emoji}\n{t.Label}",
                    Width = 148,
                    Height = 84,
                    BackColor = Color.White,
                    ForeColor = Color.FromArgb(15, 23, 42),
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand,
                    Margin = new Padding(0, 0, 10, 10)
                };
                btn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
                btn.FlatAppearance.BorderSize = 1;
                btn.Click += (s, e) => t.Click();
                row.Controls.Add(btn);
            }
            scroll.Controls.Add(row);
        }

        AddGroup("📷 স্ক্যান", new (string, string, Action)[]
        {
            ("📷", "স্মার্ট স্ক্যান", () => StartSmartScanFlow()),
            ("💳", "আইডি কার্ড (২-সাইড)", () => NavigateTo("studio_idcard", "💳 আইডি কার্ড (২-সাইড A4)", showBack: true)),
            ("🪪", "আইডি / পাসপোর্ট ফটো", () => NavigateTo("studio_passport", "🪪 পাসপোর্ট ও আইডি ফটো স্টুডিও", showBack: true)),
            ("📖", "বই স্ক্যান (স্প্লিট)", () => StartSmartScanFlow()),
            ("🧑‍🏫", "হোয়াইটবোর্ড", () => ImportImagesToNewDoc(openCropFirst: true)),
            ("🏁", "QR কোড তৈরি", () => NavigateTo("studio_ocr", "🔤 OCR ও QR স্টুডিও", showBack: true))
        });

        AddGroup("📂 ইমপোর্ট", new (string, string, Action)[]
        {
            ("🖼️", "ছবি ইমপোর্ট", () => ImportImagesToNewDoc(openCropFirst: true)),
            ("📄", "PDF ইমপোর্ট", () => ImportExternalPdfToVault())
        });

        AddGroup("🔄 কনভার্ট", new (string, string, Action)[]
        {
            ("📝", "ডকুমেন্ট → Word", () => NavigateTo("studio_ocr", "🔤 OCR → Word (.doc)", showBack: true)),
            ("📊", "ছবি → Excel (.csv)", () => NavigateTo("studio_ocr", "🔤 OCR → Excel (.csv)", showBack: true)),
            ("📽️", "PPT স্লাইড ডেক", () => NavigateTo("studio_pdftools", "📑 PDF টুলস ও PPT স্লাইড", showBack: true)),
            ("🖼️", "লং ইমেজ স্টিচ", () => NavigateTo("studio_pdftools", "📑 লং ইমেজ স্টিচ", showBack: true))
        });

        AddGroup("📑 PDF এডিট ও সুরক্ষা", new (string, string, Action)[]
        {
            ("📑", "PDF মার্জ ও স্প্লিট", () => NavigateTo("studio_pdftools", "📑 PDF মার্জ ও স্প্লিট", showBack: true)),
            ("🗜️", "PDF কম্প্রেস", () => NavigateTo("studio_pdftools", "📑 PDF কম্প্রেসর", showBack: true)),
            ("✍️", "সিগনেচার ও সিল", () => NavigateTo("studio_watermark", "✍️ ওয়াটারমার্ক, সিগনেচার ও সিল", showBack: true)),
            ("💧", "ওয়াটারমার্ক", () => NavigateTo("studio_watermark", "✍️ ওয়াটারমার্ক স্টুডিও", showBack: true))
        });

        AddGroup("🧰 অন্যান্য", new (string, string, Action)[]
        {
            ("🔤", "টেক্সট বের (OCR)", () => NavigateTo("studio_ocr", "🔤 অফলাইন OCR টেক্সট রিডার", showBack: true)),
            ("🧩", "কোলাজ A4", () => NavigateTo("studio_pdftools", "📑 কোলাজ A4 স্টুডিও", showBack: true)),
            ("🗑️", "ট্র্যাশ খুলুন", () =>
            {
                _activeFileFilterKind = "trash";
                _activeFileFilterKey = "";
                RefreshFilesNav();
                RefreshFilesList();
                NavigateTo("files", "🗑️ ট্র্যাশ", showBack: false);
            })
        });

        host.Controls.Add(scroll);
    }

    // =========================================================================
    // VIEW 5: ME & SETTINGS (§9)
    // =========================================================================
    private void BuildMeView(Panel host)
    {
        host.Padding = new Padding(20, 14, 20, 16);
        var scroll = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true
        };

        // Profile Card
        var profileBox = CreateSectionPanel("👤 প্রোফাইল", 760, 108);
        var profRow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8, 6, 8, 6) };
        profRow.Controls.Add(new Label { Text = "ব্যবহারকারীর নাম:", AutoSize = true, Padding = new Padding(0, 8, 8, 0), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) });
        _txtProfileName = new TextBox { Width = 280, Font = new Font("Segoe UI", 10.5f), Text = _store.Settings.UserName };
        var btnSaveName = CreateAccentButton("💾 সংরক্ষণ", 110);
        btnSaveName.Click += (s, e) =>
        {
            _store.Settings.UserName = string.IsNullOrWhiteSpace(_txtProfileName.Text) ? "camlab ব্যবহারকারী" : _txtProfileName.Text.Trim();
            _store.SaveSettings();
            MessageBox.Show("✅ প্রোফাইল নাম সংরক্ষিত হয়েছে!", "camlab");
        };
        profRow.Controls.AddRange(new Control[] { _txtProfileName, btnSaveName });
        profileBox.Controls.Add(profRow);
        scroll.Controls.Add(profileBox);

        // Storage Meter Card
        var storageBox = CreateSectionPanel("💾 লোকাল স্টোরেজ (অফলাইন ভল্ট)", 760, 126);
        var storFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8, 4, 8, 4) };
        _lblStorageInfo = new Label { AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold), ForeColor = _teal, Text = "হিসাব করা হচ্ছে..." };
        _pbStorage = new ProgressBar { Width = 710, Height = 16, Minimum = 0, Maximum = 100, Value = 5, Margin = new Padding(0, 6, 0, 6) };
        var btnOpenVaultLoc = CreateOutlineButton("📂 ভল্ট ফোল্ডার খুলুন (Downloads\\camlab\\vault)", 320);
        btnOpenVaultLoc.Click += (s, e) => { try { Process.Start("explorer.exe", _store.RootDir); } catch { } };
        storFlow.Controls.AddRange(new Control[] { _lblStorageInfo, _pbStorage, btnOpenVaultLoc });
        storageBox.Controls.Add(storFlow);
        scroll.Controls.Add(storageBox);

        // Settings Card
        var setBox = CreateSectionPanel("⚙️ অ্যাপ সেটিংস", 760, 270);
        var setFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8, 4, 8, 4) };

        var r1 = new FlowLayoutPanel { Width = 720, AutoSize = true };
        r1.Controls.Add(new Label { Text = "ডিফল্ট স্ক্যান ফিল্টার:", Width = 170, Padding = new Padding(0, 6, 0, 0), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) });
        _cbSetFilter = new ComboBox { Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var fn in FilterNames) _cbSetFilter.Items.Add(fn);
        _cbSetFilter.SelectedIndex = Math.Clamp(_store.Settings.DefaultFilter, 0, FilterNames.Length - 1);
        _cbSetFilter.SelectedIndexChanged += (s, e) => { _store.Settings.DefaultFilter = _cbSetFilter.SelectedIndex; _store.SaveSettings(); };
        r1.Controls.Add(_cbSetFilter);
        setFlow.Controls.Add(r1);

        var r2 = new FlowLayoutPanel { Width = 720, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        r2.Controls.Add(new Label { Text = "ডিফল্ট PDF পেজ সাইজ:", Width = 170, Padding = new Padding(0, 6, 0, 0), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) });
        _cbSetPdfSize = new ComboBox { Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
        _cbSetPdfSize.Items.AddRange(new object[] { "A4", "Letter", "Auto" });
        int szIdx = _cbSetPdfSize.Items.IndexOf(_store.Settings.PdfPageSize);
        _cbSetPdfSize.SelectedIndex = szIdx >= 0 ? szIdx : 0;
        _cbSetPdfSize.SelectedIndexChanged += (s, e) => { _store.Settings.PdfPageSize = _cbSetPdfSize.SelectedItem?.ToString() ?? "A4"; _store.SaveSettings(); };
        r2.Controls.Add(_cbSetPdfSize);
        setFlow.Controls.Add(r2);

        var r3 = new FlowLayoutPanel { Width = 720, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        _lblSetPdfQuality = new Label { Text = $"PDF কোয়ালিটি: {_store.Settings.PdfQuality}%", Width = 170, Padding = new Padding(0, 8, 0, 0), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
        _tbSetPdfQuality = new TrackBar { Width = 240, Minimum = 30, Maximum = 100, Value = Math.Clamp(_store.Settings.PdfQuality, 30, 100), TickFrequency = 10 };
        _tbSetPdfQuality.Scroll += (s, e) =>
        {
            _store.Settings.PdfQuality = _tbSetPdfQuality.Value;
            _lblSetPdfQuality.Text = $"PDF কোয়ালিটি: {_tbSetPdfQuality.Value}%";
            _store.SaveSettings();
        };
        r3.Controls.AddRange(new Control[] { _lblSetPdfQuality, _tbSetPdfQuality });
        setFlow.Controls.Add(r3);

        _chkSetAutoCrop = new CheckBox { Text = "✂️ ইমপোর্টের সময় অটো-ক্রপ চালু রাখুন", Checked = _store.Settings.AutoCrop, AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Margin = new Padding(0, 6, 0, 4) };
        _chkSetAutoCrop.CheckedChanged += (s, e) => { _store.Settings.AutoCrop = _chkSetAutoCrop.Checked; _store.SaveSettings(); };
        setFlow.Controls.Add(_chkSetAutoCrop);

        _chkSetDarkMode = new CheckBox { Text = "🌙 ডার্ক মোড (Dark Mode)", Checked = _store.Settings.DarkMode, AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Margin = new Padding(0, 4, 0, 4) };
        _chkSetDarkMode.CheckedChanged += (s, e) =>
        {
            _store.Settings.DarkMode = _chkSetDarkMode.Checked;
            _store.SaveSettings();
            ApplyThemePalette(_store.Settings.DarkMode);
            ApplyThemeToControls();
        };
        setFlow.Controls.Add(_chkSetDarkMode);

        setBox.Controls.Add(setFlow);
        scroll.Controls.Add(setBox);

        // Backup & Restore Card
        var backupBox = CreateSectionPanel("📦 ব্যাকআপ ও রিস্টোর (.camlab.json)", 760, 102);
        var bkRow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8, 10, 8, 6) };
        var btnExportBk = CreateAccentButton("📤 ব্যাকআপ এক্সপোর্ট (.camlab.json)", 240);
        btnExportBk.Click += (s, e) =>
        {
            using var sfd = new SaveFileDialog { Filter = "camlab Backup|*.camlab.json", FileName = $"camlab_backup_{DateTime.Now:yyyyMMdd}.camlab.json" };
            if (sfd.ShowDialog() != DialogResult.OK) return;
            try
            {
                _store.ExportBackup(sfd.FileName);
                MessageBox.Show("✅ সম্পূর্ণ ব্যাকআপ সফলভাবে এক্সপোর্ট হয়েছে!", "camlab");
            }
            catch (Exception ex) { MessageBox.Show("ব্যাকআপ ব্যর্থ: " + ex.Message); }
        };
        var btnRestoreBk = CreateOutlineButton("📥 ব্যাকআপ রিস্টোর করুন", 200);
        btnRestoreBk.Click += (s, e) =>
        {
            using var ofd = new OpenFileDialog { Filter = "camlab Backup|*.camlab.json|JSON|*.json" };
            if (ofd.ShowDialog() != DialogResult.OK) return;
            try
            {
                int count = _store.RestoreBackup(ofd.FileName);
                RefreshAllDocumentViews();
                RefreshMeView();
                MessageBox.Show($"✅ ব্যাকআপ রিস্টোর সম্পন্ন ({count}টি নতুন ডকুমেন্ট যুক্ত হয়েছে)!", "camlab");
            }
            catch (Exception ex) { MessageBox.Show("রিস্টোর ব্যর্থ: " + ex.Message); }
        };
        bkRow.Controls.AddRange(new Control[] { btnExportBk, btnRestoreBk });
        backupBox.Controls.Add(bkRow);
        scroll.Controls.Add(backupBox);

        // About Card
        var aboutBox = CreateSectionPanel("ℹ️ অ্যাপ সম্পর্কে", 760, 92);
        aboutBox.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 6, 10, 6),
            Text = "camlab Desktop Studio v6.84 (.NET 8 Native Windows)\n১০০% অফলাইন ডকুমেন্ট স্ক্যানার, ৮-হ্যান্ডেল পার্সপেক্টিভ ক্রপ, OCR, PDF টুলস, আইডি কার্ড ও পাসপোর্ট প্রিন্ট স্টুডিও।",
            ForeColor = Color.FromArgb(71, 85, 105),
            Font = new Font("Segoe UI", 9.5f)
        });
        scroll.Controls.Add(aboutBox);

        host.Controls.Add(scroll);
    }

    private void RefreshMeView()
    {
        if (_lblStorageInfo == null) return;
        var stats = _store.GetStorageStats();
        _lblStorageInfo.Text = $"সক্রিয় ডকুমেন্ট: {stats.ActiveDocs}টি  •  ট্র্যাশে: {stats.TrashedDocs}টি  •  ব্যবহৃত জায়গা: {stats.TotalMb:0.00} MB";
        _pbStorage.Value = Math.Clamp((int)Math.Round(stats.TotalMb / 5.0), 2, 100);
        _txtProfileName.Text = _store.Settings.UserName;
    }

    // =========================================================================
    // SHARED HELPERS & DIALOGS
    // =========================================================================
    private (double WidthMm, double HeightMm) GetConfiguredPdfPageMm()
    {
        return _store.Settings.PdfPageSize switch
        {
            "Letter" => (215.9, 279.4),
            _ => (210.0, 297.0)
        };
    }

    private static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return $"camlab_{DateTime.Now:yyyyMMdd_HHmm}";
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }

    private void PromptMoveDocToFolder(DocRecord doc)
    {
        string? folderId = PromptPickFolderId();
        if (folderId == "__CANCEL__") return;
        _store.MoveDocumentToFolder(doc.Id, folderId);
        RefreshAllDocumentViews();
    }

    private string? PromptPickFolderId()
    {
        using var dlg = new Form
        {
            Text = "ফোল্ডার নির্বাচন করুন",
            Size = new Size(360, 260),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false
        };
        var lb = new ListBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10f) };
        lb.Items.Add("📄 মূল ফোল্ডার (কোনো ফোল্ডার নয়)");
        foreach (var f in _store.Index.Folders) lb.Items.Add("📁 " + f.Name);
        lb.SelectedIndex = 0;

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var ok = CreateAccentButton("✓ সরান", 90);
        ok.DialogResult = DialogResult.OK;
        var cancel = CreateOutlineButton("বাতিল", 80);
        cancel.DialogResult = DialogResult.Cancel;
        bottom.Controls.AddRange(new Control[] { ok, cancel });

        dlg.Controls.Add(lb);
        dlg.Controls.Add(bottom);
        dlg.AcceptButton = ok;

        if (dlg.ShowDialog(this) != DialogResult.OK) return "__CANCEL__";
        if (lb.SelectedIndex <= 0) return null;
        return _store.Index.Folders[lb.SelectedIndex - 1].Id;
    }

    private string? PromptInputDialog(string title, string prompt, string defaultValue)
    {
        using var dlg = new Form
        {
            Text = title,
            Size = new Size(390, 175),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            Padding = new Padding(12)
        };
        var lbl = new Label { Dock = DockStyle.Top, Height = 26, Text = prompt, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
        var txt = new TextBox { Dock = DockStyle.Top, Text = defaultValue, Font = new Font("Segoe UI", 10.5f) };
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 6, 0, 0) };
        var ok = CreateAccentButton("ঠিক আছে", 96);
        ok.DialogResult = DialogResult.OK;
        var cancel = CreateOutlineButton("বাতিল", 80);
        cancel.DialogResult = DialogResult.Cancel;
        bottom.Controls.AddRange(new Control[] { ok, cancel });

        dlg.Controls.Add(txt);
        dlg.Controls.Add(lbl);
        dlg.Controls.Add(bottom);
        dlg.AcceptButton = ok;

        return dlg.ShowDialog(this) == DialogResult.OK ? txt.Text : null;
    }

    private void SaveImageFile(Bitmap? bmp, string defaultName, ImageFormat fmt)
    {
        if (bmp == null) { MessageBox.Show("প্রথমে একটি ছবি ইমপোর্ট করুন!"); return; }
        using var sfd = new SaveFileDialog { Filter = fmt.Equals(ImageFormat.Png) ? "PNG|*.png" : "JPEG|*.jpg", FileName = defaultName };
        if (sfd.ShowDialog() != DialogResult.OK) return;
        bmp.Save(sfd.FileName, fmt);
        SaveCopyToVault(sfd.FileName);
        MessageBox.Show("✅ ছবি সংরক্ষিত হয়েছে!", "camlab");
    }

    private void PrintBitmap(Bitmap? bmp)
    {
        if (bmp == null) { MessageBox.Show("প্রিন্ট করার জন্য প্রথমে ছবি বা ডকুমেন্ট নিন!"); return; }
        using var pd = new PrintDocument();
        pd.DocumentName = "camlab Print Job";
        pd.DefaultPageSettings.Landscape = bmp.Width > bmp.Height;
        pd.PrintPage += (s, e) =>
        {
            if (e.Graphics == null) return;
            var m = e.PageBounds;
            float scale = Math.Min((float)m.Width / bmp.Width, (float)m.Height / bmp.Height);
            float dw = bmp.Width * scale, dh = bmp.Height * scale;
            e.Graphics.DrawImage(bmp, m.Left + (m.Width - dw) / 2f, m.Top + (m.Height - dh) / 2f, dw, dh);
        };
        using var dlg = new PrintDialog { Document = pd };
        if (dlg.ShowDialog() == DialogResult.OK) pd.Print();
    }

    private GroupBox CreateSectionPanel(string title, int width, int height) => new()
    {
        Text = title,
        Width = width,
        Height = height,
        BackColor = Color.White,
        ForeColor = Color.FromArgb(15, 23, 42),
        Font = new Font("Segoe UI", 10f, FontStyle.Bold),
        Padding = new Padding(10),
        Margin = new Padding(0, 0, 0, 12)
    };

    private GroupBox CreateCard(string title) => new()
    {
        Text = title,
        Dock = DockStyle.Fill,
        BackColor = Color.White,
        ForeColor = Color.FromArgb(15, 23, 42),
        Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
        Padding = new Padding(10)
    };

    private Label CreateFieldLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(0, 8, 0, 2),
        ForeColor = Color.FromArgb(71, 85, 105),
        Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
    };

    private Button CreateAccentButton(string text, int width)
    {
        var btn = new Button
        {
            Text = text,
            Width = width,
            Height = 36,
            BackColor = _teal,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private Button CreateDangerButton(string text, int width)
    {
        var btn = new Button
        {
            Text = text,
            Width = width,
            Height = 36,
            BackColor = _danger,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private Button CreateOutlineButton(string text, int width)
    {
        var btn = new Button
        {
            Text = text,
            Width = width,
            Height = 34,
            BackColor = Color.FromArgb(241, 245, 249),
            ForeColor = Color.FromArgb(15, 23, 42),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }
}
