using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Glide.Core;

public sealed record HotKeyOption(string Id, string Label, int Vk, bool Ctrl, bool Alt, bool Shift);

/// Combines Win32 RegisterHotKey (cleanly suppresses Alt+Space system menu and Alt menu-bar focus)
/// with a non-blocking low-level keyboard hook to detect key-up for push-to-talk vs hands-free tap.
/// Also registers an emergency shortcut (Ctrl + Alt + Shift + Esc) to disable overlays and release hooks.
public sealed class HotKeyManager : IDisposable
{
    public static readonly HotKeyOption[] Options =
    {
        new("altSpace", "Alt + Space", 0x20, Ctrl: false, Alt: true, Shift: false),
        new("ctrlAltSpace", "Ctrl + Alt + Space", 0x20, Ctrl: true, Alt: true, Shift: false),
        new("shiftAltSpace", "Shift + Alt + Space", 0x20, Ctrl: false, Alt: true, Shift: true),
        new("ctrlShiftSpace", "Ctrl + Shift + Space", 0x20, Ctrl: true, Alt: false, Shift: true),
        new("altD", "Alt + D", 0x44 /* D */, Ctrl: false, Alt: true, Shift: false),
    };

    public static HotKeyOption CurrentOption
    {
        get
        {
            var id = AppSettings.Read(d => d.HotKey);
            return Options.FirstOrDefault(o => o.Id == id) ?? Options[0];
        }
    }

    public static string CurrentLabel => CurrentOption.Label;

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_HOTKEY = 0x0312;
    private const int HotKeyId = 0x4D44;
    private const int EmergencyHotKeyId = 0x4D45;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_NOREPEAT = 0x4000;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    private sealed class HotKeyWindow : NativeWindow
    {
        private readonly Action _onHotKey;
        private readonly Action _onEmergency;
        public HotKeyWindow(Action onHotKey, Action onEmergency)
        {
            _onHotKey = onHotKey;
            _onEmergency = onEmergency;
            CreateHandle(new CreateParams());
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HotKeyId) _onHotKey();
                else if (id == EmergencyHotKeyId) _onEmergency();
            }
            base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly LowLevelKeyboardProc _proc;
    private readonly HotKeyWindow _msgWin;
    private IntPtr _hookId;
    private volatile bool _comboActive;
    private long _comboDownTicks;
    private volatile bool _disposed;
    private readonly Action<DateTime> _onDown;
    private readonly Action<DateTime> _onUp;
    private readonly Action? _onEmergency;
    private readonly Action? _onPreDown;

    public HotKeyManager(Action<DateTime> onDown, Action<DateTime> onUp, Action? onEmergency = null, Action? onPreDown = null)
    {
        _onDown = onDown;
        _onUp = onUp;
        _onEmergency = onEmergency;
        _onPreDown = onPreDown;
        _msgWin = new HotKeyWindow(HandleHotKeyDown, HandleEmergency);
        _proc = HookCallback;

        using var proc = Process.GetCurrentProcess();
        using var mod = proc.MainModule;
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(mod?.ModuleName), 0);

        RegisterCurrent();
        RegisterEmergency();
        AppSettings.Changed += OnSettingsChanged;
    }

    private void OnSettingsChanged(string prop)
    {
        if (prop == "HotKey" && !_disposed)
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(RegisterCurrent);
    }

    private void RegisterCurrent()
    {
        if (_disposed) return;
        UnregisterHotKey(_msgWin.Handle, HotKeyId);
        var opt = CurrentOption;
        uint mods = MOD_NOREPEAT;
        if (opt.Alt) mods |= MOD_ALT;
        if (opt.Ctrl) mods |= MOD_CONTROL;
        if (opt.Shift) mods |= MOD_SHIFT;

        bool ok = RegisterHotKey(_msgWin.Handle, HotKeyId, mods, (uint)opt.Vk);
        TraceLog.Log("hotkey", new Dictionary<string, object?>
        {
            ["registered"] = ok,
            ["keys"] = opt.Label
        });
    }

    private void RegisterEmergency()
    {
        if (_disposed) return;
        UnregisterHotKey(_msgWin.Handle, EmergencyHotKeyId);
        uint mods = MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_NOREPEAT;
        bool ok = RegisterHotKey(_msgWin.Handle, EmergencyHotKeyId, mods, 0x1B /* VK_ESCAPE */);
        if (!ok)
            ok = RegisterHotKey(_msgWin.Handle, EmergencyHotKeyId, mods, 0x7B /* VK_F12 */);
        TraceLog.Log("emergency_hotkey", new Dictionary<string, object?> { ["registered"] = ok });
    }

    private void HandleHotKeyDown()
    {
        if (_disposed) return;
        // Recover from a missed key-up (e.g., UAC/lock-screen/focus transition): MOD_NOREPEAT guarantees WM_HOTKEY only fires on a new press.
        if (_comboActive)
        {
            var opt = CurrentOption;
            bool vkStillDown = (GetAsyncKeyState(opt.Vk) & 0x8000) != 0;
            bool stuckTooLong = (DateTime.UtcNow.Ticks - Interlocked.Read(ref _comboDownTicks)) > TimeSpan.FromSeconds(10).Ticks;
            if (!vkStillDown || stuckTooLong)
                _comboActive = false;
            else
                return;
        }
        _comboActive = true;
        var now = DateTime.UtcNow;
        Interlocked.Exchange(ref _comboDownTicks, now.Ticks);
        try { _onPreDown?.Invoke(); } catch { }
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Send,
            () => _onDown(now));
    }

    private void HandleEmergency()
    {
        if (_disposed) return;
        _comboActive = false;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Send,
            () => _onEmergency?.Invoke());
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _comboActive)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
            {
                var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                int vk = (int)info.vkCode;
                bool isModRelease = vk is 0x10 or 0xA0 or 0xA1 or 0x11 or 0xA2 or 0xA3 or 0x12 or 0xA4 or 0xA5;
                if (vk == CurrentOption.Vk || isModRelease)
                {
                    _comboActive = false;
                    var now = DateTime.UtcNow;
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Send,
                        () => _onUp(now));
                }
            }
        }
        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        AppSettings.Changed -= OnSettingsChanged;
        UnregisterHotKey(_msgWin.Handle, HotKeyId);
        UnregisterHotKey(_msgWin.Handle, EmergencyHotKeyId);
        _msgWin.DestroyHandle();
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
