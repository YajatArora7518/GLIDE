using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Glide.Core;

public sealed record MemoryEntry(Guid Id, DateTime CreatedAt, string Fact);

/// Privacy-controlled local memory store (%LOCALAPPDATA%\Glide\memory.json).
/// Persists only when EnablePersistentMemory is explicitly enabled by the user, and
/// rejects strings resembling API keys or sensitive tokens.
public static partial class MemoryStore
{
    private static readonly object LockObj = new();
    private static readonly string FilePath = Path.Combine(AppSettings.DataDirectory, "memory.json");
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    [GeneratedRegex(@"AIza[0-9A-Za-z_\-]{20,}", RegexOptions.IgnoreCase)]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex(@"\b\d{4}[\s\-]?\d{4}[\s\-]?\d{4}[\s\-]?\d{4}\b")]
    private static partial Regex CardRegex();

    private static List<MemoryEntry> LoadLocked()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<List<MemoryEntry>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new();
    }

    private static void SaveLocked(List<MemoryEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDirectory);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(entries, JsonOpts));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { }
    }

    public static List<MemoryEntry> All()
    {
        if (!AppSettings.Read(d => d.EnablePersistentMemory)) return new();
        lock (LockObj) return LoadLocked();
    }

    public static bool TryRemember(string fact, out string reason)
    {
        if (!AppSettings.Read(d => d.EnablePersistentMemory))
        {
            reason = "Persistent memory is disabled in Privacy settings.";
            return false;
        }
        var clean = (fact ?? "").Trim();
        if (string.IsNullOrWhiteSpace(clean))
        {
            reason = "Empty memory entry.";
            return false;
        }
        if (ApiKeyRegex().IsMatch(clean) || CardRegex().IsMatch(clean) ||
            clean.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            clean.Contains("otp", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Refused to store sensitive credential or payment data.";
            return false;
        }

        lock (LockObj)
        {
            var list = LoadLocked();
            if (!list.Any(e => e.Fact.Equals(clean, StringComparison.OrdinalIgnoreCase)))
            {
                list.Insert(0, new MemoryEntry(Guid.NewGuid(), DateTime.Now, clean.Length > 240 ? clean[..240] : clean));
                if (list.Count > 40) list.RemoveRange(40, list.Count - 40);
                SaveLocked(list);
            }
        }
        reason = "Saved to local memory.";
        return true;
    }

    public static void Remove(Guid id)
    {
        lock (LockObj)
        {
            var list = LoadLocked();
            list.RemoveAll(x => x.Id == id);
            SaveLocked(list);
        }
    }

    public static void Clear()
    {
        lock (LockObj)
        {
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
        }
    }

    public static string PromptContext()
    {
        if (!AppSettings.Read(d => d.EnablePersistentMemory)) return "";
        var list = All();
        if (list.Count == 0) return "";
        return "\n- Remembered user preferences (local memory): " +
               string.Join("; ", list.Take(12).Select(x => x.Fact));
    }
}
