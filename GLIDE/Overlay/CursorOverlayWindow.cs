using System.Drawing;
using System.Numerics;
using Glide.Automation;
using Glide.Core;
using Glide.Live;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Glide.Overlay;

public enum CursorFeedbackKind { Click, Type, ScrollUp, ScrollDown, Drag }

/// Multi-monitor click-through 144+ Hz GPU cursor overlay spanning the full VirtualScreen.
/// Renders Glide's flying orange pixel arrow, trail, 3 square click ripples, target element highlight,
/// and real action feedback (click, typing, scroll, drag) strictly tied to actual tool coordinates.
public sealed class CursorOverlayWindow : IDisposable
{
    public static readonly CursorOverlayWindow Shared = new();

    private readonly object _lock = new();
    private GpuSurfaceHost? _host;
    private D2DCharacterRenderer? _charRenderer;
    private ID2D1SolidColorBrush? _brush;
    private IDWriteTextFormat? _labelFormat;
    private IDWriteTextLayout? _cachedLabelLayout;
    private string _cachedLabelText = "";

    private record struct Mark(float X, float Y, double Born);
    private readonly List<Mark> _trail = new();
    private readonly List<Mark> _ripples = new();

    private Vector2? _pos;
    private Vector2 _flightStart;
    private Vector2 _flightEnd;
    private double _flightStartTime;
    private double _flightDuration = 0.20;
    private float _flightLift;
    private bool _flying;
    private bool _startedFromHome;
    private bool _returning;
    private double _arrivedAt = -1;
    private double _returnAt = double.MaxValue;
    private bool _ripplesSpawned;
    private string _label = "";
    private CursorFeedbackKind _feedbackKind = CursorFeedbackKind.Click;
    private RectangleF? _highlightRect;
    private double _hideAt;
    private double _lastTrailEmit;
    private volatile bool _characterDispatched;

    private float _cachedOpacity = 1f;

    public readonly record struct CharacterRenderSnapshot(
        bool ShowCharacter,
        SkinKind Skin,
        CharacterMood Mood,
        float InputLevel,
        float OutputLevel,
        float CharScale,
        float AnimSpeed);

    public Func<CharacterRenderSnapshot>? CharacterStateProvider { get; set; }
    public Action? OnReturnedHome { get; set; }
    public bool IsCharacterAway => _characterDispatched;

    private CursorOverlayWindow()
    {
        _cachedOpacity = Math.Clamp((float)AppSettings.Read(d => d.OverlayOpacity), 0.35f, 1.0f);
        AppSettings.Changed += prop =>
        {
            if (prop == "OverlayOpacity")
                _cachedOpacity = Math.Clamp((float)AppSettings.Read(d => d.OverlayOpacity), 0.35f, 1.0f);
        };
    }

    public Vector2? Home { get; set; }

    public void Install()
    {
        var vb = ScreenCapture.VirtualBounds;
        if (_host != null)
        {
            if (_host.Width != vb.Width || _host.Height != vb.Height)
            {
                _host.Dispose();
                _host = null;
            }
            else
            {
                if (_host.X != vb.Left || _host.Y != vb.Top)
                    _host.SetPosition(vb.Left, vb.Top);
                return;
            }
        }

        // Ensure GpuSurfaceHost HWND is always created on the WPF UI thread so Win32 messages pump cleanly.
        var disp = System.Windows.Application.Current?.Dispatcher;
        if (disp != null && !disp.CheckAccess())
        {
            disp.Invoke(Install);
            return;
        }

        _host = new GpuSurfaceHost("GlideCursorOverlay", vb.Left, vb.Top, vb.Width, vb.Height, clickThrough: true);
        _host.InitializeResources = (_, dw) =>
        {
            _labelFormat = dw.CreateTextFormat("Segoe UI", FontWeight.SemiBold, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, 12f);
        };
        _host.RenderFrame = Render;
        _host.SetActive(false);
    }

    public void HideImmediately()
    {
        bool wasAway;
        lock (_lock)
        {
            wasAway = _characterDispatched;
            _flying = false;
            _returning = false;
            _startedFromHome = false;
            _characterDispatched = false;
            _pos = null;
            _highlightRect = null;
            _trail.Clear();
            _ripples.Clear();
            _label = "";
            _arrivedAt = -1;
            _returnAt = double.MaxValue;
        }
        _host?.SetActive(false);
        _host?.RequestVisibility(false);
        if (wasAway) OnReturnedHome?.Invoke();
    }

    public void FlyTo(
        int targetX,
        int targetY,
        string label = "",
        RectangleF? targetHighlight = null,
        CursorFeedbackKind kind = CursorFeedbackKind.Click)
    {
        Install();
        var snap = CharacterStateProvider?.Invoke();
        bool useChar = snap?.ShowCharacter ?? false;
        lock (_lock)
        {
            int ox = _host?.X ?? 0;
            int oy = _host?.Y ?? 0;
            var end = new Vector2(targetX - ox, targetY - oy);
            bool fromHome = !_pos.HasValue || _returning;
            var start = _pos ?? (Home.HasValue
                ? new Vector2(Home.Value.X - ox, Home.Value.Y - oy)
                : new Vector2(end.X - 160, end.Y - 110));
            float dist = Vector2.Distance(start, end);

            _flightStart = start;
            _flightEnd = end;
            _flightLift = kind == CursorFeedbackKind.Drag ? 0f : Math.Min(85f, dist * 0.22f);
            _flightStartTime = -1;
            _flightDuration = kind == CursorFeedbackKind.Drag
                ? 0.30
                : Math.Clamp(0.14 + dist / 4500.0, 0.15, 0.23);
            _flying = true;
            _returning = false;
            _startedFromHome = fromHome && Home.HasValue;
            _arrivedAt = -1;
            _returnAt = double.MaxValue;
            _ripplesSpawned = false;
            _feedbackKind = kind;
            _label = FormatLabel(label, kind);
            _highlightRect = targetHighlight.HasValue
                ? new RectangleF(targetHighlight.Value.Left - ox, targetHighlight.Value.Top - oy, targetHighlight.Value.Width, targetHighlight.Value.Height)
                : null;
            _hideAt = double.MaxValue;
            _characterDispatched = useChar;
        }
        _host?.RequestVisibility(true);
        _host?.SetActive(true);
    }

    public void FlyDrag(int fromX, int fromY, int toX, int toY, string label = "Dragging")
    {
        Install();
        var snap = CharacterStateProvider?.Invoke();
        bool useChar = snap?.ShowCharacter ?? false;
        lock (_lock)
        {
            int ox = _host?.X ?? 0;
            int oy = _host?.Y ?? 0;
            _pos = new Vector2(fromX - ox, fromY - oy);
            _flightStart = _pos.Value;
            _flightEnd = new Vector2(toX - ox, toY - oy);
            _flightLift = 0f;
            _flightStartTime = -1;
            _flightDuration = 0.30;
            _flying = true;
            _returning = false;
            _startedFromHome = false;
            _arrivedAt = -1;
            _returnAt = double.MaxValue;
            _ripplesSpawned = false;
            _feedbackKind = CursorFeedbackKind.Drag;
            _label = label;
            _highlightRect = null;
            _hideAt = double.MaxValue;
            _characterDispatched = useChar;
        }
        _host?.RequestVisibility(true);
        _host?.SetActive(true);
    }

    private static string FormatLabel(string label, CursorFeedbackKind kind) => kind switch
    {
        CursorFeedbackKind.Type => string.IsNullOrEmpty(label) ? "Typing…" : $"Typing: {label}",
        CursorFeedbackKind.ScrollUp => "Scrolling ↑",
        CursorFeedbackKind.ScrollDown => "Scrolling ↓",
        CursorFeedbackKind.Drag => string.IsNullOrEmpty(label) ? "Dragging" : label,
        _ => label
    };

    private void Render(ID2D1DeviceContext ctx, IDWriteFactory dw, double t)
    {
        _brush ??= ctx.CreateSolidColorBrush(D2DCharacterRenderer.Orange);
        _labelFormat ??= dw.CreateTextFormat("Segoe UI", FontWeight.SemiBold, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, 12f);
        float opacity = _cachedOpacity;
        var snap = CharacterStateProvider?.Invoke() ?? new CharacterRenderSnapshot(false, SkinKind.Iron, CharacterMood.Working, 0f, 0f, 1f, 1f);
        bool returnedHomeNow = false;

        lock (_lock)
        {
            float hostW = _host?.Width ?? 1920f;
            float hostH = _host?.Height ?? 1080f;
            int ox = _host?.X ?? 0;
            int oy = _host?.Y ?? 0;

            if ((_flying || _returning) && _flightStartTime < 0)
            {
                _flightStartTime = t;
                _hideAt = t + 3.0;
            }

            double kCur = 1.0;
            if (_flying)
            {
                double elapsed = t - _flightStartTime;
                double k = Math.Clamp(elapsed / _flightDuration, 0.0, 1.0);
                kCur = k;
                double e = 1.0 - Math.Pow(1.0 - k, 3.0);

                float x = (float)(_flightStart.X + (_flightEnd.X - _flightStart.X) * e);
                float y = (float)(_flightStart.Y + (_flightEnd.Y - _flightStart.Y) * e - Math.Sin(k * Math.PI) * _flightLift);
                var nextPos = _characterDispatched ? new Vector2(x, y) : new Vector2(MathF.Round(x / 3f) * 3f, MathF.Round(y / 3f) * 3f);

                if (t - _lastTrailEmit >= 0.014 && _pos.HasValue)
                {
                    _trail.Add(new Mark(_pos.Value.X, _pos.Value.Y, t));
                    _lastTrailEmit = t;
                }
                _pos = nextPos;

                if (k >= 1.0)
                {
                    _pos = _flightEnd;
                    _flying = false;
                    _arrivedAt = t;
                    _returnAt = t + 0.65;
                    _hideAt = t + 1.8;
                    if (!_ripplesSpawned)
                    {
                        _ripplesSpawned = true;
                        _ripples.Add(new Mark(_flightEnd.X, _flightEnd.Y, t));
                        _ripples.Add(new Mark(_flightEnd.X, _flightEnd.Y, t + 0.10));
                        _ripples.Add(new Mark(_flightEnd.X, _flightEnd.Y, t + 0.20));
                    }
                }
            }
            else if (!_returning && _characterDispatched && _pos.HasValue && t >= _returnAt)
            {
                if (Home is { } h)
                {
                    var homeLocal = new Vector2(h.X - ox, h.Y - oy);
                    float dist = Vector2.Distance(_pos.Value, homeLocal);
                    _flightStart = _pos.Value;
                    _flightEnd = homeLocal;
                    _flightLift = Math.Min(70f, dist * 0.20f);
                    _flightDuration = Math.Clamp(0.16 + dist / 4800.0, 0.16, 0.25);
                    _flightStartTime = t;
                    _returning = true;
                    _highlightRect = null;
                    _label = "";
                    _hideAt = t + 1.2;
                }
                else
                {
                    _pos = null;
                    _highlightRect = null;
                    _label = "";
                    _characterDispatched = false;
                    returnedHomeNow = true;
                }
            }
            else if (_returning)
            {
                if (Home is { } hLive)
                    _flightEnd = new Vector2(hLive.X - ox, hLive.Y - oy);
                double elapsed = t - _flightStartTime;
                double k = Math.Clamp(elapsed / _flightDuration, 0.0, 1.0);
                kCur = k;
                double e = k * k * (3.0 - 2.0 * k);
                float x = (float)(_flightStart.X + (_flightEnd.X - _flightStart.X) * e);
                float y = (float)(_flightStart.Y + (_flightEnd.Y - _flightStart.Y) * e - Math.Sin(k * Math.PI) * _flightLift);
                _pos = new Vector2(x, y);

                if (k >= 1.0)
                {
                    _pos = null;
                    _returning = false;
                    _startedFromHome = false;
                    _characterDispatched = false;
                    _highlightRect = null;
                    _label = "";
                    _hideAt = t;
                    returnedHomeNow = true;
                }
            }

            _trail.RemoveAll(m => t - m.Born > 0.26);
            _ripples.RemoveAll(m => t - m.Born > 0.58);

            if (!_returning && _pos.HasValue && t >= _hideAt)
            {
                _pos = null;
                _highlightRect = null;
                _label = "";
                if (_characterDispatched)
                {
                    _characterDispatched = false;
                    returnedHomeNow = true;
                }
            }

            // Target element highlight frame (for clicks/typing into fields)
            if (_highlightRect is { } hr)
            {
                float remain = (float)Math.Clamp((_hideAt - t) / 1.8, 0.0, 1.0);
                _brush.Color = new Color4(1f, 0.384f, 0.141f, 0.16f * remain * opacity);
                ctx.FillRoundedRectangle(new RoundedRectangle
                {
                    Rect = new Vortice.RawRectF(hr.Left, hr.Top, hr.Right, hr.Bottom),
                    RadiusX = 6f,
                    RadiusY = 6f
                }, _brush);
                _brush.Color = new Color4(1f, 0.384f, 0.141f, 0.85f * remain * opacity);
                ctx.DrawRoundedRectangle(new RoundedRectangle
                {
                    Rect = new Vortice.RawRectF(hr.Left, hr.Top, hr.Right, hr.Bottom),
                    RadiusX = 6f,
                    RadiusY = 6f
                }, _brush, 2f);
            }

            // Fading pixel trail
            foreach (var tr in _trail)
            {
                float age = (float)((t - tr.Born) / 0.26);
                _brush.Color = new Color4(1f, 0.384f, 0.141f, Math.Max(0f, 0.52f * (1f - age)) * opacity);
                ctx.FillRectangle(new Vortice.RawRectF(tr.X - 3f, tr.Y - 3f, tr.X + 3f, tr.Y + 3f), _brush);
            }

            // Three expanding square pixelated ripples
            foreach (var rp in _ripples)
            {
                if (t < rp.Born) continue;
                float age = Math.Min(1f, (float)((t - rp.Born) / 0.55));
                float size = 10f + MathF.Floor(age * 6f) * 11f;
                float half = size / 2f;
                _brush.Color = new Color4(1f, 0.384f, 0.141f, Math.Max(0f, 1f - age) * opacity);
                ctx.DrawRectangle(new Vortice.RawRectF(rp.X - half, rp.Y - half, rp.X + half, rp.Y + half), _brush, 3f);
            }

            // Active character flying onto target & tapping, plus small PixelArrow reticle + label
            if (_pos is { } p)
            {
                if (_characterDispatched && snap.ShowCharacter)
                {
                    _charRenderer ??= new D2DCharacterRenderer();
                    float charH = 64f * snap.CharScale;
                    float charW = _charRenderer.MeasureWidth(ctx, snap.Skin, charH);

                    float targetBlend = _returning
                        ? (float)(1.0 - (kCur * kCur * (3.0 - 2.0 * kCur)))
                        : (_flying && _startedFromHome ? (float)(kCur * kCur * (3.0 - 2.0 * kCur)) : 1f);

                    float anchorY = charH * (0.5f + 0.36f * targetBlend);
                    float rawDrawX = Math.Clamp(p.X - charW * 0.5f, 4f, Math.Max(4f, hostW - charW - 4f));
                    float rawDrawY = Math.Clamp(p.Y - anchorY, 4f, Math.Max(4f, hostH - charH - 4f));

                    float tapDy = 0f;
                    float tapScale = 1f;
                    float flightTiltDeg = 0f;
                    if (_flying || _returning)
                    {
                        float dir = Math.Clamp((_flightEnd.X - _flightStart.X) / 28f, -12f, 12f);
                        flightTiltDeg = dir * MathF.Sin((float)(kCur * Math.PI));
                    }
                    else if (_arrivedAt > 0 && t - _arrivedAt < 0.22)
                    {
                        double tp = Math.Clamp((t - _arrivedAt) / 0.22, 0.0, 1.0);
                        float bounce = MathF.Sin((float)(tp * Math.PI));
                        tapDy = 6f * bounce;
                        tapScale = 1f + 0.08f * bounce;
                    }

                    var drawMood = (!_returning && (_flying || (_arrivedAt > 0 && t - _arrivedAt < 0.45)))
                        ? CharacterMood.Working
                        : snap.Mood;

                    var pivot = new Vector2(rawDrawX + charW * 0.5f, rawDrawY + charH * 0.85f);
                    var prevTx = ctx.Transform;
                    if (MathF.Abs(flightTiltDeg) > 0.05f || MathF.Abs(tapScale - 1f) > 0.002f || MathF.Abs(tapDy) > 0.05f)
                    {
                        ctx.Transform =
                            Matrix3x2.CreateScale(tapScale, tapScale, pivot) *
                            Matrix3x2.CreateRotation(flightTiltDeg * (float)Math.PI / 180f, pivot) *
                            Matrix3x2.CreateTranslation(0f, tapDy) *
                            prevTx;
                    }
                    _charRenderer.DrawCharacter(ctx, snap.Skin, drawMood, snap.InputLevel, snap.OutputLevel, t, snap.AnimSpeed, rawDrawX, rawDrawY, charH);
                    ctx.Transform = prevTx;
                }

                if (!_returning)
                {
                    D2DCharacterRenderer.DrawPixelArrow(ctx, _brush, p.X, p.Y, 2.0f, D2DCharacterRenderer.Orange, D2DCharacterRenderer.Ink);

                    if (_feedbackKind == CursorFeedbackKind.Type)
                    {
                        if (((int)(t * 4)) % 2 == 0)
                        {
                            _brush.Color = D2DCharacterRenderer.Orange;
                            ctx.FillRectangle(new Vortice.RawRectF(p.X + 18f, p.Y + 4f, p.X + 21f, p.Y + 18f), _brush);
                        }
                    }

                    if (!string.IsNullOrEmpty(_label) && _labelFormat != null)
                    {
                        if (_cachedLabelLayout == null || _cachedLabelText != _label)
                        {
                            _cachedLabelLayout?.Dispose();
                            _cachedLabelLayout = dw.CreateTextLayout(_label, _labelFormat, 240f, 24f);
                            _cachedLabelText = _label;
                        }
                        var m = _cachedLabelLayout.Metrics;
                        float px = Math.Clamp(p.X + 22f, 4f, Math.Max(4f, hostW - (m.Width + 24f)));
                        float py = Math.Clamp(p.Y + 26f, 4f, Math.Max(4f, hostH - (m.Height + 12f)));
                        float pw = m.Width + 16f;
                        float ph = m.Height + 6f;

                        _brush.Color = new Color4(0f, 0f, 0f, 0.84f * opacity);
                        ctx.FillRoundedRectangle(new RoundedRectangle
                        {
                            Rect = new Vortice.RawRectF(px, py, px + pw, py + ph),
                            RadiusX = ph / 2f,
                            RadiusY = ph / 2f
                        }, _brush);

                        _brush.Color = new Color4(1f, 1f, 1f, opacity);
                        ctx.DrawTextLayout(new Vector2(px + 8f, py + 3f), _cachedLabelLayout, _brush);
                    }
                }
            }

            if (!_flying && !_returning && !_characterDispatched && _pos == null && _trail.Count == 0 && _ripples.Count == 0)
            {
                _host?.SetActive(false);
                _host?.RequestVisibility(false);
                // After being idle for > 25s, free the full-screen swapchain & D2D COM objects cleanly.
                if (_hideAt < double.MaxValue && t - _hideAt > 25.0)
                {
                    _cachedLabelLayout?.Dispose();
                    _cachedLabelLayout = null;
                    _cachedLabelText = "";
                    _labelFormat?.Dispose();
                    _labelFormat = null;
                    _brush?.Dispose();
                    _brush = null;
                    _charRenderer?.Dispose();
                    _charRenderer = null;
                    var old = _host;
                    _host = null;
                    _ = Task.Run(() => { try { old?.Dispose(); } catch { } });
                }
            }
        }

        if (returnedHomeNow) OnReturnedHome?.Invoke();
    }

    public void Dispose()
    {
        _cachedLabelLayout?.Dispose();
        _charRenderer?.Dispose();
        _brush?.Dispose();
        _labelFormat?.Dispose();
        _host?.Dispose();
    }
}
