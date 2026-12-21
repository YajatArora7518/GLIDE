using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glide.Live;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace Glide.UI;

/// Hardware-accelerated 144+ Hz VSync-locked WPF character renderer (driven by CompositionTarget.Rendering).
/// Renders Bit, Iron Man, and Doctor Doom across all 11 unified states with parity to D2DCharacterRenderer.
public sealed class WpfCharacterView : FrameworkElement
{
    public static readonly DependencyProperty SkinProperty = DependencyProperty.Register(
        nameof(Skin), typeof(SkinKind), typeof(WpfCharacterView),
        new FrameworkPropertyMetadata(SkinKind.Iron, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MoodProperty = DependencyProperty.Register(
        nameof(Mood), typeof(CharacterMood), typeof(WpfCharacterView),
        new FrameworkPropertyMetadata(CharacterMood.Idle, FrameworkPropertyMetadataOptions.AffectsRender, OnAnimPropertyChanged));

    public static readonly DependencyProperty IsAnimatedProperty = DependencyProperty.Register(
        nameof(IsAnimated), typeof(bool), typeof(WpfCharacterView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, OnAnimPropertyChanged));

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(float), typeof(WpfCharacterView),
        new FrameworkPropertyMetadata(0f, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OutputLevelProperty = DependencyProperty.Register(
        nameof(OutputLevel), typeof(float), typeof(WpfCharacterView),
        new FrameworkPropertyMetadata(0f, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AnimationSpeedProperty = DependencyProperty.Register(
        nameof(AnimationSpeed), typeof(double), typeof(WpfCharacterView),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ArtHeightProperty = DependencyProperty.Register(
        nameof(ArtHeight), typeof(double), typeof(WpfCharacterView),
        new FrameworkPropertyMetadata(110.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public SkinKind Skin { get => (SkinKind)GetValue(SkinProperty); set => SetValue(SkinProperty, value); }
    public CharacterMood Mood { get => (CharacterMood)GetValue(MoodProperty); set => SetValue(MoodProperty, value); }
    public bool IsAnimated { get => (bool)GetValue(IsAnimatedProperty); set => SetValue(IsAnimatedProperty, value); }
    public float Level { get => (float)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public float OutputLevel { get => (float)GetValue(OutputLevelProperty); set => SetValue(OutputLevelProperty, value); }
    public double AnimationSpeed { get => (double)GetValue(AnimationSpeedProperty); set => SetValue(AnimationSpeedProperty, value); }
    public double ArtHeight { get => (double)GetValue(ArtHeightProperty); set => SetValue(ArtHeightProperty, value); }

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly Dictionary<SkinKind, (BitmapImage Image, ImageSkinMeta Meta)> Cache = new();

    private static readonly Brush OrangeBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x62, 0x24)));
    private static readonly Brush AmberBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x38)));
    private static readonly Brush InkBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x16, 0x11, 0x0E)));
    private static readonly Brush CreamBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF1, 0xE6, 0xD1)));
    private static readonly Brush ScreenBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x14, 0x0F, 0x0F)));
    private static readonly Brush RedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x59, 0x4D)));
    private static readonly Brush ScanBrush = Freeze(new SolidColorBrush(Color.FromArgb(13, 255, 255, 255)));
    private static readonly Brush VentBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xBF, 0xAD, 0x94)));
    private static readonly Brush GreenLedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x7D, 0xD9, 0x57)));
    private static readonly Brush GrayLedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)));
    private static readonly Brush LidBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2B, 0x2E, 0x30)));

    private bool _subscribed;

    public WpfCharacterView()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => UpdateSubscription();
        Unloaded += (_, _) => Unsubscribe();
        IsVisibleChanged += (_, _) => UpdateSubscription();
    }

    private static void OnAnimPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is WpfCharacterView v) v.UpdateSubscription();
    }

    private void UpdateSubscription()
    {
        bool shouldTick = IsLoaded && IsVisible && (IsAnimated || Mood != CharacterMood.Idle);
        if (shouldTick) Subscribe();
        else Unsubscribe();
    }

    private void Subscribe()
    {
        if (_subscribed) return;
        _subscribed = true;
        CompositionTarget.Rendering += OnRenderTick;
    }

    private void Unsubscribe()
    {
        if (!_subscribed) return;
        _subscribed = false;
        CompositionTarget.Rendering -= OnRenderTick;
    }

    private void OnRenderTick(object? sender, EventArgs e) => InvalidateVisual();

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private static (BitmapImage Image, ImageSkinMeta Meta)? LoadSkin(SkinKind skin)
    {
        if (skin == SkinKind.Bit) return null;
        if (Cache.TryGetValue(skin, out var hit)) return hit;
        var meta = SkinCatalog.LoadImageMeta(skin);
        if (meta == null || !File.Exists(meta.ImagePath)) return null;

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = new Uri(meta.ImagePath, UriKind.Absolute);
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();

        var entry = (bmp, meta);
        Cache[skin] = entry;
        return entry;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double h = ArtHeight;
        if (Skin == SkinKind.Bit)
        {
            double s = h / 60.0;
            return new Size(48 * s, 52 * s);
        }
        var loaded = LoadSkin(Skin);
        if (loaded == null) return new Size(h, h);
        double aspect = loaded.Value.Image.PixelWidth / Math.Max(1.0, loaded.Value.Image.PixelHeight);
        return new Size(h * aspect, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double t = Clock.Elapsed.TotalSeconds * Math.Clamp(AnimationSpeed, 0.4, 2.5);
        var skin = Skin;
        var mood = Mood;
        float level = mood == CharacterMood.Speaking ? Math.Max(OutputLevel, 0.08f) : Level;
        double h = ArtHeight;

        if (skin == SkinKind.Bit)
        {
            DrawBit(dc, mood, level, t, h / 60.0);
            return;
        }

        var loaded = LoadSkin(skin);
        if (loaded == null)
        {
            DrawBit(dc, mood, level, t, h / 60.0);
            return;
        }

        var (img, meta) = loaded.Value;
        double aspect = img.PixelWidth / Math.Max(1.0, img.PixelHeight);
        double w = h * aspect;

        bool hasRig = skin is SkinKind.Iron or SkinKind.Doom;
        double breathAmp = mood switch
        {
            CharacterMood.Cancelled => 0.004,
            CharacterMood.Error => 0.006,
            CharacterMood.Listening => hasRig ? 0.018 : 0.016,
            CharacterMood.Speaking => hasRig ? 0.013 : 0.014 + Math.Min(0.018, OutputLevel * 0.025),
            _ => 0.013
        };
        double breath = IsAnimated || mood != CharacterMood.Idle ? 1.0 + breathAmp * Math.Sin(t * (hasRig ? 2.2 : 2.0)) : 1.0;
        double rot = !IsAnimated && mood == CharacterMood.Idle ? 0.0 : mood switch
        {
            CharacterMood.Working => (skin == SkinKind.Iron ? 2.4 : 1.5) * Math.Sin(t * (hasRig ? 9.0 : 5.5)),
            CharacterMood.Looking => 1.6 * Math.Sin(t * 3.0),
            CharacterMood.Thinking => hasRig ? 0.8 * Math.Sin(t * 1.6) : 1.8 * Math.Sin(t * 1.8),
            CharacterMood.Error => hasRig ? 0.0 : 1.4 * Math.Sin(t * 12.0),
            CharacterMood.Cancelled => 0.0,
            _ => (skin == SkinKind.Doom ? 0.6 : 1.1) * Math.Sin(t * 0.9)
        };
        double floatY = hasRig || (!IsAnimated && mood == CharacterMood.Idle) ? 0.0 : mood switch
        {
            CharacterMood.Idle => -1.2 * (0.5 + 0.5 * Math.Sin(t * 1.8)),
            CharacterMood.Listening => -1.8 * (0.5 + 0.5 * Math.Sin(t * 3.4)),
            CharacterMood.Speaking => -(1.0 + Math.Min(2.8, OutputLevel * 5.0)) * Math.Abs(Math.Sin(t * 5.2)),
            CharacterMood.Working => -1.8 * Math.Abs(Math.Sin(t * 6.0)),
            CharacterMood.Done => -4.5 * Math.Abs(Math.Sin(t * 6.0)),
            _ => 0.0
        };
        double hop = mood == CharacterMood.Done && hasRig ? -4.0 * Math.Abs(Math.Sin(t * 6.0)) : floatY;

        dc.PushTransform(new TranslateTransform(0, hop));
        dc.PushTransform(new RotateTransform(rot, w / 2.0, h));
        dc.PushTransform(new ScaleTransform(breath, breath, w / 2.0, h));

        if (!hasRig && mood != CharacterMood.Idle && mood != CharacterMood.Cancelled)
        {
            var aura = mood switch
            {
                CharacterMood.Error => Color.FromRgb(255, 89, 77),
                CharacterMood.Connecting or CharacterMood.Reconnecting => Color.FromRgb(255, 184, 56),
                CharacterMood.Looking => Color.FromRgb(61, 184, 255),
                CharacterMood.Speaking => Color.FromRgb(82, 194, 255),
                CharacterMood.Done => Color.FromRgb(97, 230, 143),
                _ => Color.FromRgb(255, 98, 36)
            };
            double auraAlpha = mood is CharacterMood.Listening or CharacterMood.Speaking
                ? Math.Clamp(0.24 + level * 0.55, 0.22, 0.65)
                : 0.26 + 0.14 * Math.Sin(t * 4.0);
            DrawGlow(dc, new Point(w / 2.0, h * 0.88), Math.Max(w, h) * 0.42, aura, auraAlpha);
        }

        var rect = new Rect(0, 0, w, h);
        var eyeBase = skin == SkinKind.Iron ? Color.FromRgb(140, 235, 255) : Color.FromRgb(107, 255, 133);
        var eyeColor = mood switch
        {
            CharacterMood.Error => Color.FromRgb(255, 56, 41),
            CharacterMood.Connecting or CharacterMood.Reconnecting => Color.FromRgb(255, 199, 77),
            CharacterMood.Cancelled => Color.FromRgb((byte)(eyeBase.R * 0.6), (byte)(eyeBase.G * 0.6), (byte)(eyeBase.B * 0.6)),
            CharacterMood.Done => Color.FromRgb(242, 255, 250),
            _ => eyeBase
        };

        if (meta.Arm is { } arm)
        {
            var box = new Rect(arm.X * w, arm.Y * h, arm.Width * w, arm.Height * h);
            var hole = new GeometryGroup { FillRule = FillRule.EvenOdd };
            hole.Children.Add(new RectangleGeometry(rect));
            hole.Children.Add(new RectangleGeometry(box));
            dc.PushClip(hole);
            dc.DrawImage(img, rect);
            dc.Pop();

            double armAngle = mood switch
            {
                CharacterMood.Idle => (t % 7.0) < 1.6 ? 10.0 * Math.Sin((t % 7.0) * 2.0 * Math.PI / 0.8) : 2.0 * Math.Sin(t * 1.3),
                CharacterMood.Connecting or CharacterMood.Reconnecting => 3.0 * Math.Sin(t * 3.0),
                CharacterMood.Listening => 4.0 * Math.Sin(t * 2.5),
                CharacterMood.Thinking => -4.0 + 3.0 * Math.Sin(t * 1.5),
                CharacterMood.Looking => -2.0 + 3.0 * Math.Sin(t * 4.5),
                CharacterMood.Working => -6.0 + 2.0 * Math.Sin(t * 18.0),
                CharacterMood.Speaking => 6.0 * Math.Sin(t * 5.0),
                CharacterMood.Done => 14.0 * Math.Sin(t * 2.0 * Math.PI / 0.7),
                CharacterMood.Error => -10.0,
                CharacterMood.Cancelled => -3.0,
                _ => 0.0
            };

            dc.PushTransform(new RotateTransform(armAngle, arm.PivotX * w, arm.PivotY * h));
            dc.PushClip(new RectangleGeometry(box));
            dc.DrawImage(img, rect);
            for (int i = 0; i < meta.Lights.Count; i++)
            {
                var l = meta.Lights[i];
                var pt = new Point(l.X * w, l.Y * h);
                if (box.Contains(pt)) DrawGlow(dc, pt, l.Radius * h * 1.5, eyeColor, LightAlpha(mood, level, t, i));
            }
            dc.Pop();
            dc.Pop();
        }
        else
        {
            dc.DrawImage(img, rect);
        }

        for (int i = 0; i < meta.Lights.Count; i++)
        {
            var l = meta.Lights[i];
            var pt = new Point(l.X * w, l.Y * h);
            bool onArm = meta.Arm is { } a && new Rect(a.X * w, a.Y * h, a.Width * w, a.Height * h).Contains(pt);
            if (!onArm) DrawGlow(dc, pt, l.Radius * h * 1.55, eyeColor, LightAlpha(mood, level, t, i));
        }

        for (int i = 0; i < meta.Eyes.Count; i++)
        {
            var e = meta.Eyes[i];
            DrawGlow(dc, new Point(e.X * w, e.Y * h), meta.EyeSize * h, eyeColor, EyeAlpha(mood, level, t, i));
        }

        if (mood == CharacterMood.Looking && meta.Eyes.Count >= 2)
        {
            double minEx = meta.Eyes.Min(e => e.X) * w - h * 0.04;
            double maxEx = meta.Eyes.Max(e => e.X) * w + h * 0.04;
            double eyeY = meta.Eyes.Average(e => e.Y) * h;
            double scanPhase = (Math.Sin(t * 5.2) + 1.0) / 2.0;
            DrawGlow(dc, new Point(minEx + (maxEx - minEx) * scanPhase, eyeY), h * 0.075, eyeColor, 0.9);
        }

        if (skin == SkinKind.Doom && mood == CharacterMood.Speaking && meta.Eyes.Count >= 2)
        {
            double cx = meta.Eyes.Average(e => e.X) * w;
            double vy = meta.Eyes.Average(e => e.Y) * h + h * 0.075;
            double pulse = Math.Clamp(0.18 + OutputLevel * 0.55, 0.15, 0.65);
            DrawGlow(dc, new Point(cx, vy), h * 0.065, eyeColor, pulse);
        }

        bool blink = hasRig && meta.Eyes.Count > 0 && (mood is CharacterMood.Idle or CharacterMood.Listening) &&
                     ((t % 3.7) < 0.13 || ((t % 3.7) > 0.32 && (t % 3.7) < 0.42 && ((int)(t / 3.7) % 3 == 0)));
        if (blink)
        {
            double ew = meta.EyeCover.Width * h;
            double eh = meta.EyeCover.Height * h;
            foreach (var e in meta.Eyes)
                dc.DrawRoundedRectangle(LidBrush, null, new Rect(e.X * w - ew / 2, e.Y * h - eh / 2, ew, eh), eh / 2, eh / 2);
        }

        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private static void DrawGlow(DrawingContext dc, Point center, double r, Color c, double a)
    {
        if (a <= 0.01 || r <= 0.5) return;
        byte a0 = (byte)Math.Clamp(a * 255, 0, 255);
        byte a1 = (byte)Math.Clamp(a * 0.35 * 255, 0, 255);
        var grad = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(a0, c.R, c.G, c.B), 0.0),
                new GradientStop(Color.FromArgb(a1, c.R, c.G, c.B), 0.55),
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1.0)
            }
        };
        dc.DrawEllipse(grad, null, center, r, r);
    }

    private static double LightAlpha(CharacterMood mood, float level, double t, int index) => mood switch
    {
        CharacterMood.Idle => 0.42 + 0.16 * Math.Sin(t * 2.0 + index),
        CharacterMood.Connecting or CharacterMood.Reconnecting => 0.35 + 0.45 * (0.5 + 0.5 * Math.Sin(t * 4.5 + index)),
        CharacterMood.Listening => 0.48 + 0.52 * Math.Min(1.0, level * 3.2),
        CharacterMood.Thinking => 0.4 + 0.48 * Math.Max(0.0, Math.Sin(t * 5.0 + index * Math.PI)),
        CharacterMood.Looking => 0.6 + 0.35 * Math.Sin(t * 8.0 + index),
        CharacterMood.Working => 0.75 + 0.25 * Math.Sin(t * 14.0),
        CharacterMood.Speaking => 0.48 + 0.52 * Math.Min(1.0, level * 2.6),
        CharacterMood.Done => 0.95,
        CharacterMood.Error => 0.55 + 0.3 * Math.Sin(t * 10.0),
        CharacterMood.Cancelled => 0.25,
        _ => 0.35
    };

    private static double EyeAlpha(CharacterMood mood, float level, double t, int index) => mood switch
    {
        CharacterMood.Idle => 0.32 + 0.14 * Math.Sin(t * 1.5),
        CharacterMood.Connecting or CharacterMood.Reconnecting => 0.3 + 0.55 * (0.5 + 0.5 * Math.Sin(t * 4.5)),
        CharacterMood.Listening => 0.42 + 0.58 * Math.Min(1.0, level * 3.2),
        CharacterMood.Thinking => 0.3 + 0.65 * Math.Max(0.0, Math.Sin(t * 6.0 + index * Math.PI)),
        CharacterMood.Looking => 0.65 + 0.3 * Math.Sin(t * 7.0 + index * 1.2),
        CharacterMood.Working => 0.85,
        CharacterMood.Speaking => 0.45 + 0.55 * Math.Min(1.0, level * 2.6),
        CharacterMood.Done => 0.92,
        CharacterMood.Error => 0.88,
        CharacterMood.Cancelled => 0.22,
        _ => 0.35
    };

    private static void DrawBit(DrawingContext dc, CharacterMood mood, float level, double t, double s)
    {
        Rect R(double x, double y, double w, double h) => new(x * s, y * s, w * s, h * s);
        var antPen = new Pen(InkBrush, 2 * s) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(antPen, new Point(18 * s, 6 * s), new Point(13 * s, 0.5 * s));
        dc.DrawEllipse(mood == CharacterMood.Idle ? InkBrush : (mood is CharacterMood.Connecting or CharacterMood.Reconnecting ? AmberBrush : OrangeBrush),
            null, new Point(13 * s, 1 * s), 2 * s, 2 * s);

        dc.DrawRoundedRectangle(CreamBrush, new Pen(InkBrush, 2 * s), R(2, 5, 44, 38), 9 * s, 9 * s);
        dc.DrawRoundedRectangle(ScreenBrush, null, R(7, 9, 34, 27), 5 * s, 5 * s);
        for (double y = 10; y < 35; y += 2) dc.DrawRectangle(ScanBrush, null, R(7.5, y, 33, 0.5));

        dc.DrawRectangle(VentBrush, null, R(10, 38.5, 10, 1.6));
        var led = mood == CharacterMood.Error ? RedBrush
            : (mood is CharacterMood.Connecting or CharacterMood.Reconnecting ? AmberBrush
            : (mood == CharacterMood.Cancelled ? GrayLedBrush : GreenLedBrush));
        dc.DrawRectangle(led, null, R(34, 38, 3, 3));
        dc.DrawRoundedRectangle(InkBrush, null, R(11, 43, 5, 6), 2 * s, 2 * s);
        dc.DrawRoundedRectangle(InkBrush, null, R(32, 43, 5, 6), 2 * s, 2 * s);

        var glow = mood == CharacterMood.Error ? RedBrush
            : (mood is CharacterMood.Connecting or CharacterMood.Reconnecting ? AmberBrush : OrangeBrush);
        void Px(int x, int y) => dc.DrawRectangle(glow, null, R(9 + x * 2.5, 10.5 + y * 2.5, 2.6, 2.6));
        void Eyes(int dx = 0, bool open = true)
        {
            if (open) { foreach (var (ex, ey) in new[] { (3, 2), (4, 2), (3, 3), (4, 3), (8, 2), (9, 2), (8, 3), (9, 3) }) Px(ex + dx, ey); }
            else { foreach (int ex in new[] { 3, 4, 8, 9 }) Px(ex + dx, 3); }
        }

        int tick = (int)(t / (mood is CharacterMood.Listening or CharacterMood.Speaking ? 0.12 : 0.26));
        switch (mood)
        {
            case CharacterMood.Idle:
                Eyes(open: tick % 12 != 0);
                for (int x = 5; x <= 7; x++) Px(x, 6);
                break;
            case CharacterMood.Connecting:
            case CharacterMood.Reconnecting:
                Eyes();
                Px(4 + (tick % 4), 6);
                break;
            case CharacterMood.Listening:
                for (int i = 0; i < 7; i++)
                {
                    double wob = (Math.Sin(t * 7.5 + i * 1.4) + 1.0) / 2.0;
                    int bh = Math.Max(1, (int)((level * 9.0 + 1.5) * (0.45 + 0.55 * wob)));
                    for (int k = 0; k < Math.Min(6, bh); k++) Px(2 + i + (i > 2 ? 1 : 0), 6 - k);
                }
                break;
            case CharacterMood.Thinking:
                int d = new[] { 0, 1, 2, 1 }[tick % 4] - 1;
                Eyes(d);
                Px(5, 6); Px(6, 6);
                break;
            case CharacterMood.Looking:
                int scan = new[] { -1, 0, 1, 0 }[tick % 4];
                Eyes(scan);
                Px(2 + (tick % 8), 6);
                break;
            case CharacterMood.Working:
                Eyes();
                for (int x = 5; x <= 7; x++) Px(x, 6);
                if (tick % 2 == 0) Px(10, 6);
                break;
            case CharacterMood.Speaking:
                Eyes();
                if (level > 0.12f || tick % 2 == 0) { for (int x = 5; x <= 7; x++) { Px(x, 5); Px(x, 6); } }
                else { for (int x = 5; x <= 7; x++) Px(x, 6); }
                break;
            case CharacterMood.Done:
                foreach (var (ex, ey) in new[] { (3, 3), (4, 2), (5, 3), (7, 3), (8, 2), (9, 3) }) Px(ex, ey);
                foreach (var (mx, my) in new[] { (4, 5), (5, 6), (6, 6), (7, 6), (8, 5) }) Px(mx, my);
                break;
            case CharacterMood.Cancelled:
                Eyes(open: false);
                for (int x = 5; x <= 7; x++) Px(x, 6);
                break;
            case CharacterMood.Error:
                foreach (var (ex, ey) in new[] { (3, 2), (5, 2), (4, 3), (3, 4), (5, 4), (7, 2), (9, 2), (8, 3), (7, 4), (9, 4) }) Px(ex, ey);
                for (int x = 5; x <= 7; x++) Px(x, 6);
                break;
        }
    }
}
