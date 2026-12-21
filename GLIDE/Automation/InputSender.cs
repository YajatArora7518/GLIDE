using System.Drawing;
using System.Runtime.InteropServices;

namespace Glide.Automation;

/// Sends real Win32 keyboard, mouse, scroll, drag, and media key events via SendInput,
/// restores the user's real cursor position, and detects manual user takeover.
public static class InputSender
{
    private const int INPUT_MOUSE = 0;
    private const int INPUT_KEYBOARD = 1;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public int type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern short VkKeyScanW(char ch);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private static volatile bool _glideActing;
    private static DateTime _lastGlideActionAt = DateTime.MinValue;
    private static POINT _lastExpectedCursor;
    private static bool _hasExpectedCursor;

    public static bool IsGlideActing => _glideActing || (DateTime.UtcNow - _lastGlideActionAt).TotalMilliseconds < 140;

    public static Point CurrentCursorPosition
    {
        get
        {
            GetCursorPos(out var pt);
            return new Point(pt.X, pt.Y);
        }
    }

    public static void ResetTakeoverBaseline()
    {
        GetCursorPos(out _lastExpectedCursor);
        _hasExpectedCursor = true;
    }

    /// Detects if the human user manually moved the mouse (> 32px while Glide is not warping),
    /// clicked a mouse button, or pressed Escape to take over control.
    public static bool DetectUserInterference(out string reason)
    {
        if ((GetAsyncKeyState(0x1B /* VK_ESCAPE */) & 0x8000) != 0 && !IsGlideActing)
        {
            reason = "User pressed Escape";
            return true;
        }
        if (!IsGlideActing && ((GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0))
        {
            reason = "User clicked mouse";
            return true;
        }
        if (!IsGlideActing && _hasExpectedCursor && GetCursorPos(out var cur))
        {
            int dx = cur.X - _lastExpectedCursor.X;
            int dy = cur.Y - _lastExpectedCursor.Y;
            if (dx * dx + dy * dy > 45 * 45)
            {
                reason = "User moved mouse";
                return true;
            }
        }
        reason = "";
        return false;
    }

    private static readonly Dictionary<string, ushort> KeyCodes = BuildKeyCodes();
    private static readonly HashSet<ushort> ExtendedKeys = new()
    {
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E,
        0x5B, 0x5C, 0xA3, 0xA5
    };

    private static Dictionary<string, ushort> BuildKeyCodes()
    {
        var k = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            ["return"] = 0x0D, ["enter"] = 0x0D, ["tab"] = 0x09, ["space"] = 0x20,
            ["delete"] = 0x08, ["backspace"] = 0x08, ["forwarddelete"] = 0x2E, ["del"] = 0x2E,
            ["escape"] = 0x1B, ["esc"] = 0x1B, ["home"] = 0x24, ["end"] = 0x23,
            ["pageup"] = 0x21, ["pagedown"] = 0x22,
            ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
            ["f1"] = 0x70, ["f2"] = 0x71, ["f3"] = 0x72, ["f4"] = 0x73,
            ["f5"] = 0x74, ["f6"] = 0x75, ["f7"] = 0x76, ["f8"] = 0x77,
            ["f9"] = 0x78, ["f10"] = 0x79, ["f11"] = 0x7A, ["f12"] = 0x7B,
            ["-"] = 0xBD, ["="] = 0xBB, ["["] = 0xDB, ["]"] = 0xDD,
            [";"] = 0xBA, ["'"] = 0xDE, [","] = 0xBC, ["."] = 0xBE,
            ["/"] = 0xBF, ["\\"] = 0xDC, ["`"] = 0xC0,
        };
        for (char c = 'a'; c <= 'z'; c++) k[c.ToString()] = (ushort)(0x41 + (c - 'a'));
        for (char c = '0'; c <= '9'; c++) k[c.ToString()] = (ushort)(0x30 + (c - '0'));
        return k;
    }

    private static readonly Dictionary<string, ushort> Modifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11, ["control"] = 0x11,
        ["cmd"] = 0x11, ["command"] = 0x11,
        ["alt"] = 0x12, ["option"] = 0x12, ["opt"] = 0x12,
        ["shift"] = 0x10,
        ["win"] = 0x5B, ["windows"] = 0x5B, ["super"] = 0x5B,
    };

    private static void SendKey(ushort vk, bool down)
    {
        uint flags = down ? 0u : KEYEVENTF_KEYUP;
        if (ExtendedKeys.Contains(vk)) flags |= KEYEVENTF_EXTENDEDKEY;
        var inp = new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } }
        };
        SendInput(1, new[] { inp }, Marshal.SizeOf<INPUT>());
    }

    public static string? Press(string combo)
    {
        _glideActing = true;
        try
        {
            var parts = combo.ToLowerInvariant().Replace(" ", "").Split('+', StringSplitOptions.RemoveEmptyEntries);
            var mods = new List<ushort>();
            ushort? key = null;

            foreach (var p in parts)
            {
                if (Modifiers.TryGetValue(p, out var m)) mods.Add(m);
                else if (KeyCodes.TryGetValue(p, out var k)) key = k;
                else return $"unknown key {p}";
            }
            if (key == null) return $"no key in {combo}";

            foreach (var m in mods) { SendKey(m, true); Thread.Sleep(4); }
            SendKey(key.Value, true);
            Thread.Sleep(8);
            SendKey(key.Value, false);
            for (int i = mods.Count - 1; i >= 0; i--) { Thread.Sleep(4); SendKey(mods[i], false); }
            return null;
        }
        finally
        {
            _lastGlideActionAt = DateTime.UtcNow;
            _glideActing = false;
        }
    }

    public static void Type(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(text) || ct.IsCancellationRequested) return;
        _glideActing = true;
        try
        {
            foreach (char ch in text)
            {
                if (ct.IsCancellationRequested) break;
                if (ch == '\r') continue;
                if (ch == '\n')
                {
                    SendKey(0x0D, true);
                    Thread.Sleep(5);
                    SendKey(0x0D, false);
                    Thread.Sleep(8);
                    continue;
                }

                if (ch <= 0x7F && TryGetVk(ch, out ushort vk, out bool shift))
                {
                    if (shift) SendKey(0x10, true);
                    SendKey(vk, true);
                    Thread.Sleep(4);
                    SendKey(vk, false);
                    if (shift) SendKey(0x10, false);
                }
                else
                {
                    var down = new INPUT
                    {
                        type = INPUT_KEYBOARD,
                        U = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = ch, dwFlags = KEYEVENTF_UNICODE } }
                    };
                    var up = new INPUT
                    {
                        type = INPUT_KEYBOARD,
                        U = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } }
                    };
                    SendInput(2, new[] { down, up }, Marshal.SizeOf<INPUT>());
                }
                Thread.Sleep(text.Length <= 400 ? 8 : 3);
            }
        }
        finally
        {
            _lastGlideActionAt = DateTime.UtcNow;
            _glideActing = false;
        }
    }

    private static bool TryGetVk(char ch, out ushort vk, out bool shift)
    {
        vk = 0; shift = false;
        if (ch is >= '0' and <= '9' or '+' or '-' or '*' or '/' or '=' or '.' or '(' or ')' or '%')
        {
            short res = VkKeyScanW(ch);
            if (res != -1)
            {
                byte low = (byte)(res & 0xFF);
                byte high = (byte)((res >> 8) & 0xFF);
                if ((high & 6) == 0)
                {
                    vk = low;
                    shift = (high & 1) != 0;
                    return true;
                }
            }
        }
        return false;
    }

    public static string? Media(string action)
    {
        ushort? vk = action switch
        {
            "play_pause" => 0xB3,
            "next" => 0xB0,
            "previous" => 0xB1,
            "mute" => 0xAD,
            "volume_up" => 0xAF,
            "volume_down" => 0xAE,
            _ => null
        };
        if (vk == null) return $"unknown media action {action}";
        SendKey(vk.Value, true);
        Thread.Sleep(10);
        SendKey(vk.Value, false);
        return null;
    }

    public static Point? FrontWindowCenter()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return null;
        return new Point((r.Left + r.Right) / 2, r.Top + (int)((r.Bottom - r.Top) * 0.55));
    }

    public static void Click(Point p, bool doubleClick = false, bool rightClick = false)
    {
        _glideActing = true;
        GetCursorPos(out var home);
        try
        {
            MoveMouseAbsolute(p.X, p.Y);
            Thread.Sleep(18);
            uint downFlag = rightClick ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN;
            uint upFlag = rightClick ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP;

            int count = doubleClick ? 2 : 1;
            for (int i = 0; i < count; i++)
            {
                SendMouse(downFlag, 0);
                Thread.Sleep(12);
                SendMouse(upFlag, 0);
                if (i + 1 < count) Thread.Sleep(40);
            }
        }
        finally
        {
            Thread.Sleep(15);
            SetCursorPos(home.X, home.Y);
            _lastExpectedCursor = home;
            _hasExpectedCursor = true;
            _lastGlideActionAt = DateTime.UtcNow;
            _glideActing = false;
        }
    }

    public static void Drag(Point from, Point to)
    {
        _glideActing = true;
        GetCursorPos(out var home);
        try
        {
            MoveMouseAbsolute(from.X, from.Y);
            Thread.Sleep(24);
            SendMouse(MOUSEEVENTF_LEFTDOWN, 0);
            Thread.Sleep(35);
            const int steps = 10;
            for (int i = 1; i <= steps; i++)
            {
                int ix = from.X + (to.X - from.X) * i / steps;
                int iy = from.Y + (to.Y - from.Y) * i / steps;
                MoveMouseAbsolute(ix, iy);
                Thread.Sleep(14);
            }
            SendMouse(MOUSEEVENTF_LEFTUP, 0);
        }
        finally
        {
            Thread.Sleep(20);
            SetCursorPos(home.X, home.Y);
            _lastExpectedCursor = home;
            _hasExpectedCursor = true;
            _lastGlideActionAt = DateTime.UtcNow;
            _glideActing = false;
        }
    }

    public static void Scroll(int lines, Point? at = null)
    {
        _glideActing = true;
        GetCursorPos(out var home);
        try
        {
            var target = at ?? FrontWindowCenter();
            if (target.HasValue)
            {
                MoveMouseAbsolute(target.Value.X, target.Value.Y);
                Thread.Sleep(18);
            }
            int steps = Math.Max(1, Math.Abs(lines) / 3);
            int delta = lines > 0 ? -360 : 360;
            for (int i = 0; i < steps; i++)
            {
                SendMouse(MOUSEEVENTF_WHEEL, (uint)delta);
                Thread.Sleep(12);
            }
        }
        finally
        {
            Thread.Sleep(25);
            SetCursorPos(home.X, home.Y);
            _lastExpectedCursor = home;
            _hasExpectedCursor = true;
            _lastGlideActionAt = DateTime.UtcNow;
            _glideActing = false;
        }
    }

    private static void MoveMouseAbsolute(int x, int y)
    {
        int vx = GetSystemMetrics(76); // SM_XVIRTUALSCREEN
        int vy = GetSystemMetrics(77); // SM_YVIRTUALSCREEN
        int vw = Math.Max(1, GetSystemMetrics(78)); // SM_CXVIRTUALSCREEN
        int vh = Math.Max(1, GetSystemMetrics(79)); // SM_CYVIRTUALSCREEN

        int ax = (int)Math.Round((x - vx) * 65535.0 / Math.Max(1, vw - 1));
        int ay = (int)Math.Round((y - vy) * 65535.0 / Math.Max(1, vh - 1));

        var inp = new INPUT
        {
            type = INPUT_MOUSE,
            U = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    dx = ax,
                    dy = ay,
                    dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK
                }
            }
        };
        SendInput(1, new[] { inp }, Marshal.SizeOf<INPUT>());
    }

    private static void SendMouse(uint flags, uint mouseData)
    {
        var inp = new INPUT
        {
            type = INPUT_MOUSE,
            U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = mouseData } }
        };
        SendInput(1, new[] { inp }, Marshal.SizeOf<INPUT>());
    }
}
