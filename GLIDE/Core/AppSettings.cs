using System.IO;
using System.Text.Json;

namespace Glide.Core;

public enum CharacterMode
{
    Always,
    Talking,
    Hidden
}

public static class CharacterModeExtensions
{
    public static string Key(this CharacterMode m) => m switch
    {
        CharacterMode.Always => "always",
        CharacterMode.Talking => "talking",
        CharacterMode.Hidden => "hidden",
        _ => "talking"
    };

    public static string Title(this CharacterMode m) => m switch
    {
        CharacterMode.Always => "Always on screen",
        CharacterMode.Talking => "Only while talking",
        CharacterMode.Hidden => "Hidden (voice only)",
        _ => "Only while talking"
    };

    public static CharacterMode Parse(string? s) => s switch
    {
        "always" => CharacterMode.Always,
        "hidden" => CharacterMode.Hidden,
        _ => CharacterMode.Talking
    };
}

public sealed class AppSettingsData
{
    public string Model { get; set; } = "gemini-4-live";
    public string Voice { get; set; } = "Kore";
    public string Skin { get; set; } = "iron";
    public string CallMe { get; set; } = "Sir";
    public string ReplyLanguage { get; set; } = "auto";
    public string MyAccounts { get; set; } = "";
    public string CharacterMode { get; set; } = "talking";
    public string HotKey { get; set; } = "altSpace";
    public bool TapHandsFree { get; set; } = true;
    public string StopWords { get; set; } = DefaultStopWords;
    public int IdleClose { get; set; } = 45;
    public double? PillX { get; set; }
    public double? PillY { get; set; }
    public bool DevInbox { get; set; } = false;

    // Character & Overlay Controls
    public double CharacterScale { get; set; } = 1.0;
    public double AnimationSpeed { get; set; } = 1.0;
    public double OverlayOpacity { get; set; } = 1.0;
    public string MonitorMode { get; set; } = "primary"; // "primary" | "cursor"

    // Voice, Audio & Transcription Controls
    public string MicDevice { get; set; } = "";
    public string SpeakerDevice { get; set; } = "";
    public bool NoiseSuppression { get; set; } = true;
    public double MicSensitivity { get; set; } = 1.0;
    public bool AutoVoicePreset { get; set; } = true;
    public bool WakeWordEnabled { get; set; } = false;
    public string WakeWord { get; set; } = "Hey Glide";
    public bool LiveTranscription { get; set; } = true;

    // Safety & Privacy Controls
    public bool ConfirmSensitiveActions { get; set; } = true;
    public bool EnablePersistentMemory { get; set; } = false;
    public bool AllowScreenHistory { get; set; } = false;

    public Dictionary<string, int> SessionsByDay { get; set; } = new();
    public Dictionary<string, Dictionary<string, long>> UsageByDay { get; set; } = new();
    public List<RequestRecord> History { get; set; } = new();

    public const string DefaultStopWords = "bas, stop listening, ruko, ab mat suno, bye";
}

/// Thread-safe persistent settings backed by %LOCALAPPDATA%\Glide\settings.json.
public static class AppSettings
{
    private static readonly object LockObj = new();
    private static readonly string AppDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Glide");
    private static readonly string LegacyAppDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Monster Dive");
    private static readonly string FilePath = Path.Combine(AppDir, "settings.json");
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private static AppSettingsData _data = Load();

    public static event Action<string>? Changed;

    public static string DataDirectory => AppDir;

    private static void TryMigrateLegacyData()
    {
        try
        {
            if (File.Exists(FilePath) || !Directory.Exists(LegacyAppDir)) return;
            Directory.CreateDirectory(AppDir);
            foreach (var name in new[] { "settings.json", "memory.json" })
            {
                var src = Path.Combine(LegacyAppDir, name);
                var dst = Path.Combine(AppDir, name);
                if (File.Exists(src) && !File.Exists(dst))
                    File.Copy(src, dst, overwrite: false);
            }
        }
        catch { }
    }

    private static AppSettingsData Load()
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            TryMigrateLegacyData();
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var loaded = JsonSerializer.Deserialize<AppSettingsData>(json) ?? new AppSettingsData();
                if (string.IsNullOrWhiteSpace(loaded.WakeWord) || loaded.WakeWord.Trim().Equals("hey dive", StringComparison.OrdinalIgnoreCase))
                    loaded.WakeWord = "Hey Glide";
                return loaded;
            }
        }
        catch { }
        return new AppSettingsData();
    }

    private static void SaveLocked()
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_data, JsonOpts));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { }
    }

    public static T Read<T>(Func<AppSettingsData, T> getter)
    {
        lock (LockObj) return getter(_data);
    }

    public static void Update(string propertyName, Action<AppSettingsData> mutator)
    {
        lock (LockObj)
        {
            mutator(_data);
            SaveLocked();
        }
        Changed?.Invoke(propertyName);
    }
}
