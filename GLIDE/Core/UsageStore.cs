namespace Glide.Core;

public sealed class RequestRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime At { get; set; } = DateTime.Now;
    public string Text { get; set; } = "";
    public string Said { get; set; } = "";
    public List<string> Tools { get; set; } = new();
    public int Tokens { get; set; }
    public bool Test { get; set; }
    public int DurationMs { get; set; }
    public string Status { get; set; } = "done"; // "done" | "error" | "cancelled"
    public List<string> Traces { get; set; } = new();
}

/// Daily token accounting and INR cost estimates matching Google's Gemini Live pricing.
public static class UsageStore
{
    public static readonly Dictionary<string, double> UsdPerM = new()
    {
        ["in_text"] = 0.75,
        ["in_image"] = 1.0,
        ["in_audio"] = 3.0,
        ["out_text"] = 4.5,
        ["out_audio"] = 12.0,
    };

    public const double InrPerUsd = 85.0;

    public static readonly (string Key, string Label)[] Names =
    {
        ("in_text", "Text in (instructions, page text, history)"),
        ("in_image", "Screenshots"),
        ("in_audio", "Your voice"),
        ("out_text", "Thinking and text out"),
        ("out_audio", "Spoken replies"),
    };

    public static string TodayKey => DateTime.Now.ToString("yyyy-MM-dd");

    public static Dictionary<string, long> Day(string? day = null)
    {
        var k = day ?? TodayKey;
        return AppSettings.Read(d =>
            d.UsageByDay.TryGetValue(k, out var m)
                ? new Dictionary<string, long>(m)
                : new Dictionary<string, long>());
    }

    public static void Add(Dictionary<string, int> t, bool test = false)
    {
        long Get(string key) => t.TryGetValue(key, out var v) ? v : 0;
        var inImage = Get("in_image");
        var inAudio = Get("in_audio");
        var outAudio = Get("out_audio");
        var prompt = t.ContainsKey("prompt") ? Get("prompt") : (Get("in_text") + inImage + inAudio);
        var response = t.ContainsKey("response") ? Get("response") : outAudio;
        var total = t.ContainsKey("total") ? Get("total") : (prompt + response);
        var day = TodayKey;

        AppSettings.Update("usage", s =>
        {
            if (!s.UsageByDay.TryGetValue(day, out var d))
            {
                d = new Dictionary<string, long>();
                s.UsageByDay[day] = d;
            }
            static void Inc(Dictionary<string, long> dict, string k, long delta)
            {
                dict[k] = dict.GetValueOrDefault(k) + delta;
            }
            Inc(d, "in_image", inImage);
            Inc(d, "in_audio", inAudio);
            Inc(d, "in_text", Math.Max(0, prompt - inImage - inAudio));
            Inc(d, "out_audio", outAudio);
            Inc(d, "out_text", Math.Max(0, response - outAudio));
            Inc(d, "total", total);
            if (test) Inc(d, "test_total", total);
        });
    }

    public static double Inr(Dictionary<string, long> d, string kind)
    {
        var count = d.GetValueOrDefault(kind);
        var rate = UsdPerM.GetValueOrDefault(kind);
        return count / 1_000_000.0 * rate * InrPerUsd;
    }

    public static double Inr(Dictionary<string, long> d)
    {
        double sum = 0;
        foreach (var k in UsdPerM.Keys) sum += Inr(d, kind: k);
        return sum;
    }

    public static List<(string Label, double Inr, long Tokens)> Week()
    {
        var res = new List<(string, double, long)>(7);
        for (int back = 6; back >= 0; back--)
        {
            var dt = DateTime.Now.AddDays(-back);
            var d = Day(dt.ToString("yyyy-MM-dd"));
            res.Add((back == 0 ? "Today" : dt.ToString("ddd"), Inr(d), d.GetValueOrDefault("total")));
        }
        return res;
    }

    public static string StableHash(string s)
    {
        ulong h = 5381;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(s))
            h = (h * 33) ^ b;
        return Convert.ToString((long)h, 16);
    }

    public static List<RequestRecord> AllHistory() =>
        AppSettings.Read(d => new List<RequestRecord>(d.History));

    public static void AddRequest(RequestRecord r)
    {
        AppSettings.Update("history", d =>
        {
            d.History.Insert(0, r);
            if (d.History.Count > 100) d.History.RemoveRange(100, d.History.Count - 100);
        });
    }

    public static void ClearHistory()
    {
        AppSettings.Update("history", d => d.History.Clear());
    }
}
