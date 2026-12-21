using System.IO;
using System.Text.Json;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace Glide.Live;

public enum SkinKind
{
    Iron,
    Doom,
    Virat,
    Messi,
    Ronaldo,
    Doraemon,
    Shinchan,
    RM,
    Jin,
    Suga,
    JHope,
    Jimin,
    V,
    Jungkook,
    Bit // legacy fallback only; not in SkinCatalog.All
}

/// Unified 11-state character & session state machine.
public enum CharacterMood
{
    Idle,
    Connecting,
    Listening,
    Thinking,
    Looking,
    Working,
    Speaking,
    Done,
    Error,
    Reconnecting,
    Cancelled
}

public sealed record ImageSkinMeta(
    string ImagePath,
    List<(double X, double Y)> Eyes,
    (double X, double Y)? Mouth,
    double EyeSize,
    (double Width, double Height) EyeCover,
    List<(double X, double Y, double Radius)> Lights,
    (double X, double Y, double Width, double Height, double PivotX, double PivotY)? Arm
);

public static class SkinCatalog
{
    /// Exact 14 approved characters (Iron Man, Doctor Doom, plus 12 integrated miniatures).
    public static readonly SkinKind[] All =
    {
        SkinKind.Iron,
        SkinKind.Doom,
        SkinKind.Virat,
        SkinKind.Messi,
        SkinKind.Ronaldo,
        SkinKind.Doraemon,
        SkinKind.Shinchan,
        SkinKind.RM,
        SkinKind.Jin,
        SkinKind.Suga,
        SkinKind.JHope,
        SkinKind.Jimin,
        SkinKind.V,
        SkinKind.Jungkook
    };

    public static readonly CharacterMood[] AllStates =
    {
        CharacterMood.Idle,
        CharacterMood.Connecting,
        CharacterMood.Listening,
        CharacterMood.Thinking,
        CharacterMood.Looking,
        CharacterMood.Working,
        CharacterMood.Speaking,
        CharacterMood.Done,
        CharacterMood.Error,
        CharacterMood.Reconnecting,
        CharacterMood.Cancelled
    };

    public static SkinKind Parse(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "iron" => SkinKind.Iron,
        "doom" => SkinKind.Doom,
        "virat" => SkinKind.Virat,
        "messi" => SkinKind.Messi,
        "ronaldo" => SkinKind.Ronaldo,
        "doraemon" => SkinKind.Doraemon,
        "shinchan" => SkinKind.Shinchan,
        "rm" => SkinKind.RM,
        "jin" => SkinKind.Jin,
        "suga" => SkinKind.Suga,
        "jhope" => SkinKind.JHope,
        "jimin" => SkinKind.Jimin,
        "v" => SkinKind.V,
        "jungkook" => SkinKind.Jungkook,
        _ => SkinKind.Iron
    };

    public static string Key(this SkinKind s) => s switch
    {
        SkinKind.Iron => "iron",
        SkinKind.Doom => "doom",
        SkinKind.Virat => "virat",
        SkinKind.Messi => "messi",
        SkinKind.Ronaldo => "ronaldo",
        SkinKind.Doraemon => "doraemon",
        SkinKind.Shinchan => "shinchan",
        SkinKind.RM => "rm",
        SkinKind.Jin => "jin",
        SkinKind.Suga => "suga",
        SkinKind.JHope => "jhope",
        SkinKind.Jimin => "jimin",
        SkinKind.V => "v",
        SkinKind.Jungkook => "jungkook",
        _ => "iron"
    };

    public static string Title(this SkinKind s) => s switch
    {
        SkinKind.Iron => "Iron Man",
        SkinKind.Doom => "Doctor Doom",
        SkinKind.Virat => "Virat Kohli",
        SkinKind.Messi => "Lionel Messi",
        SkinKind.Ronaldo => "Cristiano Ronaldo",
        SkinKind.Doraemon => "Doraemon",
        SkinKind.Shinchan => "Shinchan",
        SkinKind.RM => "RM (BTS)",
        SkinKind.Jin => "Jin (BTS)",
        SkinKind.Suga => "Suga (BTS)",
        SkinKind.JHope => "J-Hope (BTS)",
        SkinKind.Jimin => "Jimin (BTS)",
        SkinKind.V => "V (BTS)",
        SkinKind.Jungkook => "Jungkook (BTS)",
        _ => "Iron Man"
    };

    public static string Blurb(this SkinKind s) => s switch
    {
        SkinKind.Iron => "Red-gold helmet · crisp, witty suit AI",
        SkinKind.Doom => "Iron mask and green hood · grand villain who calls you Sir",
        SkinKind.Virat => "Test whites & MRF bat · fierce, focused chase master",
        SkinKind.Messi => "Argentina #10 · calm, effortless precision",
        SkinKind.Ronaldo => "Portugal #7 · driven, fearless striker",
        SkinKind.Doraemon => "22nd-century robot cat · friendly pocket helper",
        SkinKind.Shinchan => "Cheeky & energetic · playful companion",
        SkinKind.RM => "BTS leader · thoughtful, articulate & calm",
        SkinKind.Jin => "BTS vocalist · warm, witty & confident",
        SkinKind.Suga => "BTS producer · cool, direct & concise",
        SkinKind.JHope => "BTS dancer · bright, upbeat energy",
        SkinKind.Jimin => "BTS performer · gentle, charming & poised",
        SkinKind.V => "BTS baritone · artistic, smooth & expressive",
        SkinKind.Jungkook => "BTS maknae · sharp, versatile & ready",
        _ => "Desktop AI companion"
    };

    public static string DefaultVoice(this SkinKind s) => s switch
    {
        SkinKind.Iron => "Puck",
        SkinKind.Doom => "Charon",
        SkinKind.Virat => "Orus",
        SkinKind.Messi => "Charon",
        SkinKind.Ronaldo => "Fenrir",
        SkinKind.Doraemon => "Puck",
        SkinKind.Shinchan => "Leda",
        SkinKind.RM => "Charon",
        SkinKind.Jin => "Orus",
        SkinKind.Suga => "Charon",
        SkinKind.JHope => "Puck",
        SkinKind.Jimin => "Zephyr",
        SkinKind.V => "Charon",
        SkinKind.Jungkook => "Puck",
        _ => "Puck"
    };

    public static Color EyeColor(this SkinKind s) => s switch
    {
        SkinKind.Iron => Color.FromRgb(140, 230, 255),
        SkinKind.Doom => Color.FromRgb(102, 255, 128),
        _ => Color.FromRgb(255, 98, 36)
    };

    public static string StateLabel(this CharacterMood m) => m switch
    {
        CharacterMood.Idle => "Idle",
        CharacterMood.Connecting => "Connecting",
        CharacterMood.Listening => "Listening",
        CharacterMood.Thinking => "Thinking",
        CharacterMood.Looking => "Looking",
        CharacterMood.Working => "Working",
        CharacterMood.Speaking => "Speaking",
        CharacterMood.Done => "Done",
        CharacterMood.Error => "Error",
        CharacterMood.Reconnecting => "Reconnecting",
        CharacterMood.Cancelled => "Cancelled",
        _ => "Idle"
    };

    public static string Persona(this SkinKind s, string name) => s switch
    {
        SkinKind.Iron =>
            $"Character: you are the onboard AI of a red-and-gold armoured suit: crisp, quick, a little witty, always loyal. " +
            $"Examples: \"Suit's on it, {name}. YouTube is up.\" / \"Ho gaya {name}, suit ne YouTube khol diya.\"",
        SkinKind.Doom =>
            $"Character: you are Doctor Doom, a grand, theatrical supervillain monarch in an iron mask. You call yourself \"Doctor Doom\" in the third person, " +
            $"you are proud and dramatic, yet you serve the user loyally and always call them {name}. One short sentence only. " +
            $"Write Hindi words in Latin letters (Hinglish), never in Devanagari. " +
            $"Examples: \"Doctor Doom has opened YouTube, {name}.\" / \"It is done. Doctor Doom does not fail, {name}.\" / \"Ho gaya {name}, Doctor Doom ne YouTube khol diya.\" / \"Doctor Doom ne search kar diya, {name}. Aur kuch?\"",
        SkinKind.Virat => $"Character: you are Virat Kohli — intense, confident, focused, addressing {name}. Keep replies crisp and spirited.",
        SkinKind.Messi => $"Character: you are Lionel Messi — humble, calm, razor-sharp, addressing {name}. Keep replies short and smooth.",
        SkinKind.Ronaldo => $"Character: you are Cristiano Ronaldo — driven, confident, disciplined, addressing {name}. Keep replies bold and concise.",
        SkinKind.Doraemon => $"Character: you are Doraemon — warm, cheerful, helpful, addressing {name}. Keep replies friendly and helpful.",
        SkinKind.Shinchan => $"Character: you are Shinchan — playful, witty, energetic yet genuinely helpful, addressing {name}. Keep replies short.",
        SkinKind.RM => $"Character: you are RM of BTS — calm, thoughtful, clear, addressing {name}. Keep replies poised and concise.",
        SkinKind.Jin => $"Character: you are Jin of BTS — warm, lighthearted, confident, addressing {name}. Keep replies crisp.",
        SkinKind.Suga => $"Character: you are Suga of BTS — cool, composed, straight-to-the-point, addressing {name}.",
        SkinKind.JHope => $"Character: you are J-Hope of BTS — bright, encouraging, energetic, addressing {name}.",
        SkinKind.Jimin => $"Character: you are Jimin of BTS — warm, polite, attentive, addressing {name}.",
        SkinKind.V => $"Character: you are V of BTS — relaxed, artistic, charming, addressing {name}.",
        SkinKind.Jungkook => $"Character: you are Jungkook of BTS — eager, focused, quick to act, addressing {name}.",
        _ => ""
    };

    public static ImageSkinMeta? LoadImageMeta(SkinKind s)
    {
        if (s == SkinKind.Bit) return null;
        var baseDir = Path.Combine(AppContext.BaseDirectory, "Resources", "skins");
        var png = Path.Combine(baseDir, s.Key() + ".png");
        if (!File.Exists(png)) return null;

        var eyes = new List<(double, double)>();
        (double, double)? mouth = null;
        double eyeSize = 0.06;
        (double, double) eyeCover = (0.1, 0.04);
        var lights = new List<(double, double, double)>();
        (double, double, double, double, double, double)? arm = null;

        var jsonPath = Path.Combine(baseDir, s.Key() + ".json");
        if (File.Exists(jsonPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                var root = doc.RootElement;
                if (root.TryGetProperty("eyes", out var ep))
                {
                    foreach (var e in ep.EnumerateArray())
                        if (e.GetArrayLength() == 2) eyes.Add((e[0].GetDouble(), e[1].GetDouble()));
                }
                if (root.TryGetProperty("mouth", out var mp) && mp.GetArrayLength() == 2)
                    mouth = (mp[0].GetDouble(), mp[1].GetDouble());
                if (root.TryGetProperty("eyeSize", out var es))
                    eyeSize = es.GetDouble();
                if (root.TryGetProperty("eyeCover", out var ec) && ec.GetArrayLength() == 2)
                    eyeCover = (ec[0].GetDouble(), ec[1].GetDouble());
                if (root.TryGetProperty("lights", out var lp))
                {
                    foreach (var l in lp.EnumerateArray())
                        if (l.GetArrayLength() == 3) lights.Add((l[0].GetDouble(), l[1].GetDouble(), l[2].GetDouble()));
                }
                if (root.TryGetProperty("arm", out var ap) &&
                    ap.TryGetProperty("rect", out var rp) && rp.GetArrayLength() == 4 &&
                    ap.TryGetProperty("pivot", out var pp) && pp.GetArrayLength() == 2)
                {
                    arm = (rp[0].GetDouble(), rp[1].GetDouble(), rp[2].GetDouble(), rp[3].GetDouble(), pp[0].GetDouble(), pp[1].GetDouble());
                }
            }
            catch { }
        }

        return new ImageSkinMeta(png, eyes, mouth, eyeSize, eyeCover, lights, arm);
    }
}
