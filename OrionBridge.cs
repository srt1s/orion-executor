// OrionBridge.cs
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace toprak_executor
{
    public sealed class BridgeSessionInfo
    {
        public int Pid { get; set; }
        public int Port { get; set; }
        public string Token { get; set; }
        public string Version { get; set; }
        public string Username { get; set; }
        public long PlaceId { get; set; }
        public bool EmulatorAttached { get; set; }
        public bool UsingLegacyTcpOnly { get; set; }
    }

    public sealed class BridgeOperationResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public BridgeSessionInfo Session { get; set; }

        public static BridgeOperationResult Ok(string message, BridgeSessionInfo session = null)
        {
            return new BridgeOperationResult { Success = true, Message = message, Session = session };
        }

        public static BridgeOperationResult Fail(string message)
        {
            return new BridgeOperationResult { Success = false, Message = message };
        }
    }

    /// <summary>
    /// Orion Module v1.6.5 tam köprü istemcisi:
    /// 1) HTTP Bridge (127.0.0.1:6970..6984, %LOCALAPPDATA%\Orion\bridge-&lt;pid&gt;.json, Bearer token)
    /// 2) TCP Script Kanalı (127.0.0.1:6969, %LOCALAPPDATA%\Orion\port.token, uint32 BE frame)
    /// 3) Harici x64 DLL yükleyici yedeği (external-&lt;pid&gt;.flag + LoadLibraryW + orion_emu_attach)
    /// </summary>
    public sealed class OrionBridge : IDisposable
    {
        private const string RobloxProcessName = "RobloxPlayerBeta";
        private const string AttachExportName = "orion_emu_attach";
        private const int LegacyTcpPort = 6969;
        private const int MaxScriptBytes = 64 * 1024 * 1024;

        private readonly HttpClient _http;
        private readonly JavaScriptSerializer _json;
        private readonly object _sync = new object();
        private BridgeSessionInfo _currentSession;

        public OrionBridge()
        {
            _http = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
            _json = new JavaScriptSerializer
            {
                MaxJsonLength = 112 * 1024 * 1024
            };
        }

        public BridgeSessionInfo CurrentSession
        {
            get
            {
                lock (_sync)
                {
                    return _currentSession;
                }
            }
            private set
            {
                lock (_sync)
                {
                    _currentSession = value;
                }
            }
        }

        public bool IsConnected => CurrentSession != null;

        public static string OrionLocalAppDataDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Orion");

        public static string OrionRoamingAppDataDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Orion");

        public static string GetDefaultScriptsDirectory()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates =
            {
                Path.Combine(baseDir, "Scripts"),
                Path.Combine(baseDir, "Orion", "Scripts"),
                Path.GetFullPath(Path.Combine(baseDir, @"..\Orion\Scripts")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\Scripts")),
                Path.Combine(local, "Fishstrap", "Versions", "Orion", "Scripts"),
                Path.Combine(local, "Bloxstrap", "Versions", "Orion", "Scripts"),
                Path.Combine(local, "ExploitStrap", "Versions", "Orion", "Scripts"),
                Path.Combine(local, "Roblox", "Versions", "Orion", "Scripts")
            };

            foreach (string dir in candidates)
            {
                if (Directory.Exists(dir))
                    return dir;
            }

            string fallback = Path.Combine(baseDir, "Scripts");
            try
            {
                Directory.CreateDirectory(fallback);
            }
            catch
            {
            }
            return fallback;
        }

        public static string ResolveModuleDllPath()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "Module.dll"),
                Path.Combine(Environment.CurrentDirectory, "Module.dll"),
                Path.GetFullPath(Path.Combine(baseDir, @"..\Module.dll")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\Module.dll"))
            };

            foreach (string path in candidates)
            {
                if (File.Exists(path))
                    return path;
            }
            return null;
        }

        /// <summary>
        /// Arka plan durum yoklaması: bağlı oturum hâlâ ayakta mı kontrol eder veya
        /// zaten yüklenmiş yeni bir Orion modülü varsa sessizce keşfeder.
        /// </summary>
        public async Task<BridgeSessionInfo> RefreshStatusAsync()
        {
            BridgeSessionInfo active = CurrentSession;
            if (active != null && !active.UsingLegacyTcpOnly)
            {
                if (IsProcessAlive(active.Pid))
                {
                    BridgeSessionInfo refreshed = await ProbeBridgeEndpointAsync(active.Pid, active.Port, active.Token, enableExternalMode: false).ConfigureAwait(false);
                    if (refreshed != null)
                    {
                        CurrentSession = refreshed;
                        return refreshed;
                    }
                }
            }

            BridgeSessionInfo discovered = await DiscoverActiveBridgeAsync(enableExternalMode: true).ConfigureAwait(false);
            if (discovered != null)
            {
                CurrentSession = discovered;
                return discovered;
            }

            if (CanConnectLegacyPort(out int legacyPid))
            {
                var legacy = new BridgeSessionInfo
                {
                    Pid = legacyPid,
                    Port = LegacyTcpPort,
                    Version = "1.6.5",
                    UsingLegacyTcpOnly = true
                };
                CurrentSession = legacy;
                return legacy;
            }

            CurrentSession = null;
            return null;
        }

        /// <summary>
        /// Attach akışı:
        /// 1) Halihazırda çalışan Orion HTTP Bridge veya TCP :6969 varsa anında bağlanır.
        /// 2) Açık RobloxPlayerBeta.exe varsa ama modül henüz yüklenmemişse external-&lt;pid&gt;.flag
        ///    bırakıp Module.dll yüklemeyi + orion_emu_attach başlatmayı dener ve köprüyü bekler.
        /// </summary>
        public async Task<BridgeOperationResult> AttachAsync()
        {
            BridgeSessionInfo existing = await DiscoverActiveBridgeAsync(enableExternalMode: true).ConfigureAwait(false);
            if (existing != null)
            {
                CurrentSession = existing;
                string userLabel = string.IsNullOrWhiteSpace(existing.Username) ? "Oyun bekleniyor" : "@" + existing.Username;
                return BridgeOperationResult.Ok(
                    $"Orion köprüsüne bağlanıldı (PID: {existing.Pid}, Port: {existing.Port}, {userLabel}).",
                    existing);
            }

            if (CanConnectLegacyPort(out int legacyPid))
            {
                var legacy = new BridgeSessionInfo
                {
                    Pid = legacyPid,
                    Port = LegacyTcpPort,
                    Version = "1.6.5",
                    UsingLegacyTcpOnly = true
                };
                CurrentSession = legacy;
                return BridgeOperationResult.Ok($"Orion TCP kanalına bağlanıldı (127.0.0.1:{LegacyTcpPort}).", legacy);
            }

            Process[] robloxProcs = Process.GetProcessesByName(RobloxProcessName);
            if (robloxProcs == null || robloxProcs.Length == 0)
            {
                CurrentSession = null;
                return BridgeOperationResult.Fail("Açık Roblox (RobloxPlayerBeta.exe) bulunamadı. Önce oyunu başlatın.");
            }

            string dllPath = ResolveModuleDllPath();
            if (string.IsNullOrEmpty(dllPath) || !File.Exists(dllPath))
            {
                return BridgeOperationResult.Fail("Module.dll bulunamadı. Lütfen Module.dll dosyasının uygulama klasöründe olduğundan emin olun.");
            }

            if (!Environment.Is64BitProcess)
            {
                return BridgeOperationResult.Fail("Executor 32-bit modda çalışıyor; x64 Roblox için 64-bit çalışma gerekiyor.");
            }

            Process target = SelectPrimaryRobloxProcess(robloxProcs);
            int targetPid = target.Id;

            WriteExternalUiMarker(targetPid);

            string injectError;
            bool injected = await Task.Run(() => TryInjectAndAttachModule(targetPid, dllPath, out injectError)).ConfigureAwait(false);
            if (!injected)
            {
                return BridgeOperationResult.Fail(
                    $"Roblox bulundu (PID: {targetPid}) fakat doğrudan DLL enjeksiyonu engellendi.\n" +
                    "Not: Hyperion korumalı istemcide Module.dll'in Orion Emulator (RobloxPlayerBeta.dll) ile yüklenmesi gerekir.");
            }

            // Modül yüklendiyse bridge-<pid>.json veya port.token oluşmasını 6 saniyeye kadar bekle
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 6000)
            {
                BridgeSessionInfo session = await DiscoverActiveBridgeAsync(enableExternalMode: true).ConfigureAwait(false);
                if (session != null)
                {
                    CurrentSession = session;
                    return BridgeOperationResult.Ok(
                        $"Module.dll yüklendi ve köprü kuruldu (PID: {session.Pid}, Port: {session.Port}).",
                        session);
                }

                if (CanConnectLegacyPort(out int lPid))
                {
                    var legacy = new BridgeSessionInfo
                    {
                        Pid = lPid > 0 ? lPid : targetPid,
                        Port = LegacyTcpPort,
                        Version = "1.6.5",
                        UsingLegacyTcpOnly = true
                    };
                    CurrentSession = legacy;
                    return BridgeOperationResult.Ok($"Module.dll yüklendi ve TCP kanalına bağlanıldı (PID: {legacy.Pid}).", legacy);
                }

                await Task.Delay(250).ConfigureAwait(false);
            }

            return BridgeOperationResult.Fail("Module.dll hedef sürece gönderildi ancak 6 saniye içinde Orion köprüsü yanıt vermedi.");
        }

        /// <summary>
        /// Luau kodunu bağlı Orion modülüne gönderir (önce HTTP Bridge dispatch.exec, yedek olarak TCP 127.0.0.1:6969).
        /// </summary>
        public async Task<BridgeOperationResult> ExecuteScriptAsync(string script, string mode = "all")
        {
            if (string.IsNullOrWhiteSpace(script))
                return BridgeOperationResult.Fail("Çalıştırılacak script boş.");

            byte[] utf8 = Encoding.UTF8.GetBytes(script);
            if (utf8.Length > MaxScriptBytes)
                return BridgeOperationResult.Fail("Script boyutu 64 MB sınırını aşıyor.");

            BridgeSessionInfo session = CurrentSession ?? await RefreshStatusAsync().ConfigureAwait(false);
            if (session == null)
                return BridgeOperationResult.Fail("Orion bağlı değil. Önce 'attach' butonuna basın.");

            // 1) HTTP Bridge üzerinden gönder (çoklu istemci / dispatch desteği)
            if (!session.UsingLegacyTcpOnly && session.Port > 0 && !string.IsNullOrEmpty(session.Token))
            {
                var parameters = new Dictionary<string, object>
                {
                    { "code", script },
                    { "mode", string.IsNullOrEmpty(mode) ? "all" : mode }
                };

                Dictionary<string, object> resp = await CallBridgeRawAsync(session.Port, session.Token, "dispatch.exec", parameters).ConfigureAwait(false);
                if (resp != null && GetBool(resp, "ok"))
                {
                    var resultObj = GetDict(resp, "result");
                    long batchId = resultObj != null ? GetLong(resultObj, "batchId") : 0;
                    if (batchId > 0)
                        return BridgeOperationResult.Ok($"Script çalıştırıldı (Batch #{batchId}).", session);
                }
            }

            // 2) Yedek: Doğrudan TCP 127.0.0.1:6969 + %LOCALAPPDATA%\Orion\port.token protokolü
            string tcpErr = await SendViaLegacyTcpAsync(utf8).ConfigureAwait(false);
            if (tcpErr == null)
                return BridgeOperationResult.Ok("Script TCP köprüsü üzerinden çalıştırıldı.", session);

            // Bağlantı düşmüş olabilir: oturumu yeniden yokla
            CurrentSession = null;
            return BridgeOperationResult.Fail("Script gönderilemedi: " + tcpErr);
        }

        /// <summary>
        /// İleride menüye eklenecek tüm özellikler için genel Orion HTTP Bridge RPC çağrısı
        /// (ör. logs.list, browser.fetch, autoexec.list, settings.set, explorer.tree, saveinstance.run, unload).
        /// </summary>
        public async Task<Dictionary<string, object>> CallBridgeMethodAsync(string method, Dictionary<string, object> parameters = null)
        {
            BridgeSessionInfo session = CurrentSession ?? await RefreshStatusAsync().ConfigureAwait(false);
            if (session == null || session.UsingLegacyTcpOnly)
                return null;
            return await CallBridgeRawAsync(session.Port, session.Token, method, parameters ?? new Dictionary<string, object>()).ConfigureAwait(false);
        }

        private async Task<BridgeSessionInfo> DiscoverActiveBridgeAsync(bool enableExternalMode)
        {
            string dir = OrionLocalAppDataDir;
            if (!Directory.Exists(dir))
                return null;

            string[] files;
            try
            {
                files = Directory.GetFiles(dir, "bridge-*.json");
            }
            catch
            {
                return null;
            }

            // En yeni oluşturulan bridge dosyasından başla
            Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));

            foreach (string file in files)
            {
                Dictionary<string, object> reg = ReadJsonFileShared(file);
                if (reg == null)
                    continue;

                int pid = (int)GetLong(reg, "pid");
                int port = (int)GetLong(reg, "port");
                string token = GetString(reg, "token");

                if (pid <= 0 || port < 6970 || port > 6984 || string.IsNullOrEmpty(token))
                    continue;

                if (!IsProcessAlive(pid))
                    continue;

                BridgeSessionInfo probed = await ProbeBridgeEndpointAsync(pid, port, token, enableExternalMode).ConfigureAwait(false);
                if (probed != null)
                    return probed;
            }

            return null;
        }

        private async Task<BridgeSessionInfo> ProbeBridgeEndpointAsync(int pid, int port, string token, bool enableExternalMode)
        {
            Dictionary<string, object> stateResp = await CallBridgeRawAsync(port, token, "state", new Dictionary<string, object>()).ConfigureAwait(false);
            if (stateResp == null || !GetBool(stateResp, "ok"))
                return null;

            Dictionary<string, object> result = GetDict(stateResp, "result");
            if (result == null)
                return null;

            if (enableExternalMode)
            {
                var extParams = new Dictionary<string, object> { { "enabled", true } };
                await CallBridgeRawAsync(port, token, "external.set", extParams).ConfigureAwait(false);
            }

            Dictionary<string, object> self = GetDict(result, "self");
            return new BridgeSessionInfo
            {
                Pid = (int)GetLong(result, "pid", pid),
                Port = port,
                Token = token,
                Version = GetString(result, "version", "1.6.5"),
                EmulatorAttached = GetBool(result, "emulatorAttached"),
                Username = self != null ? GetString(self, "username") : string.Empty,
                PlaceId = self != null ? GetLong(self, "placeId") : 0,
                UsingLegacyTcpOnly = false
            };
        }

        private async Task<Dictionary<string, object>> CallBridgeRawAsync(int port, string token, string method, Dictionary<string, object> parameters)
        {
            try
            {
                var payload = new Dictionary<string, object>
                {
                    { "method", method },
                    { "params", parameters ?? new Dictionary<string, object>() }
                };

                string body = _json.Serialize(payload);
                using (var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/bridge"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    req.Content = new StringContent(body, Encoding.UTF8, "application/json");

                    using (HttpResponseMessage res = await _http.SendAsync(req).ConfigureAwait(false))
                    {
                        string text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (string.IsNullOrWhiteSpace(text))
                            return null;
                        return _json.Deserialize<Dictionary<string, object>>(text);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static bool CanConnectLegacyPort(out int robloxPid)
        {
            robloxPid = 0;
            string tokenPath = Path.Combine(OrionLocalAppDataDir, "port.token");
            if (!File.Exists(tokenPath))
                return false;

            Process[] procs = Process.GetProcessesByName(RobloxProcessName);
            if (procs == null || procs.Length == 0)
                return false;

            robloxPid = SelectPrimaryRobloxProcess(procs).Id;

            try
            {
                using (var client = new TcpClient())
                {
                    IAsyncResult ar = client.BeginConnect("127.0.0.1", LegacyTcpPort, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(350));
                    if (!ok)
                        return false;
                    client.EndConnect(ar);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static async Task<string> SendViaLegacyTcpAsync(byte[] scriptUtf8)
        {
            string tokenPath = Path.Combine(OrionLocalAppDataDir, "port.token");
            if (!File.Exists(tokenPath))
                return "port.token dosyası bulunamadı.";

            string tokenText;
            try
            {
                tokenText = ReadAllTextShared(tokenPath)?.Trim();
            }
            catch (Exception ex)
            {
                return "port.token okunamadı: " + ex.Message;
            }

            if (string.IsNullOrEmpty(tokenText) || tokenText.Length != 32)
                return "port.token geçersiz uzunlukta.";

            byte[] tokenBytes = Encoding.ASCII.GetBytes(tokenText);
            uint len = (uint)scriptUtf8.Length;
            byte[] lenBe =
            {
                (byte)((len >> 24) & 0xFF),
                (byte)((len >> 16) & 0xFF),
                (byte)((len >> 8) & 0xFF),
                (byte)(len & 0xFF)
            };

            try
            {
                using (var client = new TcpClient())
                {
                    Task connectTask = client.ConnectAsync("127.0.0.1", LegacyTcpPort);
                    Task finished = await Task.WhenAny(connectTask, Task.Delay(2500)).ConfigureAwait(false);
                    if (finished != connectTask)
                        return "127.0.0.1:6969 bağlantı zaman aşımı.";
                    await connectTask.ConfigureAwait(false);

                    NetworkStream stream = client.GetStream();
                    await stream.WriteAsync(tokenBytes, 0, tokenBytes.Length).ConfigureAwait(false);
                    await stream.WriteAsync(lenBe, 0, lenBe.Length).ConfigureAwait(false);
                    await stream.WriteAsync(scriptUtf8, 0, scriptUtf8.Length).ConfigureAwait(false);
                    await stream.FlushAsync().ConfigureAwait(false);
                    return null;
                }
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private static void WriteExternalUiMarker(int targetPid)
        {
            try
            {
                string dir = OrionLocalAppDataDir;
                Directory.CreateDirectory(dir);
                string flagPath = Path.Combine(dir, $"external-{targetPid}.flag");
                File.WriteAllText(flagPath, "1", Encoding.ASCII);
            }
            catch
            {
            }
        }

        private static Process SelectPrimaryRobloxProcess(Process[] procs)
        {
            // Ana oyun penceresi olan ve bellek kullanımı en yüksek RobloxPlayerBeta sürecini seç
            Process best = procs[0];
            long bestMem = -1;
            foreach (Process p in procs)
            {
                try
                {
                    long score = p.WorkingSet64 + (p.MainWindowHandle != IntPtr.Zero ? (1L << 40) : 0);
                    if (score > bestMem)
                    {
                        bestMem = score;
                        best = p;
                    }
                }
                catch
                {
                }
            }
            return best;
        }

        private static bool IsProcessAlive(int pid)
        {
            if (pid <= 0)
                return false;
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    return !p.HasExited;
                }
            }
            catch
            {
                return false;
            }
        }

        private Dictionary<string, object> ReadJsonFileShared(string path)
        {
            try
            {
                string content = ReadAllTextShared(path);
                if (string.IsNullOrWhiteSpace(content))
                    return null;
                return _json.Deserialize<Dictionary<string, object>>(content);
            }
            catch
            {
                return null;
            }
        }

        private static string ReadAllTextShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private static bool GetBool(Dictionary<string, object> dict, string key, bool fallback = false)
        {
            if (dict != null && dict.TryGetValue(key, out object val) && val != null)
            {
                if (val is bool b)
                    return b;
                if (bool.TryParse(val.ToString(), out bool parsed))
                    return parsed;
            }
            return fallback;
        }

        private static long GetLong(Dictionary<string, object> dict, string key, long fallback = 0)
        {
            if (dict != null && dict.TryGetValue(key, out object val) && val != null)
            {
                if (val is int i)
                    return i;
                if (val is long l)
                    return l;
                if (long.TryParse(val.ToString(), out long parsed))
                    return parsed;
            }
            return fallback;
        }

        private static string GetString(Dictionary<string, object> dict, string key, string fallback = "")
        {
            if (dict != null && dict.TryGetValue(key, out object val) && val != null)
                return val.ToString();
            return fallback;
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            if (dict != null && dict.TryGetValue(key, out object val))
                return val as Dictionary<string, object>;
            return null;
        }

        #region Native x64 Loader + orion_emu_attach Invoker

        private const uint PROCESS_CREATE_THREAD = 0x0002;
        private const uint PROCESS_QUERY_INFORMATION = 0x0400;
        private const uint PROCESS_VM_OPERATION = 0x0008;
        private const uint PROCESS_VM_WRITE = 0x0020;
        private const uint PROCESS_VM_READ = 0x0010;
        private const uint MEM_COMMIT = 0x1000;
        private const uint MEM_RESERVE = 0x2000;
        private const uint MEM_RELEASE = 0x8000;
        private const uint PAGE_READWRITE = 0x04;
        private const uint TH32CS_SNAPMODULE = 0x00000008;
        private const uint TH32CS_SNAPMODULE32 = 0x00000010;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MODULEENTRY32W
        {
            public uint dwSize;
            public uint th32ModuleID;
            public uint th32ProcessID;
            public uint GlblcntUsage;
            public uint ProccntUsage;
            public IntPtr modBaseAddr;
            public uint modBaseSize;
            public IntPtr hModule;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szModule;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExePath;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, UIntPtr dwSize, uint flAllocationType, uint flProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, UIntPtr dwSize, uint dwFreeType);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, UIntPtr nSize, out UIntPtr lpNumberOfBytesWritten);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateRemoteThread(IntPtr hProcess, IntPtr lpThreadAttributes, UIntPtr dwStackSize, IntPtr lpStartAddress, IntPtr lpParameter, uint dwCreationFlags, out uint lpThreadId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Module32FirstW(IntPtr hSnapshot, ref MODULEENTRY32W lpme);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Module32NextW(IntPtr hSnapshot, ref MODULEENTRY32W lpme);

        private static bool TryInjectAndAttachModule(int pid, string dllPath, out string error)
        {
            error = null;
            uint attachRva = ParseExportRva(dllPath, AttachExportName);
            if (attachRva == 0)
            {
                error = "Module.dll içinde orion_emu_attach exportu bulunamadı.";
                return false;
            }

            uint access = PROCESS_CREATE_THREAD | PROCESS_QUERY_INFORMATION | PROCESS_VM_OPERATION | PROCESS_VM_WRITE | PROCESS_VM_READ;
            IntPtr hProc = OpenProcess(access, false, pid);
            if (hProc == IntPtr.Zero)
            {
                error = "OpenProcess başarısız (Win32 " + Marshal.GetLastWin32Error() + ").";
                return false;
            }

            IntPtr remoteStr = IntPtr.Zero;
            try
            {
                IntPtr remoteBase = FindRemoteModuleBase(pid, Path.GetFileName(dllPath));
                if (remoteBase == IntPtr.Zero)
                {
                    IntPtr hKernel32 = GetModuleHandleW("kernel32.dll");
                    IntPtr pLoadLibraryW = GetProcAddress(hKernel32, "LoadLibraryW");
                    if (pLoadLibraryW == IntPtr.Zero)
                    {
                        error = "LoadLibraryW çözümlenemedi.";
                        return false;
                    }

                    byte[] pathBytes = Encoding.Unicode.GetBytes(dllPath + "\0");
                    remoteStr = VirtualAllocEx(hProc, IntPtr.Zero, (UIntPtr)pathBytes.Length, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
                    if (remoteStr == IntPtr.Zero)
                    {
                        error = "VirtualAllocEx başarısız (Win32 " + Marshal.GetLastWin32Error() + ").";
                        return false;
                    }

                    if (!WriteProcessMemory(hProc, remoteStr, pathBytes, (UIntPtr)pathBytes.Length, out _))
                    {
                        error = "WriteProcessMemory başarısız (Win32 " + Marshal.GetLastWin32Error() + ").";
                        return false;
                    }

                    IntPtr hLoadThread = CreateRemoteThread(hProc, IntPtr.Zero, UIntPtr.Zero, pLoadLibraryW, remoteStr, 0, out _);
                    if (hLoadThread == IntPtr.Zero)
                    {
                        error = "CreateRemoteThread(LoadLibraryW) başarısız (Win32 " + Marshal.GetLastWin32Error() + ").";
                        return false;
                    }

                    WaitForSingleObject(hLoadThread, 10000);
                    CloseHandle(hLoadThread);

                    remoteBase = FindRemoteModuleBase(pid, Path.GetFileName(dllPath));
                    if (remoteBase == IntPtr.Zero)
                    {
                        error = "Module.dll hedef süreç modül listesinde doğrulanamadı.";
                        return false;
                    }
                }

                // Module.dll MainThread'i orion_emu_attach(nullptr) çağrısıyla başlar (entry.cpp)
                IntPtr pAttach = new IntPtr(remoteBase.ToInt64() + attachRva);
                IntPtr hAttachThread = CreateRemoteThread(hProc, IntPtr.Zero, UIntPtr.Zero, pAttach, IntPtr.Zero, 0, out _);
                if (hAttachThread == IntPtr.Zero)
                {
                    error = "CreateRemoteThread(orion_emu_attach) başarısız (Win32 " + Marshal.GetLastWin32Error() + ").";
                    return false;
                }

                WaitForSingleObject(hAttachThread, 5000);
                CloseHandle(hAttachThread);
                return true;
            }
            finally
            {
                if (remoteStr != IntPtr.Zero)
                    VirtualFreeEx(hProc, remoteStr, UIntPtr.Zero, MEM_RELEASE);
                CloseHandle(hProc);
            }
        }

        private static IntPtr FindRemoteModuleBase(int pid, string moduleName)
        {
            IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, (uint)pid);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1))
                return IntPtr.Zero;

            try
            {
                var entry = new MODULEENTRY32W { dwSize = (uint)Marshal.SizeOf(typeof(MODULEENTRY32W)) };
                if (Module32FirstW(snap, ref entry))
                {
                    do
                    {
                        if (string.Equals(entry.szModule, moduleName, StringComparison.OrdinalIgnoreCase))
                            return entry.modBaseAddr;
                    }
                    while (Module32NextW(snap, ref entry));
                }
            }
            finally
            {
                CloseHandle(snap);
            }
            return IntPtr.Zero;
        }

        private static uint ParseExportRva(string pePath, string exportName)
        {
            try
            {
                byte[] data = File.ReadAllBytes(pePath);
                if (data.Length < 0x100 || data[0] != 'M' || data[1] != 'Z')
                    return 0;

                int peOff = BitConverter.ToInt32(data, 0x3C);
                if (peOff <= 0 || peOff + 24 > data.Length)
                    return 0;
                if (BitConverter.ToUInt32(data, peOff) != 0x00004550) // "PE\0\0"
                    return 0;

                ushort numSections = BitConverter.ToUInt16(data, peOff + 6);
                ushort optSize = BitConverter.ToUInt16(data, peOff + 20);
                int optOff = peOff + 24;
                ushort magic = BitConverter.ToUInt16(data, optOff);
                if (magic != 0x20B) // PE32+ (x64)
                    return 0;

                uint exportDirRva = BitConverter.ToUInt32(data, optOff + 112);
                if (exportDirRva == 0)
                    return 0;

                int secTableOff = optOff + optSize;
                int RvaToOffset(uint rva)
                {
                    for (int i = 0; i < numSections; i++)
                    {
                        int s = secTableOff + (i * 40);
                        uint vSize = BitConverter.ToUInt32(data, s + 8);
                        uint vAddr = BitConverter.ToUInt32(data, s + 12);
                        uint rawSize = BitConverter.ToUInt32(data, s + 16);
                        uint rawPtr = BitConverter.ToUInt32(data, s + 20);
                        uint span = vSize > 0 ? vSize : rawSize;
                        if (rva >= vAddr && rva < vAddr + span)
                        {
                            uint delta = rva - vAddr;
                            return delta < rawSize ? (int)(rawPtr + delta) : -1;
                        }
                    }
                    return -1;
                }

                int expOff = RvaToOffset(exportDirRva);
                if (expOff < 0)
                    return 0;

                uint numNames = BitConverter.ToUInt32(data, expOff + 24);
                uint funcsRva = BitConverter.ToUInt32(data, expOff + 28);
                uint namesRva = BitConverter.ToUInt32(data, expOff + 32);
                uint ordsRva = BitConverter.ToUInt32(data, expOff + 36);

                int funcsOff = RvaToOffset(funcsRva);
                int namesOff = RvaToOffset(namesRva);
                int ordsOff = RvaToOffset(ordsRva);
                if (funcsOff < 0 || namesOff < 0 || ordsOff < 0)
                    return 0;

                for (uint i = 0; i < numNames; i++)
                {
                    uint nameRva = BitConverter.ToUInt32(data, namesOff + (int)(i * 4));
                    int nameOff = RvaToOffset(nameRva);
                    if (nameOff < 0)
                        continue;

                    int end = nameOff;
                    while (end < data.Length && data[end] != 0)
                        end++;

                    string name = Encoding.ASCII.GetString(data, nameOff, end - nameOff);
                    if (string.Equals(name, exportName, StringComparison.Ordinal))
                    {
                        ushort ordinalIndex = BitConverter.ToUInt16(data, ordsOff + (int)(i * 2));
                        return BitConverter.ToUInt32(data, funcsOff + (ordinalIndex * 4));
                    }
                }
            }
            catch
            {
            }
            return 0;
        }

        #endregion

        public void Dispose()
        {
            _http.Dispose();
        }
    }
}
