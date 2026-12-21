using System.Diagnostics;
using System.Text.Json;
using System.Windows.Threading;
using Glide.Audio;
using Glide.Automation;
using Glide.Core;
using Glide.Overlay;

namespace Glide.Live;

public enum SessionMode { PushToTalk, HandsFree }

/// Unified event-driven 11-state controller coordinating microphone audio, audio output amplitude,
/// wake-word listener, Gemini Live reconnection, automation tools, manual user takeover, and
/// sensitive-action confirmations.
public sealed class SessionController : IDisposable
{
    public const string KeyAccount = "GEMINI_API_KEY";
    public const string DefaultModel = "gemini-4-live";
    public const string DefaultVoice = "Kore";

    private readonly AudioEngine _audio = new();
    private readonly WakeWordListener _wakeWord = new();
    private LiveClient? _live;
    private DispatcherTimer? _idleTimer;
    private DispatcherTimer? _takeoverTimer;
    private CancellationTokenSource? _ephemeralCts;
    private volatile bool _micOpen;
    private DateTime _downAt = DateTime.MinValue;
    private bool _startedByPress;
    private bool _interruptedThisPress;
    private bool _stopAfterTurn;
    private bool _isDown;
    private long _sessionGen;
    private long _turnUiGen;
    private double _lastLevelUiAt;
    private double _lastOutLevelUiAt;
    private double _lastCancelReqAt;
    private double _lastHotDownAt;
    private bool _loggedListeningThisPress;
    private bool _loggedFirstPlaybackThisTurn;

    private readonly List<string> _turnTools = new();
    private readonly List<string> _turnTraces = new();
    private string _turnText = "";
    private string _lastSubmittedText = "";
    private int _turnStartTokens;
    private Stopwatch? _turnTimer;
    private TaskCompletionSource<bool>? _confirmTcs;

    public CharacterMood Phase { get; private set; } = CharacterMood.Idle;
    public SessionMode Mode { get; private set; } = SessionMode.PushToTalk;
    public string Heard { get; private set; } = "";
    public string Said { get; private set; } = "";
    public string ActionText { get; private set; } = "";
    public float Level { get; private set; }
    public float OutputLevel { get; private set; }
    public string? Problem { get; private set; }
    public string? LastFailedTask { get; private set; }
    public string? PendingConfirmation { get; private set; }
    public int StepIndex { get; private set; }
    public int StepTotal { get; private set; }
    public int? LastLatencyMs { get; private set; }
    public int ReconnectAttempts => _live?.ReconnectAttempts ?? 0;
    public bool IsTest { get; set; }

    public bool MicOpen => _micOpen;
    public bool On => Phase is not CharacterMood.Idle and not CharacterMood.Error and not CharacterMood.Done and not CharacterMood.Cancelled;
    public bool HasKey => !string.IsNullOrEmpty(CredentialStore.Read(KeyAccount));

    public SkinKind Skin => SkinCatalog.Parse(AppSettings.Read(d => d.Skin));
    public string CallMe => AppSettings.Read(d => d.CallMe);
    public string ReplyLanguage => AppSettings.Read(d => d.ReplyLanguage);
    public string Model => AppSettings.Read(d => d.Model);
    public string Voice => AppSettings.Read(d => d.Voice);
    public int TodaySessions => AppSettings.Read(d => d.SessionsByDay.GetValueOrDefault(UsageStore.TodayKey));

    public event Action? StateChanged;
    public event Action? RequestOpenSettings;

    public SessionController()
    {
        _audio.OnMic += pcm =>
        {
            if (_micOpen) _live?.SendAudio(pcm);
        };
        _audio.OnLevel += v =>
        {
            Level = v;
            double now = TraceLog.NowMs;
            if (now - _lastLevelUiAt >= 45.0)
            {
                _lastLevelUiAt = now;
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => StateChanged?.Invoke());
            }
        };
        _audio.OnOutputLevel += v =>
        {
            OutputLevel = v;
            double now = TraceLog.NowMs;
            if (v == 0f || now - _lastOutLevelUiAt >= 45.0)
            {
                _lastOutLevelUiAt = now;
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => StateChanged?.Invoke());
            }
        };
        _audio.OnBargeIn += () =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (Phase == CharacterMood.Speaking)
                {
                    _live?.InterruptTurn();
                    Interlocked.Increment(ref _turnUiGen);
                    Phase = CharacterMood.Listening;
                    OutputLevel = 0;
                    TraceLog.Log("barge_in_listening");
                    Notify();
                }
            });
        };
        _audio.OnPlaybackIdle += () =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                OutputLevel = 0;
                if (Phase == CharacterMood.Speaking && !_audio.Speaking)
                {
                    Phase = CharacterMood.Listening;
                    Notify();
                }
            });
        };

        Tools.OnLookingChanged += looking =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!On) return;
                if (looking)
                {
                    Phase = CharacterMood.Looking;
                    ActionText = "Looking at the screen…";
                    Notify();
                }
                else if (Phase == CharacterMood.Looking)
                {
                    Phase = CharacterMood.Working;
                    Notify();
                }
            });
        };

        Tools.ConfirmSensitiveActionAsync = RequestConfirmationAsync;

        _wakeWord.WakeWordDetected += () =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!On && HasKey)
                {
                    Mode = SessionMode.HandsFree;
                    _micOpen = true;
                    Start();
                }
            });
        };

        AppSettings.Changed += prop =>
        {
            if (prop is "WakeWordEnabled" or "WakeWord")
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(SyncWakeWord);
        };

        _takeoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _takeoverTimer.Tick += (_, _) =>
        {
            if (Phase is CharacterMood.Working or CharacterMood.Looking &&
                PendingConfirmation == null &&
                InputSender.DetectUserInterference(out var reason))
            {
                TraceLog.Log("manual_takeover", new Dictionary<string, object?> { ["reason"] = reason });
                Cancel(reason);
            }
        };
        _takeoverTimer.Start();

        SyncWakeWord();
    }

    public void SyncWakeWord()
    {
        bool enabled = AppSettings.Read(d => d.WakeWordEnabled);
        var phrase = AppSettings.Read(d => d.WakeWord);
        _wakeWord.Sync(enabled && !On && HasKey, phrase);
    }

    private void Notify() => StateChanged?.Invoke();

    public void Toggle()
    {
        if (On) Cancel("Stopped by user");
        else { Mode = SessionMode.HandsFree; _micOpen = true; Start(); }
    }

    /// Runs synchronously on HotKey message arrival (< 1 ms) so playback buffer & active external window
    /// target are captured BEFORE WPF Dispatcher processes key-down or focus shifts.
    public void FastPreInterrupt()
    {
        WindowManager.CaptureExternalTarget();
        if (Phase is CharacterMood.Speaking or CharacterMood.Thinking or CharacterMood.Looking or CharacterMood.Working
            || PendingConfirmation != null)
        {
            _lastCancelReqAt = TraceLog.NowMs;
            _audio.Interrupt();
            OutputLevel = 0;
            _live?.InterruptTurn();
            Interlocked.Increment(ref _turnUiGen);
            CursorOverlayWindow.Shared.HideImmediately();
        }
    }

    public void HotDown(DateTime? at = null)
    {
        _downAt = at ?? DateTime.UtcNow;
        _lastHotDownAt = TraceLog.NowMs;
        _loggedListeningThisPress = false;
        WindowManager.CaptureExternalTarget();

        bool wasBusy = On && (
            Phase is CharacterMood.Speaking or CharacterMood.Thinking or CharacterMood.Looking
                or CharacterMood.Working or CharacterMood.Connecting or CharacterMood.Reconnecting
            || PendingConfirmation != null);

        if (_isDown && !wasBusy) return;
        _isDown = true;

        _startedByPress = !On;
        _interruptedThisPress = wasBusy;

        if (!On)
        {
            Mode = SessionMode.PushToTalk;
            Start();
        }
        else if (wasBusy)
        {
            InterruptActiveTurn("hotkey_interrupt");
        }

        _micOpen = true;
        if (Phase is not CharacterMood.Connecting and not CharacterMood.Reconnecting)
        {
            Phase = CharacterMood.Listening;
            if (!_loggedListeningThisPress && _lastHotDownAt > 0)
            {
                _loggedListeningThisPress = true;
                TraceLog.Log("listening_shown", new Dictionary<string, object?> { ["ms_since_hotkey"] = Math.Round(TraceLog.NowMs - _lastHotDownAt, 2) });
            }
        }
        TraceLog.Log("ptt_down", new Dictionary<string, object?>
        {
            ["mode"] = Mode.ToString(),
            ["new_session"] = _startedByPress,
            ["interrupted"] = wasBusy
        });
        Notify();
    }

    /// Stops audio, cancels active local response & automation immediately, invalidates stale callbacks,
    /// and returns cleanly to Listening (keeping any active WebSocket session alive).
    public void InterruptActiveTurn(string reason = "interrupted")
    {
        double reqMs = _lastCancelReqAt > 0 ? _lastCancelReqAt : TraceLog.NowMs;
        _audio.Interrupt();
        double audioStopMs = TraceLog.NowMs - reqMs;
        OutputLevel = 0;
        _confirmTcs?.TrySetResult(false);
        _confirmTcs = null;
        PendingConfirmation = null;
        _stopAfterTurn = false;
        CursorOverlayWindow.Shared.HideImmediately();
        _live?.InterruptTurn();
        Interlocked.Increment(ref _turnUiGen);

        _turnTools.Clear();
        _turnTraces.Clear();
        _turnText = "";
        _turnTimer = null;
        StepIndex = 0;
        StepTotal = 0;
        ActionText = "";
        Said = "";
        Problem = null;
        _micOpen = true;
        if (Phase is not CharacterMood.Connecting and not CharacterMood.Reconnecting)
            Phase = CharacterMood.Listening;

        double ackMs = TraceLog.NowMs - reqMs;
        _lastCancelReqAt = 0;
        TraceLog.Log("interrupt_latency", new Dictionary<string, object?>
        {
            ["reason"] = reason,
            ["audio_stop_ms"] = Math.Round(Math.Max(0, audioStopMs), 2),
            ["cancel_ms"] = Math.Round(Math.Max(0, ackMs), 2)
        });
        Notify();
    }

    public void HotUp(DateTime? at = null)
    {
        if (!_isDown) return;
        _isDown = false;
        var held = ((at ?? DateTime.UtcNow) - _downAt).TotalSeconds;
        bool wasInterrupt = _interruptedThisPress;
        _interruptedThisPress = false;
        TraceLog.Log("ptt_up", new Dictionary<string, object?> { ["held_ms"] = (int)(held * 1000), ["mode"] = Mode.ToString(), ["after_interrupt"] = wasInterrupt });

        if (held < 0.35)
        {
            // Pressing Alt+Space while busy interrupted the AI; releasing quickly enters HandsFree Listening
            // rather than toggling off or killing the new turn.
            if (wasInterrupt)
            {
                Mode = SessionMode.HandsFree;
                _micOpen = true;
                if (Phase is not CharacterMood.Connecting and not CharacterMood.Reconnecting)
                    Phase = CharacterMood.Listening;
                Notify();
                return;
            }
            if (!AppSettings.Read(d => d.TapHandsFree))
            {
                if (_startedByPress) Stop(silent: true);
                return;
            }
            if (_startedByPress || Mode == SessionMode.PushToTalk)
            {
                Mode = SessionMode.HandsFree;
                _micOpen = true;
                if (Phase is not CharacterMood.Connecting and not CharacterMood.Reconnecting)
                    Phase = CharacterMood.Listening;
                TraceLog.Log("hands_free_on");
                Notify();
            }
            else
            {
                Cancel("Stopped hands-free");
            }
            return;
        }

        if (Mode == SessionMode.HandsFree && !wasInterrupt) return;
        _micOpen = false;
        _live?.EndAudio();
        if (Phase == CharacterMood.Listening)
        {
            Phase = CharacterMood.Thinking;
            ActionText = "Thinking…";
        }
        BumpIdle();
        Notify();
    }

    public void Start()
    {
        var key = CredentialStore.Read(KeyAccount);
        if (string.IsNullOrEmpty(key))
        {
            ShowProblem("Add your Gemini API key in Settings first.");
            RequestOpenSettings?.Invoke();
            return;
        }

        // Single authoritative session lifecycle: close any superseded LiveClient before starting a fresh one.
        long sGen = Interlocked.Increment(ref _sessionGen);
        long tGen = Interlocked.Increment(ref _turnUiGen);
        _live?.Close();
        _live = null;

        _wakeWord.Stop();
        _ephemeralCts?.Cancel();
        Problem = null;
        Heard = "";
        Said = "";
        ActionText = "Waking up…";
        StepIndex = 0;
        StepTotal = 0;
        PendingConfirmation = null;
        Phase = CharacterMood.Connecting;
        Notify();

        TraceLog.Log("session_start", new Dictionary<string, object?> { ["model"] = Model, ["voice"] = Voice, ["gen"] = sGen });

        var name = string.IsNullOrWhiteSpace(CallMe) ? "Sir" : CallMe;
        var persona = LiveClient.BuildPersona(name, ReplyLanguage) + "\n" + Skin.Persona(name);
        var l = new LiveClient(key, Model, Voice, persona);
        _live = l;

        l.OnState += s =>
        {
            if (_live != l || Volatile.Read(ref _sessionGen) != sGen) return;
            switch (s)
            {
                case LiveClient.ConnectionState.Ready:
                    if (Phase is CharacterMood.Connecting or CharacterMood.Reconnecting)
                    {
                        Phase = CharacterMood.Listening;
                        if (!_loggedListeningThisPress && _lastHotDownAt > 0)
                        {
                            _loggedListeningThisPress = true;
                            TraceLog.Log("listening_shown", new Dictionary<string, object?> { ["ms_since_hotkey"] = Math.Round(TraceLog.NowMs - _lastHotDownAt, 2) });
                        }
                    }
                    ActionText = "";
                    BumpIdle();
                    Notify();
                    break;
                case LiveClient.ConnectionState.Reconnecting:
                    Phase = CharacterMood.Reconnecting;
                    ActionText = "Reconnecting…";
                    Notify();
                    break;
                case LiveClient.ConnectionState.Closed:
                    if (Phase is not CharacterMood.Error and not CharacterMood.Cancelled)
                        Stop(silent: true);
                    break;
            }
        };

        l.OnLatency += ms =>
        {
            if (_live == l && Volatile.Read(ref _sessionGen) == sGen) { LastLatencyMs = ms; Notify(); }
        };

        l.OnAudio += pcm =>
        {
            if (_live != l || Volatile.Read(ref _sessionGen) != sGen) return;
            _audio.Play(pcm, _audio.PlaybackEpoch);
            if (!_loggedFirstPlaybackThisTurn)
            {
                _loggedFirstPlaybackThisTurn = true;
                TraceLog.Log("first_audio_playback", new Dictionary<string, object?> { ["gen"] = sGen });
            }
            if (Phase is not CharacterMood.Working and not CharacterMood.Looking and not CharacterMood.Error and not CharacterMood.Cancelled)
            {
                if (Phase != CharacterMood.Speaking)
                {
                    Phase = CharacterMood.Speaking;
                    Notify();
                }
            }
        };

        l.OnInterrupted += () =>
        {
            if (_live == l && Volatile.Read(ref _sessionGen) == sGen)
            {
                _audio.Interrupt();
                OutputLevel = 0;
                if (Phase == CharacterMood.Speaking) { Phase = CharacterMood.Listening; Notify(); }
            }
        };

        l.OnHeard += t =>
        {
            if (_live != l || Volatile.Read(ref _sessionGen) != sGen) return;
            _ephemeralCts?.Cancel();
            _loggedFirstPlaybackThisTurn = false;
            Heard = t;
            _turnText = t;
            _lastSubmittedText = t;
            _turnTimer ??= Stopwatch.StartNew();
            Said = "";
            if (Phase != CharacterMood.Listening) Phase = CharacterMood.Listening;
            BumpIdle();
            Notify();
        };

        l.OnSaid += t =>
        {
            if (_live != l || Volatile.Read(ref _sessionGen) != sGen) return;
            Said += t;
            Notify();
        };

        l.OnTool += (toolName, args, step, total) =>
        {
            if (_live != l || Volatile.Read(ref _sessionGen) != sGen) return;
            _ephemeralCts?.Cancel();
            _turnTimer ??= Stopwatch.StartNew();
            _turnTools.Add(toolName);
            var desc = Describe(toolName, args);
            _turnTraces.Add(desc);
            StepIndex = step;
            StepTotal = total;

            if (toolName == "stop_listening")
            {
                _micOpen = false;
                _stopAfterTurn = true;
                _ = Task.Delay(4000).ContinueWith(_ =>
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { if (_stopAfterTurn && Volatile.Read(ref _sessionGen) == sGen) Stop(); }));
            }

            Phase = toolName is "look" or "read_page" or "read_selection" ? CharacterMood.Looking : CharacterMood.Working;
            ActionText = total > 1 ? $"[{step}/{total}] {desc}" : desc;
            BumpIdle();
            Notify();
        };

        l.OnTurnDone += () =>
        {
            if (_live != l || Volatile.Read(ref _sessionGen) != sGen) return;
            int now = l.Tokens.GetValueOrDefault("total");
            int durMs = (int)(_turnTimer?.ElapsedMilliseconds ?? 0);
            _turnTimer = null;

            bool hadError = _turnTraces.Any(t => t.Contains("error", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(_turnText) || !string.IsNullOrEmpty(Said))
            {
                UsageStore.AddRequest(new RequestRecord
                {
                    At = DateTime.Now,
                    Text = _turnText,
                    Said = Said,
                    Tools = new List<string>(_turnTools),
                    Tokens = now - _turnStartTokens,
                    Test = IsTest,
                    DurationMs = durMs,
                    Status = hadError ? "error" : "done",
                    Traces = new List<string>(_turnTraces)
                });
                TraceLog.Log("cmd_verified_done", new Dictionary<string, object?>
                {
                    ["cmd_ms"] = durMs,
                    ["tools"] = _turnTools.Count,
                    ["status"] = hadError ? "error" : "done"
                });
                if (hadError) LastFailedTask = _turnText;
                else LastFailedTask = null;
            }
            _loggedFirstPlaybackThisTurn = false;
            _turnStartTokens = now;
            _turnTools.Clear();
            _turnTraces.Clear();
            _turnText = "";
            StepIndex = 0;
            StepTotal = 0;

            if (_stopAfterTurn)
            {
                _ = Task.Delay(1200).ContinueWith(_ =>
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { if (Volatile.Read(ref _sessionGen) == sGen) Stop(); }));
                return;
            }

            ActionText = "";
            Heard = "";
            if (!string.IsNullOrEmpty(Said))
            {
                Phase = CharacterMood.Done;
                ScheduleReturnToListeningOrIdle(3500);
            }
            else
            {
                Phase = CharacterMood.Listening;
            }
            Notify();
        };

        l.OnError += why => { if (_live == l && Volatile.Read(ref _sessionGen) == sGen) ShowProblem(FriendlyError(why)); };

        // Start audio capture + WebSocket off the UI thread so hotkey/UI remains 100% responsive (< 5 ms).
        _ = Task.Run(() =>
        {
            if (Volatile.Read(ref _sessionGen) != sGen) return;
            try
            {
                var sw = Stopwatch.StartNew();
                _audio.Start();
                double hotToMic = _lastHotDownAt > 0 ? Math.Round(TraceLog.NowMs - _lastHotDownAt, 2) : -1;
                TraceLog.Log("mic_started", new Dictionary<string, object?> { ["ms"] = sw.ElapsedMilliseconds, ["ms_since_hotkey"] = hotToMic, ["gen"] = sGen });
                if (Volatile.Read(ref _sessionGen) != sGen) { _audio.Stop(); return; }
                l.Connect();
            }
            catch (Exception ex)
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (Volatile.Read(ref _sessionGen) == sGen)
                        ShowProblem(ex.Message);
                });
            }
        });
    }

    private void ScheduleReturnToListeningOrIdle(int delayMs)
    {
        _ephemeralCts?.Cancel();
        _ephemeralCts = new CancellationTokenSource();
        var tok = _ephemeralCts.Token;
        _ = Task.Delay(delayMs, tok).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (Phase == CharacterMood.Done)
                {
                    Said = "";
                    Phase = _live?.State == LiveClient.ConnectionState.Ready ? CharacterMood.Listening : CharacterMood.Idle;
                    Notify();
                    SyncWakeWord();
                }
                else if (Phase == CharacterMood.Cancelled)
                {
                    ActionText = "";
                    Phase = CharacterMood.Idle;
                    Notify();
                    SyncWakeWord();
                }
            });
        });
    }

    public Task<bool> RequestConfirmationAsync(string summary)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _confirmTcs?.TrySetResult(false);
            _confirmTcs = tcs;
            PendingConfirmation = summary;
            ActionText = "Waiting for confirmation…";
            Notify();
        });
        return tcs.Task;
    }

    public void ResolveConfirmation(bool allow)
    {
        PendingConfirmation = null;
        _confirmTcs?.TrySetResult(allow);
        _confirmTcs = null;
        Notify();
    }

    public void Cancel(string reason = "Cancelled")
    {
        _confirmTcs?.TrySetResult(false);
        _confirmTcs = null;
        PendingConfirmation = null;
        CursorOverlayWindow.Shared.HideImmediately();

        if (!string.IsNullOrEmpty(_turnText))
        {
            LastFailedTask = _turnText;
            UsageStore.AddRequest(new RequestRecord
            {
                At = DateTime.Now,
                Text = _turnText,
                Said = reason,
                Tools = new List<string>(_turnTools),
                Tokens = 0,
                Test = IsTest,
                DurationMs = (int)(_turnTimer?.ElapsedMilliseconds ?? 0),
                Status = "cancelled",
                Traces = new List<string>(_turnTraces)
            });
        }

        _live?.CancelCurrentTurn();
        Stop(silent: true);
        Phase = CharacterMood.Cancelled;
        ActionText = reason;
        TraceLog.Log("session_cancelled", new Dictionary<string, object?> { ["reason"] = reason });
        Notify();

        _ephemeralCts?.Cancel();
        _ephemeralCts = new CancellationTokenSource();
        var tok = _ephemeralCts.Token;
        _ = Task.Delay(1800, tok).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (Phase == CharacterMood.Cancelled)
                {
                    ActionText = "";
                    Phase = CharacterMood.Idle;
                    Notify();
                    SyncWakeWord();
                }
            });
        });
    }

    public void Stop(bool silent = false)
    {
        Interlocked.Increment(ref _sessionGen);
        Interlocked.Increment(ref _turnUiGen);
        _idleTimer?.Stop();
        _confirmTcs?.TrySetResult(false);
        _confirmTcs = null;
        PendingConfirmation = null;

        if (_live != null && _live.Tokens.TryGetValue("total", out int total) && total > 0)
        {
            UsageStore.Add(_live.Tokens, IsTest);
            var day = UsageStore.TodayKey;
            AppSettings.Update("sessions", d => d.SessionsByDay[day] = d.SessionsByDay.GetValueOrDefault(day) + 1);
        }

        _micOpen = false;
        _isDown = false;
        _interruptedThisPress = false;
        _stopAfterTurn = false;
        _audio.Stop();
        var oldLive = _live;
        _live = null;
        if (oldLive != null) _ = Task.Run(() => { try { oldLive.Close(); } catch { } });
        if (!silent) TraceLog.Log("session_stop");
        Phase = CharacterMood.Idle;
        Level = 0;
        OutputLevel = 0;
        StepIndex = 0;
        StepTotal = 0;
        IsTest = false;
        _turnStartTokens = 0;
        _turnTools.Clear();
        _turnTraces.Clear();
        _turnText = "";
        _turnTimer = null;
        Notify();
        SyncWakeWord();
    }

    public async void Typed(string text)
    {
        if (!On) { Mode = SessionMode.PushToTalk; _micOpen = false; Start(); }
        long sGen = Volatile.Read(ref _sessionGen);
        long tGen = Interlocked.Increment(ref _turnUiGen);
        var l = _live;
        Heard = text;
        _turnText = text;
        _lastSubmittedText = text;
        _turnTimer = Stopwatch.StartNew();
        ActionText = "Thinking…";
        if (Phase == CharacterMood.Listening) Phase = CharacterMood.Thinking;
        Notify();

        for (int i = 0; i < 100 && _live?.State != LiveClient.ConnectionState.Ready; i++)
        {
            if (Volatile.Read(ref _sessionGen) != sGen || Volatile.Read(ref _turnUiGen) != tGen)
                return;
            await Task.Delay(50);
        }
        if (Volatile.Read(ref _sessionGen) == sGen && Volatile.Read(ref _turnUiGen) == tGen && l != null && _live == l)
        {
            _loggedFirstPlaybackThisTurn = false;
            l.SendText(text);
        }
    }

    public void RetryLastTask()
    {
        var t = LastFailedTask ?? _lastSubmittedText;
        if (!string.IsNullOrWhiteSpace(t))
        {
            LastFailedTask = null;
            Typed(t);
        }
    }

    /// Runs a real runtime microphone + speaker interruption test for the Voice settings page.
    public async Task<string> RunInterruptionTestAsync()
    {
        if (On) return "Stop the active session before running the interruption test.";
        var testAudio = new AudioEngine();
        bool interrupted = false;
        float maxMic = 0;
        testAudio.OnLevel += v => { if (v > maxMic) maxMic = v; };
        testAudio.OnBargeIn += () => interrupted = true;
        try
        {
            testAudio.Start();
            // Generate a 1.6s soft 440 Hz tone at 24 kHz PCM16 so speaker output is live while mic listens
            var tone = new byte[24_000 * 2];
            for (int i = 0; i < 24_000; i++)
            {
                short s = (short)(Math.Sin(2 * Math.PI * 440 * i / 24_000.0) * 3800);
                tone[i * 2] = (byte)(s & 0xFF);
                tone[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }
            testAudio.Play(tone);
            for (int i = 0; i < 18 && !interrupted; i++)
                await Task.Delay(100);

            testAudio.Stop();
            return interrupted
                ? $"✓ Voice interruption verified (mic peak {maxMic:F2} cut playback immediately)"
                : $"No speech interruption detected during 1.8s test tone (mic peak {maxMic:F2}). Speak louder over the tone to trigger barge-in.";
        }
        catch (Exception ex)
        {
            testAudio.Stop();
            return $"Interruption test failed: {ex.Message}";
        }
    }

    public string RunAudioSelfTest()
    {
        var mics = AudioEngine.ListMicDevices();
        var spks = AudioEngine.ListSpeakerDevices();
        var ae = new AudioEngine();
        try
        {
            var swStart = Stopwatch.StartNew();
            ae.Start();
            long startMs = swStart.ElapsedMilliseconds;
            var silence = new byte[24_000 * 2];
            ae.Play(silence, ae.PlaybackEpoch);
            int qBefore = ae.QueuedOutputMs;
            var swInt = Stopwatch.StartNew();
            ae.Interrupt();
            double intMs = swInt.Elapsed.TotalMilliseconds;
            int qAfter = ae.QueuedOutputMs;
            ae.Stop();
            ae.Dispose();
            return $"mics={mics.Count}, speakers={spks.Count}, audio_start_ms={startMs}, q_before_ms={qBefore}, interrupt_ms={intMs:F3}, q_after_ms={qAfter}, has_key={HasKey}";
        }
        catch (Exception ex)
        {
            ae.Dispose();
            return $"mics={mics.Count}, speakers={spks.Count}, has_key={HasKey}, error={ex.Message}";
        }
    }

    public bool IsDevPreview { get; private set; }

    public void SetDevState(CharacterMood? mood)
    {
        _ephemeralCts?.Cancel();
        PendingConfirmation = null;
        if (mood == null)
        {
            IsDevPreview = false;
            Phase = CharacterMood.Idle;
            Level = 0;
            OutputLevel = 0;
            ActionText = "";
            Said = "";
            Heard = "";
            Problem = null;
            StepIndex = 0;
            StepTotal = 0;
            Notify();
            return;
        }
        var m = mood.Value;
        IsDevPreview = m != CharacterMood.Idle;
        if (m == CharacterMood.Error)
            Problem = "Sample error state";
        else
            Problem = null;
        Phase = m;
        Level = m == CharacterMood.Listening ? 0.65f : 0f;
        OutputLevel = m == CharacterMood.Speaking ? 0.78f : 0f;
        ActionText = m switch
        {
            CharacterMood.Connecting => "Opening socket…",
            CharacterMood.Looking => "Looking at the screen…",
            CharacterMood.Working => "Opening Calculator…",
            CharacterMood.Reconnecting => "Network interrupted",
            CharacterMood.Cancelled => "Cancelled by user",
            _ => ""
        };
        Said = m == CharacterMood.Speaking
            ? "Voice glow is synced to output audio."
            : (m == CharacterMood.Done ? "All done!" : "");
        Heard = m == CharacterMood.Listening ? "Open YouTube and search" : "";
        if (m == CharacterMood.Working) { StepIndex = 2; StepTotal = 4; }
        else { StepIndex = 0; StepTotal = 0; }
        Notify();
    }

    public void SetDevConfirmation(string? prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            ResolveConfirmation(false);
            return;
        }
        _ = RequestConfirmationAsync(prompt);
    }

    private void ShowProblem(string p)
    {
        if (!string.IsNullOrEmpty(_turnText)) LastFailedTask = _turnText;
        Stop(silent: true);
        Problem = p;
        Phase = CharacterMood.Error;
        TraceLog.Log("problem", new Dictionary<string, object?> { ["text"] = p });
        Notify();
    }

    private void BumpIdle()
    {
        _idleTimer?.Stop();
        int quiet = AppSettings.Read(d => d.IdleClose);
        int secs = Mode == SessionMode.HandsFree ? 180 : (quiet > 0 ? quiet : 45);
        _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(secs) };
        _idleTimer.Tick += (_, _) =>
        {
            _idleTimer?.Stop();
            TraceLog.Log("idle_stop");
            Stop();
        };
        _idleTimer.Start();
    }

    public static string Describe(string name, Dictionary<string, JsonElement> a)
    {
        string S(string k) => a.TryGetValue(k, out var el) ? (el.ValueKind == JsonValueKind.String ? el.GetString() ?? "" : el.ToString()) : "";
        int Count(string k) => a.TryGetValue(k, out var el) && el.ValueKind == JsonValueKind.Array ? el.GetArrayLength() : 0;

        return name switch
        {
            "open_app" => $"Opening {S("name")}…",
            "open_url" => $"Opening {S("url")}…",
            "search" => $"Searching {S("site")} for {S("query")}…",
            "look" => "Looking at the screen…",
            "read_selection" => "Reading selected text…",
            "remember" => "Saving to local memory…",
            "click" => $"Clicking {S("target")}…",
            "click_at" => "Clicking…",
            "drag" => "Dragging…",
            "type_text" => $"Typing {(S("text").Length > 26 ? S("text")[..26] + "…" : S("text"))}",
            "press_keys" => $"Pressing {S("keys")}",
            "scroll" => $"Scrolling {S("direction")}",
            "add_to_cart" => $"Adding {Count("items")} items to cart…",
            "copy_links" => "Copying links…",
            "gmail_draft" => "Writing Gmail draft…",
            "read_page" => "Reading the page…",
            "window" => S("action").ToLowerInvariant() switch
            {
                "close" or "close_window" => "Closing window…",
                "close_tab" => "Closing tab…",
                "minimize" => "Minimizing window…",
                "maximize" or "full" => "Maximizing window…",
                "restore" => "Restoring window…",
                "show_desktop" or "minimize_all" => "Showing desktop…",
                _ => "Arranging window…"
            },
            "arrange_windows" => $"Arranging {Count("windows")} windows…",
            "system" => $"Changing {S("action").Replace('_', ' ')}",
            "media" => S("action") == "play_pause" ? "Play / pause" : S("action").Replace('_', ' '),
            _ => name
        };
    }

    public static string FriendlyError(string why)
    {
        var w = why.ToLowerInvariant();
        if (w.Contains("api key") || w.Contains("api_key") || w.Contains("permission denied") || w.Contains("1008"))
            return "Gemini refused the key. Check it in Connection.";
        if (w.Contains("model") && (w.Contains("not found") || w.Contains("not supported")))
            return "Gemini doesn't know the model name. Change it in Connection.";
        return $"Voice connection dropped. Press {HotKeyManager.CurrentLabel} to start again.";
    }

    public void Dispose()
    {
        _takeoverTimer?.Stop();
        _wakeWord.Dispose();
        Stop(silent: true);
        _audio.Dispose();
    }
}
