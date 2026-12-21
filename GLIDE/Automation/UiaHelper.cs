using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using Glide.Core;
using Glide.Overlay;
using Point = System.Drawing.Point;

namespace Glide.Automation;

/// Reads the foreground window via Windows UI Automation (no screenshot needed).
public static class UiaHelper
{
    public sealed class Item
    {
        public required AutomationElement Element { get; init; }
        public required string Role { get; init; }
        public required string Label { get; init; }
        public required RectangleF Frame { get; init; }
        public string? Url { get; init; }
        public bool InPage { get; init; }
        public Point Center => new((int)(Frame.Left + Frame.Width / 2f), (int)(Frame.Top + Frame.Height / 2f));
        public bool IsField => Role is "TextField" or "SearchField" or "TextArea" or "ComboBox" or "Edit";
    }

    public static List<Item> LastItems { get; set; } = new();

    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "firefox", "opera", "vivaldi", "arc", "chromium"
    };

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    public static (IntPtr Hwnd, int Pid, string ProcessName, string Title) FrontWindowInfo()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return (IntPtr.Zero, 0, "", "");
        GetWindowThreadProcessId(hwnd, out int pid);
        string proc = "";
        try { proc = Process.GetProcessById(pid).ProcessName; } catch { }
        var sb = new StringBuilder(512);
        GetWindowText(hwnd, sb, sb.Capacity);
        return (hwnd, pid, proc, sb.ToString());
    }

    public static bool FrontIsBrowser => BrowserProcesses.Contains(FrontWindowInfo().ProcessName);
    public static string FrontWindowTitle => FrontWindowInfo().Title;
    public static string FrontAppName => FrontWindowInfo().ProcessName;

    private static string RoleName(ControlType ct)
    {
        if (ct == ControlType.Button) return "Button";
        if (ct == ControlType.Hyperlink) return "Link";
        if (ct == ControlType.Edit) return "TextField";
        if (ct == ControlType.Document) return "WebArea";
        if (ct == ControlType.ComboBox) return "ComboBox";
        if (ct == ControlType.MenuItem) return "MenuItem";
        if (ct == ControlType.CheckBox) return "CheckBox";
        if (ct == ControlType.RadioButton) return "RadioButton";
        if (ct == ControlType.TabItem) return "Tab";
        if (ct == ControlType.DataItem || ct == ControlType.ListItem) return "Row";
        if (ct == ControlType.Image) return "Image";
        if (ct == ControlType.Slider) return "Slider";
        if (ct == ControlType.Text) return "StaticText";
        return ct.ProgrammaticName.Replace("ControlType.", "");
    }

    private static bool IsActionable(ControlType ct) =>
        ct == ControlType.Button || ct == ControlType.Hyperlink || ct == ControlType.Edit ||
        ct == ControlType.ComboBox || ct == ControlType.MenuItem || ct == ControlType.CheckBox ||
        ct == ControlType.RadioButton || ct == ControlType.TabItem || ct == ControlType.ListItem ||
        ct == ControlType.DataItem || ct == ControlType.Image || ct == ControlType.Slider ||
        ct == ControlType.Text || ct == ControlType.HeaderItem || ct == ControlType.Spinner;

    private static AutomationElement? VisibleDocument(AutomationElement win, Rect winRect)
    {
        if (winRect.IsEmpty || winRect.Width < 100 || winRect.Height < 150) return null;
        var walker = TreeWalker.ControlViewWalker;
        foreach (double py in new[] { 0.55, 0.7, 0.4 })
        {
            try
            {
                var pt = new System.Windows.Point(winRect.Left + winRect.Width / 2.0, winRect.Top + winRect.Height * py);
                var hit = AutomationElement.FromPoint(pt);
                var cur = hit;
                for (int i = 0; i < 45 && cur != null; i++)
                {
                    if (cur.Current.ControlType == ControlType.Document) return cur;
                    if (cur == win) break;
                    cur = walker.GetParent(cur);
                }
            }
            catch { }
        }
        return null;
    }

    private static AutomationElement? ShallowDocument(AutomationElement root)
    {
        try
        {
            return root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
        }
        catch { return null; }
    }

    public static List<Item> Items(int limit = 400, double budgetSeconds = 0.65, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return new();
        var (hwnd, pid, _, _) = FrontWindowInfo();
        if (hwnd == IntPtr.Zero || pid == Process.GetCurrentProcess().Id) return new();

        try
        {
            var win = AutomationElement.FromHandle(hwnd);
            if (win == null) return new();

            var winRect = win.Current.BoundingRectangle;
            var visible = ScreenCapture.Bounds;
            var winBox = winRect.IsEmpty
                ? new RectangleF(visible.Left, visible.Top, visible.Width, visible.Height)
                : new RectangleF((float)winRect.Left, (float)winRect.Top, (float)winRect.Width, (float)winRect.Height);

            var cache = new CacheRequest();
            cache.Add(AutomationElement.NameProperty);
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            cache.Add(ValuePattern.Pattern);
            cache.Add(ValuePattern.ValueProperty);
            cache.TreeScope = TreeScope.Element | TreeScope.Children;

            var deadline = DateTime.UtcNow.AddSeconds(budgetSeconds);
            var page = new List<Item>();
            var chrome = new List<Item>();
            var queue = new Queue<(AutomationElement El, bool InPage)>();

            var doc = FrontIsBrowser ? (VisibleDocument(win, winRect) ?? ShallowDocument(win)) : null;
            if (doc != null)
            {
                queue.Enqueue((doc, true));
                queue.Enqueue((win, false));
            }
            else
            {
                queue.Enqueue((win, false));
            }

            var seen = new HashSet<string>();
            int visited = 0;

            using (cache.Activate())
            {
                while (!ct.IsCancellationRequested && queue.Count > 0 && page.Count + chrome.Count < limit && DateTime.UtcNow < deadline && visited < 5000)
                {
                    var (el, inPage) = queue.Dequeue();
                    string rid;
                    try
                    {
                        rid = string.Join(",", el.GetRuntimeId());
                    }
                    catch { continue; }
                    if (!seen.Add(rid)) continue;
                    visited++;

                    try
                    {
                        var updated = el.GetUpdatedCache(cache);
                        var ctype = updated.Cached.ControlType;
                        bool nowInPage = inPage || ctype == ControlType.Document;
                        var br = updated.Cached.BoundingRectangle;
                        bool offscreen = updated.Cached.IsOffscreen;

                        if (!offscreen && !br.IsEmpty && br.Width > 2 && br.Height > 2 && IsActionable(ctype))
                        {
                            var f = new RectangleF((float)br.Left, (float)br.Top, (float)br.Width, (float)br.Height);
                            var screenRect = new RectangleF(visible.Left, visible.Top, visible.Width, visible.Height);
                            if (f.IntersectsWith(winBox) && f.IntersectsWith(screenRect))
                            {
                                var label = (updated.Cached.Name ?? "").Trim();
                                string? url = null;
                                if (updated.TryGetCachedPattern(ValuePattern.Pattern, out var vpObj) && vpObj is ValuePattern vp)
                                {
                                    url = vp.Cached.Value;
                                    if (string.IsNullOrEmpty(label) && ctype == ControlType.Text && !string.IsNullOrWhiteSpace(url))
                                        label = url.Trim();
                                }
                                if (label.Length > 80) label = label[..80];

                                if (!string.IsNullOrEmpty(label) || ctype == ControlType.Edit || ctype == ControlType.ComboBox)
                                {
                                    var item = new Item
                                    {
                                        Element = el,
                                        Role = RoleName(ctype),
                                        Label = label,
                                        Frame = f,
                                        Url = url,
                                        InPage = nowInPage
                                    };
                                    if (nowInPage) page.Add(item);
                                    else chrome.Add(item);
                                }
                            }
                        }

                        var children = updated.CachedChildren;
                        for (int i = 0; i < children.Count; i++)
                            queue.Enqueue((children[i], nowInPage));
                    }
                    catch { }
                }
            }

            page.Sort((a, b) =>
            {
                int ra = (int)((a.Frame.Top + a.Frame.Height / 2f) / 18f);
                int rb = (int)((b.Frame.Top + b.Frame.Height / 2f) / 18f);
                return ra != rb ? ra.CompareTo(rb) : a.Frame.Left.CompareTo(b.Frame.Left);
            });

            var linkNames = page.Where(i => i.Role != "StaticText").Select(i => Norm(i.Label)).ToHashSet();
            page = page.Where(i => i.Role != "StaticText" || !linkNames.Contains(Norm(i.Label))).ToList();

            var combined = new List<Item>(160);
            combined.AddRange(page);
            combined.AddRange(chrome.Take(page.Count == 0 ? 60 : 10));
            return combined.Take(160).ToList();
        }
        catch
        {
            return new();
        }
    }

    public static List<(string Label, string Url)> Links(string filter)
    {
        var outList = new List<(string, string)>();
        var seen = new HashSet<string>();
        foreach (var it in Items(400, 1.2))
        {
            if (!it.InPage || it.Role != "Link") continue;
            var url = it.Url;
            if (string.IsNullOrWhiteSpace(url))
            {
                try
                {
                    if (it.Element.TryGetCurrentPattern(ValuePattern.Pattern, out var vpObj) && vpObj is ValuePattern vp)
                        url = vp.Current.Value;
                }
                catch { }
            }
            if (string.IsNullOrWhiteSpace(url)) continue;
            if (!string.IsNullOrEmpty(filter) && !url.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            if (seen.Add(url)) outList.Add((it.Label, url));
        }
        return outList;
    }

    public static int PageSignature()
    {
        var hc = new HashCode();
        foreach (var it in Items(160, 0.25).Where(i => i.InPage))
        {
            hc.Add(it.Label);
            hc.Add((int)it.Frame.Left);
            hc.Add((int)it.Frame.Top);
        }
        return hc.ToHashCode();
    }

    public static string Describe(List<Item> items, Rectangle screen)
    {
        var lines = new List<string>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            int x = (int)((it.Center.X - screen.Left) / (double)Math.Max(1, screen.Width) * 1000.0);
            int y = (int)((it.Center.Y - screen.Top) / (double)Math.Max(1, screen.Height) * 1000.0);
            lines.Add($"#{i} {(it.InPage ? "" : "browser-")}{it.Role.ToLowerInvariant()} \"{it.Label}\" @{x},{y}");
        }
        return string.Join("\n", lines);
    }

    public static string Norm(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var normalized = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        bool inSpace = false;
        foreach (char c in normalized)
        {
            var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
                inSpace = false;
            }
            else if (!inSpace && sb.Length > 0)
            {
                sb.Append(' ');
                inSpace = true;
            }
        }
        return sb.ToString().Trim();
    }

    public static Item? Find(string target, List<Item> items)
    {
        var t = Norm(target);
        if (string.IsNullOrEmpty(t)) return null;

        Item? best = null;
        int bestScore = 0;
        foreach (var it in items)
        {
            var l = Norm(it.Label);
            if (string.IsNullOrEmpty(l)) continue;
            int s = 0;
            if (l == t) s = 100;
            else if (l.StartsWith(t)) s = 70;
            else if (l.Contains(t)) s = 50;
            else if (t.Contains(l) && l.Length >= 3) s = 30;
            else continue;

            if (it.Role is "Button" or "Link" or "MenuItem" or "Tab" or "SearchField" or "TextField") s += 10;
            if (it.Role == "StaticText") s -= 5;
            if (it.InPage) s += 5;

            if (s > bestScore)
            {
                bestScore = s;
                best = it;
            }
        }
        return best;
    }

    public static void ShowCursor(Point p, string label, RectangleF? highlight = null, CursorFeedbackKind kind = CursorFeedbackKind.Click)
    {
        var shortLabel = label.Length > 28 ? label[..27] + "…" : label;
        CursorOverlayWindow.Shared.FlyTo(p.X, p.Y, shortLabel, highlight, kind);
    }

    /// Waits briefly (cancellable) so the flying character visually lands on the target before the physical click fires.
    public static void WaitArrival(CancellationToken ct, int ms = 165)
    {
        if (ct.IsCancellationRequested || ms <= 0) return;
        if (ct.CanBeCanceled)
            ct.WaitHandle.WaitOne(ms);
        else
            Thread.Sleep(ms);
    }

    public static string GetSelectedText()
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused != null && focused.TryGetCurrentPattern(TextPattern.Pattern, out var tpObj) && tpObj is TextPattern tp)
            {
                var ranges = tp.GetSelection();
                if (ranges != null && ranges.Length > 0)
                {
                    var txt = string.Join("\n", ranges.Select(r => r.GetText(4000))).Trim();
                    if (!string.IsNullOrEmpty(txt)) return txt;
                }
            }
        }
        catch { }
        return "";
    }

    public static string Activate(Item it, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return "cancelled";
        ShowCursor(it.Center, it.Label, it.Frame, it.IsField ? CursorFeedbackKind.Type : CursorFeedbackKind.Click);
        WaitArrival(ct);
        if (ct.IsCancellationRequested) return "cancelled";
        if (it.IsField)
        {
            try { it.Element.SetFocus(); } catch { }
            InputSender.Click(it.Center);
            return $"focused {it.Role} \"{it.Label}\"";
        }

        int? before = FrontIsBrowser ? PageSignature() : null;
        try
        {
            if (it.Element.TryGetCurrentPattern(InvokePattern.Pattern, out var invObj) && invObj is InvokePattern inv)
            {
                inv.Invoke();
                if (before.HasValue)
                {
                    for (int s = 0; s < 15 && !ct.IsCancellationRequested; s++)
                    {
                        Thread.Sleep(30);
                        if (PageSignature() != before.Value)
                            return $"pressed \"{it.Label}\"";
                    }
                    if (!ct.IsCancellationRequested && PageSignature() == before.Value)
                    {
                        InputSender.Click(it.Center);
                        TraceLog.Log("press_fallback_click", new Dictionary<string, object?> { ["label"] = it.Label });
                        return $"clicked \"{it.Label}\" (the press alone did nothing)";
                    }
                }
                return $"pressed \"{it.Label}\"";
            }
        }
        catch { }

        if (ct.IsCancellationRequested) return "cancelled";
        InputSender.Click(it.Center);
        return $"clicked \"{it.Label}\"";
    }
}
