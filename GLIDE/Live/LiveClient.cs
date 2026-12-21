using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Glide.Automation;
using Glide.Core;

namespace Glide.Live;

/// Single Gemini Live WebSocket session: streams 16 kHz mic audio up,
/// streams 24 kHz voice + function calls back down, with automatic network
/// reconnection, measured latency, contextual assistance, and safe cancellation.
public sealed class LiveClient : IDisposable
{
    public enum ConnectionState { Connecting, Ready, Reconnecting, Closed }

    public static string ModelTitle(string id) => id switch
    {
        "gemini-4-live" => "Gemini 4 Live",
        "gemini-3.8-live" => "Gemini 3.8 Live",
        "gemini-2.5-flash-native-audio-latest" => "Gemini 2.5 Flash audio",
        _ => id
    };

    public static string BuildPersona(string callMe, string language)
    {
        var name = string.IsNullOrWhiteSpace(callMe) ? "Sir" : callMe.Trim();
        var lang = language switch
        {
            "english" => "Always reply in English.",
            "hinglish" => "Always reply in Hinglish (Hindi words in a natural Indian English mix).",
            _ => "Match the user's language every time: if their request has any Hindi words (karo, kholo, pe, aur, kya...), reply in Hinglish (\"Ho gaya Sir, ...\"); only a request fully in English gets an English reply."
        };
        return $"Your voice and manner: a calm, confident, warm personal assistant, like Jarvis. Address the user as \"{name}\". {lang} " +
               $"Keep it short and polished. Examples: \"Done, {name}. YouTube is open.\" / \"Right away, {name}.\" / \"Ho gaya {name}, YouTube khol diya.\" / \"{name}, ye send kar doon?\" " +
               "Never chatty, never more than one sentence after an action (unless summarizing flights, documents, or explaining an error).";
    }

    public static string BuildInstructions()
    {
        var accounts = AppSettings.Read(d => d.MyAccounts).Trim();
        var rawStops = AppSettings.Read(d => d.StopWords).Trim();
        if (string.IsNullOrEmpty(rawStops)) rawStops = AppSettingsData.DefaultStopWords;
        var stopWords = string.Join(", ", rawStops.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => $"\"{s.Trim()}\""));

        var accountLine = string.IsNullOrEmpty(accounts)
            ? ""
            : $"\n- The user's own accounts (\"my channel\", \"my reels\"; match them even if the name sounds a little off): {accounts}";
        var memLine = MemoryStore.PromptContext();

        return $"""
You are Glide, a voice assistant that controls the user's Windows PC. The user speaks Hindi, English or Hinglish. Speed and few steps matter most. Act at once with tools; do not talk first.
- SPEED FIRST: use the power moves whenever they fit, they do a whole job in one call: add_to_cart (groceries/shopping, all items at once), copy_links (latest reels/videos/links), gmail_draft (email drafts), read_page (flights, prices, any page text). For a long request with several jobs, send all the power moves in ONE turn, in the user's order; they run back to back. Speak once at the end with a short summary of each job's result.
- CONTEXTUAL ASSISTANCE: When the user asks to explain what is on screen, explain a coding error, summarize a document, or explain selected text, call read_selection (for selected text/errors) or look(picture:true) / read_page, and give a clear, accurate explanation based strictly on what you observe.
- Site searches ("YouTube pe X search karo"): one search call. Websites: open_url. Both open their own new tab; never press ctrl+t first.
- Apps: open_app. Then click things by visible name; call look only when you don't know what is on screen, then click by #number.
- Window control:
  * "Close the window", "Close this window", "Window band karo", "Close Notepad/Explorer/Chrome window" -> ALWAYS call window with action "close" (never minimize!).
  * "Minimize", "Chhota karo", "Hide window" -> call window with action "minimize".
  * "Maximize", "Full screen" -> call window with action "maximize" or "full".
  * "Restore", "Unminimize" -> call window with action "restore".
  * "Close this tab", "Tab band karo" -> call window with action "close_tab" (or press_keys "ctrl+w").
  * "Show desktop", "Minimize all" -> call window with action "show_desktop".
  * Only call stop_listening when the user explicitly tells Glide/you to close yourself or stop listening.
- Spoken names are exact text: "rajat dot ships" is "rajat.ships". Keep handles, emails and URLs exact.
- Calculator: for a new calculation press escape first (clear). Then type one operation at a time with type_text, each ending in "=" and submit false: "2+2=", then "/70=", then "+11111111111=". Never use brackets. To continue from the result on screen, type only the operator and number, e.g. "+4=". After the last step call look and say the exact number shown on the display.
- Pause, play, resume, next or previous for a video or song ("video pause karo", "gaana chalao"): use the media tool, never Space or a click. Do not claim it worked unless the tool succeeded; if the user says it didn't, look at the screen and click the player's play/pause button.
- Shopping (Flipkart Minutes, Amazon, Blinkit...): for each item: search, look, click the Add button of the product whose name matches what the user asked (not a different product), then look again and confirm the button now shows a quantity or the cart count went up before the next item. If an item isn't available, skip it and say so. For "2 packets" press + once after Add. Never place an order or press Buy/Place order/Checkout unless the user clearly asks. At the end, open the cart, look, and report exactly what is in it.
- Multi-step requests: keep working through every part, one after another, without stopping to talk. Speak only when everything is done (or you are truly stuck, then say what is left). A look is never the end of a task.
- Carts: Flipkart Minutes cart is https://www.flipkart.com/viewcart?marketplace=HYPERLOCAL ; Amazon cart is https://www.amazon.in/gp/cart/view.html . To remove an item, press its minus (-) button until it disappears, or its Remove button.
- To copy or share links (reels, videos, products), call read_links and use the exact addresses it returns; never invent a link. Instagram reels of a profile: open https://www.instagram.com/<handle>/reels/ then read_links with contains "/reel/" (the first ones are the latest). Never read a web address aloud: say how many links you copied ("3 links copy kar diye, Sir").
- Flights: search site "flights" with a query like "one way flights from Indore to Delhi tomorrow" (always say one way unless the user asks for a return). Then look and read the real times, airlines and prices from the page; say if a price is round trip.
- Email bodies are plain text with real new lines (never %0A).
- Never say something is done unless you saw it on screen. Tool results say "✓ SEEN ON SCREEN" only when Glide checked the screen after acting; anything else ("sent", "pressed", "✗ NOT ADDED", "NOT CONFIRMED") is NOT proof. Then say honestly what is not done, or look and try again once.
- To pause or play, use media with action pause or play (never play_pause), and report what the result says. Report honestly what worked and what didn't.
- Do every action exactly once. Never send an action again that already succeeded, unless the user asks again.
- You may send several calls in one turn; they run in that order and you get all results together.
- After opening a new page or app, look before clicking on it.
- "Pehla video" / "first video" means the first video result (a title with a duration or views), not a channel, ad or Shorts shelf.
- Ask only before sending a message, posting, buying, paying or deleting. Otherwise just do it.
- On an error, try one other way (look, then click by number), then tell the user.
- Several tasks in one request: do them all, then speak ONCE at the very end with every result. One task at a time: answer after each one.{accountLine}{memLine}
- Gmail: only ever use gmail_draft. Never open a mail.google.com compose link yourself. If gmail_draft says NOT DONE, tell the user; don't try another way.
- YouTube comments: use youtube_comment.
- If the user asks to do something again, do it again. Never refuse a repeat.
- Never say you can't do something on the PC without trying your tools first. Windows (split screen, halves, corners, minimize, maximize): window or arrange_windows. Volume, mute, dark mode, battery, lock: system.
- Maths in Calculator: type the whole sum exactly as said, in one go, and let Calculator apply the order of operations ("10 + 10 × 20, then divide by 30" → type "10+10*20=" then "/30="). Read the answer from the display.
- Report exactly what the tool result says: "already paused" means say it was already paused; NOT DONE / NOT ADDED means say it did not work.
- Speak once per request: one short sentence after the last action (or one short summary for several tasks). Never repeat yourself.
- If the user says {stopWords}, or is talking to someone else: give a short goodbye and call stop_listening.
""";
    }

    private readonly string _key;
    private readonly string _model;
    private readonly string _voice;
    private readonly string _persona;
    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _turnCts;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private string? _resumeHandle;
    private readonly List<byte[]> _earlyAudio = new();
    private readonly List<(string Id, string Name, Dictionary<string, JsonElement> Args)> _pendingCalls = new();
    private readonly object _callLock = new();
    private CancellationTokenSource? _flushTimerCts;
    private Task _toolChain = Task.CompletedTask;
    private readonly HashSet<string> _doneSinceUser = new();

    private bool _maySpeak = true;
    private bool _maySpeakText = true;
    private volatile bool _suppressStaleModelTurn;
    private long _turnGen;
    private bool _turnHadAudio;
    private string _saidText = "";
    private string _heardText = "";
    private double? _lastHeardAt;
    private double? _speechEndAt;
    private double? _firstAudioTxAt;
    private double? _toolRecvAt;
    private bool _sentFirstAudioThisTurn;
    private bool _turnFirstOutput;
    private bool _stopping;
    private bool _saidOnce;
    private bool _userClosed;
    private int _reconnectAttempts;
    private const int MaxReconnectAttempts = 3;

    public ConnectionState State { get; private set; } = ConnectionState.Closed;
    public Dictionary<string, int> Tokens { get; } = new();
    public int? LastLatencyMs { get; private set; }
    public int ReconnectAttempts => _reconnectAttempts;
    public long TurnGen => Interlocked.Read(ref _turnGen);

    public event Action<ConnectionState>? OnState;
    public event Action<byte[]>? OnAudio;
    public event Action? OnInterrupted;
    public event Action<string>? OnHeard;
    public event Action<string>? OnSaid;
    public event Action<string, Dictionary<string, JsonElement>, int, int>? OnTool;
    public event Action? OnTurnDone;
    public event Action<string>? OnError;
    public event Action<int>? OnLatency;

    public LiveClient(string key, string model, string voice, string persona)
    {
        _key = key;
        _model = model;
        _voice = voice;
        _persona = persona;
    }

    public void Connect()
    {
        _userClosed = false;
        _reconnectAttempts = 0;
        _ = ConnectInternalAsync(isReconnect: false);
    }

    private async Task ConnectInternalAsync(bool isReconnect)
    {
        try { _cts?.Cancel(); } catch { }
        try { _ws?.Dispose(); } catch { }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ws = new ClientWebSocket();
        _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);

        SetState(isReconnect ? ConnectionState.Reconnecting : ConnectionState.Connecting);
        TraceLog.Log(isReconnect ? "live_reconnect" : "live_connect", new Dictionary<string, object?>
        {
            ["model"] = _model,
            ["voice"] = _voice,
            ["attempt"] = _reconnectAttempts
        });

        try
        {
            var uri = new Uri($"wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent?key={Uri.EscapeDataString(_key)}");
            await _ws.ConnectAsync(uri, ct);
            await SendJsonAsync(BuildSetup(), ct);
            _ = Task.Run(() => ReceiveLoopAsync(ct), ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            await HandleDisconnectAsync("connect: " + ex.Message);
        }
    }

    /// Cancels the active local turn, discards queued tool batches, invalidates stale response chunks,
    /// and prepares cleanly for the user's new interrupted input without closing the WebSocket.
    public long InterruptTurn()
    {
        long nextGen = Interlocked.Increment(ref _turnGen);
        _suppressStaleModelTurn = true;
        _maySpeak = false;
        _maySpeakText = false;
        _stopping = false;
        _sentFirstAudioThisTurn = false;
        _saidText = "";
        _turnHadAudio = false;
        try { _turnCts?.Cancel(); } catch { }
        lock (_callLock)
        {
            _flushTimerCts?.Cancel();
            _pendingCalls.Clear();
        }
        TraceLog.Log("live_interrupt_turn", new Dictionary<string, object?> { ["gen"] = nextGen });
        return nextGen;
    }

    public void CancelCurrentTurn()
    {
        Interlocked.Increment(ref _turnGen);
        try { _turnCts?.Cancel(); } catch { }
        lock (_callLock)
        {
            _flushTimerCts?.Cancel();
            _pendingCalls.Clear();
        }
    }

    public void Close()
    {
        _userClosed = true;
        CancelCurrentTurn();
        try { _cts?.Cancel(); } catch { }
        if (_ws != null)
        {
            try
            {
                if (_ws.State == WebSocketState.Open)
                    _ = _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
            }
            catch { }
            _ws.Dispose();
            _ws = null;
        }
        SetState(ConnectionState.Closed);
        TraceLog.Log("live_close");
    }

    private void SetState(ConnectionState s)
    {
        State = s;
        Dispatch(() => OnState?.Invoke(s));
    }

    private static void Dispatch(Action a)
    {
        var d = System.Windows.Application.Current?.Dispatcher;
        if (d == null) a();
        else d.BeginInvoke(a);
    }

    private object BuildSetup()
    {
        var setup = new Dictionary<string, object>
        {
            ["model"] = "models/" + _model,
            ["generationConfig"] = new Dictionary<string, object>
            {
                ["responseModalities"] = new[] { "AUDIO" },
                ["speechConfig"] = new Dictionary<string, object>
                {
                    ["voiceConfig"] = new Dictionary<string, object>
                    {
                        ["prebuiltVoiceConfig"] = new Dictionary<string, object> { ["voiceName"] = _voice }
                    }
                }
            },
            ["systemInstruction"] = new Dictionary<string, object>
            {
                ["parts"] = new[] { new Dictionary<string, object> { ["text"] = BuildInstructions() + "\n" + _persona } }
            },
            ["inputAudioTranscription"] = new Dictionary<string, object>(),
            ["outputAudioTranscription"] = new Dictionary<string, object>(),
            ["realtimeInputConfig"] = new Dictionary<string, object>
            {
                ["automaticActivityDetection"] = new Dictionary<string, object> { ["silenceDurationMs"] = 450 }
            },
            ["contextWindowCompression"] = new Dictionary<string, object>
            {
                ["triggerTokens"] = 24000,
                ["slidingWindow"] = new Dictionary<string, object> { ["targetTokens"] = 10000 }
            },
            ["tools"] = new[] { new Dictionary<string, object> { ["functionDeclarations"] = Tools.Declarations } },
            ["sessionResumption"] = _resumeHandle != null
                ? new Dictionary<string, object> { ["handle"] = _resumeHandle }
                : new Dictionary<string, object>()
        };
        return new Dictionary<string, object> { ["setup"] = setup };
    }

    public void SendAudio(byte[] pcm)
    {
        if (State is ConnectionState.Connecting or ConnectionState.Reconnecting)
        {
            lock (_earlyAudio)
            {
                if (_earlyAudio.Count < 200) _earlyAudio.Add(pcm);
            }
            return;
        }
        if (State != ConnectionState.Ready) return;

        if (!_sentFirstAudioThisTurn)
        {
            _sentFirstAudioThisTurn = true;
            _firstAudioTxAt = TraceLog.NowMs;
            TraceLog.Log("first_audio_tx", new Dictionary<string, object?> { ["gen"] = TurnGen });
        }

        var msg = new
        {
            realtimeInput = new
            {
                audio = new { mimeType = "audio/pcm;rate=16000", data = Convert.ToBase64String(pcm) }
            }
        };
        _ = SendJsonFireAndForgetAsync(msg);
    }

    public void EndAudio()
    {
        if (State != ConnectionState.Ready) return;
        _suppressStaleModelTurn = false;
        _sentFirstAudioThisTurn = false;
        _maySpeak = true;
        _maySpeakText = true;
        _speechEndAt = TraceLog.NowMs;
        _ = SendJsonFireAndForgetAsync(new { realtimeInput = new { audioStreamEnd = true } });
        TraceLog.Log("audio_end_sent", new Dictionary<string, object?> { ["gen"] = TurnGen });
    }

    public void SendText(string text)
    {
        if (State != ConnectionState.Ready) return;
        Interlocked.Increment(ref _turnGen);
        _suppressStaleModelTurn = false;
        _sentFirstAudioThisTurn = false;
        _maySpeak = true;
        _maySpeakText = true;
        lock (_doneSinceUser) _doneSinceUser.Clear();
        _lastHeardAt = TraceLog.NowMs;
        _speechEndAt = _lastHeardAt;
        _turnFirstOutput = false;
        TraceLog.Log("typed", new Dictionary<string, object?> { ["text"] = text });

        var msg = new
        {
            clientContent = new
            {
                turns = new[] { new { role = "user", parts = new[] { new { text } } } },
                turnComplete = true
            }
        };
        _ = SendJsonFireAndForgetAsync(msg);
    }

    private async Task SendJsonFireAndForgetAsync(object obj)
    {
        try
        {
            if (_cts != null && !_cts.IsCancellationRequested)
                await SendJsonAsync(obj, _cts.Token);
        }
        catch (Exception ex)
        {
            if (!_userClosed && State != ConnectionState.Closed)
                await HandleDisconnectAsync("send: " + ex.Message);
        }
    }

    private async Task SendJsonAsync(object obj, CancellationToken ct)
    {
        if (_ws == null || _ws.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(obj));
        await _sendLock.WaitAsync(ct);
        try
        {
            if (_ws?.State == WebSocketState.Open)
                await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var ms = new System.IO.MemoryStream();

        try
        {
            while (_ws != null && _ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                ms.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await _ws.ReceiveAsync(buffer, ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        var why = result.CloseStatusDescription ?? "";
                        TraceLog.Log("live_closed", new Dictionary<string, object?> { ["code"] = (int?)result.CloseStatus, ["reason"] = why });
                        if (!_userClosed && State != ConnectionState.Closed)
                        {
                            if (IsFatalAuthOrModelError(why)) Fail(why);
                            else await HandleDisconnectAsync(why);
                        }
                        return;
                    }
                    ms.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                if (ms.Length > 0)
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(ms.GetBuffer().AsMemory(0, (int)ms.Length));
                        HandleMessage(doc.RootElement);
                    }
                    catch { }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_userClosed && State != ConnectionState.Closed)
                await HandleDisconnectAsync("receive: " + ex.Message);
        }
    }

    private static bool IsFatalAuthOrModelError(string why)
    {
        var w = why.ToLowerInvariant();
        return w.Contains("api key") || w.Contains("api_key") || w.Contains("permission denied") ||
               w.Contains("1008") || w.Contains("not found") || w.Contains("not supported");
    }

    private async Task HandleDisconnectAsync(string why)
    {
        if (_userClosed) return;
        if (IsFatalAuthOrModelError(why))
        {
            Fail(why);
            return;
        }
        if (_reconnectAttempts < MaxReconnectAttempts)
        {
            _reconnectAttempts++;
            int delayMs = 1000 * (1 << (_reconnectAttempts - 1));
            SetState(ConnectionState.Reconnecting);
            TraceLog.Log("live_reconnecting", new Dictionary<string, object?>
            {
                ["attempt"] = _reconnectAttempts,
                ["delay_ms"] = delayMs,
                ["reason"] = why
            });
            await Task.Delay(delayMs);
            if (!_userClosed)
                await ConnectInternalAsync(isReconnect: true);
            return;
        }
        Fail(string.IsNullOrEmpty(why) ? "connection dropped after retries" : why);
    }

    private void Fail(string why)
    {
        TraceLog.Log("live_error", new Dictionary<string, object?> { ["error"] = why });
        SetState(ConnectionState.Closed);
        Dispatch(() => OnError?.Invoke(why));
    }

    private void FirstOutput(string kind)
    {
        if (_turnFirstOutput || !_lastHeardAt.HasValue) return;
        _turnFirstOutput = true;
        int ms = (int)Math.Max(0, TraceLog.NowMs - _lastHeardAt.Value);
        LastLatencyMs = ms;
        Dispatch(() => OnLatency?.Invoke(ms));
        TraceLog.Log("latency", new Dictionary<string, object?>
        {
            ["first"] = kind,
            ["ms_after_speech"] = ms
        });
    }

    private void HandleMessage(JsonElement e)
    {
        if (e.TryGetProperty("setupComplete", out _))
        {
            _reconnectAttempts = 0;
            SetState(ConnectionState.Ready);
            List<byte[]> held;
            lock (_earlyAudio)
            {
                held = new List<byte[]>(_earlyAudio);
                _earlyAudio.Clear();
            }
            TraceLog.Log("live_ready", new Dictionary<string, object?> { ["buffered_chunks"] = held.Count });
            foreach (var chunk in held) SendAudio(chunk);
            return;
        }

        if (e.TryGetProperty("usageMetadata", out var usageEl)) TrackUsage(usageEl);
        if (e.TryGetProperty("sessionResumptionUpdate", out var resEl) && resEl.TryGetProperty("newHandle", out var hEl))
            _resumeHandle = hEl.GetString();
        if (e.TryGetProperty("goAway", out _))
        {
            TraceLog.Log("live_goaway");
            if (!_userClosed) _ = HandleDisconnectAsync("server goAway");
        }
        if (e.TryGetProperty("error", out var errEl)) Fail("server: " + errEl);

        if (e.TryGetProperty("serverContent", out var content))
        {
            if (content.TryGetProperty("inputTranscription", out var inTr) &&
                inTr.TryGetProperty("text", out var inTxtEl))
            {
                var txt = inTxtEl.GetString();
                if (!string.IsNullOrEmpty(txt))
                {
                    if (_heardText.Length == 0) _turnFirstOutput = false;
                    _heardText += txt;
                    lock (_doneSinceUser) _doneSinceUser.Clear();
                    _suppressStaleModelTurn = false;
                    _maySpeak = true;
                    _maySpeakText = true;
                    _lastHeardAt = TraceLog.NowMs;
                    var snapshot = _heardText;
                    long g = TurnGen;
                    Dispatch(() => { if (TurnGen == g) OnHeard?.Invoke(snapshot); });
                }
            }

            if (content.TryGetProperty("interrupted", out var intEl) && intEl.ValueKind == JsonValueKind.True)
            {
                // Do NOT clear _suppressStaleModelTurn here: the interrupted turn's trailing turnComplete arrives right after.
                // Suppression stays active until a new user turn starts via inputTranscription, EndAudio(), or SendText().
                TraceLog.Log("interrupted", new Dictionary<string, object?>
                {
                    ["ack_after_speech_ms"] = _speechEndAt.HasValue ? (int)(TraceLog.NowMs - _speechEndAt.Value) : -1
                });
                Dispatch(() => OnInterrupted?.Invoke());
            }

            if (content.TryGetProperty("modelTurn", out var turn) && turn.TryGetProperty("parts", out var parts))
            {
                if (_suppressStaleModelTurn) return;
                long g = TurnGen;
                foreach (var p in parts.EnumerateArray())
                {
                    if (p.TryGetProperty("inlineData", out var inline) &&
                        inline.TryGetProperty("data", out var b64El))
                    {
                        var b64 = b64El.GetString();
                        if (!string.IsNullOrEmpty(b64))
                        {
                            var pcm = Convert.FromBase64String(b64);
                            _turnHadAudio = true;
                            if (_maySpeak && !(_stopping && _saidOnce) && !_suppressStaleModelTurn)
                            {
                                FirstOutput("voice");
                                Dispatch(() => { if (TurnGen == g && !_suppressStaleModelTurn) OnAudio?.Invoke(pcm); });
                            }
                        }
                    }
                }
            }

            if (content.TryGetProperty("outputTranscription", out var outTr) &&
                outTr.TryGetProperty("text", out var outTxtEl))
            {
                var txt = outTxtEl.GetString();
                if (!string.IsNullOrEmpty(txt) && !_suppressStaleModelTurn)
                {
                    _saidText += txt;
                    long g = TurnGen;
                    if (_maySpeakText) Dispatch(() => { if (TurnGen == g && !_suppressStaleModelTurn) OnSaid?.Invoke(txt); });
                }
            }

            if (content.TryGetProperty("turnComplete", out var tcEl) && tcEl.ValueKind == JsonValueKind.True)
            {
                if (_suppressStaleModelTurn)
                {
                    _suppressStaleModelTurn = false;
                    _heardText = "";
                    _saidText = "";
                    _turnHadAudio = false;
                    return;
                }
                FlushCalls();
                if (!string.IsNullOrEmpty(_heardText)) TraceLog.Log("heard", new Dictionary<string, object?> { ["text"] = _heardText });
                if (!string.IsNullOrEmpty(_saidText)) TraceLog.Log(_maySpeakText ? "said" : "said_muted", new Dictionary<string, object?> { ["text"] = _saidText });
                if (_turnHadAudio)
                {
                    _maySpeak = false;
                    if (_stopping) _saidOnce = true;
                }
                _maySpeakText = _maySpeak;
                _heardText = "";
                _saidText = "";
                _turnHadAudio = false;
                TraceLog.Log("turn_done");
                long g = TurnGen;
                Dispatch(() => { if (TurnGen == g) OnTurnDone?.Invoke(); });
            }
        }

        if (e.TryGetProperty("toolCall", out var callEl) && callEl.TryGetProperty("functionCalls", out var callsEl))
        {
            if (_suppressStaleModelTurn) return;
            FirstOutput("tool");
            _toolRecvAt = TraceLog.NowMs;
            if (!string.IsNullOrEmpty(_heardText))
            {
                TraceLog.Log("heard", new Dictionary<string, object?> { ["text"] = _heardText });
                _heardText = "";
            }
            _maySpeak = true;
            _maySpeakText = true;

            bool immediate = false;
            lock (_callLock)
            {
                foreach (var c in callsEl.EnumerateArray())
                {
                    var id = c.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                    var name = c.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    var args = new Dictionary<string, JsonElement>();
                    if (c.TryGetProperty("args", out var argsEl) && argsEl.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in argsEl.EnumerateObject())
                            args[prop.Name] = prop.Value.Clone();
                    }
                    _pendingCalls.Add((id, name, args));
                    if (name is "window" or "media" or "stop_listening" or "press_keys" or "system" or "read_selection" or "remember")
                        immediate = true;
                }
                _flushTimerCts?.Cancel();
                if (!immediate)
                {
                    // Short 25 ms window catches back-to-back tool frames without the old 250 ms penalty
                    _flushTimerCts = new CancellationTokenSource();
                    var timerToken = _flushTimerCts.Token;
                    _ = Task.Delay(25, timerToken).ContinueWith(t =>
                    {
                        if (!t.IsCanceled) FlushCalls();
                    }, TaskScheduler.Default);
                }
            }
            if (immediate) FlushCalls();
        }
    }

    private void FlushCalls()
    {
        List<(string Id, string Name, Dictionary<string, JsonElement> Args)> calls;
        lock (_callLock)
        {
            _flushTimerCts?.Cancel();
            if (_pendingCalls.Count == 0) return;
            calls = new List<(string, string, Dictionary<string, JsonElement>)>(_pendingCalls);
            _pendingCalls.Clear();
        }

        var gen = TurnGen;
        TraceLog.Log("tool_batch", new Dictionary<string, object?>
        {
            ["count"] = calls.Count,
            ["dispatch_wait_ms"] = _toolRecvAt.HasValue ? (int)(TraceLog.NowMs - _toolRecvAt.Value) : 0
        });
        _turnCts?.Cancel();
        _turnCts = new CancellationTokenSource();
        var ct = _turnCts.Token;

        var prev = _toolChain;
        _toolChain = Task.Run(async () =>
        {
            try { await prev; } catch { }
            if (!ct.IsCancellationRequested && TurnGen == gen)
                await RunToolsAsync(calls, gen, ct);
        }, ct);
    }

    private async Task RunToolsAsync(List<(string Id, string Name, Dictionary<string, JsonElement> Args)> calls, long gen, CancellationToken ct)
    {
        if (_stopping || ct.IsCancellationRequested || TurnGen != gen) return;
        var responses = new List<Dictionary<string, object>>();
        int lastLook = calls.FindLastIndex(c => c.Name == "look");
        var batchSigs = new HashSet<string>();
        var okSigs = new HashSet<string>();
        bool openedInBatch = false;
        int totalSteps = calls.Count;

        try
        {
            for (int index = 0; index < calls.Count; index++)
            {
                if (ct.IsCancellationRequested) break;
                var (id, name, args) = calls[index];
                if (name == "look" && lastLook >= 0 && index != lastLook) continue;

                TraceLog.Log("tool_call", new Dictionary<string, object?> { ["name"] = name });
                if (name == "stop_listening") _stopping = true;

                if (name is "search" or "open_url" or "open_app")
                {
                    if (openedInBatch)
                    {
                        responses.Add(new Dictionary<string, object>
                        {
                            ["id"] = id,
                            ["name"] = name,
                            ["response"] = new Dictionary<string, object> { ["result"] = "not run: open one page at a time. Finish what you are doing on the page just opened, then ask for this one." }
                        });
                        continue;
                    }
                    openedInBatch = true;
                }

                var sig = name + ":" + JsonSerializer.Serialize(new SortedDictionary<string, JsonElement>(args));
                bool isRepeatAct = name is "type_text" or "press_keys" or "click" or "click_at" or "media";
                bool alreadyDone;
                lock (_doneSinceUser) alreadyDone = _doneSinceUser.Contains(sig);

                if (isRepeatAct && alreadyDone && !batchSigs.Contains(sig))
                {
                    responses.Add(new Dictionary<string, object>
                    {
                        ["id"] = id,
                        ["name"] = name,
                        ["response"] = new Dictionary<string, object> { ["result"] = "skipped: this exact action already ran for this request. It is done; do not send it again." }
                    });
                    continue;
                }

                batchSigs.Add(sig);
                int stepNum = index + 1;
                Dispatch(() => { if (TurnGen == gen) OnTool?.Invoke(name, args, stepNum, totalSteps); });

                var started = TraceLog.NowMs;
                var result = await Tools.RunAsync(name, args, ct);
                if (ct.IsCancellationRequested || TurnGen != gen) break;
                if (result.Ok) okSigs.Add(sig);

                TraceLog.Log(result.Cancelled ? "tool_cancelled" : (result.Ok ? "tool_result" : "tool_error"), new Dictionary<string, object?>
                {
                    ["name"] = name,
                    ["result"] = result.Text,
                    ["took_ms"] = (int)(TraceLog.NowMs - started),
                    ["image"] = result.Jpeg != null
                });

                var resp = new Dictionary<string, object>
                {
                    ["id"] = id,
                    ["name"] = name,
                    ["response"] = new Dictionary<string, object> { ["result"] = result.Text }
                };
                if (result.Jpeg != null)
                {
                    resp["parts"] = new[]
                    {
                        new Dictionary<string, object>
                        {
                            ["inlineData"] = new Dictionary<string, object>
                            {
                                ["mimeType"] = "image/jpeg",
                                ["data"] = Convert.ToBase64String(result.Jpeg)
                            }
                        }
                    };
                }
                responses.Add(resp);
                if (result.Cancelled) break;
            }
        }
        finally
        {
            lock (_doneSinceUser)
            {
                foreach (var s in okSigs) _doneSinceUser.Add(s);
            }
        }

        if (!ct.IsCancellationRequested && responses.Count > 0)
            await SendJsonFireAndForgetAsync(new { toolResponse = new { functionResponses = responses } });
    }

    private void TrackUsage(JsonElement u)
    {
        void AddModalities(string field, string prefix)
        {
            if (!u.TryGetProperty(field, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
            foreach (var d in arr.EnumerateArray())
            {
                if (d.TryGetProperty("modality", out var m) && d.TryGetProperty("tokenCount", out var c))
                {
                    var k = prefix + (m.GetString() ?? "").ToLowerInvariant();
                    Tokens[k] = Tokens.GetValueOrDefault(k) + c.GetInt32();
                }
            }
        }

        AddModalities("promptTokensDetails", "in_");
        AddModalities("responseTokensDetails", "out_");
        if (u.TryGetProperty("totalTokenCount", out var tot)) Tokens["total"] = Tokens.GetValueOrDefault("total") + tot.GetInt32();
        if (u.TryGetProperty("promptTokenCount", out var pr)) Tokens["prompt"] = Tokens.GetValueOrDefault("prompt") + pr.GetInt32();
        int resp = (u.TryGetProperty("responseTokenCount", out var rc) ? rc.GetInt32() : 0) +
                   (u.TryGetProperty("thoughtsTokenCount", out var tc) ? tc.GetInt32() : 0);
        Tokens["response"] = Tokens.GetValueOrDefault("response") + resp;
    }

    public void Dispose() => Close();
}
