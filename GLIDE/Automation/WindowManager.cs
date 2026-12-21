using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Glide.Core;

namespace Glide.Automation;

/// Window snapping, arranging up to 4 windows across halves/corners/thirds,
/// Chrome profile launching, and Windows system controls (volume, dark mode, battery, lock).
public static class WindowManager
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetWindowAttributeInt(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public Point ptMinPosition;
        public Point ptMaxPosition;
        public RECT rcNormalPosition;
    }

    private const uint WM_CLOSE = 0x0010;
    private const uint GW_HWNDNEXT = 2;
    private const uint GW_OWNER = 4;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;
    private const int SW_MAXIMIZE = 3;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_CLOAKED = 14;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private static IntPtr _lastExternalHwnd = IntPtr.Zero;

    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
        "Windows.UI.Core.CoreWindow"
    };

    private static bool IsShellClass(IntPtr hwnd)
    {
        var cls = new StringBuilder(64);
        if (GetClassName(hwnd, cls, cls.Capacity) == 0) return false;
        return ShellClasses.Contains(cls.ToString());
    }

    private static bool IsStandardWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || !IsWindowVisible(hwnd)) return false;
        if (DwmGetWindowAttributeInt(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return false;
        if ((GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return false;
        if (GetWindowTextLength(hwnd) == 0) return false;
        GetWindowThreadProcessId(hwnd, out int pid);
        if (pid == Environment.ProcessId) return false;
        if (IsShellClass(hwnd)) return false;
        return true;
    }

    public static bool IsWindowMaximized(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || IsIconic(hwnd)) return false;
        if (IsZoomed(hwnd)) return true;
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (GetWindowPlacement(hwnd, ref wp) && wp.showCmd == SW_MAXIMIZE) return true;
        var wa = WorkArea(hwnd);
        var vb = VisualBounds(hwnd);
        return vb.Width >= wa.Width - 20 && vb.Height >= wa.Height - 20;
    }

    /// Snapshots the current external foreground window before Glide overlays/dashboard interact.
    public static void CaptureExternalTarget()
    {
        var fg = GetForegroundWindow();
        if (IsStandardWindow(fg))
        {
            _lastExternalHwnd = fg;
            return;
        }
        var top = TopExternalWindow();
        if (top != IntPtr.Zero) _lastExternalHwnd = top;
    }

    public static IntPtr TopExternalWindow(bool includeMinimized = false)
    {
        IntPtr cur = GetTopWindow(IntPtr.Zero);
        while (cur != IntPtr.Zero)
        {
            if (IsStandardWindow(cur) && (includeMinimized || !IsIconic(cur)))
            {
                var sb = new StringBuilder(128);
                GetWindowText(cur, sb, sb.Capacity);
                if (!sb.ToString().Equals("Program Manager", StringComparison.OrdinalIgnoreCase))
                    return cur;
            }
            cur = GetWindow(cur, GW_HWNDNEXT);
        }
        return IntPtr.Zero;
    }

    public static List<(IntPtr Hwnd, int Pid, string ProcessName, string Title)> AllWindows()
    {
        var list = new List<(IntPtr, int, string, string)>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsStandardWindow(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out int pid);
            string proc = "";
            try { proc = Process.GetProcessById(pid).ProcessName; } catch { }
            if (proc.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(proc))
            {
                var sb = new StringBuilder(256);
                GetWindowText(hwnd, sb, sb.Capacity);
                var title = sb.ToString();
                if (!title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase))
                    list.Add((hwnd, pid, proc, title));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static IntPtr FindRunningWindow(string name)
    {
        var mapped = AppsManager.Aliases.TryGetValue(name, out var a) ? a : name;
        var key = UiaHelper.Norm(mapped);
        var rawKey = UiaHelper.Norm(name);
        var wins = AllWindows();

        static int Score(string candidate, string k)
        {
            var c = UiaHelper.Norm(candidate);
            if (string.IsNullOrEmpty(c) || string.IsNullOrEmpty(k)) return 0;
            if (c == k) return 100;
            if (c.StartsWith(k)) return 70;
            if (c.Contains(k)) return 40;
            return 0;
        }

        IntPtr best = IntPtr.Zero;
        int bestScore = 0;
        foreach (var w in wins)
        {
            int s = Math.Max(
                Math.Max(Score(w.ProcessName, key), Score(w.ProcessName, rawKey)),
                Math.Max(Score(w.Title, key), Score(w.Title, rawKey)));
            if (s > bestScore)
            {
                bestScore = s;
                best = w.Hwnd;
            }
        }
        return best;
    }

    private static Rectangle WorkArea(IntPtr hwnd)
    {
        var mon = MonitorFromWindow(hwnd != IntPtr.Zero ? hwnd : GetForegroundWindow(), 2 /* MONITOR_DEFAULTTONEAREST */);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(mon, ref mi))
            return new Rectangle(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right - mi.rcWork.Left, mi.rcWork.Bottom - mi.rcWork.Top);
        var b = ScreenCapture.Bounds;
        return b;
    }

    private static Rectangle? SlotRect(string slot, Rectangle a)
    {
        int x = a.Left, y = a.Top, w = a.Width, h = a.Height;
        return slot switch
        {
            "full" or "maximize" => a,
            "left_half" => new Rectangle(x, y, w / 2, h),
            "right_half" => new Rectangle(x + w / 2, y, w / 2, h),
            "top_half" => new Rectangle(x, y, w, h / 2),
            "bottom_half" => new Rectangle(x, y + h / 2, w, h / 2),
            "top_left" => new Rectangle(x, y, w / 2, h / 2),
            "top_right" => new Rectangle(x + w / 2, y, w / 2, h / 2),
            "bottom_left" => new Rectangle(x, y + h / 2, w / 2, h / 2),
            "bottom_right" => new Rectangle(x + w / 2, y + h / 2, w / 2, h / 2),
            "left_third" => new Rectangle(x, y, w / 3, h),
            "middle_third" => new Rectangle(x + w / 3, y, w / 3, h),
            "right_third" => new Rectangle(x + 2 * w / 3, y, w / 3, h),
            "center" => new Rectangle(x + (int)(w * 0.15), y + (int)(h * 0.1), (int)(w * 0.7), (int)(h * 0.8)),
            _ => null
        };
    }

    /// Compensate for Windows 10/11 invisible drop-shadow borders so snapped windows touch cleanly.
    private static void SetVisualBounds(IntPtr hwnd, Rectangle target)
    {
        if (IsIconic(hwnd) || IsZoomed(hwnd))
            ShowWindow(hwnd, SW_RESTORE);

        SetWindowPos(hwnd, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height, SWP_NOZORDER | SWP_NOACTIVATE);

        if (GetWindowRect(hwnd, out var wr) && DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var eb, Marshal.SizeOf<RECT>()) == 0)
        {
            int leftPad = eb.Left - wr.Left;
            int topPad = eb.Top - wr.Top;
            int rightPad = wr.Right - eb.Right;
            int bottomPad = wr.Bottom - eb.Bottom;

            if (leftPad != 0 || topPad != 0 || rightPad != 0 || bottomPad != 0)
            {
                SetWindowPos(
                    hwnd,
                    IntPtr.Zero,
                    target.Left - leftPad,
                    target.Top - topPad,
                    target.Width + leftPad + rightPad,
                    target.Height + topPad + bottomPad,
                    SWP_NOZORDER | SWP_NOACTIVATE);
            }
        }
    }

    private static Rectangle VisualBounds(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var eb, Marshal.SizeOf<RECT>()) == 0)
            return new Rectangle(eb.Left, eb.Top, eb.Right - eb.Left, eb.Bottom - eb.Top);
        GetWindowRect(hwnd, out var wr);
        return new Rectangle(wr.Left, wr.Top, wr.Right - wr.Left, wr.Bottom - wr.Top);
    }

    private static bool CloseEnough(Rectangle a, Rectangle b) =>
        Math.Abs(a.Left - b.Left) < 40 && Math.Abs(a.Top - b.Top) < 40;

    public static async Task<string> PlaceAsync(string? app, string action, CancellationToken ct = default)
    {
        var act = NormalizeAction(action);

        if (act is "minimize_all" or "show_desktop")
        {
            int attempted = 0, verified = 0;
            var targets = new List<IntPtr>();
            foreach (var w in AllWindows())
            {
                if (ct.IsCancellationRequested) break;
                if (!IsIconic(w.Hwnd))
                {
                    attempted++;
                    ShowWindow(w.Hwnd, SW_MINIMIZE);
                    targets.Add(w.Hwnd);
                }
            }
            if (targets.Count > 0 && !ct.IsCancellationRequested)
            {
                await Task.Delay(60, ct);
                foreach (var h in targets)
                    if (!IsWindow(h) || IsIconic(h)) verified++;
            }
            return $"✓ minimized {verified}/{attempted} windows";
        }

        IntPtr hwnd;
        if (string.IsNullOrWhiteSpace(app))
        {
            var fg = GetForegroundWindow();
            if (IsStandardWindow(fg))
            {
                hwnd = fg;
            }
            else if (_lastExternalHwnd != IntPtr.Zero && IsStandardWindow(_lastExternalHwnd) && (act == "restore" || !IsIconic(_lastExternalHwnd)))
            {
                hwnd = _lastExternalHwnd;
            }
            else
            {
                hwnd = TopExternalWindow(includeMinimized: act == "restore");
            }
        }
        else
        {
            hwnd = FindRunningWindow(app);
        }

        if (hwnd == IntPtr.Zero)
            return string.IsNullOrWhiteSpace(app)
                ? "✗ NOT DONE: no external application window is open to act on"
                : $"✗ NOT DONE: {app} is not open. Open it first (open_app).";

        // Double check we never target Glide itself or a shell desktop window
        GetWindowThreadProcessId(hwnd, out int targetPid);
        if (targetPid == Environment.ProcessId || IsShellClass(hwnd))
            return "✗ NOT DONE: skipped desktop/assistant window";

        var sb = new StringBuilder(128);
        GetWindowText(hwnd, sb, sb.Capacity);
        var title = sb.ToString();
        var appName = string.IsNullOrWhiteSpace(app) ? (string.IsNullOrWhiteSpace(title) ? "Window" : title) : app;

        switch (act)
        {
            case "close":
                return await CloseWindowAsync(hwnd, targetPid, appName, ct);

            case "close_tab":
                AppsManager.ForceForeground(hwnd);
                await Task.Delay(50, ct);
                _ = InputSender.Press("ctrl+w");
                for (int i = 0; i < 8; i++)
                {
                    if (ct.IsCancellationRequested) break;
                    await Task.Delay(35, ct);
                    if (!IsWindow(hwnd))
                        return $"✓ SEEN: closed tab (and {appName}'s window closed)";
                }
                return $"✓ closed current tab in {appName}";

            case "minimize":
                ShowWindow(hwnd, SW_MINIMIZE);
                for (int i = 0; i < 30; i++)
                {
                    if (IsIconic(hwnd))
                        return $"✓ SEEN: {appName}'s window is minimized";
                    await Task.Delay(15, ct);
                }
                return IsIconic(hwnd) ? $"✓ SEEN: {appName}'s window is minimized" : $"✗ NOT DONE: {appName} did not minimize";

            case "restore":
                ShowWindow(hwnd, SW_RESTORE);
                AppsManager.ForceForeground(hwnd);
                for (int i = 0; i < 15 && IsIconic(hwnd); i++)
                    await Task.Delay(15, ct);
                return !IsIconic(hwnd) ? $"✓ SEEN: {appName}'s window is restored" : $"✗ NOT DONE: {appName} remained minimized";

            default:
                return await MoveAsync(hwnd, appName, act, ct);
        }
    }

    private static string NormalizeAction(string raw)
    {
        var a = raw.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");
        return a switch
        {
            "close_window" or "closewindow" or "quit_window" or "band" or "band_karo" => "close",
            "closetab" => "close_tab",
            "unminimize" => "restore",
            "maximize" => "full",
            _ => a
        };
    }

    private static async Task<string> CloseWindowAsync(IntPtr hwnd, int targetPid, string appName, CancellationToken ct)
    {
        bool wasIconicBefore = IsIconic(hwnd);
        if (!PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero))
            return $"✗ NOT DONE: could not send close request to {appName}";

        for (int i = 0; i < 50; i++)
        {
            if (ct.IsCancellationRequested)
                return $"cancelled waiting for {appName} to close";

            await Task.Delay(15, ct);

            if (!IsWindow(hwnd) || (!IsWindowVisible(hwnd) && !IsIconic(hwnd)))
            {
                if (_lastExternalHwnd == hwnd) _lastExternalHwnd = IntPtr.Zero;
                return $"✓ SEEN: closed {appName}'s window";
            }

            if (HasPendingModalDialog(hwnd, targetPid, out var dialogTitle))
                return $"⚠ PENDING CONFIRMATION: {appName} opened a confirmation dialog (\"{dialogTitle}\") — waiting for user decision so unsaved work is preserved";
        }

        if (!IsWindow(hwnd) || !IsWindowVisible(hwnd))
        {
            if (_lastExternalHwnd == hwnd) _lastExternalHwnd = IntPtr.Zero;
            return $"✓ SEEN: closed {appName}'s window";
        }

        if (IsIconic(hwnd) && !wasIconicBefore)
            return $"✗ NOT DONE: {appName}'s window became minimized instead of closing";

        return $"✗ NOT DONE: {appName}'s window is still open";
    }

    private static bool HasPendingModalDialog(IntPtr parentHwnd, int targetPid, out string dialogTitle)
    {
        var popup = GetLastActivePopup(parentHwnd);
        if (popup != IntPtr.Zero && popup != parentHwnd && IsWindowVisible(popup))
        {
            var sb = new StringBuilder(128);
            GetWindowText(popup, sb, sb.Capacity);
            dialogTitle = sb.Length > 0 ? sb.ToString() : "Save / Confirm";
            return true;
        }

        string found = "";
        EnumWindows((w, _) =>
        {
            if (w == parentHwnd || !IsWindowVisible(w)) return true;
            GetWindowThreadProcessId(w, out int pid);
            if (pid != targetPid) return true;
            var cls = new StringBuilder(64);
            GetClassName(w, cls, cls.Capacity);
            var c = cls.ToString();
            if (c == "#32770" || GetWindow(w, GW_OWNER) == parentHwnd || c.Contains("ContentDialog", StringComparison.OrdinalIgnoreCase))
            {
                var sb = new StringBuilder(128);
                GetWindowText(w, sb, sb.Capacity);
                var t = sb.ToString();
                if (!string.IsNullOrWhiteSpace(t))
                {
                    found = t;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);

        dialogTitle = found;
        return !string.IsNullOrEmpty(found);
    }

    private static async Task<string> MoveAsync(IntPtr hwnd, string appName, string action, CancellationToken ct)
    {
        var target = SlotRect(action, WorkArea(hwnd));
        if (target == null) return $"error: unknown window action {action}";

        if (action is "full" or "maximize")
        {
            if (ct.IsCancellationRequested) return "cancelled";
            ShowWindow(hwnd, SW_MAXIMIZE);
            AppsManager.ForceForeground(hwnd);
            for (int i = 0; i < 30; i++)
            {
                if (ct.IsCancellationRequested) return "cancelled";
                if (IsWindowMaximized(hwnd))
                    return $"✓ SEEN: {appName} is now maximized";
                await Task.Delay(15, ct);
            }
            // Retry once if focus activation interfered
            if (!ct.IsCancellationRequested)
            {
                ShowWindow(hwnd, SW_MAXIMIZE);
                await Task.Delay(120, ct);
            }
            return IsWindowMaximized(hwnd)
                ? $"✓ SEEN: {appName} is now maximized"
                : $"✗ NOT DONE: {appName} did not maximize (it may disallow maximization)";
        }

        SetVisualBounds(hwnd, target.Value);
        for (int i = 0; i < 4; i++)
        {
            if (CloseEnough(VisualBounds(hwnd), target.Value)) break;
            await Task.Delay(120, ct);
            SetVisualBounds(hwnd, target.Value);
        }
        AppsManager.ForceForeground(hwnd);

        return CloseEnough(VisualBounds(hwnd), target.Value)
            ? $"✓ SEEN: {appName} now fills the {action.Replace('_', ' ')} of the screen"
            : $"✗ NOT DONE: {appName} did not move to {action} (it may not allow resizing)";
    }

    public static async Task<string> ArrangeAsync(List<(string App, string Slot, string? Profile, bool NewWindow)> items)
    {
        var outLines = new List<string>();
        var placed = new HashSet<IntPtr>();

        foreach (var it in items)
        {
            bool isChrome = UiaHelper.Norm(it.App).Contains("chrome");
            var existing = AllWindows().Where(w =>
                UiaHelper.Norm(w.ProcessName).Contains(UiaHelper.Norm(it.App)) ||
                UiaHelper.Norm(w.Title).Contains(UiaHelper.Norm(it.App))).ToList();
            var oldSet = existing.Select(e => e.Hwnd).ToHashSet();

            IntPtr target = IntPtr.Zero;
            if (!string.IsNullOrWhiteSpace(it.Profile) && isChrome)
            {
                var r = OpenChromeProfile(it.Profile);
                if (r.StartsWith("✗")) { outLines.Add(r); continue; }
                target = await WaitForNewWindowAsync(oldSet);
            }
            else if (existing.Count == 0)
            {
                _ = await AppsManager.OpenAsync(it.App);
                await Task.Delay(500);
                target = FindRunningWindow(it.App);
            }
            else
            {
                var free = existing.FirstOrDefault(w => !placed.Contains(w.Hwnd)).Hwnd;
                if (free != IntPtr.Zero && !it.NewWindow)
                {
                    target = free;
                }
                else
                {
                    AppsManager.ForceForeground(existing[0].Hwnd);
                    await Task.Delay(120);
                    _ = InputSender.Press("ctrl+n");
                    target = await WaitForNewWindowAsync(oldSet);
                }
            }

            if (target == IntPtr.Zero)
            {
                outLines.Add($"{it.App} → {it.Slot}: ✗ NOT DONE: no window to move");
                continue;
            }

            var res = await MoveAsync(target, it.App, it.Slot, CancellationToken.None);
            placed.Add(target);
            outLines.Add($"{it.App} → {it.Slot}: {res}");
        }
        return string.Join("\n", outLines);
    }

    private static async Task<IntPtr> WaitForNewWindowAsync(HashSet<IntPtr> oldSet)
    {
        for (int i = 0; i < 32; i++)
        {
            var fresh = AllWindows().FirstOrDefault(w => !oldSet.Contains(w.Hwnd)).Hwnd;
            if (fresh != IntPtr.Zero) return fresh;
            await Task.Delay(125);
        }
        return IntPtr.Zero;
    }

    public static string OpenChromeProfile(string wanted)
    {
        var localState = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Google", "Chrome", "User Data", "Local State");

        if (!File.Exists(localState))
            return "✗ NOT DONE: could not read Chrome's profiles";

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(localState));
            var infoCache = doc.RootElement.GetProperty("profile").GetProperty("info_cache");
            var w = UiaHelper.Norm(wanted);

            int ScoreField(string? val, int top)
            {
                if (string.IsNullOrEmpty(val)) return 0;
                var n = UiaHelper.Norm(val);
                if (n == w) return top;
                if (n.StartsWith(w + " ") || n.StartsWith(w)) return top - 20;
                if (n.Split(' ').Contains(w)) return top - 40;
                if (n.Contains(w)) return top - 60;
                return 0;
            }

            string? bestKey = null;
            string bestDisplay = "";
            int bestScore = 0;

            foreach (var prop in infoCache.EnumerateObject())
            {
                var name = prop.Value.TryGetProperty("name", out var np) ? np.GetString() : "";
                var gaia = prop.Value.TryGetProperty("gaia_name", out var gp) ? gp.GetString() : "";
                int best = Math.Max(ScoreField(name, 100), ScoreField(gaia, 80));
                int total = best > 0 ? best * 10 + (prop.Name == "Default" ? 5 : 0) : 0;
                if (total > bestScore)
                {
                    bestScore = total;
                    bestKey = prop.Name;
                    bestDisplay = string.IsNullOrEmpty(name) ? prop.Name : name!;
                }
            }

            if (bestKey == null)
                return $"✗ NOT DONE: no Chrome profile called {wanted}";

            var chromePath = AppsManager.FindExecutablePath("chrome.exe") ?? "chrome.exe";
            Process.Start(new ProcessStartInfo(chromePath, $"--profile-directory=\"{bestKey}\" --new-window")
            {
                UseShellExecute = true
            });
            return $"opened Chrome profile \"{bestDisplay}\"";
        }
        catch
        {
            return "✗ NOT DONE: could not read Chrome's profiles";
        }
    }
}

/// Windows system settings: volume, mute/unmute, dark/light mode, battery, lock screen.
public static class SystemTools
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("user32.dll")]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    public static string Act(string action, int? value)
    {
        try
        {
            switch (action)
            {
                case "volume":
                {
                    int v = Math.Clamp(value ?? 50, 0, 100);
                    using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
                    using var dev = enumerator.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
                    dev.AudioEndpointVolume.Mute = false;
                    dev.AudioEndpointVolume.MasterVolumeLevelScalar = v / 100f;
                    int actual = (int)Math.Round(dev.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
                    return $"✓ volume is now {actual}%";
                }
                case "mute":
                {
                    using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
                    using var dev = enumerator.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
                    dev.AudioEndpointVolume.Mute = true;
                    return dev.AudioEndpointVolume.Mute ? "✓ sound muted" : "✗ could not mute";
                }
                case "unmute":
                {
                    using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
                    using var dev = enumerator.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
                    dev.AudioEndpointVolume.Mute = false;
                    int actual = (int)Math.Round(dev.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
                    return $"✓ sound on, volume {actual}%";
                }
                case "dark_mode" or "light_mode" or "toggle_dark_mode":
                {
                    const string subKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
                    using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: true);
                    if (key == null) return "✗ NOT DONE: could not open personalization registry key";
                    int cur = (int)(key.GetValue("AppsUseLightTheme") ?? 1);
                    int next = action == "dark_mode" ? 0 : action == "light_mode" ? 1 : (cur == 0 ? 1 : 0);
                    key.SetValue("AppsUseLightTheme", next, RegistryValueKind.DWord);
                    key.SetValue("SystemUsesLightTheme", next, RegistryValueKind.DWord);
                    SendMessageTimeout(new IntPtr(0xFFFF), 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, "ImmersiveColorSet", 2, 1000, out _);
                    return $"✓ dark mode is now {(next == 0 ? "on" : "off")}";
                }
                case "battery":
                {
                    if (!GetSystemPowerStatus(out var s)) return "✗ could not read battery status";
                    var ac = s.ACLineStatus == 1 ? "plugged in" : "on battery";
                    var pct = s.BatteryLifePercent <= 100 ? $"{s.BatteryLifePercent}%" : "unknown";
                    return $"Battery: {pct}, {ac}";
                }
                case "lock_screen":
                    LockWorkStation();
                    return "✓ screen locked";
                default:
                    return $"error: unknown system action {action}";
            }
        }
        catch (Exception ex)
        {
            return $"error: {ex.Message}";
        }
    }
}
