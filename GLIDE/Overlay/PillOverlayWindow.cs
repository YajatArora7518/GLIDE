using System.Numerics;
using System.Windows.Forms;
using Glide.Automation;
using Glide.Core;
using Glide.Live;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Glide.Overlay;

/// 600x90 top-center floating character + speech bubble DirectComposition window.
/// Animates at native 144+ Hz GPU refresh rate, passes clicks through transparent areas,
/// never steals focus, and can be dragged to any monitor.
public sealed class PillOverlayWindow : IDisposable
{
    private const int PanelWidth = 680;
    private const int PanelHeight = 128;
    private const float CharCenterOffsetX = 300f;

    private readonly SessionController _controller;
    private readonly D2DCharacterRenderer _renderer = new();
    private GpuSurfaceHost? _host;
    private ID2D1SolidColorBrush? _brush;
    private IDWriteTextFormat? _titleFormat;
    private IDWriteTextFormat? _subFormat;
    private IDWriteTextLayout? _cachedTitleLayout;
    private string _cachedTitleText = "";
    private float _cachedTitleMaxW = -1f;
    private IDWriteTextLayout? _cachedSubLayout;
    private string _cachedSubText = "";
    private float _cachedSubMaxW = -1f;
    private IDWriteTextLayout? _cachedAllowLayout;
    private IDWriteTextLayout? _cachedDenyLayout;
    private ID2D1PathGeometry? _tailGeo;

    private CancellationTokenSource? _hideCts;
    private bool _hover;
    private bool _dragging;
    private bool _dragMoved;
    private int _dragStartMouseX, _dragStartMouseY;
    private int _dragStartWinX, _dragStartWinY;
    private float _animBw;
    private Vortice.RawRectF _allowHitRect;
    private Vortice.RawRectF _denyHitRect;
    private bool _hasConfirmButtons;

    // Hitboxes updated each frame in panel client coordinates
    private Vortice.RawRectF _charHitRect = new(268, 12, 336, 116);
    private Vortice.RawRectF _stopHitRect;
    private bool _hasStopButton;

    private float _cachedCharScale = 1f;
    private float _cachedAnimSpeed = 1f;
    private float _cachedOverlayOpacity = 1f;
    private bool _cachedLiveTranscription = true;
    private volatile bool _cachedShowChar = true;

    public PillOverlayWindow(SessionController controller)
    {
        _controller = controller;
        RefreshCachedSettings();
        _controller.StateChanged += OnStateChanged;
        AppSettings.Changed += OnSettingsChanged;
    }

    private void RefreshCachedSettings()
    {
        _cachedCharScale = Math.Clamp((float)AppSettings.Read(d => d.CharacterScale), 0.7f, 1.5f);
        _cachedAnimSpeed = Math.Clamp((float)AppSettings.Read(d => d.AnimationSpeed), 0.5f, 2.0f);
        _cachedOverlayOpacity = Math.Clamp((float)AppSettings.Read(d => d.OverlayOpacity), 0.4f, 1.0f);
        _cachedLiveTranscription = AppSettings.Read(d => d.LiveTranscription);
        _cachedShowChar = CharacterModeExtensions.Parse(AppSettings.Read(d => d.CharacterMode)) != CharacterMode.Hidden;
    }

    public void Initialize()
    {
        if (_host != null) return;
        var (x, y) = ComputeInitialOrigin();
        _host = new GpuSurfaceHost("GlidePill", x, y, PanelWidth, PanelHeight, clickThrough: false);
        _host.InitializeResources = (_, dw) =>
        {
            _titleFormat = dw.CreateTextFormat("Segoe UI", FontWeight.SemiBold, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, 12.5f);
            _subFormat = dw.CreateTextFormat("Segoe UI", FontWeight.Medium, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, 11f);
        };
        _host.HitTest = (mx, my) =>
            PointIn(mx, my, _charHitRect)
            || (_hasStopButton && PointIn(mx, my, _stopHitRect))
            || (_hasConfirmButtons && (PointIn(mx, my, _allowHitRect) || PointIn(mx, my, _denyHitRect)));
        _host.MouseDown = OnMouseDown;
        _host.MouseMove = OnMouseMove;
        _host.MouseUp = OnMouseUp;
        _host.MouseLeave = () => { _hover = false; };
        _host.CaptureLost = () => { _dragging = false; _dragMoved = false; };
        _host.RenderFrame = Render;

        CursorOverlayWindow.Shared.CharacterStateProvider = () =>
            new CursorOverlayWindow.CharacterRenderSnapshot(
                _cachedShowChar,
                _controller.Skin,
                _controller.Phase,
                _controller.Level,
                _controller.OutputLevel,
                _cachedCharScale,
                _cachedAnimSpeed);
        CursorOverlayWindow.Shared.OnReturnedHome = () => _host?.Wake();

        UpdateHomeCursor();
        UpdateVisibility();
    }

    public void ForceHide()
    {
        _hideCts?.Cancel();
        _hideCts = null;
        _dragging = false;
        _dragMoved = false;
        _host?.SetActive(false);
        _host?.Hide();
    }

    private static bool PointIn(int x, int y, Vortice.RawRectF r) =>
        x >= r.Left && x <= r.Right && y >= r.Top && y <= r.Bottom;

    private (int X, int Y) ComputeInitialOrigin()
    {
        var savedX = AppSettings.Read(d => d.PillX);
        var savedY = AppSettings.Read(d => d.PillY);
        if (savedX.HasValue && savedY.HasValue)
        {
            var charRect = new System.Drawing.Rectangle((int)savedX.Value + 270, (int)savedY.Value, 80, 90);
            if (Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(charRect)))
                return ((int)savedX.Value, (int)savedY.Value);
        }
        var primary = Screen.PrimaryScreen?.WorkingArea ?? ScreenCapture.Bounds;
        return (primary.Left + (primary.Width - PanelWidth) / 2, primary.Top + 4);
    }

    public void ResetPosition()
    {
        AppSettings.Update("pillOrigin", d => { d.PillX = null; d.PillY = null; });
        var (x, y) = ComputeInitialOrigin();
        _host?.SetPosition(x, y);
        UpdateHomeCursor();
    }

    private void UpdateHomeCursor()
    {
        if (_host == null) return;
        CursorOverlayWindow.Shared.Home = new Vector2(_host.X + CharCenterOffsetX, _host.Y + PanelHeight / 2f);
    }

    private void OnSettingsChanged(string prop)
    {
        RefreshCachedSettings();
        if (prop == "CharacterMode")
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(UpdateVisibility);
        _host?.Wake();
    }

    private void OnStateChanged()
    {
        UpdateVisibility();
        _host?.Wake();
    }

    public void UpdateVisibility()
    {
        if (_host == null) return;
        var mode = CharacterModeExtensions.Parse(AppSettings.Read(d => d.CharacterMode));
        bool busy = _controller.On || _controller.Phase != CharacterMood.Idle
            || _controller.PendingConfirmation != null;
        bool show = mode switch
        {
            CharacterMode.Always => true,
            CharacterMode.Hidden => false,
            _ => busy
        };

        if (show)
        {
            _hideCts?.Cancel();
            _hideCts = null;
            if (!_host.Visible) _host.Show();
            _host.SetActive(true);
        }
        else if (_host.Visible && _hideCts == null)
        {
            int delayMs = mode == CharacterMode.Hidden ? 0 : 4000;
            _hideCts = new CancellationTokenSource();
            var tok = _hideCts.Token;
            _ = Task.Delay(delayMs, tok).ContinueWith(t =>
            {
                if (t.IsCanceled) return;
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    _hideCts = null;
                    bool still = _controller.On || _controller.Phase == CharacterMood.Done
                        || _controller.PendingConfirmation != null;
                    var curMode = CharacterModeExtensions.Parse(AppSettings.Read(d => d.CharacterMode));
                    if (curMode == CharacterMode.Hidden || !still)
                    {
                        _host?.SetActive(false);
                        _host?.Hide();
                    }
                });
            });
        }
    }

    private void OnMouseDown(int x, int y)
    {
        if (_host == null) return;
        if (_hasConfirmButtons)
        {
            if (PointIn(x, y, _allowHitRect)) { _controller.ResolveConfirmation(true); return; }
            if (PointIn(x, y, _denyHitRect)) { _controller.ResolveConfirmation(false); return; }
        }
        if (_hasStopButton && PointIn(x, y, _stopHitRect))
        {
            _controller.Stop();
            return;
        }
        var pt = System.Windows.Forms.Cursor.Position;
        _dragging = true;
        _dragMoved = false;
        _dragStartMouseX = pt.X;
        _dragStartMouseY = pt.Y;
        _dragStartWinX = _host.X;
        _dragStartWinY = _host.Y;
    }

    private void OnMouseMove(int x, int y)
    {
        _hover = PointIn(x, y, _charHitRect)
            || (_hasConfirmButtons && (PointIn(x, y, _allowHitRect) || PointIn(x, y, _denyHitRect)));
        if (!_dragging || _host == null) return;
        var pt = System.Windows.Forms.Cursor.Position;
        int dx = pt.X - _dragStartMouseX;
        int dy = pt.Y - _dragStartMouseY;
        if (!_dragMoved && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4)) _dragMoved = true;
        if (_dragMoved)
        {
            _host.SetPosition(_dragStartWinX + dx, _dragStartWinY + dy);
            UpdateHomeCursor();
        }
    }

    private void OnMouseUp(int x, int y)
    {
        if (!_dragging) return;
        _dragging = false;
        if (_dragMoved && _host != null)
        {
            int nx = _host.X, ny = _host.Y;
            AppSettings.Update("pillOrigin", d => { d.PillX = nx; d.PillY = ny; });
            UpdateHomeCursor();
            TraceLog.Log("pill_moved", new Dictionary<string, object?> { ["x"] = nx, ["y"] = ny });
        }
        else if (PointIn(x, y, _charHitRect))
        {
            _controller.Toggle();
        }
    }

    private CharacterMood CurrentMood() => _controller.Phase;

    private string CurrentTitle()
    {
        if (_controller.PendingConfirmation is string pending) return pending;
        if (!string.IsNullOrEmpty(_controller.Problem)) return _controller.Problem;
        return _controller.Phase switch
        {
            CharacterMood.Idle => $"Hold {HotKeyManager.CurrentLabel} to talk",
            CharacterMood.Connecting => "Connecting…",
            CharacterMood.Reconnecting => $"Reconnecting ({_controller.ReconnectAttempts}/3)…",
            CharacterMood.Listening => !string.IsNullOrEmpty(_controller.Heard) && _cachedLiveTranscription
                ? _controller.Heard
                : (_controller.Mode == SessionMode.HandsFree ? "Listening…" : (_controller.MicOpen ? "Listening… let go to send" : $"Hold {HotKeyManager.CurrentLabel} to talk")),
            CharacterMood.Thinking => "Thinking…",
            CharacterMood.Looking => string.IsNullOrEmpty(_controller.ActionText) ? "Looking at the screen…" : _controller.ActionText,
            CharacterMood.Working => string.IsNullOrEmpty(_controller.ActionText) ? "Working…" : _controller.ActionText,
            CharacterMood.Speaking => string.IsNullOrEmpty(_controller.Said) ? "Speaking…" : _controller.Said,
            CharacterMood.Done => string.IsNullOrEmpty(_controller.Said) ? "Done" : _controller.Said,
            CharacterMood.Error => _controller.Problem ?? "Something went wrong",
            CharacterMood.Cancelled => "Cancelled",
            _ => ""
        };
    }

    private string? CurrentSubtitle()
    {
        if (_controller.PendingConfirmation != null)
            return "Confirm before Glide runs sensitive action";
        bool showTranscript = _cachedLiveTranscription;
        string stepPrefix = _controller.StepTotal > 1 && _controller.StepIndex > 0
            ? $"Step {Math.Clamp(_controller.StepIndex, 1, _controller.StepTotal)}/{_controller.StepTotal}"
            : "";

        return _controller.Phase switch
        {
            CharacterMood.Idle => "Tap for hands-free · say “bas” to stop",
            CharacterMood.Listening when _controller.Mode == SessionMode.HandsFree && (!showTranscript || string.IsNullOrEmpty(_controller.Heard))
                => $"Hands-free · say “bas” or tap {HotKeyManager.CurrentLabel} to stop",
            CharacterMood.Connecting or CharacterMood.Reconnecting => _controller.ActionText,
            CharacterMood.Thinking or CharacterMood.Looking or CharacterMood.Working or CharacterMood.Speaking =>
                (!string.IsNullOrEmpty(stepPrefix), showTranscript && !string.IsNullOrEmpty(_controller.Heard)) switch
                {
                    (true, true) => $"{stepPrefix} · “{_controller.Heard}”",
                    (true, false) => stepPrefix,
                    (false, true) => $"“{_controller.Heard}”",
                    _ => null
                },
            _ => null
        };
    }

    private string? CurrentBubble(string title)
    {
        if (_controller.PendingConfirmation != null || _controller.IsDevPreview) return title;
        if (_controller.Phase is CharacterMood.Error or CharacterMood.Cancelled or CharacterMood.Done)
            return title;
        if (!_controller.On)
            return _hover ? $"Hold {HotKeyManager.CurrentLabel} to talk · drag me anywhere" : null;
        return title;
    }

    private void Render(ID2D1DeviceContext ctx, IDWriteFactory dw, double t)
    {
        _brush ??= ctx.CreateSolidColorBrush(D2DCharacterRenderer.Ink);
        _titleFormat ??= dw.CreateTextFormat("Segoe UI", FontWeight.SemiBold, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, 12.5f);
        _subFormat ??= dw.CreateTextFormat("Segoe UI", FontWeight.Medium, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, 11f);
        var skin = _controller.Skin;
        var mood = CurrentMood();
        float charScale = _cachedCharScale;
        float animSpeed = _cachedAnimSpeed;
        float overlayOpacity = _cachedOverlayOpacity;

        // Target compact 64 logical px miniature height across all 14 approved characters (preserves aspect ratio & zero crop).
        float charH = 64f * charScale;
        float charW = _renderer.MeasureWidth(ctx, skin, charH);
        float charX = CharCenterOffsetX - charW / 2f;
        float charY = (PanelHeight - charH) / 2f;
        if (mood == CharacterMood.Done && skin == SkinKind.Bit) charY -= 3f * charScale;

        _charHitRect = new Vortice.RawRectF(charX - 6f, charY - 4f, charX + charW + 6f, charY + charH + 4f);
        if (!CursorOverlayWindow.Shared.IsCharacterAway)
            _renderer.DrawCharacter(ctx, skin, mood, _controller.Level, _controller.OutputLevel, t, animSpeed, charX, charY, charH);

        var title = CurrentTitle();
        var bubble = CurrentBubble(title);
        if (string.IsNullOrEmpty(bubble) || _titleFormat == null || _subFormat == null)
        {
            _hasStopButton = false;
            _hasConfirmButtons = false;
            _animBw = 0f;
            _host?.SetInteractiveRegion(new System.Drawing.Rectangle(
                (int)MathF.Floor(_charHitRect.Left),
                (int)MathF.Floor(_charHitRect.Top),
                (int)MathF.Ceiling(_charHitRect.Right - _charHitRect.Left),
                (int)MathF.Ceiling(_charHitRect.Bottom - _charHitRect.Top)));
            return;
        }

        bool hasConfirm = _controller.PendingConfirmation != null;
        bool hasWave = mood is CharacterMood.Listening or CharacterMood.Speaking && !hasConfirm;
        bool hasDots = mood is CharacterMood.Connecting or CharacterMood.Reconnecting or CharacterMood.Thinking or CharacterMood.Looking && !hasConfirm;
        float leadPad = (hasWave || hasDots) ? 26f : 0f;

        var sub = (_controller.On || mood == CharacterMood.Done || hasConfirm) ? CurrentSubtitle() : null;
        float maxTextW = (_controller.On || hasConfirm) ? 220f : 245f;

        if (_cachedTitleLayout == null || _cachedTitleText != bubble || Math.Abs(_cachedTitleMaxW - maxTextW) > 0.5f)
        {
            _cachedTitleLayout?.Dispose();
            _cachedTitleLayout = dw.CreateTextLayout(bubble, _titleFormat, maxTextW, 42f);
            _cachedTitleLayout.TextAlignment = TextAlignment.Leading;
            _cachedTitleLayout.WordWrapping = WordWrapping.Wrap;
            _cachedTitleText = bubble;
            _cachedTitleMaxW = maxTextW;
        }
        var tm = _cachedTitleLayout.Metrics;

        float subH = 0, subW = 0;
        if (!string.IsNullOrEmpty(sub))
        {
            if (_cachedSubLayout == null || _cachedSubText != sub || Math.Abs(_cachedSubMaxW - maxTextW) > 0.5f)
            {
                _cachedSubLayout?.Dispose();
                _cachedSubLayout = dw.CreateTextLayout(sub, _subFormat, maxTextW, 18f);
                _cachedSubLayout.WordWrapping = WordWrapping.NoWrap;
                var st = new Trimming { Granularity = TrimmingGranularity.Character };
                using var ell = dw.CreateEllipsisTrimmingSign(_subFormat);
                _cachedSubLayout.SetTrimming(st, ell);
                _cachedSubText = sub;
                _cachedSubMaxW = maxTextW;
            }
            subH = _cachedSubLayout.Metrics.Height + 2f;
            subW = Math.Min(maxTextW, _cachedSubLayout.Metrics.Width);
        }

        float textW = Math.Min(maxTextW, Math.Max(tm.Width, subW));
        float stopSpace = (_controller.On || _controller.IsDevPreview) && !hasConfirm ? 30f : 0f;
        float confirmH = hasConfirm ? 28f : 0f;
        float progressH = (_controller.StepTotal > 1 && _controller.StepIndex > 0 && !hasConfirm) ? 5f : 0f;

        float targetBw = Math.Min(315f, Math.Max(hasConfirm ? 200f : 0f, textW + leadPad + 24f + stopSpace));
        _animBw = _animBw <= 1f ? targetBw : _animBw + (targetBw - _animBw) * 0.28f;
        float bw = _animBw;
        float bh = Math.Max(34f, tm.Height + subH + confirmH + progressH + 16f);
        float bx = charX + charW + 10f;
        float by = Math.Max(6f, (PanelHeight - bh) / 2f);

        var bRect = new Vortice.RawRectF(bx, by, bx + bw, by + bh);
        var bRr = new RoundedRectangle { Rect = bRect, RadiusX = 12f, RadiusY = 12f };

        // Speech bubble background + tail (cached geometry translated via GPU transform -> zero per-frame allocations)
        _brush.Color = new Color4(1f, 1f, 1f, 0.97f * overlayOpacity);
        ctx.FillRoundedRectangle(bRr, _brush);
        float tailY = Math.Min(by + 18f, by + bh / 2f);
        if (_tailGeo == null)
        {
            _tailGeo = ctx.Factory.CreatePathGeometry();
            using var sink = _tailGeo.Open();
            sink.BeginFigure(new Vector2(1f, -5f), FigureBegin.Filled);
            sink.AddLine(new Vector2(-6f, 0f));
            sink.AddLine(new Vector2(1f, 5f));
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }
        var oldTx = ctx.Transform;
        ctx.Transform = Matrix3x2.CreateTranslation(bx, tailY) * oldTx;
        ctx.FillGeometry(_tailGeo, _brush);
        ctx.Transform = oldTx;

        _brush.Color = new Color4(0.086f, 0.067f, 0.055f, 0.14f * overlayOpacity);
        ctx.DrawRoundedRectangle(bRr, _brush, 1f);

        // Live waveform or animated thinking dots on left side of bubble
        float textLeft = bx + 11f + leadPad;
        if (hasWave)
        {
            float lvl = mood == CharacterMood.Speaking ? Math.Max(_controller.OutputLevel, 0.14f) : Math.Max(_controller.Level, 0.08f);
            float baseX = bx + 11f;
            float midY = by + 17f;
            _brush.Color = mood == CharacterMood.Speaking
                ? new Color4(0.18f, 0.56f, 0.95f, overlayOpacity)
                : new Color4(1f, 0.384f, 0.141f, overlayOpacity);
            for (int b = 0; b < 5; b++)
            {
                float wave = 0.45f + 0.55f * MathF.Sin((float)(t * 8.5 * animSpeed) + b * 1.1f);
                float barH = Math.Clamp((4f + 13f * lvl * wave), 3f, 16f);
                float x0 = baseX + b * 4f;
                ctx.FillRoundedRectangle(new RoundedRectangle
                {
                    Rect = new Vortice.RawRectF(x0, midY - barH / 2f, x0 + 2.4f, midY + barH / 2f),
                    RadiusX = 1.2f,
                    RadiusY = 1.2f
                }, _brush);
            }
        }
        else if (hasDots)
        {
            float baseX = bx + 11f;
            float midY = by + 17f;
            for (int d = 0; d < 3; d++)
            {
                float phase = (float)((t * 2.8 * animSpeed - d * 0.22) % 1.0);
                float pulse = 0.35f + 0.65f * MathF.Max(0f, MathF.Sin(phase * MathF.PI));
                _brush.Color = mood == CharacterMood.Looking
                    ? new Color4(0.24f, 0.72f, 1f, pulse * overlayOpacity)
                    : new Color4(1f, 0.384f, 0.141f, pulse * overlayOpacity);
                ctx.FillEllipse(new Ellipse(new Vector2(baseX + d * 6.5f + 2.5f, midY), 2.3f, 2.3f), _brush);
            }
        }

        // Title Text
        _brush.Color = mood switch
        {
            CharacterMood.Error => new Color4(0.8f, 0.15f, 0.1f, overlayOpacity),
            CharacterMood.Cancelled => new Color4(0.45f, 0.42f, 0.40f, overlayOpacity),
            _ => new Color4(D2DCharacterRenderer.Ink.R, D2DCharacterRenderer.Ink.G, D2DCharacterRenderer.Ink.B, overlayOpacity)
        };
        ctx.DrawTextLayout(new Vector2(textLeft, by + 7f), _cachedTitleLayout, _brush);

        if (!string.IsNullOrEmpty(sub) && _cachedSubLayout != null)
        {
            _brush.Color = new Color4(0.086f, 0.067f, 0.055f, 0.58f * overlayOpacity);
            ctx.DrawTextLayout(new Vector2(textLeft, by + 7f + tm.Height + 2f), _cachedSubLayout, _brush);
        }

        // Inline Allow / Deny confirmation buttons
        if (hasConfirm)
        {
            _hasStopButton = false;
            _hasConfirmButtons = true;
            float btnY = by + bh - 26f;
            _allowHitRect = new Vortice.RawRectF(bx + 11f, btnY, bx + 75f, btnY + 20f);
            _denyHitRect = new Vortice.RawRectF(bx + 83f, btnY, bx + 145f, btnY + 20f);

            _brush.Color = new Color4(1f, 0.384f, 0.141f, overlayOpacity);
            ctx.FillRoundedRectangle(new RoundedRectangle { Rect = _allowHitRect, RadiusX = 6f, RadiusY = 6f }, _brush);
            _brush.Color = new Color4(1f, 1f, 1f, overlayOpacity);
            if (_cachedAllowLayout == null)
            {
                _cachedAllowLayout = dw.CreateTextLayout("Allow", _subFormat, 64f, 20f);
                _cachedAllowLayout.TextAlignment = TextAlignment.Center;
            }
            ctx.DrawTextLayout(new Vector2(_allowHitRect.Left, btnY + 2.5f), _cachedAllowLayout, _brush);

            _brush.Color = new Color4(0.086f, 0.067f, 0.055f, 0.12f * overlayOpacity);
            ctx.FillRoundedRectangle(new RoundedRectangle { Rect = _denyHitRect, RadiusX = 6f, RadiusY = 6f }, _brush);
            _brush.Color = new Color4(0.086f, 0.067f, 0.055f, 0.85f * overlayOpacity);
            if (_cachedDenyLayout == null)
            {
                _cachedDenyLayout = dw.CreateTextLayout("Deny", _subFormat, 62f, 20f);
                _cachedDenyLayout.TextAlignment = TextAlignment.Center;
            }
            ctx.DrawTextLayout(new Vector2(_denyHitRect.Left, btnY + 2.5f), _cachedDenyLayout, _brush);
        }
        else
        {
            _hasConfirmButtons = false;
            if (_controller.On)
            {
                float sx = bx + bw - 29f;
                float sy = by + (bh - 22f) / 2f;
                _stopHitRect = new Vortice.RawRectF(sx, sy, sx + 22f, sy + 22f);
                _hasStopButton = true;

                _brush.Color = new Color4(0.086f, 0.067f, 0.055f, 0.08f * overlayOpacity);
                ctx.FillEllipse(new Ellipse(new Vector2(sx + 11f, sy + 11f), 11f, 11f), _brush);
                _brush.Color = new Color4(D2DCharacterRenderer.Ink.R, D2DCharacterRenderer.Ink.G, D2DCharacterRenderer.Ink.B, overlayOpacity);
                ctx.FillRectangle(new Vortice.RawRectF(sx + 7.5f, sy + 7.5f, sx + 14.5f, sy + 14.5f), _brush);
            }
            else
            {
                _hasStopButton = false;
            }
        }

        // Multi-step progress bar along bottom edge
        if (progressH > 0f)
        {
            float frac = Math.Clamp((float)_controller.StepIndex / _controller.StepTotal, 0f, 1f);
            float py = by + bh - 4.5f;
            float pw = Math.Max(20f, bw - 22f);
            _brush.Color = new Color4(0.086f, 0.067f, 0.055f, 0.1f * overlayOpacity);
            ctx.FillRoundedRectangle(new RoundedRectangle
            {
                Rect = new Vortice.RawRectF(bx + 11f, py, bx + 11f + pw, py + 2.5f),
                RadiusX = 1.2f,
                RadiusY = 1.2f
            }, _brush);
            _brush.Color = new Color4(1f, 0.384f, 0.141f, overlayOpacity);
            ctx.FillRoundedRectangle(new RoundedRectangle
            {
                Rect = new Vortice.RawRectF(bx + 11f, py, bx + 11f + pw * frac, py + 2.5f),
                RadiusX = 1.2f,
                RadiusY = 1.2f
            }, _brush);
        }

        var charRegion = new System.Drawing.Rectangle(
            (int)MathF.Floor(_charHitRect.Left),
            (int)MathF.Floor(_charHitRect.Top),
            (int)MathF.Ceiling(_charHitRect.Right - _charHitRect.Left),
            (int)MathF.Ceiling(_charHitRect.Bottom - _charHitRect.Top));
        var bubbleRegion = new System.Drawing.Rectangle(
            (int)MathF.Floor(bx - 8f),
            (int)MathF.Floor(by - 2f),
            (int)MathF.Ceiling(bw + 10f),
            (int)MathF.Ceiling(bh + 4f));
        _host?.SetInteractiveRegion(charRegion, bubbleRegion);
    }

    public void Dispose()
    {
        _controller.StateChanged -= OnStateChanged;
        AppSettings.Changed -= OnSettingsChanged;
        CursorOverlayWindow.Shared.CharacterStateProvider = null;
        CursorOverlayWindow.Shared.OnReturnedHome = null;
        _hideCts?.Cancel();
        _cachedTitleLayout?.Dispose();
        _cachedSubLayout?.Dispose();
        _cachedAllowLayout?.Dispose();
        _cachedDenyLayout?.Dispose();
        _tailGeo?.Dispose();
        _brush?.Dispose();
        _titleFormat?.Dispose();
        _subFormat?.Dispose();
        _renderer.Dispose();
        _host?.Dispose();
    }
}
