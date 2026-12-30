// D:\toprak executor\Form1.cs
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace toprak_executor
{
    public partial class Form1 : Form
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private readonly OrionBridge _bridge = new OrionBridge();
        private readonly Timer _statusTimer = new Timer();
        private bool _busyAttach;
        private bool _busyExec;
        private bool _pollingStatus;
        private string _pendingLargeScript;
        private bool _suppressTextChanged;
        private const int LargeScriptThresholdBytes = 65536;

        public Form1()
        {
            InitializeComponent();
            WireBridgeEvents();
        }

        private void WireBridgeEvents()
        {
            // Form1.Designer.cs üzerindeki mevcut kontrollere hiçbir görsel müdahale yapmadan olayları bağla
            this.KeyPreview = true;
            this.KeyDown += Form1_KeyDown;
            this.Load += Form1_Load;
            this.FormClosed += Form1_FormClosed;

            // button1: "attach"
            this.button1.Click += ButtonAttach_Click;
            // button2: "temizle"
            this.button2.Click += ButtonClear_Click;
            // button3: "kopyala"
            this.button3.Click += ButtonCopy_Click;
            // button4: "kaydet"
            this.button4.Click += ButtonSave_Click;
            // button5: "execute"
            this.button5.Click += ButtonExecute_Click;
            // button6: "yükle"
            this.button6.Click += ButtonLoad_Click;

            // Sürükle-bırak (.lua / .luau / .txt) desteği — görsel düzeni değiştirmez
            this.richTextBox1.WordWrap = false;
            this.richTextBox1.MaxLength = int.MaxValue;
            this.richTextBox1.AllowDrop = true;
            this.richTextBox1.AcceptsTab = true;
            this.richTextBox1.TextChanged += RichTextBox1_TextChanged;
            this.richTextBox1.DragEnter += RichTextBox1_DragEnter;
            this.richTextBox1.DragDrop += RichTextBox1_DragDrop;

            _statusTimer.Interval = 2000;
            _statusTimer.Tick += StatusTimer_Tick;
        }

        private async void Form1_Load(object sender, EventArgs e)
        {
            UpdateWindowTitle(null);
            _statusTimer.Start();
            await PollBridgeStatusAsync();
        }

        private void Form1_FormClosed(object sender, FormClosedEventArgs e)
        {
            _statusTimer.Stop();
            _statusTimer.Dispose();
            _bridge.Dispose();
        }

        private async void StatusTimer_Tick(object sender, EventArgs e)
        {
            await PollBridgeStatusAsync();
        }

        private async Task PollBridgeStatusAsync()
        {
            if (_pollingStatus || _busyAttach)
                return;

            _pollingStatus = true;
            try
            {
                BridgeSessionInfo session = await _bridge.RefreshStatusAsync();
                if (!this.IsDisposed)
                    UpdateWindowTitle(session);
            }
            finally
            {
                _pollingStatus = false;
            }
        }

        private void UpdateWindowTitle(BridgeSessionInfo session)
        {
            if (session == null)
            {
                this.Text = "toprak executor — Bağlı Değil";
                return;
            }

            if (session.UsingLegacyTcpOnly)
            {
                this.Text = $"toprak executor — Bağlı (TCP:{session.Port}, PID:{session.Pid})";
                return;
            }

            string user = string.IsNullOrWhiteSpace(session.Username) ? "Menüde" : "@" + session.Username;
            this.Text = $"toprak executor — Bağlı (PID:{session.Pid} • {user} • v{session.Version})";
        }

        private async void ButtonAttach_Click(object sender, EventArgs e)
        {
            if (_busyAttach)
                return;

            _busyAttach = true;
            this.button1.Enabled = false;
            try
            {
                this.Text = "toprak executor — Bağlanıyor...";
                BridgeOperationResult res = await _bridge.AttachAsync();
                UpdateWindowTitle(_bridge.CurrentSession);

                MessageBox.Show(
                    this,
                    res.Message,
                    "toprak executor",
                    MessageBoxButtons.OK,
                    res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            finally
            {
                if (!this.IsDisposed)
                    this.button1.Enabled = true;
                _busyAttach = false;
            }
        }

        private void ButtonClear_Click(object sender, EventArgs e)
        {
            _pendingLargeScript = null;
            this.richTextBox1.Clear();
            this.richTextBox1.Focus();
        }

        private void RichTextBox1_TextChanged(object sender, EventArgs e)
        {
            if (_suppressTextChanged)
                return;
            _pendingLargeScript = null;
        }

        private void LoadScriptTextFast(string content, string sourceName = null)
        {
            if (content == null)
                content = string.Empty;

            _suppressTextChanged = true;
            try
            {
                if (content.Length > LargeScriptThresholdBytes)
                {
                    _pendingLargeScript = content;
                    int previewLen = Math.Min(4096, content.Length);
                    string preview = content.Substring(0, previewLen);
                    string nameLabel = string.IsNullOrEmpty(sourceName) ? "Script" : Path.GetFileName(sourceName);
                    this.richTextBox1.Text =
                        $"-- [Büyük Dosya Bellekte: {nameLabel} | {content.Length:N0} karakter]\r\n" +
                        "-- Editör donmasını önlemek için sadece önizleme gösteriliyor; 'execute' tuşuna basınca TAMAMI çalıştırılır.\r\n\r\n" +
                        preview + "\r\n\r\n-- ... (devamı bellekte hazır)";
                }
                else
                {
                    _pendingLargeScript = null;
                    this.richTextBox1.Text = content;
                }
            }
            finally
            {
                _suppressTextChanged = false;
            }
        }

        private void ButtonCopy_Click(object sender, EventArgs e)
        {
            string textToCopy = this.richTextBox1.SelectionLength > 0
                ? this.richTextBox1.SelectedText
                : this.richTextBox1.Text;

            if (string.IsNullOrEmpty(textToCopy))
                return;

            try
            {
                Clipboard.SetText(textToCopy);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Panoya kopyalanamadı: " + ex.Message, "toprak executor", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ButtonSave_Click(object sender, EventArgs e)
        {
            SaveEditorToFile();
        }

        private async void ButtonLoad_Click(object sender, EventArgs e)
        {
            await OpenFileIntoEditorAsync();
        }

        private async void ButtonExecute_Click(object sender, EventArgs e)
        {
            await ExecuteCurrentScriptAsync();
        }

        private async Task ExecuteCurrentScriptAsync()
        {
            if (_busyExec)
                return;

            string script = _pendingLargeScript ?? this.richTextBox1.Text;
            if (string.IsNullOrWhiteSpace(script))
                return;

            _busyExec = true;
            this.button5.Enabled = false;
            try
            {
                BridgeOperationResult res = await _bridge.ExecuteScriptAsync(script, mode: "all");
                UpdateWindowTitle(_bridge.CurrentSession);

                if (!res.Success)
                {
                    MessageBox.Show(
                        this,
                        res.Message,
                        "toprak executor",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            finally
            {
                if (!this.IsDisposed)
                    this.button5.Enabled = true;
                _busyExec = false;
            }
        }

        private void SaveEditorToFile()
        {
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "Script Kaydet";
                dlg.InitialDirectory = OrionBridge.GetDefaultScriptsDirectory();
                dlg.Filter = "Lua Script (*.lua;*.luau)|*.lua;*.luau|Metin Dosyası (*.txt)|*.txt|Tüm Dosyalar (*.*)|*.*";
                dlg.DefaultExt = "lua";
                dlg.FileName = "script.lua";

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        File.WriteAllText(dlg.FileName, _pendingLargeScript ?? this.richTextBox1.Text, Utf8NoBom);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "Dosya kaydedilemedi: " + ex.Message, "toprak executor", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private async Task OpenFileIntoEditorAsync()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Script Aç (Ctrl+O)";
                dlg.InitialDirectory = OrionBridge.GetDefaultScriptsDirectory();
                dlg.Filter = "Script Dosyaları (*.lua;*.luau;*.txt)|*.lua;*.luau;*.txt|Tüm Dosyalar (*.*)|*.*";

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        string path = dlg.FileName;
                        string text = await Task.Run(() => File.ReadAllText(path, Encoding.UTF8));
                        if (!this.IsDisposed)
                            LoadScriptTextFast(text, path);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "Dosya okunamadı: " + ex.Message, "toprak executor", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private async void Form1_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.S)
            {
                e.SuppressKeyPress = true;
                SaveEditorToFile();
            }
            else if (e.Control && e.KeyCode == Keys.O)
            {
                e.SuppressKeyPress = true;
                await OpenFileIntoEditorAsync();
            }
            else if (e.KeyCode == Keys.F5 || (e.Control && e.KeyCode == Keys.Return))
            {
                e.SuppressKeyPress = true;
                await ExecuteCurrentScriptAsync();
            }
        }

        private void RichTextBox1_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Copy;
            else
                e.Effect = DragDropEffects.None;
        }

        private async void RichTextBox1_DragDrop(object sender, DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
                return;

            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0 || !File.Exists(files[0]))
                return;

            try
            {
                string path = files[0];
                string text = await Task.Run(() => File.ReadAllText(path, Encoding.UTF8));
                if (!this.IsDisposed)
                    LoadScriptTextFast(text, path);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Dosya yüklenemedi: " + ex.Message, "toprak executor", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
