using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Glide.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Glide.Audio;

public enum VoicePlayState { Idle, Loading, Playing }

/// Plays a short character voice preview from Gemini Speech (cached on disk as WAV).
public sealed class VoicePreviewService
{
    public static readonly VoicePreviewService Shared = new();
    private const string Model = "gemini-3.8-flash-tts";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private static readonly string CacheDir = Path.Combine(AppSettings.DataDirectory, "cache", "voices");

    private IWavePlayer? _player;
    private WaveFileReader? _reader;
    private CancellationTokenSource? _cts;

    public string? Playing { get; private set; }
    public string? Loading { get; private set; }
    public string? Problem { get; private set; }

    public event Action? StateChanged;

    private VoicePreviewService()
    {
        try { Directory.CreateDirectory(CacheDir); } catch { }
    }

    public static string LineFor(string skin, string name) => skin switch
    {
        "doom" => $"Doctor Doom is at your service, {name}. Speak, and it shall be done.",
        "iron" => $"Suit's online, {name}. Tell me what you need.",
        "virat" => $"Let's focus and get it done, {name}.",
        "messi" => $"Ready whenever you are, {name}.",
        "ronaldo" => $"Ready to give my best for you, {name}.",
        "doraemon" => $"Hello {name}! Tell me what you need today.",
        "shinchan" => $"Hey {name}! Ready for action.",
        "rm" or "jin" or "suga" or "jhope" or "jimin" or "v" or "jungkook" => $"Hey {name}, ready to assist you right now.",
        _ => $"Hello {name}, I'm Glide. Hold {HotKeyManager.CurrentLabel} and tell me what to do."
    };

    public async void Play(string voice, string skin, string name)
    {
        if (Playing == voice || Loading == voice)
        {
            Stop();
            return;
        }
        Stop();
        Problem = null;

        var text = LineFor(skin, string.IsNullOrWhiteSpace(name) ? "Sir" : name);
        var file = Path.Combine(CacheDir, $"{voice}-{UsageStore.StableHash(text)}.wav");

        if (File.Exists(file))
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(file);
                StartPlayback(bytes, voice);
                return;
            }
            catch { }
        }

        var key = CredentialStore.Read("GEMINI_API_KEY");
        if (string.IsNullOrEmpty(key))
        {
            Problem = "Add your Gemini key first.";
            StateChanged?.Invoke();
            return;
        }

        Loading = voice;
        StateChanged?.Invoke();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        try
        {
            var data = await FetchAsync(text, voice, key, token);
            var wav = IsRiff(data) ? data : WrapWav(data);
            try { await File.WriteAllBytesAsync(file, wav, token); } catch { }
            if (Loading != voice || token.IsCancellationRequested) return;
            Loading = null;
            StartPlayback(wav, voice);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (Loading == voice) Loading = null;
            Problem = $"Couldn't get the sample: {ex.Message}";
            TraceLog.Log("voice_preview_failed", new Dictionary<string, object?> { ["voice"] = voice, ["error"] = ex.Message });
            StateChanged?.Invoke();
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        try { _player?.Stop(); } catch { }
        try { _player?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        _player = null;
        _reader = null;
        Playing = null;
        Loading = null;
        StateChanged?.Invoke();
    }

    private void StartPlayback(byte[] wavBytes, string voice)
    {
        try
        {
            var wav = IsRiff(wavBytes) ? wavBytes : WrapWav(wavBytes);
            _reader = new WaveFileReader(new MemoryStream(wav));
            _player = CreateSpeakerPlayer();
            _player.Init(_reader);
            _player.PlaybackStopped += (_, _) =>
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (Playing == voice)
                    {
                        Playing = null;
                        StateChanged?.Invoke();
                    }
                });
            };
            Playing = voice;
            StateChanged?.Invoke();
            _player.Play();
            TraceLog.Log("voice_preview", new Dictionary<string, object?>
            {
                ["voice"] = voice,
                ["seconds"] = (int)_reader.TotalTime.TotalSeconds
            });
        }
        catch
        {
            Problem = "Couldn't play the sample.";
            Playing = null;
            StateChanged?.Invoke();
        }
    }

    private static IWavePlayer CreateSpeakerPlayer()
    {
        var spkId = AppSettings.Read(d => d.SpeakerDevice);
        if (!string.IsNullOrWhiteSpace(spkId))
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                var dev = enumerator.GetDevice(spkId);
                return new WasapiOut(dev, AudioClientShareMode.Shared, true, 60);
            }
            catch { }
        }
        return new WaveOutEvent();
    }

    private static bool IsRiff(byte[] d) =>
        d.Length >= 4 && d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F';

    private static async Task<byte[]> FetchAsync(string text, string voice, string key, CancellationToken ct)
    {
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Model}:generateContent";
        var payload = new
        {
            contents = new[] { new { parts = new[] { new { text } } } },
            generationConfig = new
            {
                responseModalities = new[] { "AUDIO" },
                speechConfig = new { voiceConfig = new { prebuiltVoiceConfig = new { voiceName = voice } } }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Add("x-goog-api-key", key);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await Http.SendAsync(req, ct);
        var json = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (!resp.IsSuccessStatusCode)
        {
            var msg = root.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var m)
                ? m.GetString() : $"HTTP {(int)resp.StatusCode}";
            throw new InvalidOperationException(msg ?? "TTS error");
        }

        if (root.TryGetProperty("usageMetadata", out var u) && u.TryGetProperty("totalTokenCount", out var tot))
        {
            int t = tot.GetInt32();
            UsageStore.Add(new Dictionary<string, int> { ["total"] = t, ["out_audio"] = t });
        }

        var parts = root.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts");
        foreach (var p in parts.EnumerateArray())
        {
            if (p.TryGetProperty("inlineData", out var inline) && inline.TryGetProperty("data", out var b64))
            {
                var str = b64.GetString();
                if (!string.IsNullOrEmpty(str))
                    return Convert.FromBase64String(str);
            }
        }
        throw new InvalidOperationException("no audio in the reply");
    }

    private static byte[] WrapWav(byte[] pcm, int rate = 24_000)
    {
        using var ms = new MemoryStream(44 + pcm.Length);
        using var bw = new BinaryWriter(ms);
        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + pcm.Length);
        bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(rate);
        bw.Write(rate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(pcm.Length);
        bw.Write(pcm);
        return ms.ToArray();
    }
}
