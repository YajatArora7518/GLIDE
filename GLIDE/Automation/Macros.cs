using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows;
using Glide.Core;
using Point = System.Drawing.Point;

namespace Glide.Automation;

/// Fast power moves executed directly in code in a single tool turn.
public static partial class Macros
{
    [GeneratedRegex(@"^\d+(\.\d+)?\s*(ml|l|ltr|litre|g|gm|kg|units?|pcs|pieces|pack)$", RegexOptions.IgnoreCase)]
    private static partial Regex PackRegex();

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitsRegex();

    private static void TypeAddress(string url)
    {
        InputSender.Type(url);
        Thread.Sleep(120);
        _ = InputSender.Press("forwarddelete");
        Thread.Sleep(30);
        _ = InputSender.Press("return");
    }

    private static async Task<bool> SearchOnPageAsync(string query)
    {
        var items = await MainDispatcher.RunAsync(() => UiaHelper.Items(300, 0.8));
        var top = ScreenCapture.Bounds.Height * 0.3f;
        var fields = items.Where(i => i.InPage && i.IsField && i.Frame.Top < top && i.Frame.Width > 120).ToList();
        var box = fields.FirstOrDefault(f => UiaHelper.Norm(f.Label).Contains("search")) ?? fields.FirstOrDefault();
        if (box == null) return false;

        await MainDispatcher.RunAsync(() => InputSender.Click(box.Center));
        Thread.Sleep(150);
        _ = InputSender.Press("ctrl+a");
        Thread.Sleep(40);
        InputSender.Type(query);
        Thread.Sleep(80);
        _ = InputSender.Press("return");
        Tools.LastNavigation = DateTime.UtcNow;
        TraceLog.Log("site_search", new Dictionary<string, object?> { ["query"] = query, ["box"] = box.Label });
        return true;
    }

    private static bool OnSite(string word) =>
        UiaHelper.FrontIsBrowser && UiaHelper.FrontWindowTitle.Contains(word, StringComparison.OrdinalIgnoreCase);

    private static async Task GoAsync(string url)
    {
        if (UiaHelper.FrontIsBrowser)
        {
            _ = InputSender.Press("ctrl+l");
            Thread.Sleep(70);
            TypeAddress(url);
        }
        else
        {
            _ = await AppsManager.OpenUrlAsync(url, "Google Chrome");
        }
        Tools.LastNavigation = DateTime.UtcNow;
    }

    private static async Task<List<UiaHelper.Item>> SettleAsync(double timeoutSec, int minCount, Func<UiaHelper.Item, bool> ok)
    {
        var stop = DateTime.UtcNow.AddSeconds(timeoutSec);
        await Task.Delay(350);
        List<UiaHelper.Item> items;
        do
        {
            items = await MainDispatcher.RunAsync(() => UiaHelper.Items(400, 0.8));
            if (items.Count(ok) >= minCount) return items;
            await Task.Delay(250);
        } while (DateTime.UtcNow < stop);
        return items;
    }

    private static List<string> Words(string s) =>
        UiaHelper.Norm(s).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 1).ToList();

    private static readonly Dictionary<string, string> Stores = new(StringComparer.OrdinalIgnoreCase)
    {
        ["flipkart minutes"] = "https://www.flipkart.com/search?q={0}&marketplace=HYPERLOCAL",
        ["minutes"] = "https://www.flipkart.com/search?q={0}&marketplace=HYPERLOCAL",
        ["flipkart"] = "https://www.flipkart.com/search?q={0}",
        ["amazon"] = "https://www.amazon.in/s?k={0}",
        ["amazon fresh"] = "https://www.amazon.in/s?k={0}&i=nowstore",
        ["blinkit"] = "https://blinkit.com/s/?q={0}",
        ["zepto"] = "https://www.zeptonow.com/search?query={0}",
    };

    private static string SiteWord(string store)
    {
        var s = store.ToLowerInvariant();
        if (s.Contains("flipkart") || s.Contains("minutes")) return "flipkart";
        if (s.Contains("amazon")) return "amazon";
        if (s.Contains("blinkit")) return "blinkit";
        if (s.Contains("zepto")) return "zepto";
        return s;
    }

    private static bool IsAdd(UiaHelper.Item it)
    {
        var l = UiaHelper.Norm(it.Label);
        return l is "add" or "add to cart" or "add to basket" or "add item";
    }

    private static bool IsPlus(UiaHelper.Item it)
    {
        var l = it.Label.Trim().ToLowerInvariant();
        return l == "+" || l.StartsWith("increase") || l == "add one more" || l == "increment";
    }

    private static int? CartCount(List<UiaHelper.Item> items)
    {
        foreach (var it in items)
        {
            var n = UiaHelper.Norm(it.Label);
            if (!n.StartsWith("cart")) continue;
            foreach (var part in n.Split(' '))
            {
                if (int.TryParse(part, out int count)) return count;
            }
        }
        return null;
    }

    private sealed class SeenState
    {
        public required List<UiaHelper.Item> Items { get; init; }
        public UiaHelper.Item? CardAdd { get; init; }
        public UiaHelper.Item? CardQtyItem { get; init; }
        public int? CardQty => CardQtyItem != null && int.TryParse(CardQtyItem.Label.Trim(), out int n) ? n : null;
        public required List<UiaHelper.Item> PanelRows { get; init; }
        public bool PanelOpen => PanelRows.Count > 0;
    }

    private static async Task<SeenState> SeeCardAsync(RectangleF card)
    {
        var items = await MainDispatcher.RunAsync(() => UiaHelper.Items(400, 0.9));
        var page = items.Where(i => i.InPage).ToList();

        static int? SmallInt(UiaHelper.Item it) =>
            int.TryParse(it.Label.Trim(), out int n) && n >= 1 && n <= 50 && it.Frame.Width < 60 ? n : null;

        var b = ScreenCapture.Bounds;
        float right = b.Left + b.Width * 0.84f;
        float topCut = b.Top + b.Height * 0.18f;
        var rows = page.Where(it => it.Frame.Left > right && it.Frame.Top > topCut && PackRegex().IsMatch(it.Label.Trim()))
            .OrderBy(it => it.Center.Y).ToList();

        var cardAdd = page.FirstOrDefault(it => card.Contains(it.Center) && IsAdd(it));
        UiaHelper.Item? cardQty = null;
        if (cardAdd == null)
        {
            cardQty = page.Where(it => card.Contains(it.Center) && SmallInt(it) != null && it.Center.X > card.Left + card.Width * 0.45f)
                .OrderByDescending(it => it.Center.X)
                .FirstOrDefault();
        }
        return new SeenState { Items = items, CardAdd = cardAdd, CardQtyItem = cardQty, PanelRows = rows };
    }

    private static async Task<Point?> AddButtonOnRowAsync(int y)
    {
        var shot = await ScreenCapture.CapturePixelsAsync(1440);
        if (shot == null) return null;
        var (px, w, h) = shot.Value;
        var b = ScreenCapture.Bounds;
        int iy = (int)((y - b.Top) / (double)b.Height * h);
        var xs = new List<int>();
        for (int yy = Math.Max(0, iy - 12); yy <= Math.Min(h - 1, iy + 12); yy++)
        {
            for (int xx = (int)(w * 0.72); xx < w; xx++)
            {
                int i = (yy * w + xx) * 4;
                int r = px[i], g = px[i + 1], bl = px[i + 2];
                if (r > 150 && g < 120 && bl > 60 && r - g > 80) xs.Add(xx);
            }
        }
        if (xs.Count < 8) return null;
        xs.Sort();
        int mid = xs[xs.Count / 2];
        return new Point(b.Left + (int)(mid / (double)w * b.Width), y);
    }

    private static async Task ClosePanelAsync(RectangleF card)
    {
        _ = InputSender.Press("escape");
        await Task.Delay(600);
        if ((await SeeCardAsync(card)).PanelOpen)
        {
            var b = ScreenCapture.Bounds;
            var off = new Point(b.Left + (int)(b.Width * 0.05), b.Top + (int)(b.Height * 0.6));
            await MainDispatcher.RunAsync(() => InputSender.Click(off));
            await Task.Delay(700);
        }
    }

    private static int FirstInt(string s)
    {
        var m = DigitsRegex().Match(s);
        return m.Success && int.TryParse(m.Value, out int n) ? n : 0;
    }

    public static async Task<string> AddToCartAsync(string store, List<(string Name, int Qty)> items)
    {
        var template = Stores.TryGetValue(store, out var tpl) ? tpl : Stores["flipkart minutes"];
        var report = new List<string>();
        bool usedSearch = false, badgeSeen = false;

        foreach (var (query, askedQty) in items)
        {
            int qty = Math.Clamp(askedQty, 1, 5);
            var q = Uri.EscapeDataString(query);
            var site = SiteWord(store);

            bool searched = false;
            if (OnSite(site) && (usedSearch || !store.Contains("minutes", StringComparison.OrdinalIgnoreCase) ||
                                 UiaHelper.FrontWindowTitle.Contains("minutes", StringComparison.OrdinalIgnoreCase)))
            {
                searched = await SearchOnPageAsync(query);
            }
            if (searched)
            {
                usedSearch = true;
                await Task.Delay(900);
            }
            else
            {
                await GoAsync(string.Format(template, q));
                usedSearch = true;
            }

            var want = Words(query);
            var page = await SettleAsync(6, 1, it =>
            {
                if (!it.InPage || it.Role != "Link") return false;
                var ws = Words(it.Label).ToHashSet();
                return want.Any(ws.Contains);
            });

            if (!badgeSeen) { _ = await SettleAsync(3, 1, it => CartCount(new List<UiaHelper.Item> { it }) != null); badgeSeen = true; }
            await Task.Delay(600);

            var listed = page.Where(i => i.InPage && i.Role == "Link")
                .Select(i => (Item: i, Score: want.Count(Words(i.Label).ToHashSet().Contains)))
                .Where(x => x.Score > 0)
                .ToList();

            var drawn = await ScreenText.LinesAsync();
            var products = new List<(UiaHelper.Item Item, int Score)>();
            foreach (var p in listed)
            {
                var mine = Words(p.Item.Label).Where(w => w.Length >= 3).ToHashSet();
                var area = RectangleF.Inflate(p.Item.Frame, 30, 20);
                bool seen = drawn.Count == 0 || drawn.Any(line =>
                {
                    var lw = Words(line.Text).ToHashSet();
                    return line.Bounds.IntersectsWith(area) && mine.Any(lw.Contains) && want.Any(lw.Contains);
                });
                if (seen) products.Add(p);
            }

            var adds = page.Where(i => i.InPage && IsAdd(i)).ToList();
            if (adds.Count == 0) { report.Add($"{query}: not found (no Add buttons)"); continue; }

            var best = products
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Item.Frame.Top)
                .Select(x => x.Item)
                .FirstOrDefault();

            if (best == null) { report.Add($"{query}: not available on {store} (no matching product)"); continue; }

            var name = best.Label;
            var askedM = DigitsRegex().Match(query);
            int? askedSize = askedM.Success && int.TryParse(askedM.Value, out int parsed) ? parsed : null;
            float colW = Math.Max(best.Frame.Width + 20f, ScreenCapture.Bounds.Width * 0.15f);
            var card = new RectangleF(best.Frame.Left - 15f, best.Frame.Bottom - 10f, colW, 110f);
            var nameAt = best.Frame;
            var steps = new List<string>();
            int? qtyOnCard = null;
            string chosen = "";
            int cardPresses = 0, closeTries = 0;
            bool pressedInPanel = false;

            var cardSize = page.FirstOrDefault(it =>
                it.InPage && Math.Abs(it.Center.X - best.Center.X) < colW &&
                it.Frame.Bottom <= best.Frame.Top + 4 && it.Frame.Top > best.Frame.Top - 40 &&
                PackRegex().IsMatch(it.Label.Trim()))?.Label;

            for (int iter = 0; iter < 7; iter++)
            {
                var st = await SeeCardAsync(card);
                if (st.PanelOpen)
                {
                    if (pressedInPanel)
                    {
                        await ClosePanelAsync(card);
                        if (closeTries >= 2) break;
                        closeTries++;
                        continue;
                    }
                    var row = st.PanelRows[0];
                    if (askedSize.HasValue)
                        row = st.PanelRows.OrderBy(r => Math.Abs(FirstInt(r.Label) - askedSize.Value)).First();
                    else if (!string.IsNullOrEmpty(cardSize))
                        row = st.PanelRows.FirstOrDefault(r => UiaHelper.Norm(r.Label) == UiaHelper.Norm(cardSize)) ?? row;

                    chosen = row.Label;
                    var p = await AddButtonOnRowAsync(row.Center.Y);
                    if (!p.HasValue)
                    {
                        steps.Add($"panel open but its Add for {row.Label} not found on screen");
                        _ = InputSender.Press("escape");
                        await Task.Delay(500);
                        break;
                    }
                    steps.Add($"picked {row.Label} in the side panel");
                    pressedInPanel = true;
                    await MainDispatcher.RunAsync(() => { UiaHelper.ShowCursor(p.Value, "Add"); InputSender.Click(p.Value); });
                    await Task.Delay(1000);
                    await ClosePanelAsync(card);
                    continue;
                }

                if (st.CardQty.HasValue) { qtyOnCard = st.CardQty; break; }
                if (st.CardAdd == null || cardPresses >= 2) break;
                var a = st.CardAdd;

                await Task.Delay(500);
                var again = await SeeCardAsync(card);
                bool numberNear = again.Items.Any(it =>
                    it.InPage && int.TryParse(it.Label.Trim(), out _) &&
                    Math.Abs(it.Center.Y - a.Center.Y) < 45 && Math.Abs(it.Center.X - a.Center.X) < 70 && it.Frame.Width < 60);

                var nameNow = again.Items.Where(it => it.InPage && it.Role == "Link" && it.Label == name)
                    .OrderBy(it => Hypot(it.Frame.Left - nameAt.Left, it.Frame.Top - nameAt.Top))
                    .FirstOrDefault();

                if (nameNow != null && Hypot(nameNow.Frame.Left - nameAt.Left, nameNow.Frame.Top - nameAt.Top) > 4)
                {
                    nameAt = nameNow.Frame;
                    card = new RectangleF(nameNow.Frame.Left - 15f, nameNow.Frame.Bottom - 10f, colW, 110f);
                    steps.Add("waited: the page moved");
                    continue;
                }

                if (nameNow == null || again.CardAdd == null ||
                    Hypot(again.CardAdd.Center.X - a.Center.X, again.CardAdd.Center.Y - a.Center.Y) >= 6 ||
                    numberNear || again.PanelOpen)
                {
                    steps.Add("waited: the card changed");
                    continue;
                }

                cardPresses++;
                pressedInPanel = false;
                steps.Add("pressed Add");
                await MainDispatcher.RunAsync(() => { UiaHelper.ShowCursor(a.Center, "Add"); InputSender.Click(a.Center); });
                await Task.Delay(1100);
            }

            if (qtyOnCard is int qCur && qty > qCur)
            {
                for (int k = qCur; k < qty; k++)
                {
                    var st = await SeeCardAsync(card);
                    if (st.CardQtyItem == null) break;
                    var num = st.CardQtyItem;
                    var plus = st.Items.FirstOrDefault(it => card.Contains(it.Center) && IsPlus(it))?.Center
                               ?? new Point((int)(num.Frame.Right + Math.Max(14f, num.Frame.Height * 1.2f)), num.Center.Y);

                    await MainDispatcher.RunAsync(() => { UiaHelper.ShowCursor(plus, "+"); InputSender.Click(plus); });
                    await Task.Delay(900);
                    if ((await SeeCardAsync(card)).PanelOpen) await ClosePanelAsync(card);
                    await Task.Delay(1600);

                    var after = await SeeCardAsync(card);
                    if (after.CardQtyItem == null)
                    {
                        await MainDispatcher.RunAsync(() => InputSender.Scroll(-60));
                        await Task.Delay(800);
                        after = await SeeCardAsync(card);
                    }
                    if (after.CardQty is not int n || n <= qCur)
                    {
                        steps.Add($"pressed + but the shop kept it at {after.CardQty ?? qCur} (probably a limit per order)");
                        break;
                    }
                    qCur = n;
                }
                qtyOnCard = qCur;
            }

            if (steps.Count > 0 || qty > 1) await Task.Delay(1000);
            var what = $"\"{(name.Length > 50 ? name[..50] : name)}\"" + (string.IsNullOrEmpty(chosen) ? "" : $" [{(chosen.Length > 24 ? chosen[..24] : chosen)}]");
            report.Add(qtyOnCard is int finalQty
                ? $"{query}: ✓ SEEN ON SCREEN: {what} shows quantity {finalQty} in the cart" + (finalQty < qty ? $" (asked {qty}: {steps.LastOrDefault() ?? "could not add more"})" : "")
                : $"{query}: ✗ NOT ADDED: {what} still shows Add after trying ({string.Join(", ", steps)})");
        }

        if (store.Contains("minutes", StringComparison.OrdinalIgnoreCase))
        {
            var cart = await ReadPageAsync("https://www.flipkart.com/viewcart?marketplace=HYPERLOCAL", 5);
            await MainDispatcher.RunAsync(() => InputSender.Scroll(12));
            await Task.Delay(700);
            cart += " | " + await ReadPageAsync(null);
            await MainDispatcher.RunAsync(() => InputSender.Scroll(-40));
            report.Add("CART PAGE NOW SHOWS: " + cart + " (nothing ordered)");
        }
        return string.Join("\n", report);
    }

    public static async Task<string> CopyLinksAsync(string url, string contains, int count)
    {
        await GoAsync(url);
        _ = await SettleAsync(6, Math.Max(1, count), it =>
            it.Role == "Link" && (string.IsNullOrEmpty(contains) || (it.Url?.Contains(contains, StringComparison.OrdinalIgnoreCase) ?? false)));
        var ls = await MainDispatcher.RunAsync(() => UiaHelper.Links(contains));
        var top = ls.Take(Math.Max(1, count)).Select(x => x.Url).ToList();
        if (top.Count == 0) return $"no links found on {url}";
        await MainDispatcher.RunOnUiAsync(() => System.Windows.Clipboard.SetText(string.Join("\n", top)));
        return $"copied {top.Count} links:\n" + string.Join("\n", top);
    }

    public static async Task<string> GmailDraftAsync(string to, string subject, string body)
    {
        var clip = await MainDispatcher.RunOnUiAsync(() => System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : "");
        var finalBody = body.Replace("{clipboard}", clip).Replace("%0A", "\n").Replace("%0a", "\n");
        static string L(UiaHelper.Item it) => UiaHelper.Norm(it.Label);

        if (!OnSite("gmail"))
        {
            if (UiaHelper.FrontIsBrowser)
            {
                _ = InputSender.Press("ctrl+t");
                Thread.Sleep(300);
                TypeAddress("https://mail.google.com/mail/u/0/#inbox");
            }
            else
            {
                _ = await AppsManager.OpenUrlAsync("https://mail.google.com/mail/u/0/#inbox", "Google Chrome");
            }
            Tools.LastNavigation = DateTime.UtcNow;
        }

        var inbox = await SettleAsync(8, 1, it => it.InPage && L(it) == "compose");
        var compose = inbox.FirstOrDefault(it => it.InPage && L(it) == "compose");
        if (compose == null)
            return "✗ NOT DONE: Gmail did not show its Compose button (not signed in, or still loading). Nothing was written or sent.";

        await MainDispatcher.RunAsync(() => { UiaHelper.ShowCursor(compose.Center, "Compose"); InputSender.Click(compose.Center); });
        var form = await SettleAsync(5, 1, it => it.InPage && L(it) == "subject");
        var subj = form.FirstOrDefault(it => it.InPage && L(it) == "subject");
        if (subj == null)
            return "✗ NOT DONE: pressed Compose but the new message window did not open. Nothing was sent.";

        var toBox = form.Where(it => it.InPage && it.IsField && (L(it).StartsWith("to") || L(it).Contains("recipient")))
            .OrderBy(it => Math.Abs(it.Frame.Top - subj.Frame.Top))
            .FirstOrDefault();
        if (toBox != null)
        {
            await MainDispatcher.RunAsync(() => InputSender.Click(toBox.Center));
            Thread.Sleep(150);
        }

        InputSender.Type(to + ",");
        Thread.Sleep(250);
        await MainDispatcher.RunAsync(() => InputSender.Click(subj.Center));
        Thread.Sleep(150);
        InputSender.Type(subject);
        Thread.Sleep(100);

        var now = await MainDispatcher.RunAsync(() => UiaHelper.Items(400, 1.0));
        var msg = now.Concat(form).FirstOrDefault(it => it.InPage && (it.Role == "TextArea" || L(it).Contains("message body") || L(it) == "body"));
        if (msg != null)
            await MainDispatcher.RunAsync(() => InputSender.Click(new Point((int)msg.Frame.Left + 20, (int)msg.Frame.Top + 14)));
        else
            _ = InputSender.Press("tab");

        Thread.Sleep(200);
        var lines = finalBody.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) { _ = InputSender.Press("return"); Thread.Sleep(50); }
            if (!string.IsNullOrEmpty(lines[i])) { InputSender.Type(lines[i]); Thread.Sleep(50); }
        }

        var saved = await SettleAsync(7, 1, it => { var l = L(it); return l == "draft saved" || l == "saved" || l.StartsWith("draft saved"); });
        if (saved.Any(it => { var l = L(it); return l == "draft saved" || l == "saved" || l.StartsWith("draft saved"); }))
            return $"✓ SEEN ON SCREEN: Gmail shows \"Draft saved\" for the mail to {to}, subject \"{subject}\" (not sent; the message window is left open)";

        return $"✗ NOT CONFIRMED: the mail to {to} is written in Gmail but \"Draft saved\" did not show yet (not sent)";
    }

    public static async Task<string> YoutubeCommentAsync(string channel, int index, string text)
    {
        int n = Math.Max(1, index);
        var handle = channel.Trim();
        if (!handle.StartsWith('@') && !handle.Contains("youtube.com", StringComparison.OrdinalIgnoreCase))
        {
            var q = Uri.EscapeDataString(handle);
            await GoAsync($"https://www.youtube.com/results?search_query={q}&sp=EgIQAg%3D%3D");
            _ = await SettleAsync(6, 1, it => it.InPage && it.Role == "Link" && (it.Url?.Contains("/@") ?? false));
            var chans = await MainDispatcher.RunAsync(() => UiaHelper.Links("/@"));
            var first = chans.FirstOrDefault(c => !c.Url.Contains("/videos") && !c.Url.Contains("/shorts"));
            if (string.IsNullOrEmpty(first.Url)) first = chans.FirstOrDefault();
            if (string.IsNullOrEmpty(first.Url)) return $"✗ NOT DONE: no YouTube channel found for \"{channel}\"";
            handle = first.Url;
        }

        var baseUrl = handle.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ? handle : $"https://www.youtube.com/{handle}";
        var root = baseUrl.Split('?')[0].Replace("/featured", "");
        var videos = new List<(string Label, string Url)>();
        foreach (var tab in new[] { "/videos", "/shorts" })
        {
            var needle = tab == "/videos" ? "watch?v=" : "/shorts/";
            await GoAsync(root + tab);
            _ = await SettleAsync(6, 1, it => it.InPage && it.Role == "Link" && (it.Url?.Contains(needle) ?? false));
            videos = await MainDispatcher.RunAsync(() => UiaHelper.Links(needle));
            if (videos.Count >= n) break;
        }
        if (videos.Count < n) return $"✗ NOT DONE: the channel shows only {videos.Count} videos";

        var (title, url) = videos[n - 1];
        await GoAsync(url);
        bool isShort = url.Contains("/shorts/");
        if (isShort)
        {
            var page = await SettleAsync(6, 1, it => { var l = UiaHelper.Norm(it.Label); return it.InPage && (l.Contains("comments") || l == "comment") && it.Role == "Button"; });
            var btn = page.FirstOrDefault(it => { var l = UiaHelper.Norm(it.Label); return it.InPage && (l.Contains("comments") || l == "comment") && it.Role == "Button"; });
            if (btn != null) await MainDispatcher.RunAsync(() => InputSender.Click(btn.Center));
        }
        else
        {
            await Task.Delay(1500);
            _ = InputSender.Press("k");
            await MainDispatcher.RunAsync(() => InputSender.Scroll(6));
        }

        UiaHelper.Item? box = null;
        for (int i = 0; i < 3; i++)
        {
            var items = await SettleAsync(4, 1, it => it.InPage && UiaHelper.Norm(it.Label).StartsWith("add a comment"));
            box = items.FirstOrDefault(it => it.InPage && UiaHelper.Norm(it.Label).StartsWith("add a comment"));
            if (box != null) break;
            await MainDispatcher.RunAsync(() => InputSender.Scroll(4));
        }

        var shortTitle = title.Length > 60 ? title[..60] : title;
        if (box == null) return $"✗ NOT DONE: opened \"{shortTitle}\" but its comment box did not show (comments may be off). Nothing posted.";

        await MainDispatcher.RunAsync(() => { UiaHelper.ShowCursor(box.Center, "comment"); InputSender.Click(box.Center); });
        await Task.Delay(500);
        InputSender.Type(text);
        Thread.Sleep(200);

        var ready = await SettleAsync(3, 1, it => it.InPage && it.Role == "Button" && UiaHelper.Norm(it.Label) == "comment");
        var send = ready.FirstOrDefault(it => it.InPage && it.Role == "Button" && UiaHelper.Norm(it.Label) == "comment");
        if (send == null) return $"✗ NOT DONE: typed the comment on \"{shortTitle}\" but found no Comment button. Not posted.";

        await MainDispatcher.RunAsync(() => InputSender.Click(send.Center));
        var key = UiaHelper.Norm(text);
        var after = await SettleAsync(6, 1, it => it.InPage && UiaHelper.Norm(it.Label) == key && !it.IsField);
        if (after.Any(it => it.InPage && UiaHelper.Norm(it.Label) == key && !it.IsField))
            return $"✓ SEEN ON SCREEN: the comment \"{text}\" shows under video {n}, \"{(title.Length > 70 ? title[..70] : title)}\"";

        return $"✗ NOT CONFIRMED: pressed Comment on \"{shortTitle}\" but the comment does not show yet";
    }

    public static async Task<string> ReadPageAsync(string? url, double waitSec = 5)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            await GoAsync(url);
            _ = await SettleAsync(waitSec, 25, it => it.InPage);
        }

        var items = await MainDispatcher.RunAsync(() => UiaHelper.Items(400, 1.2));
        var last = string.Join("|", items.Where(i => i.InPage).Select(i => i.Label));
        var stop = DateTime.UtcNow.AddSeconds(9);
        while (DateTime.UtcNow < stop)
        {
            await Task.Delay(900);
            items = await MainDispatcher.RunAsync(() => UiaHelper.Items(400, 1.2));
            var now = string.Join("|", items.Where(i => i.InPage).Select(i => i.Label));
            bool loading = now.Contains("fetching", StringComparison.OrdinalIgnoreCase) || now.Contains("loading", StringComparison.OrdinalIgnoreCase);
            if (now == last && !loading) break;
            last = now;
        }

        var outLines = new List<string>();
        foreach (var l in items.Where(i => i.InPage && !string.IsNullOrEmpty(i.Label)).Select(i => i.Label))
        {
            if (outLines.Count == 0 || outLines[^1] != l) outLines.Add(l);
        }

        if ((url ?? "").Contains("travel/flights") || outLines.Any(l => l.Contains("departing flights", StringComparison.OrdinalIgnoreCase)))
        {
            var keep = outLines.Where(l =>
            {
                var x = l.ToLowerInvariant();
                return x.Contains('₹') || x.Contains(" am") || x.Contains(" pm") || x.Contains("stop") || x.Contains("hr ") ||
                       x.Contains("indigo") || x.Contains("air india") || x.Contains("akasa") || x.Contains("spicejet") ||
                       x.Contains("cheapest") || x.Contains("best") || x.Contains("departing");
            });
            return string.Join(" | ", keep.Take(70));
        }

        return string.Join(" | ", outLines.Take(160));
    }
    private static double Hypot(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
}
