using System.IO;
using Glide.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Glide.Audio;

public sealed record AudioDeviceInfo(string Id, string Name);

/// Low-latency WASAPI audio engine:
/// - 16 kHz PCM16 mono mic capture with sensitivity gain & optional high-pass/noise-gate suppression
/// - 24 kHz PCM16 mono playback with real-time OutputLevel amplitude tracking
/// - Adaptive echo-aware barge-in detection for full-duplex voice interruption
/// - Selectable microphone & speaker devices
public sealed class AudioEngine : IDisposable
{
    private WasapiCapture? _capture;
    private WasapiOut? _player;
    private BufferedWaveProvider? _playBuffer;
    private readonly List<byte> _pending = new(4096);
    private readonly float[] _floatScratch = new float[2048];
    private readonly object _micLock = new();
    private readonly object _lifecycleLock = new();
    private DateTime _lastPlayedAt = DateTime.MinValue;
    private volatile bool _running;
    private float _prevRaw;
    private float _prevHp;
    private float _noiseFloor = 0.004f;
    private volatile float _outputLevel;
    private volatile float _micSensitivity = 1.0f;
    private volatile bool _noiseSuppression = true;
    private int _bargeInFrames;
    private long _playbackEpoch;

    public event Action<byte[]>? OnMic;
    public event Action<float>? OnLevel;
    public event Action<float>? OnOutputLevel;
    public event Action? OnBargeIn;
    public event Action? OnPlaybackIdle;

    public bool Running => _running;
    public float OutputLevel => _outputLevel;
    public long PlaybackEpoch => Interlocked.Read(ref _playbackEpoch);
    public int QueuedOutputMs => (int)(_playBuffer?.BufferedDuration.TotalMilliseconds ?? 0);

    public AudioEngine()
    {
        RefreshSettings();
        AppSettings.Changed += OnSettingsChanged;
    }

    private void OnSettingsChanged(string prop)
    {
        if (prop is "MicSensitivity" or "NoiseSuppression")
            RefreshSettings();
    }

    private void RefreshSettings()
    {
        _micSensitivity = (float)Math.Clamp(AppSettings.Read(d => d.MicSensitivity), 0.4, 3.0);
        _noiseSuppression = AppSettings.Read(d => d.NoiseSuppression);
    }

    /// True while Gemini's voice is actively playing or within the 220 ms acoustic tail.
    public bool Speaking
    {
        get
        {
            var buf = _playBuffer;
            if (buf != null && buf.BufferedDuration.TotalMilliseconds > 20)
                return true;
            return (DateTime.UtcNow - _lastPlayedAt).TotalMilliseconds < 220;
        }
    }

    public static List<AudioDeviceInfo> ListMicDevices()
    {
        var list = new List<AudioDeviceInfo> { new("", "System default microphone") };
        try
        {
            using var en = new MMDeviceEnumerator();
            foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                list.Add(new(d.ID, d.FriendlyName));
        }
        catch { }
        return list;
    }

    public static List<AudioDeviceInfo> ListSpeakerDevices()
    {
        var list = new List<AudioDeviceInfo> { new("", "System default speaker") };
        try
        {
            using var en = new MMDeviceEnumerator();
            foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                list.Add(new(d.ID, d.FriendlyName));
        }
        catch { }
        return list;
    }

    private static MMDevice ResolveDevice(MMDeviceEnumerator en, DataFlow flow, Role role, string savedId)
    {
        if (!string.IsNullOrWhiteSpace(savedId))
        {
            try
            {
                var dev = en.GetDevice(savedId);
                if (dev.State == DeviceState.Active) return dev;
            }
            catch { }
        }
        return en.GetDefaultAudioEndpoint(flow, role);
    }

    public void Start()
    {
        if (_running) return;
        RefreshSettings();
        try
        {
            lock (_lifecycleLock)
            {
                if (_running) return;
                using var enumerator = new MMDeviceEnumerator();
                var micId = AppSettings.Read(d => d.MicDevice);
                var spkId = AppSettings.Read(d => d.SpeakerDevice);
                var micDevice = ResolveDevice(enumerator, DataFlow.Capture, Role.Communications, micId);
                var outDevice = ResolveDevice(enumerator, DataFlow.Render, Role.Multimedia, spkId);

                _playBuffer = new BufferedWaveProvider(new WaveFormat(24_000, 16, 1))
                {
                    BufferDuration = TimeSpan.FromSeconds(12),
                    DiscardOnBufferOverflow = true,
                    ReadFully = true
                };

                _player = new WasapiOut(outDevice, AudioClientShareMode.Shared, useEventSync: true, latency: 30);
                _player.Init(_playBuffer);
                _player.Play();

                _capture = new WasapiCapture(micDevice, useEventSync: true, audioBufferMillisecondsLength: 20);
                var inFormat = _capture.WaveFormat;
                _capture.DataAvailable += (_, e) => ProcessMicBuffer(e.Buffer, e.BytesRecorded, inFormat);

                _prevRaw = 0;
                _prevHp = 0;
                _noiseFloor = 0.004f;
                _outputLevel = 0;
                _bargeInFrames = 0;
                _running = true;
                _capture.StartRecording();

                TraceLog.Log("audio_start", new Dictionary<string, object?>
                {
                    ["in_rate"] = inFormat.SampleRate,
                    ["in_channels"] = inFormat.Channels,
                    ["mic_device"] = micDevice.FriendlyName,
                    ["speaker_device"] = outDevice.FriendlyName
                });
            }
        }
        catch (Exception ex)
        {
            Stop();
            throw new InvalidOperationException("Microphone unavailable: " + ex.Message, ex);
        }
    }

    /// Immediately stops capture/playback logically and disposes WASAPI hardware handles off the caller thread
    /// so UI/hotkey interruption never blocks on audio device teardown.
    public void Stop()
    {
        _running = false;
        Interlocked.Increment(ref _playbackEpoch);
        _lastPlayedAt = DateTime.MinValue;
        _outputLevel = 0;
        _bargeInFrames = 0;

        var cap = _capture;
        _capture = null;
        var ply = _player;
        _player = null;
        var buf = _playBuffer;
        _playBuffer = null;

        try { buf?.ClearBuffer(); } catch { }
        lock (_micLock) _pending.Clear();

        if (cap != null || ply != null)
        {
            _ = Task.Run(() =>
            {
                lock (_lifecycleLock)
                {
                    try { cap?.StopRecording(); } catch { }
                    try { cap?.Dispose(); } catch { }
                    try { ply?.Stop(); } catch { }
                    try { ply?.Dispose(); } catch { }
                }
            });
        }
        TraceLog.Log("audio_stop");
    }

    /// Plays one chunk of the model's 24 kHz mono PCM16 voice only if its epoch is still valid.
    public void Play(byte[] pcm24k, long expectedEpoch = -1)
    {
        if (!_running || pcm24k.Length < 2) return;
        if (expectedEpoch >= 0 && expectedEpoch != Interlocked.Read(ref _playbackEpoch)) return;
        var buf = _playBuffer;
        if (buf == null) return;

        float peak = 0;
        for (int i = 0; i + 1 < pcm24k.Length; i += 2)
        {
            short s = (short)(pcm24k[i] | (pcm24k[i + 1] << 8));
            float a = Math.Abs(s / 32768f);
            if (a > peak) peak = a;
        }
        _outputLevel = Math.Max(peak, _outputLevel * 0.65f);
        OnOutputLevel?.Invoke(_outputLevel);

        buf.AddSamples(pcm24k, 0, pcm24k.Length);
        _lastPlayedAt = DateTime.UtcNow;
        var p = _player;
        if (p != null && p.PlaybackState != PlaybackState.Playing)
        {
            try { p.Play(); } catch { }
        }
    }

    /// The user interrupted the model: clear all queued playback buffers immediately (< 1 ms, lock-free).
    public long Interrupt()
    {
        long nextEpoch = Interlocked.Increment(ref _playbackEpoch);
        try { _playBuffer?.ClearBuffer(); } catch { }
        _lastPlayedAt = DateTime.MinValue;
        _outputLevel = 0;
        _bargeInFrames = 0;
        OnOutputLevel?.Invoke(0f);
        return nextEpoch;
    }

    private void ProcessMicBuffer(byte[] data, int bytesRecorded, WaveFormat inFormat)
    {
        if (!_running || bytesRecorded <= 0) return;

        bool wasSpeaking = _outputLevel > 0.01f;
        if (!Speaking && wasSpeaking)
        {
            _outputLevel *= 0.55f;
            if (_outputLevel < 0.015f)
            {
                _outputLevel = 0;
                OnOutputLevel?.Invoke(0f);
                OnPlaybackIdle?.Invoke();
            }
            else
            {
                OnOutputLevel?.Invoke(_outputLevel);
            }
        }

        double gain = _micSensitivity;
        bool suppress = _noiseSuppression;

        using var rawProvider = new RawSourceWaveStream(new MemoryStream(data, 0, bytesRecorded, writable: false), inFormat);
        ISampleProvider sampleProvider = rawProvider.ToSampleProvider();
        if (inFormat.Channels > 1)
            sampleProvider = new StereoToMonoSampleProvider(sampleProvider) { LeftVolume = 0.5f, RightVolume = 0.5f };
        if (sampleProvider.WaveFormat.SampleRate != 16_000)
            sampleProvider = new WdlResamplingSampleProvider(sampleProvider, 16_000);

        var floatBuf = _floatScratch;
        int read;
        float peak = 0;
        double sumSq = 0;
        int sampleCount = 0;

        lock (_micLock)
        {
            while ((read = sampleProvider.Read(floatBuf, 0, floatBuf.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    float x = floatBuf[i];
                    if (suppress)
                    {
                        // 1st-order DC-blocking high-pass filter (~100 Hz cutoff at 16 kHz) removes fan/AC rumble
                        float hp = 0.96f * (_prevHp + x - _prevRaw);
                        _prevRaw = x;
                        _prevHp = hp;
                        x = hp;
                    }

                    float s = Math.Clamp((float)(x * gain), -1f, 1f);
                    float abs = Math.Abs(s);
                    if (abs > peak) peak = abs;
                    sumSq += s * s;
                    sampleCount++;

                    if (suppress && abs < _noiseFloor * 1.35f)
                        s *= 0.12f; // soft noise-floor attenuation rather than hard clipping

                    short pcm16 = (short)(s * 32767f);
                    _pending.Add((byte)(pcm16 & 0xFF));
                    _pending.Add((byte)((pcm16 >> 8) & 0xFF));
                }
            }

            if (suppress && sampleCount > 0)
            {
                float rms = (float)Math.Sqrt(sumSq / sampleCount);
                if (!Speaking && rms < 0.04f)
                    _noiseFloor = Math.Clamp(_noiseFloor * 0.95f + rms * 0.05f, 0.002f, 0.025f);
            }

            OnLevel?.Invoke(peak);

            bool speakingNow = Speaking;
            bool bargeInTriggered = false;
            if (speakingNow)
            {
                // Require user speech energy clearly above speaker-bleed threshold for >=2 chunks (~40ms)
                float threshold = Math.Max(0.08f, _outputLevel * 0.60f);
                if (peak >= threshold)
                {
                    _bargeInFrames++;
                    if (_bargeInFrames >= 2)
                    {
                        bargeInTriggered = true;
                        _bargeInFrames = 0;
                    }
                }
                else
                {
                    _bargeInFrames = Math.Max(0, _bargeInFrames - 1);
                }
            }
            else
            {
                _bargeInFrames = 0;
            }

            if (bargeInTriggered)
            {
                Interrupt();
                OnBargeIn?.Invoke();
                speakingNow = false;
            }

            while (_pending.Count >= 1280)
            {
                // While AI speaks without user barge-in, suppress echo bleed while keeping stream alive
                byte[] chunk = speakingNow ? new byte[1280] : _pending.GetRange(0, 1280).ToArray();
                _pending.RemoveRange(0, 1280);
                OnMic?.Invoke(chunk);
            }
        }
    }

    public void Dispose()
    {
        AppSettings.Changed -= OnSettingsChanged;
        Stop();
    }
}
