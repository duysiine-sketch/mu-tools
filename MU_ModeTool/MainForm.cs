using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace MU_ModeTool;

public sealed class MainForm : Form
{
    private readonly ComboBox _processes = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly ComboBox _modes = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly Button _refresh = new() { Text = "Refresh process list", AutoSize = true };
    private readonly Button _enable = new() { Text = "ENABLE", Width = 120, Height = 38 };
    private readonly Button _disable = new() { Text = "DISABLE", Width = 120, Height = 38, Enabled = false };
    private readonly Label _status = new() { AutoSize = true, Text = "Status: waiting for Main.exe" };
    private readonly Label _details = new() { AutoSize = true, MaximumSize = new Size(430, 0) };

    private IPatchSession? _session;
    private readonly System.Windows.Forms.Timer _watchTimer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _licenseTimer = new() { Interval = 10_000 };
    private static readonly HttpClient LicenseHttp = new() { Timeout = TimeSpan.FromSeconds(8) };
    private const string SupabaseUrl = "https://rrifnqtkchxelpzuzkfl.supabase.co";
    private const string SupabasePublishableKey = "sb_publishable_ld4XnK8g4AQKgLthXOV8HA_t9Dy2Mj2";
    private const string LicenseEndpoint = SupabaseUrl + "/functions/v1/license-manager";
    private readonly string _licenseFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "duyduy1");
    private string _licenseKey = "";
    private string _deviceId = "";
    private bool _licenseValid;
    private bool _licenseRequestRunning;
    private string _typed = "";
    private IntPtr _keyboardHook;
    private LowLevelKeyboardProc? _keyboardProc;
    private int _autoPid;
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;

    // Existing CT modes hook.
    private const int HookRva = 0x1B5276;
    private static readonly byte[] Original = { 0x0F, 0xB7, 0x42, 0x12, 0x83, 0xF8, 0x01 };

    // //dw: 5 normal attacks, then one X5 burst.
    private const int DwHookRva = 0x19D1E7;
    private static readonly byte[] DwOriginal = { 0xE8, 0x84, 0x7B, 0xE6, 0xFF };

    internal sealed record Mode(string Name, int NormalLimit, int HackLimit, bool Vip = false, bool ResetAfterHack = false)
    {
        public override string ToString() => Name;
    }

    // The thresholds below reproduce the CT instructions exactly.
    // The reset branch itself executes the "normal" path, as in the original scripts.
    private readonly Mode[] _modeList =
    {
        new("x2 dl", 2, 4),
        new("vip 1", 0, 0, true),
        new("x3", 2, 5),
        new("x4", 2, 7),
        new("1 2", 3, 4),
        new("2 4", 4, 6)
    };

    public MainForm()
    {
        Text = "duyduy1";
        ClientSize = new Size(500, 300);
        MinimumSize = new Size(516, 340);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(25, 27, 32);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9F);

        AddLabel("Game process", 28, 78);
        _processes.Location = new Point(150, 74);
        AddLabel("CT mode", 28, 122);
        _modes.Location = new Point(150, 118);

        _refresh.Location = new Point(150, 158);
        _refresh.Click += (_, _) => RefreshProcesses();

        _enable.Location = new Point(150, 205);
        _enable.BackColor = Color.FromArgb(35, 115, 75);
        _enable.ForeColor = Color.White;
        _enable.FlatStyle = FlatStyle.Flat;
        _enable.Click += (_, _) => EnableSelected();

        _disable.Location = new Point(285, 205);
        _disable.BackColor = Color.FromArgb(125, 55, 55);
        _disable.ForeColor = Color.White;
        _disable.FlatStyle = FlatStyle.Flat;
        _disable.Click += (_, _) => DisableCurrent();

        _status.Location = new Point(28, 258);
        _details.Location = new Point(28, 282);
        _details.ForeColor = Color.Silver;

        Controls.AddRange(new Control[] { _processes, _modes, _refresh, _enable, _disable, _status, _details });
        _modes.Items.AddRange(_modeList);
        _modes.SelectedIndex = 0;

        _refresh.PerformClick();
        _watchTimer.Tick += (_, _) => WatchGame();
        _licenseTimer.Tick += async (_, _) => await CheckLicenseAsync();
        _watchTimer.Start();
        ShowInTaskbar = false;
        WindowState = FormWindowState.Minimized;
        Shown += async (_, _) =>
        {
            Hide();
            // Check GitHub Releases before starting the tool. If a newer release is
            // found, the updater replaces this EXE and relaunches it.
            if (await AutoUpdater.CheckAndInstallAsync()) return;

            if (await InitializeLicenseAsync())
            {
                _licenseTimer.Start();
            }
            else
            {
                Close();
            }
        };
        FormClosing += (_, _) => { DisableCurrent(); _watchTimer.Stop(); _licenseTimer.Stop(); if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook); };
        _keyboardProc = KeyboardCallback;
        _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, GetModuleHandle(null), 0);
    }

    private void WatchGame()
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            GetWindowThreadProcessId(hwnd, out uint pid);
            using var proc = Process.GetProcessById((int)pid);
            bool isMain = string.Equals(proc.ProcessName, "Main", StringComparison.OrdinalIgnoreCase);
            if (!isMain) { _typed = ""; return; }
            _autoPid = proc.Id;
            if (_processes.Items.Count == 0 || !_processes.Items.Cast<object>().OfType<ProcessChoice>().Any(x => x.Pid == _autoPid))
                RefreshProcesses();
        }
        catch { _typed = ""; }
    }

    private IntPtr KeyboardCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && (wParam.ToInt32() == WM_KEYDOWN || wParam.ToInt32() == WM_SYSKEYDOWN))
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                GetWindowThreadProcessId(hwnd, out uint pid);
                using var proc = Process.GetProcessById((int)pid);
                if (!string.Equals(proc.ProcessName, "Main", StringComparison.OrdinalIgnoreCase)) _typed = "";
                else
                {
                    int gamePid = proc.Id;
                    int vk = Marshal.ReadInt32(lParam);
                    if (vk == 0x0D)
                    {
                        string command = _typed; _typed = "";
                        BeginInvoke(new Action(() => RunCommand(command, gamePid)));
                    }
                    else if (vk == 0x08) { if (_typed.Length > 0) _typed = _typed[..^1]; }
                    else if (vk == 0x1B) _typed = "";
                    else if (vk == 0xBF || vk == 0xE2) _typed += "/";
                    else if (vk >= 0x30 && vk <= 0x39) _typed += (char)vk;
                    else if (vk >= 0x60 && vk <= 0x69) _typed += (char)('0' + vk - 0x60);
                    else if (vk == 0x44) _typed += "d";
                    else if (vk == 0x4C) _typed += "l";
                    else if (vk == 0x57) _typed += "w";
                    if (_typed.Length > 8) _typed = _typed[^8..];
                }
            }
            catch { _typed = ""; }
        }
        return CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    private void RunCommand(string command, int pid)
    {
        if (!command.StartsWith("//", StringComparison.Ordinal)) return;
        if (!_licenseValid) return;
        string code = command[2..];
        if (code == "1") { DisableCurrent(); return; }
        if (code == "0") { DisableCurrent(); Close(); return; }

        if (string.Equals(code, "dw1", StringComparison.OrdinalIgnoreCase))
        {
            DisableCurrent();
            try
            {
                _session = EnableDw1(pid);
                _enable.Enabled = false; _disable.Enabled = true; _modes.Enabled = false; _processes.Enabled = false;
                SetStatus("ACTIVE: Attack Delay 4 normal -> 1 Delay + 1 normal -> 1 X2 (command //dw1)");
            }
            catch (Exception ex) { _session?.Dispose(); _session = null; SetStatus("Command failed: " + ex.Message); }
            return;
        }

        if (string.Equals(code, "dl1", StringComparison.OrdinalIgnoreCase))
        {
            DisableCurrent();
            try
            {
                _session = PatchSession.EnableDl1(pid);
                _enable.Enabled = false; _disable.Enabled = true; _modes.Enabled = false; _processes.Enabled = false;
                SetStatus("ACTIVE: 2 normal attacks -> 1 X2 (command //dl1)");
            }
            catch (Exception ex) { _session?.Dispose(); _session = null; SetStatus("Command failed: " + ex.Message); }
            return;
        }

        if (string.Equals(code, "dw", StringComparison.OrdinalIgnoreCase))
        {
            DisableCurrent();
            try
            {
                _session = PatchSession.EnableDw(pid);
                _enable.Enabled = false; _disable.Enabled = true; _modes.Enabled = false; _processes.Enabled = false;
                SetStatus("ACTIVE: 5 normal attacks -> X5 (command //dw)");
            }
            catch (Exception ex) { _session?.Dispose(); _session = null; SetStatus("Command failed: " + ex.Message); }
            return;
        }

        string? modeName = code switch { "2" => "x2 dl", "3" => "x3", "4" => "x4", "12" => "1 2", "24" => "2 4", "9" => "vip 1", _ => null };
        if (modeName is null) return;
        DisableCurrent();
        var mode = _modeList.First(x => x.Name == modeName);
        try
        {
            _session = PatchSession.Enable(pid, HookRva, Original, mode);
            _enable.Enabled = false; _disable.Enabled = true; _modes.Enabled = false; _processes.Enabled = false;
            SetStatus($"ACTIVE: {mode.Name} (command //{code})");
        }
        catch (Exception ex) { _session?.Dispose(); _session = null; SetStatus("Command failed: " + ex.Message); }
    }

    private IPatchSession EnableDw1(int pid)
    {
        var sessions = new List<PatchSession>();
        try
        {
            // Hook 1: 4 normal calls, then one Delay call; reset immediately after Delay.
            sessions.Add(PatchSession.Enable(
                pid, HookRva, Original,
                new Mode("Attack Delay 4/1", 4, 5, false, true)));

            // Hook 2: one normal call, then one X2 burst (two calls).
            sessions.Add(PatchSession.EnableDwX2(pid));
            return new PatchSessionGroup(sessions);
        }
        catch
        {
            foreach (var session in sessions.AsEnumerable().Reverse())
                session.Dispose();
            throw;
        }
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc callback, IntPtr module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Auto)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    private void AddLabel(string text, int x, int y) =>
        Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(x, y + 4) });

    private void RefreshProcesses()
    {
        _processes.Items.Clear();
        foreach (var p in Process.GetProcesses().Where(p =>
        {
            try { return string.Equals(p.ProcessName, "Main", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }))
        {
            try { _processes.Items.Add(new ProcessChoice(p.Id, p.ProcessName)); }
            catch { /* process may have exited while enumerating */ }
        }
        if (_processes.Items.Count > 0) _processes.SelectedIndex = 0;
        SetStatus(_processes.Items.Count == 0 ? "Main.exe not found. Start the game, then refresh." : "Main.exe found.");
    }

    private sealed record ProcessChoice(int Pid, string Name)
    {
        public override string ToString() => $"{Name}.exe  (PID {Pid})";
    }

    private void EnableSelected()
    {
        if (!_licenseValid) { SetStatus("License not active."); return; }
        if (_session is not null)
        {
            SetStatus("A mode is already active. Disable it first.");
            return;
        }
        if (_processes.SelectedItem is not ProcessChoice choice || _modes.SelectedItem is not Mode mode)
        {
            SetStatus("Select Main.exe and one CT mode.");
            return;
        }

        try
        {
            _session = PatchSession.Enable(choice.Pid, HookRva, Original, mode);
            _enable.Enabled = false;
            _disable.Enabled = true;
            _modes.Enabled = false;
            _processes.Enabled = false;
            SetStatus($"ACTIVE: {mode.Name}");
        }
        catch (Exception ex)
        {
            _session?.Dispose();
            _session = null;
            SetStatus("Enable failed: " + ex.Message);
        }
    }

    private void DisableCurrent()
    {
        if (_session is null) return;
        try
        {
            _session.Disable();
            SetStatus("Disabled; original bytes restored.");
        }
        catch (Exception ex)
        {
            SetStatus("Disable warning: " + ex.Message);
        }
        finally
        {
            _session.Dispose();
            _session = null;
            _enable.Enabled = true;
            _disable.Enabled = false;
            _modes.Enabled = true;
            _processes.Enabled = true;
        }
    }


    private async Task<bool> InitializeLicenseAsync()
    {
        try
        {
            Directory.CreateDirectory(_licenseFolder);
            string devicePath = Path.Combine(_licenseFolder, "device.id");
            if (File.Exists(devicePath)) _deviceId = File.ReadAllText(devicePath).Trim();
            if (!Guid.TryParse(_deviceId, out _))
            {
                _deviceId = Guid.NewGuid().ToString("N");
                File.WriteAllText(devicePath, _deviceId);
            }

            string keyPath = Path.Combine(_licenseFolder, "license.key");
            if (File.Exists(keyPath)) _licenseKey = File.ReadAllText(keyPath).Trim();
            if (string.IsNullOrWhiteSpace(_licenseKey))
            {
                _licenseKey = Microsoft.VisualBasic.Interaction.InputBox(
                    "Nhập license key để kích hoạt tool:", "duyduy1 - License", "").Trim();
                if (string.IsNullOrWhiteSpace(_licenseKey)) return false;
            }

            bool ok = await SendLicenseRequestAsync("activate");
            if (!ok)
            {
                MessageBox.Show("License không hợp lệ, đã hết hạn, bị khóa hoặc không thể kích hoạt trên máy này.",
                    "License error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            File.WriteAllText(keyPath, _licenseKey);
            _licenseValid = true;
            SetStatus("License active. Server verification every 10 seconds.");
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Không thể xác thực license với máy chủ. Hãy kiểm tra Internet rồi mở lại.\n" + ex.Message,
                "License connection", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private async Task CheckLicenseAsync()
    {
        if (!_licenseValid || _licenseRequestRunning) return;
        bool ok = await SendLicenseRequestAsync("check");
        if (!ok)
        {
            _licenseValid = false;
            _licenseTimer.Stop();
            DisableCurrent();
            MessageBox.Show("License đã bị vô hiệu hóa hoặc không còn hợp lệ. Tool sẽ thoát.",
                "License revoked", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
        }
    }

    private async Task<bool> SendLicenseRequestAsync(string action)
    {
        if (_licenseRequestRunning) return false;
        _licenseRequestRunning = true;
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                action,
                license_key = _licenseKey,
                device_id = _deviceId,
                device_name = Environment.MachineName
            });
            using var request = new HttpRequestMessage(HttpMethod.Post, LicenseEndpoint);
            request.Headers.TryAddWithoutValidation("apikey", SupabasePublishableKey);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + SupabasePublishableKey);
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await LicenseHttp.SendAsync(request);
            string body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) return false;
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.TryGetProperty("valid", out var valid)) return valid.ValueKind == JsonValueKind.True;
            if (root.TryGetProperty("success", out var success)) return success.ValueKind == JsonValueKind.True;
            return false;
        }
        catch { return false; }
        finally { _licenseRequestRunning = false; }
    }

    private void SetStatus(string message)
    {
        _status.Text = "Status: " + message;
        _details.Text = $"Hook RVA: 0x{HookRva:X}  |  Expected bytes: {Convert.ToHexString(Original)}";
    }
}

internal interface IPatchSession : IDisposable
{
    void Disable();
}

internal sealed class PatchSessionGroup : IPatchSession
{
    private readonly List<PatchSession> _sessions;
    private bool _disabled;

    public PatchSessionGroup(List<PatchSession> sessions) => _sessions = sessions;

    public void Disable()
    {
        if (_disabled) return;
        Exception? firstError = null;
        foreach (var session in _sessions.AsEnumerable().Reverse())
        {
            try { session.Disable(); }
            catch (Exception ex) { firstError ??= ex; }
        }
        _disabled = true;
        if (firstError is not null) throw firstError;
    }

    public void Dispose()
    {
        foreach (var session in _sessions.AsEnumerable().Reverse())
            session.Dispose();
        _disabled = true;
    }
}

internal sealed class PatchSession : IPatchSession
{
    private const uint PROCESS_VM_OPERATION = 0x0008;
    private const uint PROCESS_VM_READ = 0x0010;
    private const uint PROCESS_VM_WRITE = 0x0020;
    private const uint PROCESS_QUERY_INFORMATION = 0x0400;

    private const uint MEM_COMMIT = 0x1000;
    private const uint MEM_RESERVE = 0x2000;
    private const uint MEM_RELEASE = 0x8000;
    private const uint PAGE_EXECUTE_READWRITE = 0x40;

    private const uint PAGE_EXECUTE_READ = 0x20;
    private const uint PAGE_READWRITE = 0x04;

    private IntPtr _handle;
    private IntPtr _remoteBlock;
    private IntPtr _patchAddress;
    private readonly byte[] _original;
    private bool _patched;

    private PatchSession(IntPtr handle, IntPtr remoteBlock, IntPtr patchAddress, byte[] original)
    {
        _handle = handle;
        _remoteBlock = remoteBlock;
        _patchAddress = patchAddress;
        _original = original;
    }

    public static PatchSession EnableDw(int pid) => EnableDwBurst(pid, 5, 5);

    public static PatchSession EnableDwX2(int pid) => EnableDwBurst(pid, 1, 2);

    private static PatchSession EnableDwBurst(int pid, int normalCount, int burstCount)
    {
        IntPtr h = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_QUERY_INFORMATION, false, pid);
        if (h == IntPtr.Zero) throw new InvalidOperationException("OpenProcess failed. Try running this tool with the same or higher privileges as the game.");

        IntPtr block = IntPtr.Zero;
        try
        {
            var proc = Process.GetProcessById(pid);
            IntPtr moduleBase = proc.MainModule?.BaseAddress ?? throw new InvalidOperationException("Could not locate Main.exe module.");
            IntPtr patch = IntPtr.Add(moduleBase, 0x19D1E7);

            byte[] expected = { 0xE8, 0x84, 0x7B, 0xE6, 0xFF };
            byte[] actual = Read(h, patch, expected.Length);
            if (!actual.SequenceEqual(expected))
                throw new InvalidOperationException($"Main.exe bytes at the //dw hook do not match the CT. Found: {Convert.ToHexString(actual)}");

            block = VirtualAllocEx(h, IntPtr.Zero, (UIntPtr)0x1000, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
            if (block == IntPtr.Zero) throw new InvalidOperationException("VirtualAllocEx failed.");

            IntPtr counter = IntPtr.Add(block, 0x800);
            IntPtr code = IntPtr.Add(block, 0x100);
            byte[] initialCounter = BitConverter.GetBytes(normalCount);
            byte[] stub = BuildDwStub(code.ToInt32(), counter.ToInt32(), patch.ToInt32() + expected.Length, normalCount, burstCount);

            Write(h, counter, initialCounter);
            Write(h, code, stub);
            FlushInstructionCache(h, code, (UIntPtr)stub.Length);

            var jump = MakeJump(patch.ToInt32(), code.ToInt32());
            byte[] patchBytes = new byte[expected.Length];
            Array.Fill(patchBytes, (byte)0x90);
            Buffer.BlockCopy(jump, 0, patchBytes, 0, jump.Length);

            var session = new PatchSession(h, block, patch, expected.ToArray());
            ProtectAndWrite(h, patch, patchBytes);
            session._patched = true;
            return session;
        }
        catch
        {
            if (block != IntPtr.Zero) VirtualFreeEx(h, block, UIntPtr.Zero, MEM_RELEASE);
            CloseHandle(h);
            throw;
        }
    }

    // //dl1: reproduce the uploaded CT script: two single calls, then two calls on the third trigger.
    public static PatchSession EnableDl1(int pid)
    {
        const int hookRva = 0x1AE1BA;
        byte[] expected = { 0xE8, 0xB1, 0x6B, 0xE5, 0xFF };
        IntPtr h = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_QUERY_INFORMATION, false, pid);
        if (h == IntPtr.Zero) throw new InvalidOperationException("OpenProcess failed. Try running this tool with the same or higher privileges as the game.");

        IntPtr block = IntPtr.Zero;
        try
        {
            var proc = Process.GetProcessById(pid);
            IntPtr moduleBase = proc.MainModule?.BaseAddress ?? throw new InvalidOperationException("Could not locate Main.exe module.");
            IntPtr patch = IntPtr.Add(moduleBase, hookRva);
            byte[] actual = Read(h, patch, expected.Length);
            if (!actual.SequenceEqual(expected))
                throw new InvalidOperationException($"Main.exe bytes at the //dl1 hook do not match the CT. Found: {Convert.ToHexString(actual)}");

            block = VirtualAllocEx(h, IntPtr.Zero, (UIntPtr)0x1000, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
            if (block == IntPtr.Zero) throw new InvalidOperationException("VirtualAllocEx failed.");

            IntPtr counter = IntPtr.Add(block, 0x800);
            IntPtr code = IntPtr.Add(block, 0x100);
            byte[] stub = BuildDl1Stub(code.ToInt32(), counter.ToInt32(), patch.ToInt32() + expected.Length);
            Write(h, counter, new byte[] { 0 });
            Write(h, code, stub);
            FlushInstructionCache(h, code, (UIntPtr)stub.Length);

            byte[] patchBytes = new byte[expected.Length];
            Array.Fill(patchBytes, (byte)0x90);
            Buffer.BlockCopy(MakeJump(patch.ToInt32(), code.ToInt32()), 0, patchBytes, 0, 5);
            var session = new PatchSession(h, block, patch, expected.ToArray());
            ProtectAndWrite(h, patch, patchBytes);
            session._patched = true;
            return session;
        }
        catch
        {
            if (block != IntPtr.Zero) VirtualFreeEx(h, block, UIntPtr.Zero, MEM_RELEASE);
            CloseHandle(h);
            throw;
        }
    }

    private static byte[] BuildDl1Stub(int codeAddress, int counterAddress, int returnAddress)
    {
        var b = new X86Builder();
        b.Emit(0xFE, 0x05); b.Int32(counterAddress);       // inc byte ptr [counter]
        b.Emit(0x53);                                      // push ebx
        b.Emit(0xBB, 0x01, 0x00, 0x00, 0x00);             // mov ebx,1
        b.Emit(0x80, 0x3D); b.Int32(counterAddress); b.Emit(0x03); // cmp byte ptr [counter],3
        b.Jcc8(0x75, "doCall");                           // jne doCall
        b.Emit(0xC6, 0x05); b.Int32(counterAddress); b.Emit(0x00); // counter=0
        b.Emit(0xBB, 0x02, 0x00, 0x00, 0x00);             // mov ebx,2
        b.Label("doCall");
        b.Emit(0x83, 0xC4, 0x08);                         // add esp,8 (CT original)
        b.Label("callLoop");
        b.Emit(0x6A, 0x00, 0x6A, 0x01);                  // push 0; push 1
        b.Emit(0x8D, 0x8D, 0xEC, 0xD6, 0xFF, 0xFF);     // lea ecx,[ebp-2914]
        b.Call32(0x00404D70);
        b.Emit(0x4B);                                     // dec ebx
        b.Jcc8(0x75, "callLoop");                        // jnz callLoop
        b.Emit(0x5B);                                     // pop ebx
        b.Jmp32(returnAddress);
        return b.ToArray(codeAddress);
    }

    private static byte[] BuildDwStub(int codeAddress, int counterAddress, int returnAddress, int normalCount, int burstCount)
    {
        var b = new X86Builder();

        b.Emit(0x83, 0xC4, 0x08);                         // add esp,8
        b.Emit(0x53);                                     // push ebx
        b.Emit(0x83, 0x3D); b.Int32(counterAddress); b.Emit(0x00); // cmp [counter],0
        b.Jcc8(0x75, "doNormal");                         // jne doNormal

        b.Emit(0xC7, 0x05); b.Int32(counterAddress); b.Emit((byte)normalCount, 0, 0, 0); // reset counter
        b.Emit(0xBB, (byte)burstCount, 0, 0, 0);        // mov ebx,burstCount

        b.Label("x5Loop");
        b.Emit(0x6A, 0x00, 0x6A, 0x01);                  // push 0; push 1
        b.Emit(0x8D, 0x8D, 0xC4, 0xE7, 0xFF, 0xFF);     // lea ecx,[ebp-183C]
        b.Call32(0x00404D70);
        b.Emit(0x4B);                                     // dec ebx
        b.Jcc8(0x75, "x5Loop");                           // jnz x5Loop
        b.Jmp8("finish");

        b.Label("doNormal");
        b.Emit(0xFF, 0x0D); b.Int32(counterAddress);     // dec [counter]
        b.Emit(0x6A, 0x00, 0x6A, 0x01);
        b.Emit(0x8D, 0x8D, 0xC4, 0xE7, 0xFF, 0xFF);
        b.Call32(0x00404D70);

        b.Label("finish");
        b.Emit(0x5B);                                     // pop ebx
        b.Jmp32(returnAddress);
        return b.ToArray(codeAddress);
    }

    public static PatchSession Enable(int pid, int hookRva, byte[] expected, MainForm.Mode mode)
    {
        IntPtr h = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_QUERY_INFORMATION, false, pid);
        if (h == IntPtr.Zero) throw new InvalidOperationException("OpenProcess failed. Try running this tool with the same or higher privileges as the game.");

        IntPtr block = IntPtr.Zero;
        PatchSession? session = null;
        try
        {
            var proc = Process.GetProcessById(pid);
            IntPtr moduleBase = proc.MainModule?.BaseAddress ?? throw new InvalidOperationException("Could not locate Main.exe module.");
            IntPtr patch = IntPtr.Add(moduleBase, hookRva);

            byte[] actual = Read(h, patch, expected.Length);
            if (!actual.SequenceEqual(expected))
                throw new InvalidOperationException($"Main.exe bytes do not match the CT. Found: {Convert.ToHexString(actual)}");

            block = VirtualAllocEx(h, IntPtr.Zero, (UIntPtr)0x1000, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
            if (block == IntPtr.Zero) throw new InvalidOperationException("VirtualAllocEx failed.");

            IntPtr counter = IntPtr.Add(block, 0x800);
            IntPtr code = IntPtr.Add(block, 0x100);
            byte[] stub = BuildStub(code.ToInt32(), counter.ToInt32(), patch.ToInt32() + expected.Length, mode);

            Write(h, counter, new byte[4]);
            Write(h, code, stub);
            FlushInstructionCache(h, code, (UIntPtr)stub.Length);

            var jump = MakeJump(patch.ToInt32(), code.ToInt32());
            byte[] patchBytes = new byte[expected.Length];
            Array.Fill(patchBytes, (byte)0x90);
            Buffer.BlockCopy(jump, 0, patchBytes, 0, jump.Length);

            session = new PatchSession(h, block, patch, expected.ToArray());
            ProtectAndWrite(h, patch, patchBytes);
            session._patched = true;
            return session;
        }
        catch
        {
            if (block != IntPtr.Zero) VirtualFreeEx(h, block, UIntPtr.Zero, MEM_RELEASE);
            CloseHandle(h);
            throw;
        }
    }

    public void Disable()
    {
        if (_handle == IntPtr.Zero || !_patched) return;
        ProtectAndWrite(_handle, _patchAddress, _original);
        _patched = false;
        if (_remoteBlock != IntPtr.Zero)
        {
            VirtualFreeEx(_handle, _remoteBlock, UIntPtr.Zero, MEM_RELEASE);
            _remoteBlock = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        try { Disable(); } catch { /* process may already have exited */ }
        if (_handle != IntPtr.Zero)
        {
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }

    private static byte[] BuildStub(int codeAddress, int counterAddress, int returnAddress, MainForm.Mode mode)
    {
        var b = new X86Builder();
        if (mode.Vip)
        {
            b.Emit(0x0F, 0xB7, 0x42, 0x12);       // movzx eax,word ptr [edx+12]
            b.Emit(0x83, 0xF8, 0x01);             // cmp eax,1
            b.Jcc8(0x74, "vip_ok");               // je vip_ok
            b.Emit(0xB8, 0x04, 0x00, 0x00, 0x00); // mov eax,4
            b.Label("vip_ok");
            b.Emit(0x66, 0x89, 0x42, 0x12);       // mov [edx+12],ax
            b.Jmp32(returnAddress);
            return b.ToArray(codeAddress);
        }

        b.Emit(0xFF, 0x05); b.Int32(counterAddress); // inc dword ptr [counter]
        b.Emit(0xA1); b.Int32(counterAddress);       // mov eax,[counter]
        b.Emit(0x83, 0xF8, checked((byte)mode.NormalLimit));
        b.Jcc8(0x7E, "normal");                      // jle normal
        b.Emit(0x83, 0xF8, checked((byte)mode.HackLimit));
        b.Jcc8(0x7E, "hack");                        // jle hack
        b.Emit(0xC7, 0x05); b.Int32(counterAddress); b.Emit(0, 0, 0, 0); // counter=0
        b.Jmp8("normal");

        b.Label("normal");
        b.Emit(0x0F, 0xB7, 0x42, 0x12, 0x83, 0xF8, 0x01);
        b.Jmp32(returnAddress);

        b.Label("hack");
        b.Emit(0x66, 0xC7, 0x42, 0x12, 0x04, 0x00); // mov word ptr [edx+12],4
        if (mode.ResetAfterHack)
        {
            b.Emit(0xC7, 0x05); b.Int32(counterAddress); b.Emit(0, 0, 0, 0); // reset after Delay
        }
        b.Emit(0x0F, 0xB7, 0x42, 0x12, 0x83, 0xF8, 0x01);
        b.Jmp32(returnAddress);
        return b.ToArray(codeAddress);
    }

    private static byte[] MakeJump(int from, int to)
    {
        int rel = unchecked(to - (from + 5));
        var bytes = new byte[5];
        bytes[0] = 0xE9;
        Buffer.BlockCopy(BitConverter.GetBytes(rel), 0, bytes, 1, 4);
        return bytes;
    }

    private static byte[] Read(IntPtr h, IntPtr address, int count)
    {
        var buffer = new byte[count];
        if (!ReadProcessMemory(h, address, buffer, count, out IntPtr read) || read.ToInt32() != count)
            throw new InvalidOperationException("Could not read the hook bytes.");
        return buffer;
    }

    private static void Write(IntPtr h, IntPtr address, byte[] bytes)
    {
        if (!WriteProcessMemory(h, address, bytes, bytes.Length, out IntPtr written) || written.ToInt32() != bytes.Length)
            throw new InvalidOperationException("Could not write to the target process.");
    }

    private static void ProtectAndWrite(IntPtr h, IntPtr address, byte[] bytes)
    {
        if (!VirtualProtectEx(h, address, (UIntPtr)bytes.Length, PAGE_EXECUTE_READWRITE, out uint old))
            throw new InvalidOperationException("VirtualProtectEx failed.");
        try
        {
            Write(h, address, bytes);
            FlushInstructionCache(h, address, (UIntPtr)bytes.Length);
        }
        finally
        {
            VirtualProtectEx(h, address, (UIntPtr)bytes.Length, old, out _);
        }
    }

    private sealed class X86Builder
    {
        private readonly List<byte> _bytes = new();
        private readonly Dictionary<string, int> _labels = new();
        private readonly List<(int Position, string Label, int Size)> _fixups = new();

        public void Emit(params byte[] data) => _bytes.AddRange(data);
        public void Int32(int value) => _bytes.AddRange(BitConverter.GetBytes(value));
        public void Label(string name) => _labels[name] = _bytes.Count;

        public void Jcc8(byte opcode, string label)
        {
            Emit(opcode, 0);
            _fixups.Add((_bytes.Count - 1, label, 1));
        }

        public void Jmp8(string label)
        {
            Emit(0xEB, 0);
            _fixups.Add((_bytes.Count - 1, label, 1));
        }

        public void Jmp32(int absoluteTarget)
        {
            Emit(0xE9);
            int displacementPosition = _bytes.Count;
            Int32(0);
            _fixups.Add((displacementPosition, "@ABS:" + absoluteTarget.ToString("X8"), 4));
        }

        public void Call32(int absoluteTarget)
        {
            Emit(0xE8);
            int displacementPosition = _bytes.Count;
            Int32(0);
            _fixups.Add((displacementPosition, "@ABS:" + absoluteTarget.ToString("X8"), 4));
        }

        public byte[] ToArray(int baseAddress)
        {
            foreach (var f in _fixups)
            {
                if (f.Size == 1)
                {
                    if (!_labels.TryGetValue(f.Label, out int target)) throw new InvalidOperationException("Missing assembly label " + f.Label);
                    int rel8 = target - (f.Position + 1);
                    if (rel8 < -128 || rel8 > 127) throw new InvalidOperationException("Short branch is out of range.");
                    _bytes[f.Position] = unchecked((byte)(sbyte)rel8);
                }
                else
                {
                    int target = Convert.ToInt32(f.Label.Substring(5), 16);
                    int nextAddress = baseAddress + f.Position + 4;
                    int rel32 = unchecked(target - nextAddress);
                    var raw = BitConverter.GetBytes(rel32);
                    for (int i = 0; i < 4; i++) _bytes[f.Position + i] = raw[i];
                }
            }
            return _bytes.ToArray();
        }
    }

    // Win32 interop
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint allocationType, uint protect);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr bytesRead);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr bytesWritten);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualProtectEx(IntPtr process, IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
}
