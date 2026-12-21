using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Glide.Core;

/// Writes one JSON line per event in %LOCALAPPDATA%\Glide\Logs\trace.jsonl.
public static class TraceLog
{
    private static readonly string DirPath = Path.Combine(AppSettings.DataDirectory, "Logs");
    public static readonly string FilePath = Path.Combine(DirPath, "trace.jsonl");
    private static readonly BlockingCollection<string> Queue = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    static TraceLog()
    {
        try { Directory.CreateDirectory(DirPath); } catch { }
        var thread = new Thread(WriteLoop)
        {
            IsBackground = true,
            Name = "Glide.TraceLog"
        };
        thread.Start();
    }

    public static double NowMs => Clock.Elapsed.TotalMilliseconds;

    public static void Log(string type, Dictionary<string, object?>? data = null)
    {
        try
        {
            var row = new SortedDictionary<string, object?>();
            if (data != null)
            {
                foreach (var kv in data)
                {
                    if (kv.Value is string s && s.Length > 8000)
                        row[kv.Key] = s[..8000] + "…";
                    else
                        row[kv.Key] = kv.Value;
                }
            }
            row["type"] = type;
            row["t"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
            row["ms"] = (long)NowMs;
            Queue.Add(JsonSerializer.Serialize(row));
        }
        catch { }
    }

    private static void WriteLoop()
    {
        foreach (var line in Queue.GetConsumingEnumerable())
        {
            try
            {
                File.AppendAllText(FilePath, line + "\n");
            }
            catch { }
        }
    }
}
