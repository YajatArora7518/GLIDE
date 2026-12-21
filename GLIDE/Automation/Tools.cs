using System.Drawing;
using System.Text.Json;
using Glide.Core;
using Glide.Overlay;

namespace Glide.Automation;

public sealed record ToolResult(string Text, byte[]? Jpeg = null, bool Cancelled = false)
{
    public bool Ok => !Cancelled && !Text.StartsWith("error") && !Text.StartsWith("✗");
}

/// All Gemini Live function declarations and tool dispatcher with:
/// - Looking-at-screen phase notifications
/// - Bounded retry / changed-UI recovery
/// - Manual user takeover / cancellation checks
/// - Sensitive-action confirmation hook
/// - Contextual assistance & privacy-controlled memory
public static class Tools
{
    private static Dictionary<string, object> Obj(Dictionary<string, object> props, params string[] required) => new()
    {
        ["type"] = "object",
        ["properties"] = props,
        ["required"] = required
    };

    private static readonly Dictionary<string, object> Str = new() { ["type"] = "string" };

    public static readonly List<Dictionary<string, object>> Declarations = new()
    {
        new() { ["name"] = "open_app", ["description"] = "Open or switch to a Windows app by name (Chrome, Notepad, Settings, Calculator, WhatsApp, Explorer...). If no such app exists it opens the matching website.", ["parametersJsonSchema"] = Obj(new() { ["name"] = Str }, "name") },
        new() { ["name"] = "open_url", ["description"] = "Open a web address in the browser. Use for any website. Optional browser: Chrome, Edge, Brave, Firefox.", ["parametersJsonSchema"] = Obj(new() { ["url"] = Str, ["browser"] = Str }, "url") },
        new() { ["name"] = "search", ["description"] = "Search a site directly in one step: youtube, google, amazon, amazon fresh, flipkart, flipkart minutes, blinkit, zepto, flights (Google Flights, e.g. 'flights from Indore to Delhi tomorrow'), instagram, maps, wikipedia, github, reddit, x, linkedin, spotify, gmail, images, news, swiggy, zomato. Always use this instead of clicking a search box.", ["parametersJsonSchema"] = Obj(new() { ["site"] = Str, ["query"] = Str, ["browser"] = Str }, "site", "query") },
        new() { ["name"] = "look", ["description"] = "See the screen: returns a numbered list of the front window's buttons, links and fields with positions on a 0-1000 grid. A screenshot comes along only when the list is thin or picture is true. Call it only when you need to find something on the screen, or to explain visible content/errors/documents.", ["parametersJsonSchema"] = Obj(new() { ["picture"] = new Dictionary<string, object> { ["type"] = "boolean" } }) },
        new() { ["name"] = "read_selection", ["description"] = "Read currently selected/highlighted text in the active Windows app (code, error message, paragraph, or document) so Glide can explain or summarize it.", ["parametersJsonSchema"] = Obj(new()) },
        new() { ["name"] = "remember", ["description"] = "Save a non-sensitive user preference or personal fact locally (only works if the user enabled persistent memory in Settings).", ["parametersJsonSchema"] = Obj(new() { ["fact"] = Str }, "fact") },
        new() { ["name"] = "stop_listening", ["description"] = "Turn the microphone off and end the session. Use when the user says to stop listening, be quiet, go to sleep, bye, 'bas', 'ruko', 'ab mat suno', or that they are talking to someone else.", ["parametersJsonSchema"] = Obj(new()) },
        new() { ["name"] = "click", ["description"] = "Click a button, link, tab, menu or field in the front window, by its visible name (\"Subscribe\", \"Compose\") or by number from the last look (\"#12\").", ["parametersJsonSchema"] = Obj(new() { ["target"] = Str, ["double"] = new Dictionary<string, object> { ["type"] = "boolean" } }, "target") },
        new() { ["name"] = "click_at", ["description"] = "Click a point on the screenshot from look, on a 0-1000 grid. Only when click by name cannot find it.", ["parametersJsonSchema"] = Obj(new() { ["x"] = new Dictionary<string, object> { ["type"] = "number" }, ["y"] = new Dictionary<string, object> { ["type"] = "number" }, ["double"] = new Dictionary<string, object> { ["type"] = "boolean" } }, "x", "y") },
        new() { ["name"] = "drag", ["description"] = "Drag from one point to another on a 0-1000 grid (sliders, files, resizing).", ["parametersJsonSchema"] = Obj(new() { ["from_x"] = new Dictionary<string, object> { ["type"] = "number" }, ["from_y"] = new Dictionary<string, object> { ["type"] = "number" }, ["to_x"] = new Dictionary<string, object> { ["type"] = "number" }, ["to_y"] = new Dictionary<string, object> { ["type"] = "number" } }, "from_x", "from_y", "to_x", "to_y") },
        new() { ["name"] = "type_text", ["description"] = "Type text where the cursor is. Optional into: the name of a field to click first. submit true presses Return after.", ["parametersJsonSchema"] = Obj(new() { ["text"] = Str, ["into"] = Str, ["submit"] = new Dictionary<string, object> { ["type"] = "boolean" } }, "text") },
        new() { ["name"] = "press_keys", ["description"] = "Press a key or shortcut, e.g. return, escape, ctrl+t, ctrl+w, ctrl+l, space, down.", ["parametersJsonSchema"] = Obj(new() { ["keys"] = Str }, "keys") },
        new() { ["name"] = "add_to_cart", ["description"] = "Fast power move: adds several grocery or shopping items to the cart in one call (search, pick the matching product, press Add, + for quantity, check). Never orders or pays. store: flipkart minutes, flipkart, amazon, amazon fresh, blinkit, zepto. items: list of {name, qty}. qty is the number of packets (max 5): '12 eggs' is name '12 eggs' with qty 1; '2 packet milk' is qty 2.", ["parametersJsonSchema"] = Obj(new() { ["store"] = Str, ["items"] = new Dictionary<string, object> { ["type"] = "array", ["items"] = Obj(new() { ["name"] = Str, ["qty"] = new Dictionary<string, object> { ["type"] = "integer" } }, "name") } }, "items") },
        new() { ["name"] = "copy_links", ["description"] = "Fast power move: opens a page, waits for it, and copies the top N link addresses containing a filter to the clipboard. E.g. latest 3 reels: url https://www.instagram.com/<handle>/reels/, contains /reel/, count 3.", ["parametersJsonSchema"] = Obj(new() { ["url"] = Str, ["contains"] = Str, ["count"] = new Dictionary<string, object> { ["type"] = "integer" } }, "url") },
        new() { ["name"] = "gmail_draft", ["description"] = "Fast power move: opens Gmail, presses Compose and types to, subject and body like a person; Gmail saves it as a draft. Never sent. Write {clipboard} in the body to insert what copy_links just copied (use it when both run in the same turn).", ["parametersJsonSchema"] = Obj(new() { ["to"] = Str, ["subject"] = Str, ["body"] = Str }, "to", "body") },
        new() { ["name"] = "window", ["description"] = "Close, minimize, maximize, restore, or snap a window (the active external window, or named app's). action: close (gracefully closes the window — ALWAYS use this for 'close window' / 'window band karo', NEVER minimize), close_tab (closes current browser tab), minimize, maximize, restore, minimize_all, show_desktop, full, left_half, right_half, top_half, bottom_half, top_left, top_right, bottom_left, bottom_right, left_third, middle_third, right_third, center.", ["parametersJsonSchema"] = Obj(new() { ["action"] = Str, ["app"] = Str }, "action") },
        new() { ["name"] = "arrange_windows", ["description"] = "Put up to 4 apps on screen at once, one per slot (e.g. the four corners, or left/right halves). Opens apps that are not open, opens a new window when the same app is listed twice or new_window is true, and opens a Chrome profile by name (profile). One call for the whole layout.", ["parametersJsonSchema"] = Obj(new() { ["windows"] = new Dictionary<string, object> { ["type"] = "array", ["items"] = Obj(new() { ["app"] = Str, ["slot"] = Str, ["profile"] = Str, ["new_window"] = new Dictionary<string, object> { ["type"] = "boolean" } }, "app", "slot") } }, "windows") },
        new() { ["name"] = "system", ["description"] = "Windows settings: volume (value 0-100), mute, unmute, dark_mode, light_mode, toggle_dark_mode, battery (read), lock_screen.", ["parametersJsonSchema"] = Obj(new() { ["action"] = Str, ["value"] = new Dictionary<string, object> { ["type"] = "integer" } }, "action") },
        new() { ["name"] = "youtube_comment", ["description"] = "Fast power move: opens a YouTube channel's Nth latest video (index 1 = newest; Shorts if the channel has no long videos) and posts the comment, then checks it shows. Only when the user asked for that exact comment. channel: a handle like @Rajat_Ships, or the channel name.", ["parametersJsonSchema"] = Obj(new() { ["channel"] = Str, ["index"] = new Dictionary<string, object> { ["type"] = "integer" }, ["text"] = Str }, "channel", "text") },
        new() { ["name"] = "read_page", ["description"] = "Fast power move: opens a URL (optional) and returns the page's visible text in reading order, to read prices, times, documents, or errors without a screenshot. For flights use https://www.google.com/travel/flights?q=one%20way%20flights%20from%20Indore%20to%20Delhi%20tomorrow", ["parametersJsonSchema"] = Obj(new() { ["url"] = Str }) },
        new() { ["name"] = "read_links", ["description"] = "Get the real web addresses of the links visible on the page, top to bottom, and copy them to the clipboard. Optional contains filters them, e.g. \"/reel/\" for Instagram reels, \"/watch\" for YouTube videos. Use it to copy or share links.", ["parametersJsonSchema"] = Obj(new() { ["contains"] = Str }) },
        new() { ["name"] = "media", ["description"] = "Control what is playing (YouTube in any browser, Spotify, Music...) like the keyboard's media keys, whatever window has focus: pause, play, play_pause, next, previous, mute, volume_up, volume_down. Always use this to pause, play or skip a video or song. Use pause / play (not play_pause) when the user says which: Glide then watches the screen and reports whether the video really stopped or started.", ["parametersJsonSchema"] = Obj(new() { ["action"] = new Dictionary<string, object> { ["type"] = "string", ["enum"] = new[] { "pause", "play", "play_pause", "next", "previous", "mute", "volume_up", "volume_down" } } }, "action") },
        new() { ["name"] = "scroll", ["description"] = "Scroll the front window. direction up or down, amount in screens (default 1).", ["parametersJsonSchema"] = Obj(new() { ["direction"] = Str, ["amount"] = new Dictionary<string, object> { ["type"] = "number" } }, "direction") },
    };

    public static DateTime LastNavigation { get; set; } = DateTime.MinValue;
    public static event Action<bool>? OnLookingChanged;
    public static Func<string, Task<bool>>? ConfirmSensitiveActionAsync;

    public static async Task<ToolResult> RunAsync(
        string name,
        Dictionary<string, JsonElement> args,
        CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested)
            return new ToolResult("cancelled by user", Cancelled: true);

        if (name is "open_app" or "open_url" or "search" or "gmail_draft" or "youtube_comment")
            LastNavigation = DateTime.UtcNow;

        string S(string k) => args.TryGetValue(k, out var el) ? (el.ValueKind == JsonValueKind.String ? el.GetString() ?? "" : el.ToString()) : "";
        bool B(string k) => args.TryGetValue(k, out var el) && el.ValueKind == JsonValueKind.True;
        double? N(string k) => args.TryGetValue(k, out var el) && el.TryGetDouble(out var d) ? d : null;

        if (ct.IsCancellationRequested)
            return new ToolResult("cancelled by user", Cancelled: true);

        InputSender.ResetTakeoverBaseline();

        try
        {
            switch (name)
            {
                case "open_app":
                    return new ToolResult(await AppsManager.OpenAsync(S("name")));
            case "open_url":
                return new ToolResult(await AppsManager.OpenUrlAsync(S("url"), S("browser")));
            case "search":
                return new ToolResult(await AppsManager.SearchAsync(S("site"), S("query"), S("browser")));
            case "look":
                OnLookingChanged?.Invoke(true);
                try { return await LookAsync(B("picture"), ct); }
                finally { OnLookingChanged?.Invoke(false); }
            case "read_selection":
            {
                OnLookingChanged?.Invoke(true);
                try
                {
                    var sel = await MainDispatcher.RunAsync(UiaHelper.GetSelectedText);
                    if (!string.IsNullOrEmpty(sel)) return new ToolResult("Selected text:\n" + sel);
                    return new ToolResult(await Macros.ReadPageAsync(null, 1));
                }
                finally { OnLookingChanged?.Invoke(false); }
            }
            case "remember":
            {
                MemoryStore.TryRemember(S("fact"), out var msg);
                return new ToolResult(msg);
            }
            case "stop_listening":
                return new ToolResult("ok, the microphone turns off after your goodbye");
            case "click":
            {
                // Bounded retry once if UI element moved or unexpected transient popup obscured it
                var first = await MainDispatcher.RunAsync(() => Click(S("target"), B("double"), ct), ct);
                if (first.Ok || ct.IsCancellationRequested) return first;
                await Task.Delay(220, ct);
                return await MainDispatcher.RunAsync(() => Click(S("target"), B("double"), ct), ct);
            }
            case "click_at":
            {
                var x = N("x");
                var y = N("y");
                if (!x.HasValue || !y.HasValue) return new ToolResult("error: x and y needed");
                var r = ScreenCapture.Bounds;
                var p = new Point(r.Left + (int)(x.Value / 1000.0 * r.Width), r.Top + (int)(y.Value / 1000.0 * r.Height));
                UiaHelper.ShowCursor(p, "");
                await Task.Delay(165, ct);
                await MainDispatcher.RunAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    InputSender.Click(p, B("double"));
                }, ct);
                return new ToolResult($"clicked at {(int)x.Value},{(int)y.Value}");
            }
            case "drag":
            {
                var fx = N("from_x"); var fy = N("from_y");
                var tx = N("to_x"); var ty = N("to_y");
                if (!fx.HasValue || !fy.HasValue || !tx.HasValue || !ty.HasValue)
                    return new ToolResult("error: from_x, from_y, to_x, to_y needed");
                var r = ScreenCapture.Bounds;
                var p1 = new Point(r.Left + (int)(fx.Value / 1000.0 * r.Width), r.Top + (int)(fy.Value / 1000.0 * r.Height));
                var p2 = new Point(r.Left + (int)(tx.Value / 1000.0 * r.Width), r.Top + (int)(ty.Value / 1000.0 * r.Height));
                await MainDispatcher.RunAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    CursorOverlayWindow.Shared.FlyDrag(p1.X, p1.Y, p2.X, p2.Y, "Dragging");
                    InputSender.Drag(p1, p2);
                }, ct);
                return new ToolResult($"dragged from {(int)fx.Value},{(int)fy.Value} to {(int)tx.Value},{(int)ty.Value}");
            }
            case "type_text":
            {
                if (!string.IsNullOrEmpty(S("into")))
                {
                    var r = await MainDispatcher.RunAsync(() => Click(S("into"), false, ct), ct);
                    if (!r.Ok) return r;
                    await Task.Delay(90, ct);
                }
                else if (InputSender.FrontWindowCenter() is { } fc)
                {
                    var txtPreview = S("text");
                    CursorOverlayWindow.Shared.FlyTo(fc.X, fc.Y, txtPreview.Length > 20 ? txtPreview[..20] + "…" : txtPreview, null, CursorFeedbackKind.Type);
                }
                if (ct.IsCancellationRequested) return new ToolResult("cancelled by user", Cancelled: true);
                var txt = S("text");
                await MainDispatcher.RunAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    InputSender.Type(txt, ct);
                    bool submit = B("submit") && !txt.EndsWith('=');
                    if (submit && !ct.IsCancellationRequested) { Thread.Sleep(35); _ = InputSender.Press("return"); }
                }, ct);
                if (ct.IsCancellationRequested) return new ToolResult("cancelled by user", Cancelled: true);
                bool sub = B("submit") && !txt.EndsWith('=');
                return new ToolResult($"typed {txt.Length} characters" + (sub ? " and pressed return" : ""));
            }
            case "add_to_cart":
            {
                if (!args.TryGetValue("items", out var raw) || raw.ValueKind != JsonValueKind.Array)
                    return new ToolResult("error: no items");
                var items = new List<(string, int)>();
                foreach (var el in raw.EnumerateArray())
                {
                    var itemName = el.TryGetProperty("name", out var np) ? np.GetString() ?? "" : "";
                    if (string.IsNullOrEmpty(itemName)) continue;
                    int qty = el.TryGetProperty("qty", out var qp) && qp.TryGetInt32(out int q) ? Math.Max(1, q) : 1;
                    items.Add((itemName, qty));
                }
                if (items.Count == 0) return new ToolResult("error: no items");
                var store = S("store");
                return new ToolResult(await Macros.AddToCartAsync(string.IsNullOrEmpty(store) ? "flipkart minutes" : store, items));
            }
            case "copy_links":
                return new ToolResult(await Macros.CopyLinksAsync(S("url"), S("contains"), (int)(N("count") ?? 3)));
            case "window":
                return new ToolResult(await WindowManager.PlaceAsync(S("app"), S("action").ToLowerInvariant(), ct));
            case "arrange_windows":
            {
                if (!args.TryGetValue("windows", out var raw) || raw.ValueKind != JsonValueKind.Array)
                    return new ToolResult("error: windows needed");
                var list = new List<(string, string, string?, bool)>();
                foreach (var el in raw.EnumerateArray().Take(6))
                {
                    var app = el.TryGetProperty("app", out var ap) ? ap.GetString() ?? "" : "";
                    if (string.IsNullOrEmpty(app)) continue;
                    var slot = el.TryGetProperty("slot", out var sp) ? (sp.GetString() ?? "full").ToLowerInvariant() : "full";
                    var prof = el.TryGetProperty("profile", out var pp) ? pp.GetString() : null;
                    bool nw = el.TryGetProperty("new_window", out var np) && np.ValueKind == JsonValueKind.True;
                    list.Add((app, slot, prof, nw));
                }
                return new ToolResult(await WindowManager.ArrangeAsync(list));
            }
            case "system":
                return new ToolResult(SystemTools.Act(S("action").ToLowerInvariant(), N("value") is double d ? (int)d : null));
            case "youtube_comment":
            {
                var ch = S("channel");
                var commentTxt = S("text");
                if (AppSettings.Read(s => s.ConfirmSensitiveActions) && ConfirmSensitiveActionAsync != null)
                {
                    bool allowed = await ConfirmSensitiveActionAsync($"Post YouTube comment on {ch}: \"{commentTxt}\"");
                    if (!allowed)
                        return new ToolResult("cancelled: user declined posting the public YouTube comment", Cancelled: true);
                }
                return new ToolResult(await Macros.YoutubeCommentAsync(ch, (int)(N("index") ?? 1), commentTxt));
            }
            case "gmail_draft":
                return new ToolResult(await Macros.GmailDraftAsync(S("to"), S("subject"), S("body")));
            case "read_page":
                OnLookingChanged?.Invoke(true);
                try { return new ToolResult(await Macros.ReadPageAsync(S("url"))); }
                finally { OnLookingChanged?.Invoke(false); }
            case "read_links":
            {
                var filter = S("contains");
                var ls = new List<(string Label, string Url)>();
                double remaining = Math.Max(0.6, 4.0 - (DateTime.UtcNow - LastNavigation).TotalSeconds);
                var stop = DateTime.UtcNow.AddSeconds(remaining);
                int prev = -1;
                do
                {
                    if (ct.IsCancellationRequested) return new ToolResult("cancelled by user", Cancelled: true);
                    ls = await MainDispatcher.RunAsync(() => UiaHelper.Links(filter));
                    if (ls.Count > 0 && ls.Count == prev) break;
                    prev = ls.Count;
                    await Task.Delay(350, ct);
                } while (DateTime.UtcNow < stop);

                if (ls.Count == 0) return new ToolResult("no matching links visible; scroll or open the right page first");
                var text = string.Join("\n", ls.Take(30).Select(x => x.Url));
                await MainDispatcher.RunOnUiAsync(() => System.Windows.Clipboard.SetText(text));
                return new ToolResult("Copied to the clipboard:\n" + string.Join("\n", ls.Take(30).Select((x, i) => $"{i + 1}. {x.Url}  ({(x.Label.Length > 50 ? x.Label[..50] : x.Label)})")));
            }
            case "media":
            {
                var act = S("action");
                if (act is "pause" or "play")
                {
                    OnLookingChanged?.Invoke(true);
                    try { return new ToolResult(await MotionChecker.MediaVerifiedAsync(act == "play", ct)); }
                    finally { OnLookingChanged?.Invoke(false); }
                }
                var err = InputSender.Media(act);
                return new ToolResult(err != null ? $"error: {err}" : $"sent {act} to what is playing");
            }
            case "press_keys":
            {
                if (ct.IsCancellationRequested) return new ToolResult("cancelled by user", Cancelled: true);
                var err = await MainDispatcher.RunAsync(() => ct.IsCancellationRequested ? "cancelled" : InputSender.Press(S("keys")), ct);
                return new ToolResult(err != null ? $"error: {err}" : $"pressed {S("keys")}");
            }
            case "scroll":
            {
                if (ct.IsCancellationRequested) return new ToolResult("cancelled by user", Cancelled: true);
                double screens = N("amount") ?? 1;
                bool up = S("direction").StartsWith("u", StringComparison.OrdinalIgnoreCase);
                int lines = (int)(screens * 15) * (up ? -1 : 1);
                await MainDispatcher.RunAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    if (InputSender.FrontWindowCenter() is { } fc)
                        CursorOverlayWindow.Shared.FlyTo(fc.X, fc.Y, "", null, up ? CursorFeedbackKind.ScrollUp : CursorFeedbackKind.ScrollDown);
                    InputSender.Scroll(lines);
                }, ct);
                return new ToolResult($"scrolled {S("direction")}");
            }
            default:
                return new ToolResult($"error: unknown tool {name}");
        }
        }
        catch (OperationCanceledException)
        {
            return new ToolResult("cancelled by user", Cancelled: true);
        }
        catch (TimeoutException ex)
        {
            return new ToolResult($"error: {ex.Message}");
        }
    }

    private static ToolResult Click(string target, bool doubleClick, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return new ToolResult("cancelled by user", Cancelled: true);
        var t = target.Trim();
        if (t.StartsWith('#') && int.TryParse(t[1..], out int i) && i >= 0 && i < UiaHelper.LastItems.Count)
        {
            var it = UiaHelper.LastItems[i];
            if (doubleClick)
            {
                UiaHelper.ShowCursor(it.Center, it.Label, it.Frame);
                UiaHelper.WaitArrival(ct);
                if (ct.IsCancellationRequested) return new ToolResult("cancelled by user", Cancelled: true);
                InputSender.Click(it.Center, doubleClick: true);
                return new ToolResult($"double-clicked \"{it.Label}\"");
            }
            return new ToolResult(UiaHelper.Activate(it, ct));
        }

        var items = UiaHelper.Items(ct: ct);
        if (ct.IsCancellationRequested) return new ToolResult("cancelled by user", Cancelled: true);
        var found = UiaHelper.Find(t, items);
        if (found == null)
        {
            UiaHelper.LastItems = items;
            var names = string.Join(", ", items.Take(40).Select(x => $"\"{x.Label}\"").Where(x => x != "\"\""));
            return new ToolResult($"error: nothing called \"{t}\" in the front window. Visible: {names}. Call look to see the screen.");
        }
        if (doubleClick)
        {
            UiaHelper.ShowCursor(found.Center, found.Label, found.Frame);
            InputSender.Click(found.Center, doubleClick: true);
            return new ToolResult($"double-clicked \"{found.Label}\"");
        }
        return new ToolResult(UiaHelper.Activate(found, ct));
    }

    private static async Task<ToolResult> LookAsync(bool picture, CancellationToken ct = default)
    {
        double since = (DateTime.UtcNow - LastNavigation).TotalSeconds;
        List<UiaHelper.Item> items = new();
        if (since < 3.5)
        {
            if (since < 0.5) await Task.Delay((int)((0.5 - since) * 1000), ct);
            int prev = -1;
            var stop = LastNavigation.AddSeconds(3.5);
            while (DateTime.UtcNow < stop && !ct.IsCancellationRequested)
            {
                items = await MainDispatcher.RunAsync(() => UiaHelper.Items(ct: ct), ct);
                bool browser = await MainDispatcher.RunAsync(() => UiaHelper.FrontIsBrowser, ct);
                int count = browser ? items.Count(i => i.InPage) : items.Count;
                if (count > 3 && count == prev && (!browser || (DateTime.UtcNow - LastNavigation).TotalSeconds > 0.8)) break;
                prev = count;
                await Task.Delay(180, ct);
            }
        }
        else
        {
            items = await MainDispatcher.RunAsync(() => UiaHelper.Items(ct: ct), ct);
        }

        UiaHelper.LastItems = items;
        var app = await MainDispatcher.RunAsync(() => UiaHelper.FrontAppName);
        int named = items.Count(i => !string.IsNullOrEmpty(i.Label));
        bool sendPicture = picture || named < 12;

        var text = $"Front app: {app}. Elements (number, kind, name, position on 0-1000 grid). Page content comes first; browser- items are the browser's own tabs and buttons."
                   + (sendPicture ? "" : " No screenshot attached: call look with picture true if you need to see images or layout.")
                   + "\n" + (items.Count == 0 ? "(no accessible elements; use the screenshot)" : UiaHelper.Describe(items, ScreenCapture.Bounds));

        byte[]? jpg = sendPicture ? await ScreenCapture.CaptureJpegAsync(1024, 0.5) : null;
        return new ToolResult(text, jpg);
    }
}
