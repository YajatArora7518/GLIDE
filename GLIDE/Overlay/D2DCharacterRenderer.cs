using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Numerics;
using Glide.Live;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using AlphaMode = Vortice.DCommon.AlphaMode;

namespace Glide.Overlay;

/// High-FPS Direct2D renderer for PixelArrow, Bit CRT TV, and animated Iron Man / Doctor Doom skins
/// supporting all 11 unified character states.
public sealed class D2DCharacterRenderer : IDisposable
{
    public static readonly Color4 Orange = new(1f, 0.384f, 0.141f, 1f);
    public static readonly Color4 Ink = new(0.086f, 0.067f, 0.055f, 1f);
    public static readonly Color4 Cream = new(0.945f, 0.90f, 0.82f, 1f);
    public static readonly Color4 ScreenDark = new(0.08f, 0.06f, 0.06f, 1f);
    public static readonly Color4 RedAlert = new(1f, 0.35f, 0.3f, 1f);
    public static readonly Color4 AmberAlert = new(1f, 0.72f, 0.22f, 1f);

    private static readonly string[] ArrowRows =
    {
        "X..........", "XX.........", "XOX........", "XOOX.......", "XOOOX......", "XOOOOX.....",
        "XOOOOOX....", "XOOOOOOX...", "XOOOOOOOX..", "XOOOOOOOOX.", "XOOOOOXXXXX", "XOOXOOX....",
        "XOX.XOOX...", "XX..XOOX...", "X....XOOX..", ".....XOOX..", "......XX...",
    };

    private readonly Dictionary<SkinKind, (ID2D1Bitmap Bitmap, ImageSkinMeta Meta)> _skins = new();
    private ID2D1SolidColorBrush? _brush;

    private ID2D1SolidColorBrush Brush(ID2D1DeviceContext ctx, Color4 c)
    {
        _brush ??= ctx.CreateSolidColorBrush(c);
        _brush.Color = c;
        return _brush;
    }

    public static void DrawPixelArrow(ID2D1DeviceContext ctx, ID2D1SolidColorBrush brush, float ox, float oy, float cell, Color4 fill, Color4 outline)
    {
        for (int y = 0; y < ArrowRows.Length; y++)
        {
            var row = ArrowRows[y];
            for (int x = 0; x < row.Length; x++)
            {
                char ch = row[x];
                if (ch == '.') continue;
                brush.Color = ch == 'O' ? fill : outline;
                ctx.FillRectangle(new Vortice.RawRectF(ox + x * cell, oy + y * cell, ox + (x + 1) * cell + 0.25f, oy + (y + 1) * cell + 0.25f), brush);
            }
        }
    }

    private (ID2D1Bitmap Bitmap, ImageSkinMeta Meta)? EnsureSkin(ID2D1DeviceContext ctx, SkinKind skin)
    {
        if (skin == SkinKind.Bit) return null;
        if (_skins.TryGetValue(skin, out var cached)) return cached;

        var meta = SkinCatalog.LoadImageMeta(skin);
        if (meta == null || !File.Exists(meta.ImagePath)) return null;

        using var sysBmp = new Bitmap(meta.ImagePath);
        var rect = new Rectangle(0, 0, sysBmp.Width, sysBmp.Height);
        var data = sysBmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var props = new BitmapProperties(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Premultiplied), 96f, 96f);
            var d2dBmp = ctx.CreateBitmap(new SizeI(sysBmp.Width, sysBmp.Height), data.Scan0, (uint)data.Stride, props);
            var entry = (d2dBmp, meta);
            _skins[skin] = entry;
            return entry;
        }
        finally
        {
            sysBmp.UnlockBits(data);
        }
    }

    public float MeasureWidth(ID2D1DeviceContext ctx, SkinKind skin, float height)
    {
        if (skin == SkinKind.Bit) return 48f * (height / 52f);
        var loaded = EnsureSkin(ctx, skin);
        if (loaded == null) return height;
        var sz = loaded.Value.Bitmap.Size;
        return height * (sz.Width / Math.Max(1f, sz.Height));
    }

    public void DrawCharacter(
        ID2D1DeviceContext ctx,
        SkinKind skin,
        CharacterMood mood,
        float inputLevel,
        float outputLevel,
        double timeSec,
        double animSpeed,
        float ox,
        float oy,
        float height)
    {
        double t = timeSec * Math.Clamp(animSpeed, 0.4, 2.5);
        float level = mood == CharacterMood.Speaking ? Math.Max(outputLevel, 0.08f) : inputLevel;

        if (skin == SkinKind.Bit)
        {
            DrawBit(ctx, mood, level, t, ox, oy, height / 52f);
            return;
        }

        var loaded = EnsureSkin(ctx, skin);
        if (loaded == null)
        {
            DrawBit(ctx, mood, level, t, ox, oy, height / 52f);
            return;
        }

        var (bmp, meta) = loaded.Value;
        float aspect = bmp.Size.Width / Math.Max(1f, bmp.Size.Height);
        float w = height * aspect;

        // Restrained, detail-preserving transforms across all 11 states
        bool hasRig = skin is SkinKind.Iron or SkinKind.Doom;
        float breathAmp = mood switch
        {
            CharacterMood.Cancelled => 0.004f,
            CharacterMood.Error => 0.006f,
            CharacterMood.Listening => hasRig ? 0.018f : 0.016f,
            CharacterMood.Speaking => hasRig ? 0.013f : 0.014f + Math.Min(0.018f, outputLevel * 0.025f),
            _ => 0.013f
        };
        float breath = 1f + breathAmp * (float)Math.Sin(t * (hasRig ? 2.2 : 2.0));
        float rotDeg = mood switch
        {
            CharacterMood.Working => (skin == SkinKind.Iron ? 2.4f : 1.5f) * (float)Math.Sin(t * (hasRig ? 9.0 : 5.5)),
            CharacterMood.Looking => 1.6f * (float)Math.Sin(t * 3.0),
            CharacterMood.Thinking => hasRig ? 0.8f * (float)Math.Sin(t * 1.6) : 1.8f * (float)Math.Sin(t * 1.8),
            CharacterMood.Error => hasRig ? 0f : 1.4f * (float)Math.Sin(t * 12.0),
            CharacterMood.Cancelled => 0f,
            _ => (skin == SkinKind.Doom ? 0.6f : 1.1f) * (float)Math.Sin(t * 0.9)
        };
        float floatY = hasRig ? 0f : mood switch
        {
            CharacterMood.Idle => -1.2f * (float)(0.5 + 0.5 * Math.Sin(t * 1.8)),
            CharacterMood.Listening => -1.8f * (float)(0.5 + 0.5 * Math.Sin(t * 3.4)),
            CharacterMood.Speaking => -(1.0f + Math.Min(2.8f, outputLevel * 5f)) * Math.Abs((float)Math.Sin(t * 5.2)),
            CharacterMood.Working => -1.8f * Math.Abs((float)Math.Sin(t * 6.0)),
            CharacterMood.Done => -4.5f * Math.Abs((float)Math.Sin(t * 6.0)),
            _ => 0f
        };
        float hopY = mood == CharacterMood.Done && hasRig ? -4f * Math.Abs((float)Math.Sin(t * 6.0)) : floatY;

        var prevTransform = ctx.Transform;
        var pivot = new Vector2(ox + w / 2f, oy + height);
        var m = Matrix3x2.CreateScale(breath, breath, pivot) *
                Matrix3x2.CreateRotation(rotDeg * (float)Math.PI / 180f, pivot) *
                Matrix3x2.CreateTranslation(0, hopY);
        ctx.Transform = m * prevTransform;

        // For static miniature figures (without mask/armor lights), draw a subtle ambient base glow BEHIND the feet during active states
        if (!hasRig && mood != CharacterMood.Idle && mood != CharacterMood.Cancelled)
        {
            Color4 aura = mood switch
            {
                CharacterMood.Error => RedAlert,
                CharacterMood.Connecting or CharacterMood.Reconnecting => AmberAlert,
                CharacterMood.Looking => new Color4(0.24f, 0.72f, 1f, 1f),
                CharacterMood.Speaking => new Color4(0.32f, 0.76f, 1f, 1f),
                CharacterMood.Done => new Color4(0.38f, 0.90f, 0.56f, 1f),
                _ => Orange
            };
            float auraAlpha = mood is CharacterMood.Listening or CharacterMood.Speaking
                ? Math.Clamp(0.24f + level * 0.55f, 0.22f, 0.65f)
                : 0.26f + 0.14f * (float)Math.Sin(t * 4.0);
            DrawRadialGlow(ctx, ox + w / 2f, oy + height * 0.88f, Math.Max(w, height) * 0.42f, aura, auraAlpha);
        }

        var destRect = new Vortice.RawRectF(ox, oy, ox + w, oy + height);
        var eyeBase = skin == SkinKind.Iron
            ? new Color4(0.55f, 0.92f, 1f, 1f)
            : new Color4(0.42f, 1f, 0.52f, 1f);
        var eyeColor = mood switch
        {
            CharacterMood.Error => new Color4(1f, 0.22f, 0.16f, 1f),
            CharacterMood.Connecting or CharacterMood.Reconnecting => new Color4(1f, 0.78f, 0.30f, 1f),
            CharacterMood.Cancelled => new Color4(eyeBase.R * 0.6f, eyeBase.G * 0.6f, eyeBase.B * 0.6f, 1f),
            CharacterMood.Done => new Color4(0.95f, 1f, 0.98f, 1f),
            _ => eyeBase
        };

        if (meta.Arm is { } arm)
        {
            var box = new Vortice.RawRectF(
                ox + (float)arm.X * w,
                oy + (float)arm.Y * height,
                ox + (float)(arm.X + arm.Width) * w,
                oy + (float)(arm.Y + arm.Height) * height);

            // Draw full body excluding the rotating arm box using 4 exact, seam-free aliased clips.
            // Avoids D2D LayerParameters MaskTransform issues and avoids allocating GPU layers per frame.
            void DrawStrip(float l, float tp, float r, float btm)
            {
                if (r <= l || btm <= tp) return;
                ctx.PushAxisAlignedClip(new Vortice.RawRectF(l, tp, r, btm), AntialiasMode.Aliased);
                ctx.DrawBitmap(bmp, destRect, 1f, InterpolationMode.HighQualityCubic, null, null);
                ctx.PopAxisAlignedClip();
            }

            float midLeft = Math.Max(destRect.Left, box.Left);
            float midRight = Math.Min(destRect.Right, box.Right);
            DrawStrip(destRect.Left, destRect.Top, box.Left, destRect.Bottom);
            DrawStrip(midLeft, destRect.Top, midRight, box.Top);
            DrawStrip(midLeft, box.Bottom, midRight, destRect.Bottom);
            DrawStrip(box.Right, destRect.Top, destRect.Right, destRect.Bottom);

            // Draw rotating arm + palm repulsor light
            float armDeg = ArmAngle(mood, t);
            var armPivot = new Vector2(ox + (float)arm.PivotX * w, oy + (float)arm.PivotY * height);
            var bodyTransform = ctx.Transform;
            ctx.Transform = Matrix3x2.CreateRotation(armDeg * (float)Math.PI / 180f, armPivot) * bodyTransform;

            ctx.PushAxisAlignedClip(box, AntialiasMode.PerPrimitive);
            ctx.DrawBitmap(bmp, destRect, 1f, InterpolationMode.HighQualityCubic, null, null);
            for (int i = 0; i < meta.Lights.Count; i++)
            {
                var l = meta.Lights[i];
                float lx = ox + (float)l.X * w;
                float ly = oy + (float)l.Y * height;
                if (lx >= box.Left && lx <= box.Right && ly >= box.Top && ly <= box.Bottom)
                    DrawRadialGlow(ctx, lx, ly, (float)l.Radius * height * 1.5f, eyeColor, (float)LightGlow(mood, level, t, i));
            }
            ctx.PopAxisAlignedClip();
            ctx.Transform = bodyTransform;
        }
        else
        {
            ctx.DrawBitmap(bmp, destRect, 1f, InterpolationMode.HighQualityCubic, null, null);
        }

        // Body lights (e.g., Iron Man chest arc reactor) not inside arm box
        for (int i = 0; i < meta.Lights.Count; i++)
        {
            var l = meta.Lights[i];
            float lx = ox + (float)l.X * w;
            float ly = oy + (float)l.Y * height;
            bool onArm = meta.Arm is { } a &&
                         l.X >= a.X && l.X <= a.X + a.Width &&
                         l.Y >= a.Y && l.Y <= a.Y + a.Height;
            if (!onArm)
                DrawRadialGlow(ctx, lx, ly, (float)l.Radius * height * 1.55f, eyeColor, (float)LightGlow(mood, level, t, i));
        }

        // Eyes glow (synchronized with mic input during Listening and audio output during Speaking)
        for (int i = 0; i < meta.Eyes.Count; i++)
        {
            var e = meta.Eyes[i];
            float alpha = (float)EyeGlow(mood, level, t, i);
            DrawRadialGlow(ctx, ox + (float)e.X * w, oy + (float)e.Y * height, (float)meta.EyeSize * height, eyeColor, alpha);
        }

        // Looking-at-the-screen horizontal visor scan sweep
        if (mood == CharacterMood.Looking && meta.Eyes.Count >= 2)
        {
            float minEx = (float)meta.Eyes.Min(e => e.X) * w + ox - height * 0.04f;
            float maxEx = (float)meta.Eyes.Max(e => e.X) * w + ox + height * 0.04f;
            float eyeY = (float)meta.Eyes.Average(e => e.Y) * height + oy;
            float scanPhase = (float)((Math.Sin(t * 5.2) + 1.0) / 2.0);
            float scanX = minEx + (maxEx - minEx) * scanPhase;
            DrawRadialGlow(ctx, scanX, eyeY, height * 0.075f, eyeColor, 0.9f);
        }

        // Subtle metallic visor inner-slit illumination for Doctor Doom during Speaking (preserves metallic mask, NO cartoon mouth)
        if (skin == SkinKind.Doom && mood == CharacterMood.Speaking && meta.Eyes.Count >= 2)
        {
            float centerX = (float)meta.Eyes.Average(e => e.X) * w + ox;
            float visorY = (float)meta.Eyes.Average(e => e.Y) * height + oy + height * 0.075f;
            float pulse = Math.Clamp(0.18f + outputLevel * 0.55f, 0.15f, 0.65f);
            DrawRadialGlow(ctx, centerX, visorY, height * 0.065f, eyeColor, pulse);
        }

        // Natural blinking in Idle / Listening (only on rigged visor/mask characters with explicit EyeCover)
        if (hasRig && meta.Eyes.Count > 0 && IsBlinking(mood, t))
        {
            var lidBrush = Brush(ctx, new Color4(0.17f, 0.18f, 0.19f, 1f));
            float ew = (float)meta.EyeCover.Width * height;
            float eh = (float)meta.EyeCover.Height * height;
            foreach (var e in meta.Eyes)
            {
                float ex = ox + (float)e.X * w;
                float ey = oy + (float)e.Y * height;
                ctx.FillRoundedRectangle(new RoundedRectangle
                {
                    Rect = new Vortice.RawRectF(ex - ew / 2f, ey - eh / 2f, ex + ew / 2f, ey + eh / 2f),
                    RadiusX = eh / 2f,
                    RadiusY = eh / 2f
                }, lidBrush);
            }
        }

        ctx.Transform = prevTransform;
    }

    private static void DrawRadialGlow(ID2D1DeviceContext ctx, float cx, float cy, float radius, Color4 color, float alpha)
    {
        if (alpha <= 0.01f || radius <= 0.5f) return;
        var stops = new[]
        {
            new GradientStop(0f, new Color4(color.R, color.G, color.B, alpha)),
            new GradientStop(0.55f, new Color4(color.R, color.G, color.B, alpha * 0.35f)),
            new GradientStop(1f, new Color4(color.R, color.G, color.B, 0f))
        };
        using var col = ctx.CreateGradientStopCollection(stops);
        using var brush = ctx.CreateRadialGradientBrush(
            new RadialGradientBrushProperties { Center = new Vector2(cx, cy), RadiusX = radius, RadiusY = radius },
            col);
        ctx.FillEllipse(new Ellipse(new Vector2(cx, cy), radius, radius), brush);
    }

    private static float ArmAngle(CharacterMood mood, double t) => mood switch
    {
        CharacterMood.Idle => (t % 7.0) < 1.6 ? 10f * (float)Math.Sin((t % 7.0) * 2.0 * Math.PI / 0.8) : 2f * (float)Math.Sin(t * 1.3),
        CharacterMood.Connecting or CharacterMood.Reconnecting => 3f * (float)Math.Sin(t * 3.0),
        CharacterMood.Listening => 4f * (float)Math.Sin(t * 2.5),
        CharacterMood.Thinking => -4f + 3f * (float)Math.Sin(t * 1.5),
        CharacterMood.Looking => -2f + 3f * (float)Math.Sin(t * 4.5),
        CharacterMood.Working => -6f + 2f * (float)Math.Sin(t * 18.0),
        CharacterMood.Speaking => 6f * (float)Math.Sin(t * 5.0),
        CharacterMood.Done => 14f * (float)Math.Sin(t * 2.0 * Math.PI / 0.7),
        CharacterMood.Error => -10f,
        CharacterMood.Cancelled => -3f,
        _ => 0f
    };

    private static double LightGlow(CharacterMood mood, float level, double t, int index) => mood switch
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

    private static double EyeGlow(CharacterMood mood, float level, double t, int index) => mood switch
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

    private static bool IsBlinking(CharacterMood mood, double t)
    {
        if (mood is not (CharacterMood.Idle or CharacterMood.Listening)) return false;
        double phase = t % 3.7;
        return phase < 0.13 || (phase > 0.32 && phase < 0.42 && ((int)(t / 3.7) % 3 == 0));
    }

    private void DrawBit(ID2D1DeviceContext ctx, CharacterMood mood, float level, double t, float ox, float oy, float s)
    {
        Vortice.RawRectF R(float x, float y, float w, float h) => new(ox + x * s, oy + y * s, ox + (x + w) * s, oy + (y + h) * s);
        var b = Brush(ctx, Ink);

        ctx.DrawLine(new Vector2(ox + 18 * s, oy + 6 * s), new Vector2(ox + 13 * s, oy + 0.5f * s), b, 2f * s);
        b.Color = mood == CharacterMood.Idle ? Ink : (mood is CharacterMood.Connecting or CharacterMood.Reconnecting ? AmberAlert : Orange);
        ctx.FillEllipse(new Ellipse(new Vector2(ox + 13 * s, oy + 1f * s), 2f * s, 2f * s), b);

        var bodyRr = new RoundedRectangle { Rect = R(2, 5, 44, 38), RadiusX = 9 * s, RadiusY = 9 * s };
        b.Color = Cream;
        ctx.FillRoundedRectangle(bodyRr, b);
        b.Color = Ink;
        ctx.DrawRoundedRectangle(bodyRr, b, 2f * s);

        var scrRr = new RoundedRectangle { Rect = R(7, 9, 34, 27), RadiusX = 5 * s, RadiusY = 5 * s };
        b.Color = ScreenDark;
        ctx.FillRoundedRectangle(scrRr, b);

        b.Color = new Color4(1f, 1f, 1f, 0.05f);
        for (float y = 10; y < 35; y += 2)
            ctx.FillRectangle(R(7.5f, y, 33, 0.5f), b);

        b.Color = new Color4(0.75f, 0.68f, 0.58f, 1f);
        ctx.FillRectangle(R(10, 38.5f, 10, 1.6f), b);
        b.Color = mood == CharacterMood.Error ? RedAlert
            : (mood is CharacterMood.Connecting or CharacterMood.Reconnecting ? AmberAlert
            : (mood == CharacterMood.Cancelled ? new Color4(0.55f, 0.55f, 0.55f, 1f) : new Color4(0.49f, 0.85f, 0.34f, 1f)));
        ctx.FillRectangle(R(34, 38, 3, 3), b);
        b.Color = Ink;
        ctx.FillRoundedRectangle(new RoundedRectangle { Rect = R(11, 43, 5, 6), RadiusX = 2 * s, RadiusY = 2 * s }, b);
        ctx.FillRoundedRectangle(new RoundedRectangle { Rect = R(32, 43, 5, 6), RadiusX = 2 * s, RadiusY = 2 * s }, b);

        var glow = mood == CharacterMood.Error ? RedAlert
            : (mood is CharacterMood.Connecting or CharacterMood.Reconnecting ? AmberAlert : Orange);
        b.Color = glow;
        void Px(int x, int y) => ctx.FillRectangle(R(9 + x * 2.5f, 10.5f + y * 2.5f, 2.6f, 2.6f), b);

        void Eyes(int dx = 0, bool open = true)
        {
            if (open)
            {
                foreach (var (ex, ey) in new[] { (3, 2), (4, 2), (3, 3), (4, 3), (8, 2), (9, 2), (8, 3), (9, 3) })
                    Px(ex + dx, ey);
            }
            else
            {
                foreach (int ex in new[] { 3, 4, 8, 9 }) Px(ex + dx, 3);
            }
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
                    int h = Math.Max(1, (int)((level * 9.0 + 1.5) * (0.45 + 0.55 * wob)));
                    for (int k = 0; k < Math.Min(6, h); k++) Px(2 + i + (i > 2 ? 1 : 0), 6 - k);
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

    public void Dispose()
    {
        _brush?.Dispose();
        foreach (var kv in _skins) kv.Value.Bitmap.Dispose();
        _skins.Clear();
    }
}
