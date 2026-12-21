using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Glide.Core;

namespace Glide.Automation;

/// Verifies whether video/media playback actually started or paused on screen.
public static class MotionChecker
{
    private const double Threshold = 0.004;

    private static byte[]? ToGray160x90(byte[] jpeg)
    {
        try
        {
            using var ms = new MemoryStream(jpeg);
            using var src = Image.FromStream(ms);
            const int w = 160, h = 90;
            using var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
                g.DrawImage(src, 0, 0, w, h);

            var px = new byte[w * h];
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                unsafe
                {
                    byte* p = (byte*)data.Scan0;
                    for (int y = 0; y < h; y++)
                    {
                        byte* row = p + y * data.Stride;
                        int dst = y * w;
                        for (int x = 0; x < w; x++)
                        {
                            int s = x * 3;
                            px[dst + x] = (byte)((row[s + 2] * 77 + row[s + 1] * 150 + row[s] * 29) >> 8);
                        }
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return px;
        }
        catch { return null; }
    }

    public static async Task<double?> MovingFractionAsync()
    {
        var a = await ScreenCapture.CaptureJpegAsync(640, 0.6);
        if (a == null) return null;
        var ga = ToGray160x90(a);
        if (ga == null) return null;

        await Task.Delay(500);
        var b = await ScreenCapture.CaptureJpegAsync(640, 0.6);
        if (b == null) return null;
        var gb = ToGray160x90(b);
        if (gb == null) return null;

        int changed = 0;
        int len = Math.Min(ga.Length, gb.Length);
        for (int i = 0; i < len; i++)
        {
            if (Math.Abs(ga[i] - gb[i]) > 14) changed++;
        }
        return (double)changed / len;
    }

    private static UiaHelper.Item? PlayerButton()
    {
        if (!UiaHelper.FrontIsBrowser) return null;
        var items = UiaHelper.Items(400, 0.8);
        return items.FirstOrDefault(it =>
        {
            var l = UiaHelper.Norm(it.Label);
            return it.InPage && it.Role == "Button" &&
                   (l.StartsWith("pause k") || l.StartsWith("play k") || l == "pause" || l == "play");
        });
    }

    public static async Task<string> MediaVerifiedAsync(bool play, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return "cancelled";
        var want = play ? "playing" : "paused";
        var b = await MainDispatcher.RunAsync(PlayerButton, ct);
        if (b != null)
        {
            bool playing = UiaHelper.Norm(b.Label).StartsWith("pause");
            TraceLog.Log("player_button", new Dictionary<string, object?> { ["label"] = b.Label });
            if (playing != play)
            {
                UiaHelper.ShowCursor(b.Center, play ? "Play" : "Pause", b.Frame);
                await Task.Delay(175, ct);
                if (ct.IsCancellationRequested) return "cancelled";
                await MainDispatcher.RunAsync(() => { if (!ct.IsCancellationRequested) InputSender.Click(b.Center); }, ct);
                await Task.Delay(500, ct);
                var b2 = await MainDispatcher.RunAsync(PlayerButton, ct);
                if (b2 != null)
                {
                    bool now = UiaHelper.Norm(b2.Label).StartsWith("pause");
                    if (now == play)
                        return $"✓ SEEN ON SCREEN: the player now shows {want} (its button reads \"{b2.Label}\")";
                    return $"✗ NOT DONE: pressed the player's button but it still reads \"{b2.Label}\"";
                }
            }
            else
            {
                return $"already {want}: the player's button reads \"{b.Label}\" (nothing pressed)";
            }
        }

        var m0 = await MovingFractionAsync();
        TraceLog.Log("motion", new Dictionary<string, object?> { ["before"] = m0 ?? -1 });
        if (m0.HasValue && play == (m0.Value > Threshold))
            return $"already {want}: the screen shows it (nothing sent)";

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            if (ct.IsCancellationRequested) return "cancelled";
            if (attempt == 1 && InputSender.FrontWindowCenter() is { } fc)
            {
                UiaHelper.ShowCursor(fc, play ? "Play" : "Pause");
                await Task.Delay(175, ct);
            }
            _ = InputSender.Media("play_pause");
            await Task.Delay(700, ct);
            var m1 = await MovingFractionAsync();
            if (!m1.HasValue) return $"sent {want}, but could not look at the screen to check";
            TraceLog.Log("motion", new Dictionary<string, object?> { ["after"] = m1.Value, ["attempt"] = attempt });
            if (play == (m1.Value > Threshold))
                return $"✓ SEEN ON SCREEN: video is {want} now";
            if (!m0.HasValue || (m0.Value <= Threshold && !play))
                return "sent pause, but no moving video is visible on screen, so it can't be confirmed";
        }
        return $"✗ NOT CONFIRMED: after pressing twice the screen still does not look {want}. Say so and offer to try clicking the player";
    }
}

