// D:\toprak executor\Form2.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace toprak_executor
{
    public partial class Form2 : Form
    {
        // ==================== THEME PALETTE ====================
        private static readonly Color BgRoot = Color.FromArgb(12, 13, 18);
        private static readonly Color BgSurface = Color.FromArgb(18, 20, 28);
        private static readonly Color BgPanel = Color.FromArgb(23, 26, 36);
        private static readonly Color BgEditor = Color.FromArgb(15, 17, 24);
        private static readonly Color BgHover = Color.FromArgb(34, 38, 54);
        private static readonly Color BorderSubtle = Color.FromArgb(40, 44, 62);
        private static readonly Color Accent = Color.FromArgb(124, 92, 255);
        private static readonly Color AccentHover = Color.FromArgb(144, 116, 255);
        private static readonly Color AccentDim = Color.FromArgb(48, 38, 92);
        private static readonly Color TextPrimary = Color.FromArgb(238, 240, 248);
        private static readonly Color TextMuted = Color.FromArgb(142, 148, 172);
        private static readonly Color StatusGreen = Color.FromArgb(34, 197, 94);
        private static readonly Color StatusAmber = Color.FromArgb(245, 158, 11);
        private static readonly Color StatusRed = Color.FromArgb(239, 68, 68);

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private const int LargeScriptThresholdBytes = 65536;

        // ==================== WIN32 DRAG / RESIZE ====================
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 0x2;

        // ==================== TAB MODEL ====================
        private sealed class EditorTab
        {
            public string Title { get; set; }
            public string Text { get; set; } = string.Empty;
            public string LargeBuffer { get; set; }
            public string FilePath { get; set; }
        }

        // ==================== STATE ====================
        private readonly OrionBridge _bridge = new OrionBridge();
        private readonly Rp2040Bridge _rp2040 = new Rp2040Bridge();
        private readonly Timer _statusTimer = new Timer();
        private readonly List<EditorTab> _tabs = new List<EditorTab>();
        private int _activeTabIndex = 0;
        private int _tabCounter = 1;
        private bool _suppressTextChanged;
        private bool _busyAttach;
        private bool _busyExec;
        private bool _pollingStatus;
        private bool _hwAntiAfk;

        // ==================== CONTROLS ====================
        private Panel _topBar;
        private Label _brandBadge;
        private Label _titleLabel;
        private Panel _statusPill;
        private Label _statusDot;
        private Label _statusLabel;
        private Button _pinBtn;
        private Button _minBtn;
        private Button _maxBtn;
        private Button _closeBtn;

        private Panel _sidebar;
        private TextBox _searchBox;
        private Button _refreshScriptsBtn;
        private ListBox _scriptsList;
        private Button _hwAntiAfkBtn;
        private Button _openScriptsDirBtn;
        private Button _classicFormBtn;

        private Panel _mainArea;
        private FlowLayoutPanel _tabStrip;
        private Button _addTabBtn;
        private Panel _editorHost;
        private RichTextBox _editor;
        private Panel _actionBar;
        private Button _execBtn;
        private Button _attachBtn;
        private Button _loadBtn;
        private Button _saveBtn;
        private Button _copyBtn;
        private Button _clearBtn;
        private Label _metaLabel;

        private Panel _logPanel;
        private RichTextBox _logBox;

        public Form2()
        {
            InitializeComponent();
            DoubleBuffered = true;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = BgRoot;
            ForeColor = TextPrimary;
            Padding = new Padding(1);
            KeyPreview = true;

            BuildModernLayout();
            AddNewTab("Script 1.lua", "-- Hoş geldin! Ctrl+O veya 'Yükle' ile 12 MB+ scriptleri donmadan açabilirsin.\r\n");
            WireEvents();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(BorderSubtle, 1))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            }
        }

        // ==================== UI CONSTRUCTION ====================
        private void BuildModernLayout()
        {
            // 1. Top Bar
            _topBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 46,
                BackColor = BgSurface,
                Padding = new Padding(14, 0, 10, 0)
            };

            _brandBadge = new Label
            {
                Text = "TE",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Accent,
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(28, 24),
                Location = new Point(14, 11)
            };

            _titleLabel = new Label
            {
                Text = "toprak executor",
                Font = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(50, 13)
            };

            _statusPill = new Panel
            {
                Size = new Size(300, 26),
                Location = new Point(185, 10),
                BackColor = BgPanel
            };

            _statusDot = new Label
            {
                Text = "●",
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = StatusRed,
                AutoSize = true,
                Location = new Point(9, 4)
            };

            _statusLabel = new Label
            {
                Text = "Bağlı Değil",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = TextMuted,
                AutoSize = true,
                Location = new Point(26, 5)
            };
            _statusPill.Controls.Add(_statusDot);
            _statusPill.Controls.Add(_statusLabel);

            _closeBtn = MakeTitleButton("✕", StatusRed);
            _maxBtn = MakeTitleButton("□", BgHover);
            _minBtn = MakeTitleButton("—", BgHover);
            _pinBtn = MakeTitleButton("📌", BgHover);
            _pinBtn.Font = new Font("Segoe UI Emoji", 8.5f);

            var winBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                FlowDirection = FlowDirection.RightToLeft,
                Width = 156,
                Padding = new Padding(0, 7, 0, 0),
                BackColor = Color.Transparent
            };
            winBtns.Controls.Add(_closeBtn);
            winBtns.Controls.Add(_maxBtn);
            winBtns.Controls.Add(_minBtn);
            winBtns.Controls.Add(_pinBtn);

            _topBar.Controls.Add(winBtns);
            _topBar.Controls.Add(_statusPill);
            _topBar.Controls.Add(_titleLabel);
            _topBar.Controls.Add(_brandBadge);

            // 2. Left Sidebar (Script Explorer)
            _sidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = 228,
                BackColor = BgSurface,
                Padding = new Padding(10)
            };

            var sideHeader = new Panel { Dock = DockStyle.Top, Height = 28 };
            var sideTitle = new Label
            {
                Text = "SCRIPT GEZGİNİ",
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                ForeColor = TextMuted,
                AutoSize = true,
                Location = new Point(2, 6)
            };
            _refreshScriptsBtn = MakeFlatButton("↻", BgPanel, TextPrimary, 28, 24);
            _refreshScriptsBtn.Dock = DockStyle.Right;
            sideHeader.Controls.Add(sideTitle);
            sideHeader.Controls.Add(_refreshScriptsBtn);

            var searchWrap = new Panel
            {
                Dock = DockStyle.Top,
                Height = 32,
                Padding = new Padding(0, 4, 0, 4)
            };
            _searchBox = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = BgEditor,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9f)
            };
            searchWrap.Controls.Add(_searchBox);

            var sideFooter = new Panel { Dock = DockStyle.Bottom, Height = 108, Padding = new Padding(0, 6, 0, 0) };
            _hwAntiAfkBtn = MakeFlatButton("HW Anti-AFK: Kapalı", BgPanel, TextMuted, 208, 30);
            _hwAntiAfkBtn.Dock = DockStyle.Top;
            var footerSpacer = new Panel { Dock = DockStyle.Top, Height = 4 };
            _openScriptsDirBtn = MakeFlatButton("Scripts Klasörünü Aç", BgPanel, TextPrimary, 208, 30);
            _openScriptsDirBtn.Dock = DockStyle.Top;
            _classicFormBtn = MakeFlatButton("Klasik Menü (Form1)", BgPanel, TextMuted, 208, 30);
            _classicFormBtn.Dock = DockStyle.Bottom;
            sideFooter.Controls.Add(_openScriptsDirBtn);
            sideFooter.Controls.Add(footerSpacer);
            sideFooter.Controls.Add(_hwAntiAfkBtn);
            sideFooter.Controls.Add(_classicFormBtn);

            _scriptsList = new ListBox
            {
                Dock = DockStyle.Fill,
                BackColor = BgEditor,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9f),
                ItemHeight = 24,
                DrawMode = DrawMode.OwnerDrawFixed,
                IntegralHeight = false
            };
            _scriptsList.DrawItem += ScriptsList_DrawItem;

            _sidebar.Controls.Add(_scriptsList);
            _sidebar.Controls.Add(searchWrap);
            _sidebar.Controls.Add(sideHeader);
            _sidebar.Controls.Add(sideFooter);

            // 3. Bottom Log Panel
            _logPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 96,
                BackColor = BgSurface,
                Padding = new Padding(12, 6, 12, 8)
            };
            var logHeader = new Label
            {
                Text = "ETKİNLİK GÜNLÜĞÜ",
                Dock = DockStyle.Top,
                Height = 18,
                Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
                ForeColor = TextMuted
            };
            _logBox = new RichTextBox
            {
                Dock = DockStyle.Fill,
                BackColor = BgEditor,
                ForeColor = TextMuted,
                BorderStyle = BorderStyle.None,
                ReadOnly = true,
                Font = new Font("Consolas", 8.5f),
                WordWrap = false,
                ScrollBars = RichTextBoxScrollBars.Vertical
            };
            _logPanel.Controls.Add(_logBox);
            _logPanel.Controls.Add(logHeader);

            // 4. Main Editor Area
            _mainArea = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = BgRoot,
                Padding = new Padding(10, 8, 10, 6)
            };

            var tabBarHost = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = BgRoot };
            _addTabBtn = MakeFlatButton("+", BgPanel, TextPrimary, 30, 28);
            _addTabBtn.Dock = DockStyle.Right;
            _tabStrip = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = true,
                BackColor = BgRoot,
                Padding = new Padding(0, 2, 0, 0)
            };
            tabBarHost.Controls.Add(_tabStrip);
            tabBarHost.Controls.Add(_addTabBtn);

            _actionBar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 46,
                BackColor = BgRoot,
                Padding = new Padding(0, 8, 0, 0)
            };

            _execBtn = MakeFlatButton("▶  Execute", Accent, Color.White, 118, 34);
            _execBtn.Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold);
            _attachBtn = MakeFlatButton("⚡  Attach", AccentDim, Color.White, 104, 34);
            _loadBtn = MakeFlatButton("Yükle", BgPanel, TextPrimary, 76, 34);
            _saveBtn = MakeFlatButton("Kaydet", BgPanel, TextPrimary, 76, 34);
            _copyBtn = MakeFlatButton("Kopyala", BgPanel, TextPrimary, 78, 34);
            _clearBtn = MakeFlatButton("Temizle", BgPanel, TextMuted, 78, 34);

            var leftBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                Width = 560,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent
            };
            leftBtns.Controls.Add(_execBtn);
            leftBtns.Controls.Add(_attachBtn);
            leftBtns.Controls.Add(_loadBtn);
            leftBtns.Controls.Add(_saveBtn);
            leftBtns.Controls.Add(_copyBtn);
            leftBtns.Controls.Add(_clearBtn);

            _metaLabel = new Label
            {
                Dock = DockStyle.Right,
                Width = 220,
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 8f),
                ForeColor = TextMuted,
                Text = "Hazır"
            };

            _actionBar.Controls.Add(_metaLabel);
            _actionBar.Controls.Add(leftBtns);

            _editorHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = BgEditor,
                Padding = new Padding(8)
            };

            _editor = new RichTextBox
            {
                Dock = DockStyle.Fill,
                BackColor = BgEditor,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 10.5f),
                WordWrap = false,
                AcceptsTab = true,
                AllowDrop = true,
                MaxLength = int.MaxValue,
                DetectUrls = false
            };
            _editorHost.Controls.Add(_editor);

            _mainArea.Controls.Add(_editorHost);
            _mainArea.Controls.Add(_actionBar);
            _mainArea.Controls.Add(tabBarHost);

            // Add top-level docked panels in proper Z-order
            Controls.Add(_mainArea);
            Controls.Add(_sidebar);
            Controls.Add(_logPanel);
            Controls.Add(_topBar);
        }

        private Button MakeFlatButton(string text, Color bg, Color fg, int w, int h)
        {
            var btn = new Button
            {
                Text = text,
                Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = fg,
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 6, 0)
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = BorderSubtle;
            btn.FlatAppearance.MouseOverBackColor = bg == Accent ? AccentHover : BgHover;
            return btn;
        }

        private Button MakeTitleButton(string text, Color hoverBg)
        {
            var btn = new Button
            {
                Text = text,
                Size = new Size(34, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.Transparent,
                ForeColor = TextMuted,
                Font = new Font("Segoe UI", 9.5f),
                Cursor = Cursors.Hand,
                Margin = new Padding(2, 0, 0, 0)
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = hoverBg;
            btn.MouseEnter += (s, e) => btn.ForeColor = Color.White;
            btn.MouseLeave += (s, e) => btn.ForeColor = TextMuted;
            return btn;
        }

        // ==================== EVENTS ====================
        private void WireEvents()
        {
            MouseDownDrag(_topBar);
            MouseDownDrag(_titleLabel);
            MouseDownDrag(_brandBadge);
            MouseDownDrag(_statusPill);

            _closeBtn.Click += (s, e) => Close();
            _minBtn.Click += (s, e) => WindowState = FormWindowState.Minimized;
            _maxBtn.Click += (s, e) => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            _pinBtn.Click += (s, e) =>
            {
                TopMost = !TopMost;
                _pinBtn.BackColor = TopMost ? AccentDim : Color.Transparent;
                Log(TopMost ? "Pencere üstte sabitlendi." : "Üstte sabitleme kapatıldı.");
            };

            _addTabBtn.Click += (s, e) =>
            {
                _tabCounter++;
                AddNewTab($"Script {_tabCounter}.lua", string.Empty);
            };

            _execBtn.Click += async (s, e) => await ExecuteActiveTabAsync();
            _attachBtn.Click += async (s, e) => await AttachAsync();
            _loadBtn.Click += async (s, e) => await OpenFileIntoActiveTabAsync();
            _saveBtn.Click += (s, e) => SaveActiveTabToFile();
            _copyBtn.Click += (s, e) => CopyActiveTab();
            _clearBtn.Click += (s, e) => ClearActiveTab();

            _refreshScriptsBtn.Click += (s, e) => RefreshScriptsList();
            _searchBox.TextChanged += (s, e) => RefreshScriptsList();
            _scriptsList.DoubleClick += async (s, e) => await LoadSelectedScriptFromListAsync();
            _hwAntiAfkBtn.Click += async (s, e) => await ToggleHwAntiAfkAsync();
            _openScriptsDirBtn.Click += (s, e) =>
            {
                string dir = OrionBridge.GetDefaultScriptsDirectory();
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", dir);
            };
            _classicFormBtn.Click += (s, e) =>
            {
                var classic = new Form1();
                classic.Show();
            };

            _editor.TextChanged += Editor_TextChanged;
            _editor.DragEnter += Editor_DragEnter;
            _editor.DragDrop += Editor_DragDrop;
            KeyDown += Form2_KeyDown;

            Load += async (s, e) =>
            {
                RefreshScriptsList();
                _statusTimer.Interval = 2000;
                _statusTimer.Tick += async (ts, te) => await PollStatusAsync();
                _statusTimer.Start();
                await ConnectRp2040Async();
                await PollStatusAsync();
            };

            FormClosed += (s, e) =>
            {
                _statusTimer.Stop();
                _statusTimer.Dispose();
                _rp2040.Dispose();
                _bridge.Dispose();
            };
        }

        private void MouseDownDrag(Control ctrl)
        {
            ctrl.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    ReleaseCapture();
                    SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
                }
            };
        }

        // ==================== TABS & LARGE SCRIPT SUPPORT ====================
        private EditorTab ActiveTab => (_activeTabIndex >= 0 && _activeTabIndex < _tabs.Count) ? _tabs[_activeTabIndex] : null;

        private void AddNewTab(string title, string initialText)
        {
            SaveCurrentEditorToModel();
            var tab = new EditorTab { Title = title, Text = initialText ?? string.Empty };
            _tabs.Add(tab);
            _activeTabIndex = _tabs.Count - 1;
            RenderTabStrip();
            LoadModelIntoEditor(tab);
        }

        private void SwitchToTab(int idx)
        {
            if (idx < 0 || idx >= _tabs.Count || idx == _activeTabIndex)
                return;
            SaveCurrentEditorToModel();
            _activeTabIndex = idx;
            RenderTabStrip();
            LoadModelIntoEditor(_tabs[idx]);
        }

        private void CloseTab(int idx)
        {
            if (_tabs.Count <= 1)
            {
                ClearActiveTab();
                return;
            }
            _tabs.RemoveAt(idx);
            if (_activeTabIndex >= _tabs.Count)
                _activeTabIndex = _tabs.Count - 1;
            RenderTabStrip();
            LoadModelIntoEditor(_tabs[_activeTabIndex]);
        }

        private void SaveCurrentEditorToModel()
        {
            if (ActiveTab != null && ActiveTab.LargeBuffer == null)
                ActiveTab.Text = _editor.Text;
        }

        private void LoadModelIntoEditor(EditorTab tab)
        {
            _suppressTextChanged = true;
            try
            {
                if (tab.LargeBuffer != null)
                {
                    int previewLen = Math.Min(4096, tab.LargeBuffer.Length);
                    string preview = tab.LargeBuffer.Substring(0, previewLen);
                    _editor.Text =
                        $"-- [Büyük Dosya Bellekte: {tab.Title} | {tab.LargeBuffer.Length:N0} karakter]\r\n" +
                        "-- Arayüz donmasını önlemek için önizleme gösteriliyor; 'Execute' basınca TAMAMI çalıştırılır.\r\n\r\n" +
                        preview + "\r\n\r\n-- ... (devamı bellekte hazır)";
                }
                else
                {
                    _editor.Text = tab.Text ?? string.Empty;
                }
            }
            finally
            {
                _suppressTextChanged = false;
            }
            UpdateMetaLabel();
        }

        private void RenderTabStrip()
        {
            _tabStrip.SuspendLayout();
            _tabStrip.Controls.Clear();
            for (int i = 0; i < _tabs.Count; i++)
            {
                int idx = i;
                bool active = idx == _activeTabIndex;
                var pill = new Panel
                {
                    Height = 28,
                    Width = 148,
                    BackColor = active ? BgPanel : BgSurface,
                    Margin = new Padding(0, 0, 4, 0),
                    Cursor = Cursors.Hand
                };
                if (active)
                {
                    var accentLine = new Panel { Dock = DockStyle.Top, Height = 2, BackColor = Accent };
                    pill.Controls.Add(accentLine);
                }
                var lbl = new Label
                {
                    Text = _tabs[idx].Title,
                    AutoEllipsis = true,
                    Location = new Point(8, 6),
                    Size = new Size(112, 18),
                    Font = new Font("Segoe UI", 8.5f, active ? FontStyle.Bold : FontStyle.Regular),
                    ForeColor = active ? TextPrimary : TextMuted,
                    Cursor = Cursors.Hand
                };
                var close = new Label
                {
                    Text = "×",
                    Location = new Point(124, 5),
                    Size = new Size(18, 18),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Font = new Font("Segoe UI", 9.5f),
                    ForeColor = TextMuted,
                    Cursor = Cursors.Hand
                };
                lbl.Click += (s, e) => SwitchToTab(idx);
                pill.Click += (s, e) => SwitchToTab(idx);
                close.Click += (s, e) => CloseTab(idx);
                close.MouseEnter += (s, e) => close.ForeColor = StatusRed;
                close.MouseLeave += (s, e) => close.ForeColor = TextMuted;

                pill.Controls.Add(lbl);
                pill.Controls.Add(close);
                _tabStrip.Controls.Add(pill);
            }
            _tabStrip.ResumeLayout();
        }

        private void Editor_TextChanged(object sender, EventArgs e)
        {
            if (_suppressTextChanged || ActiveTab == null)
                return;
            ActiveTab.LargeBuffer = null;
            ActiveTab.Text = _editor.Text;
            UpdateMetaLabel();
        }

        private void UpdateMetaLabel()
        {
            if (ActiveTab == null) return;
            int len = ActiveTab.LargeBuffer != null ? ActiveTab.LargeBuffer.Length : _editor.TextLength;
            string sizeStr = len >= 1024 * 1024
                ? $"{len / (1024.0 * 1024.0):0.00} MB"
                : len >= 1024
                    ? $"{len / 1024.0:0.0} KB"
                    : $"{len} B";
            _metaLabel.Text = $"{sizeStr} • {(ActiveTab.LargeBuffer != null ? "Bellek Modu" : "Editör")}";
        }

        // ==================== FILE & BRIDGE ACTIONS ====================
        private async Task ConnectRp2040Async()
        {
            string port = await _rp2040.AutoConnectAsync();
            if (port != null)
            {
                _rp2040.SetState(_bridge.CurrentSession != null ? "CONNECTED" : "IDLE");
                Log($"RP2040-Zero bağlandı ({port}).");
            }
        }

        private async Task ToggleHwAntiAfkAsync()
        {
            if (!_rp2040.IsConnected)
            {
                string port = await _rp2040.AutoConnectAsync();
                if (port == null)
                {
                    Log("RP2040-Zero bulunamadı (COM portu algılanmadı).");
                    return;
                }
                Log($"RP2040-Zero bağlandı ({port}).");
            }

            _hwAntiAfk = !_hwAntiAfk;
            _rp2040.SendCommand(_hwAntiAfk ? "ANTIAFK:1" : "ANTIAFK:0");
            _hwAntiAfkBtn.Text = _hwAntiAfk ? "HW Anti-AFK: Açık" : "HW Anti-AFK: Kapalı";
            _hwAntiAfkBtn.ForeColor = _hwAntiAfk ? StatusGreen : TextMuted;
            _hwAntiAfkBtn.BackColor = _hwAntiAfk ? AccentDim : BgPanel;
            Log(_hwAntiAfk ? "RP2040 donanımsal Anti-AFK aktif." : "RP2040 donanımsal Anti-AFK kapatıldı.");
        }

        private async Task AttachAsync()
        {
            if (_busyAttach) return;
            _busyAttach = true;
            _attachBtn.Enabled = false;
            _statusDot.ForeColor = StatusAmber;
            _statusLabel.Text = "Bağlanıyor...";
            _rp2040.SetState("BUSY");
            Log("Orion köprüsüne bağlanılıyor...");
            try
            {
                BridgeOperationResult res = await _bridge.AttachAsync();
                UpdateStatusUi(_bridge.CurrentSession);
                Log(res.Message);
                if (!res.Success)
                    MessageBox.Show(this, res.Message, "toprak executor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _busyAttach = false;
                if (!IsDisposed) _attachBtn.Enabled = true;
            }
        }

        private async Task ExecuteActiveTabAsync()
        {
            if (_busyExec || ActiveTab == null) return;
            string script = ActiveTab.LargeBuffer ?? _editor.Text;
            if (string.IsNullOrWhiteSpace(script))
            {
                Log("Çalıştırılacak kod boş.");
                return;
            }

            _busyExec = true;
            _execBtn.Enabled = false;
            try
            {
                BridgeOperationResult res = await _bridge.ExecuteScriptAsync(script, mode: "all");
                UpdateStatusUi(_bridge.CurrentSession);
                if (res.Success)
                    _rp2040.FlashExec(_bridge.CurrentSession != null ? "CONNECTED" : "IDLE");
                Log(res.Message);
                if (!res.Success)
                    MessageBox.Show(this, res.Message, "toprak executor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _busyExec = false;
                if (!IsDisposed) _execBtn.Enabled = true;
            }
        }

        private async Task OpenFileIntoActiveTabAsync()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Script Aç (Ctrl+O)";
                dlg.InitialDirectory = OrionBridge.GetDefaultScriptsDirectory();
                dlg.Filter = "Script Dosyaları (*.lua;*.luau;*.txt)|*.lua;*.luau;*.txt|Tüm Dosyalar (*.*)|*.*";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    await LoadFilePathIntoTabAsync(dlg.FileName);
            }
        }

        private async Task LoadFilePathIntoTabAsync(string path)
        {
            try
            {
                string text = await Task.Run(() => File.ReadAllText(path, Encoding.UTF8));
                if (IsDisposed || ActiveTab == null) return;
                ActiveTab.Title = Path.GetFileName(path);
                ActiveTab.FilePath = path;
                if (text.Length > LargeScriptThresholdBytes)
                {
                    ActiveTab.LargeBuffer = text;
                    ActiveTab.Text = string.Empty;
                }
                else
                {
                    ActiveTab.LargeBuffer = null;
                    ActiveTab.Text = text;
                }
                RenderTabStrip();
                LoadModelIntoEditor(ActiveTab);
                Log($"Yüklendi: {ActiveTab.Title} ({text.Length:N0} karakter)");
            }
            catch (Exception ex)
            {
                Log("Dosya okunamadı: " + ex.Message);
            }
        }

        private void SaveActiveTabToFile()
        {
            if (ActiveTab == null) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "Script Kaydet";
                dlg.InitialDirectory = OrionBridge.GetDefaultScriptsDirectory();
                dlg.Filter = "Lua Script (*.lua;*.luau)|*.lua;*.luau|Metin Dosyası (*.txt)|*.txt|Tüm Dosyalar (*.*)|*.*";
                dlg.DefaultExt = "lua";
                dlg.FileName = ActiveTab.Title;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        File.WriteAllText(dlg.FileName, ActiveTab.LargeBuffer ?? _editor.Text, Utf8NoBom);
                        ActiveTab.Title = Path.GetFileName(dlg.FileName);
                        RenderTabStrip();
                        Log("Kaydedildi: " + ActiveTab.Title);
                    }
                    catch (Exception ex)
                    {
                        Log("Kaydedilemedi: " + ex.Message);
                    }
                }
            }
        }

        private void CopyActiveTab()
        {
            string text = _editor.SelectionLength > 0 ? _editor.SelectedText : (ActiveTab?.LargeBuffer ?? _editor.Text);
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
                Log("Panoya kopyalandı.");
            }
            catch (Exception ex)
            {
                Log("Kopyalanamadı: " + ex.Message);
            }
        }

        private void ClearActiveTab()
        {
            if (ActiveTab == null) return;
            ActiveTab.LargeBuffer = null;
            ActiveTab.Text = string.Empty;
            _suppressTextChanged = true;
            _editor.Clear();
            _suppressTextChanged = false;
            UpdateMetaLabel();
        }

        // ==================== SIDEBAR SCRIPTS ====================
        private void RefreshScriptsList()
        {
            string filter = _searchBox.Text?.Trim() ?? string.Empty;
            string dir = OrionBridge.GetDefaultScriptsDirectory();
            _scriptsList.Items.Clear();
            if (!Directory.Exists(dir)) return;

            var files = Directory.GetFiles(dir)
                .Where(f => f.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
                         || f.EndsWith(".luau", StringComparison.OrdinalIgnoreCase)
                         || f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileName)
                .Where(n => string.IsNullOrEmpty(filter) || n.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

            foreach (string name in files)
                _scriptsList.Items.Add(name);
        }

        private async Task LoadSelectedScriptFromListAsync()
        {
            if (_scriptsList.SelectedItem == null) return;
            string path = Path.Combine(OrionBridge.GetDefaultScriptsDirectory(), _scriptsList.SelectedItem.ToString());
            if (File.Exists(path))
                await LoadFilePathIntoTabAsync(path);
        }

        private void ScriptsList_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using (var bg = new SolidBrush(selected ? AccentDim : BgEditor))
                e.Graphics.FillRectangle(bg, e.Bounds);

            string text = _scriptsList.Items[e.Index].ToString();
            TextRenderer.DrawText(
                e.Graphics,
                text,
                e.Font,
                new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 3, e.Bounds.Width - 12, e.Bounds.Height),
                selected ? Color.White : TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        // ==================== STATUS & LOGGING ====================
        private async Task PollStatusAsync()
        {
            if (_pollingStatus || _busyAttach) return;
            _pollingStatus = true;
            try
            {
                BridgeSessionInfo session = await _bridge.RefreshStatusAsync();
                if (!IsDisposed) UpdateStatusUi(session);
            }
            finally
            {
                _pollingStatus = false;
            }
        }

        private void UpdateStatusUi(BridgeSessionInfo session)
        {
            if (session == null)
            {
                _statusDot.ForeColor = StatusRed;
                _statusLabel.Text = "Bağlı Değil";
                _statusLabel.ForeColor = TextMuted;
                _rp2040.SetState("IDLE");
                return;
            }

            _statusDot.ForeColor = StatusGreen;
            _statusLabel.ForeColor = TextPrimary;
            _rp2040.SetState("CONNECTED");
            if (session.UsingLegacyTcpOnly)
            {
                _statusLabel.Text = $"Bağlı • TCP:{session.Port} (PID:{session.Pid})";
            }
            else
            {
                string user = string.IsNullOrWhiteSpace(session.Username) ? "Menüde" : "@" + session.Username;
                _statusLabel.Text = $"Bağlı • {user} (PID:{session.Pid})";
            }
        }

        private void Log(string message)
        {
            if (_logBox.IsDisposed) return;
            if (_logBox.Lines.Length > 200)
                _logBox.Clear();
            _logBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\r\n");
            _logBox.ScrollToCaret();
        }

        private async void Form2_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.S)
            {
                e.SuppressKeyPress = true;
                SaveActiveTabToFile();
            }
            else if (e.Control && e.KeyCode == Keys.O)
            {
                e.SuppressKeyPress = true;
                await OpenFileIntoActiveTabAsync();
            }
            else if (e.KeyCode == Keys.F5 || (e.Control && e.KeyCode == Keys.Return))
            {
                e.SuppressKeyPress = true;
                await ExecuteActiveTabAsync();
            }
        }

        private void Editor_DragEnter(object sender, DragEventArgs e)
        {
            e.Effect = (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        private async void Editor_DragDrop(object sender, DragEventArgs e)
        {
            string[] files = e.Data?.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0 && File.Exists(files[0]))
                await LoadFilePathIntoTabAsync(files[0]);
        }
    }
}
