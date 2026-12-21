using System.Speech.Recognition;
using Glide.Core;

namespace Glide.Audio;

/// Optional local Windows Speech Recognition wake-word listener (offline, zero API cost).
/// Only listens while WakeWordEnabled is true and no Gemini Live session is active.
/// All heavy SAPI creation/disposal runs off the WPF UI thread so session start never stalls.
public sealed class WakeWordListener : IDisposable
{
    private readonly object _lock = new();
    private SpeechRecognitionEngine? _engine;
    private string _phrase = "";
    private bool _running;
    private int _desiredSeq;
    private bool _disposed;

    public event Action? WakeWordDetected;

    public void Sync(bool shouldRun, string phrase)
    {
        if (_disposed) return;
        var clean = string.IsNullOrWhiteSpace(phrase) ? "Hey Glide" : phrase.Trim();
        int seq = Interlocked.Increment(ref _desiredSeq);
        if (!shouldRun)
        {
            if (!_running && _engine == null) return;
            _ = Task.Run(() => StopLocked());
            return;
        }
        if (_running && clean.Equals(_phrase, StringComparison.OrdinalIgnoreCase))
            return;

        _ = Task.Run(() =>
        {
            if (_disposed || seq != Volatile.Read(ref _desiredSeq)) return;
            StopLocked();
            if (_disposed || seq != Volatile.Read(ref _desiredSeq)) return;
            StartLocked(clean, seq);
        });
    }

    private void StartLocked(string phrase, int seq)
    {
        lock (_lock)
        {
            if (_disposed || seq != Volatile.Read(ref _desiredSeq)) return;
            try
            {
                var recognizers = SpeechRecognitionEngine.InstalledRecognizers();
                if (recognizers.Count == 0)
                {
                    TraceLog.Log("wake_word_unavailable", new Dictionary<string, object?> { ["reason"] = "no installed recognizer" });
                    return;
                }

                var eng = new SpeechRecognitionEngine(recognizers[0]);
                var choices = new Choices(phrase);
                var gb = new GrammarBuilder(choices) { Culture = recognizers[0].Culture };
                eng.LoadGrammar(new Grammar(gb));
                eng.SetInputToDefaultAudioDevice();
                eng.SpeechRecognized += (_, e) =>
                {
                    if (e.Result.Confidence >= 0.62f && _running)
                    {
                        TraceLog.Log("wake_word_hit", new Dictionary<string, object?>
                        {
                            ["phrase"] = phrase,
                            ["confidence"] = Math.Round(e.Result.Confidence, 2)
                        });
                        WakeWordDetected?.Invoke();
                    }
                };
                if (_disposed || seq != Volatile.Read(ref _desiredSeq))
                {
                    eng.Dispose();
                    return;
                }
                eng.RecognizeAsync(RecognizeMode.Multiple);
                _engine = eng;
                _phrase = phrase;
                _running = true;
                TraceLog.Log("wake_word_started", new Dictionary<string, object?> { ["phrase"] = phrase });
            }
            catch (Exception ex)
            {
                TraceLog.Log("wake_word_error", new Dictionary<string, object?> { ["error"] = ex.Message });
            }
        }
    }

    public void Stop()
    {
        Interlocked.Increment(ref _desiredSeq);
        if (!_running && _engine == null) return;
        _ = Task.Run(StopLocked);
    }

    private void StopLocked()
    {
        lock (_lock)
        {
            _running = false;
            var eng = _engine;
            _engine = null;
            if (eng != null)
            {
                try { eng.RecognizeAsyncCancel(); } catch { }
                try { eng.Dispose(); } catch { }
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
