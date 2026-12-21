using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Glide.Core;

namespace Glide.Automation;

/// Opens Windows apps, Start Menu shortcuts, websites, and direct site searches.
public static class AppsManager
{
    public static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Google Chrome", ["google chrome"] = "Google Chrome",
        ["settings"] = "ms-settings:", ["system settings"] = "ms-settings:", ["system preferences"] = "ms-settings:",
        ["vscode"] = "Visual Studio Code", ["vs code"] = "Visual Studio Code", ["code"] = "Visual Studio Code",
        ["whatsapp"] = "WhatsApp", ["notes"] = "notepad", ["notepad"] = "notepad", ["textedit"] = "notepad",
        ["terminal"] = "wt", ["windows terminal"] = "wt", ["cmd"] = "cmd", ["powershell"] = "powershell",
        ["finder"] = "explorer", ["explorer"] = "explorer", ["file explorer"] = "explorer",
        ["mail"] = "Outlook", ["calendar"] = "Outlook", ["music"] = "Spotify",
        ["photos"] = "ms-photos:", ["calculator"] = "calc", ["calc"] = "calc",
        ["edge"] = "Microsoft Edge", ["microsoft edge"] = "Microsoft Edge",
        ["brave"] = "Brave", ["firefox"] = "Firefox", ["arc"] = "Arc",
        ["slack"] = "Slack", ["spotify"] = "Spotify", ["zoom"] = "Zoom",
        ["figma"] = "Figma", ["notion"] = "Notion", ["telegram"] = "Telegram",
        ["discord"] = "Discord", ["paint"] = "mspaint", ["snipping tool"] = "SnippingTool",
        ["task manager"] = "taskmgr", ["activity monitor"] = "taskmgr",
        ["claude"] = "Claude", ["chatgpt"] = "ChatGPT",
    };

    public static readonly Dictionary<string, string> Sites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = "https://www.youtube.com", ["gmail"] = "https://mail.google.com", ["google"] = "https://www.google.com",
        ["instagram"] = "https://www.instagram.com", ["insta"] = "https://www.instagram.com",
        ["facebook"] = "https://www.facebook.com", ["linkedin"] = "https://www.linkedin.com",
        ["twitter"] = "https://x.com", ["x"] = "https://x.com", ["netflix"] = "https://www.netflix.com",
        ["amazon"] = "https://www.amazon.in", ["flipkart"] = "https://www.flipkart.com",
        ["github"] = "https://github.com", ["reddit"] = "https://www.reddit.com",
        ["google drive"] = "https://drive.google.com", ["drive"] = "https://drive.google.com",
        ["google docs"] = "https://docs.google.com", ["google sheets"] = "https://sheets.google.com",
        ["sheets"] = "https://sheets.google.com", ["google calendar"] = "https://calendar.google.com",
        ["google meet"] = "https://meet.google.com", ["maps"] = "https://maps.google.com",
        ["google maps"] = "https://maps.google.com", ["hotstar"] = "https://www.hotstar.com",
        ["zomato"] = "https://www.zomato.com", ["swiggy"] = "https://www.swiggy.com",
        ["wikipedia"] = "https://www.wikipedia.org", ["perplexity"] = "https://www.perplexity.ai",
        ["flipkart minutes"] = "https://www.flipkart.com/grocery-supermart-store?marketplace=HYPERLOCAL",
        ["flipkart minutes cart"] = "https://www.flipkart.com/viewcart?marketplace=HYPERLOCAL",
        ["flipkart cart"] = "https://www.flipkart.com/viewcart",
        ["amazon cart"] = "https://www.amazon.in/gp/cart/view.html",
        ["chatgpt"] = "https://chatgpt.com", ["google flights"] = "https://www.google.com/travel/flights",
    };

    public static readonly Dictionary<string, string> SearchUrls = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = "https://www.youtube.com/results?search_query={0}",
        ["google"] = "https://www.google.com/search?q={0}",
        ["amazon"] = "https://www.amazon.in/s?k={0}",
        ["flipkart"] = "https://www.flipkart.com/search?q={0}",
        ["flipkart minutes"] = "https://www.flipkart.com/search?q={0}&marketplace=HYPERLOCAL",
        ["minutes"] = "https://www.flipkart.com/search?q={0}&marketplace=HYPERLOCAL",
        ["amazon fresh"] = "https://www.amazon.in/s?k={0}&i=nowstore",
        ["blinkit"] = "https://blinkit.com/s/?q={0}",
        ["zepto"] = "https://www.zeptonow.com/search?query={0}",
        ["google flights"] = "https://www.google.com/travel/flights?q={0}",
        ["flights"] = "https://www.google.com/travel/flights?q={0}",
        ["instagram"] = "https://www.instagram.com/explore/search/keyword/?q={0}",
        ["maps"] = "https://www.google.com/maps/search/{0}",
        ["wikipedia"] = "https://en.wikipedia.org/w/index.php?search={0}",
        ["github"] = "https://github.com/search?q={0}",
        ["reddit"] = "https://www.reddit.com/search/?q={0}",
        ["twitter"] = "https://x.com/search?q={0}", ["x"] = "https://x.com/search?q={0}",
        ["linkedin"] = "https://www.linkedin.com/search/results/all/?keywords={0}",
        ["spotify"] = "https://open.spotify.com/search/{0}",
        ["gmail"] = "https://mail.google.com/mail/u/0/#search/{0}",
        ["images"] = "https://www.google.com/search?tbm=isch&q={0}",
        ["news"] = "https://news.google.com/search?q={0}",
        ["swiggy"] = "https://www.swiggy.com/search?query={0}",
        ["zomato"] = "https://www.zomato.com/search?q={0}",
    };

    private static readonly Dictionary<string, string> BrowserExes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "chrome.exe", ["google chrome"] = "chrome.exe",
        ["edge"] = "msedge.exe", ["microsoft edge"] = "msedge.exe",
        ["brave"] = "brave.exe", ["firefox"] = "firefox.exe",
    };

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    public static void ForceForeground(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        // Only restore if minimized; calling SW_RESTORE unconditionally un-maximizes zoomed windows!
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9);
        var fg = GetForegroundWindow();
        uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
        uint curThread = GetCurrentThreadId();
        if (fgThread != 0 && fgThread != curThread)
            AttachThreadInput(curThread, fgThread, true);
        SetForegroundWindow(hwnd);
        if (fgThread != 0 && fgThread != curThread)
            AttachThreadInput(curThread, fgThread, false);
    }

    public static string? FindStartMenuShortcut(string name)
    {
        var want = Aliases.TryGetValue(name, out var alias) ? alias : name;
        var key = UiaHelper.Norm(want);
        if (string.IsNullOrEmpty(key)) return null;

        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        };

        string? bestPath = null;
        int bestScore = 0;

        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    var stem = UiaHelper.Norm(Path.GetFileNameWithoutExtension(file));
                    int score = stem == key ? 100 : stem.StartsWith(key) ? 70 : stem.Contains(key) ? 40 : 0;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPath = file;
                    }
                }
            }
            catch { }
        }
        return bestPath;
    }

    public static string? FindExecutablePath(string exeName)
    {
        var subKeys = new[]
        {
            $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}",
            $@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\{exeName}",
        };
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var sk in subKeys)
            {
                using var k = hive.OpenSubKey(sk);
                var val = k?.GetValue(null) as string;
                if (!string.IsNullOrEmpty(val))
                {
                    val = val.Trim('"');
                    if (File.Exists(val)) return val;
                }
            }
        }
        return null;
    }

    public static async Task<string> OpenAsync(string name)
    {
        var n = name.Trim();
        var target = Aliases.TryGetValue(n, out var mapped) ? mapped : n;

        // If the app is already running with a visible window, bring it forward first.
        var existing = WindowManager.FindRunningWindow(n);
        if (existing != IntPtr.Zero)
        {
            ForceForeground(existing);
            await Task.Delay(150);
            return $"opened {n}";
        }

        // URI scheme (ms-settings:, ms-photos:)
        if (target.EndsWith(':'))
        {
            try
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                await Task.Delay(600);
                return $"opened {n}";
            }
            catch (Exception ex) { return $"error: {ex.Message}"; }
        }

        // Direct system exe or App Paths
        var exeName = target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target : target + ".exe";
        var appPath = FindExecutablePath(exeName);
        if (appPath != null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(appPath) { UseShellExecute = true });
                await WaitReadyAsync(n);
                return $"opened {Path.GetFileNameWithoutExtension(appPath)}";
            }
            catch (Exception ex) { return $"error: {ex.Message}"; }
        }

        // Start Menu shortcut
        var lnk = FindStartMenuShortcut(n);
        if (lnk != null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(lnk) { UseShellExecute = true });
                await WaitReadyAsync(Path.GetFileNameWithoutExtension(lnk));
                return $"opened {Path.GetFileNameWithoutExtension(lnk)}";
            }
            catch (Exception ex) { return $"error: {ex.Message}"; }
        }

        // Try launching known shell executable directly (calc, notepad, explorer, wt, cmd)
        try
        {
            var psi = new ProcessStartInfo(target) { UseShellExecute = true };
            Process.Start(psi);
            await WaitReadyAsync(n);
            return $"opened {n}";
        }
        catch { }

        // Fallback to known website
        if (Sites.TryGetValue(n, out var siteUrl))
            return await OpenUrlAsync(siteUrl, null);

        return $"error: no app called {n} is installed. Use open_url for a website.";
    }

    private static async Task WaitReadyAsync(string name)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            var hwnd = WindowManager.FindRunningWindow(name);
            if (hwnd != IntPtr.Zero)
            {
                ForceForeground(hwnd);
                await Task.Delay(180);
                return;
            }
            await Task.Delay(90);
        }
        TraceLog.Log("app_not_ready", new Dictionary<string, object?> { ["app"] = name });
    }

    public static async Task<string> OpenUrlAsync(string raw, string? browser)
    {
        var s = raw.Trim();
        if (!s.Contains("://")) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri))
            return $"error: bad url {raw}";

        try
        {
            string? browserExe = null;
            if (!string.IsNullOrWhiteSpace(browser) && BrowserExes.TryGetValue(browser.Trim(), out var mappedExe))
                browserExe = FindExecutablePath(mappedExe) ?? mappedExe;

            if (browserExe != null)
            {
                Process.Start(new ProcessStartInfo(browserExe, $"\"{uri.AbsoluteUri}\"") { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            await Task.Delay(350);
            return $"opened {uri.AbsoluteUri}";
        }
        catch (Exception ex)
        {
            return $"error: {ex.Message}";
        }
    }

    public static Task<string> SearchAsync(string site, string query, string? browser)
    {
        var key = site.ToLowerInvariant().Replace(".com", "").Replace("_", " ").Trim();
        var encoded = Uri.EscapeDataString(query);
        if (SearchUrls.TryGetValue(key, out var template))
            return OpenUrlAsync(string.Format(template, encoded), browser);
        return OpenUrlAsync($"https://www.google.com/search?q={encoded}+site:{Uri.EscapeDataString(key)}", browser);
    }
}
