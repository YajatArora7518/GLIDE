using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Glide.Core;
using Glide.Overlay;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Glide.Automation;

/// Multi-monitor aware screen capture (JPEG, RGBA pixels, and Windows on-device OCR).
/// Temporarily excludes our own overlay windows only during AI screen capture.
public static class ScreenCapture
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    public static Rectangle VirtualBounds => SystemInformation.VirtualScreen;

    /// Target monitor bounds according to user preference ("primary" or "cursor") or foreground window.
    public static Rectangle Bounds
    {
        get
        {
            var mode = AppSettings.Read(d => d.MonitorMode);
            if (mode == "cursor")
            {
                var scr = Screen.FromPoint(Cursor.Position);
                return scr.Bounds;
            }
            if (mode == "foreground")
            {
                var fg = GetForegroundWindow();
                if (fg != IntPtr.Zero) return Screen.FromHandle(fg).Bounds;
            }
            return Screen.PrimaryScreen?.Bounds ?? SystemInformation.VirtualScreen;
        }
    }

    internal static void CopyScreenClean(Bitmap bmp, Rectangle b)
    {
        bool anyVisible = GpuSurfaceHost.SetAllExcludeFromCapture(true);
        try
        {
            if (anyVisible) Thread.Sleep(16); // only wait 1 DWM tick when an overlay is actually visible
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size, CopyPixelOperation.SourceCopy);
        }
        finally
        {
            if (anyVisible) GpuSurfaceHost.SetAllExcludeFromCapture(false);
        }
    }

    public static Task<byte[]?> CaptureJpegAsync(int maxWidth = 1280, double quality = 0.6, Rectangle? region = null)
    {
        return Task.Run(() =>
        {
            try
            {
                var b = region ?? Bounds;
                if (b.Width <= 0 || b.Height <= 0) return null;

                using var full = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
                CopyScreenClean(full, b);

                double scale = Math.Min(1.0, (double)maxWidth / b.Width);
                int w = Math.Max(1, (int)(b.Width * scale));
                int h = Math.Max(1, (int)(b.Height * scale));

                Bitmap target = full;
                Bitmap? resized = null;
                if (w != b.Width || h != b.Height)
                {
                    resized = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                    using var rg = Graphics.FromImage(resized);
                    rg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    rg.DrawImage(full, 0, 0, w, h);
                    target = resized;
                }

                try
                {
                    var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                    using var ep = new EncoderParameters(1);
                    ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)Math.Clamp(quality * 100, 10, 100));
                    using var ms = new MemoryStream();
                    target.Save(ms, codec, ep);
                    return ms.ToArray();
                }
                finally
                {
                    resized?.Dispose();
                }
            }
            catch
            {
                return null;
            }
        });
    }

    public static Task<(byte[] Rgba, int Width, int Height)?> CapturePixelsAsync(int maxWidth = 1440)
    {
        return Task.Run<(byte[] Rgba, int Width, int Height)?>(() =>
        {
            try
            {
                var b = Bounds;
                if (b.Width <= 0 || b.Height <= 0) return null;

                using var full = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
                CopyScreenClean(full, b);

                double scale = Math.Min(1.0, (double)maxWidth / b.Width);
                int w = Math.Max(1, (int)(b.Width * scale));
                int h = Math.Max(1, (int)(b.Height * scale));

                using var bmp = w == b.Width ? full : new Bitmap(full, w, h);
                var rect = new Rectangle(0, 0, w, h);
                var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var rgba = new byte[w * h * 4];
                    unsafe
                    {
                        byte* src = (byte*)data.Scan0;
                        for (int y = 0; y < h; y++)
                        {
                            byte* row = src + y * data.Stride;
                            int dstRow = y * w * 4;
                            for (int x = 0; x < w; x++)
                            {
                                int s = x * 4;
                                int d = dstRow + x * 4;
                                rgba[d] = row[s + 2];
                                rgba[d + 1] = row[s + 1];
                                rgba[d + 2] = row[s];
                                rgba[d + 3] = row[s + 3];
                            }
                        }
                    }
                    return (rgba, w, h);
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
            }
            catch
            {
                return null;
            }
        });
    }
}

/// On-device OCR using Windows.Media.Ocr to verify text actually painted on screen.
public static class ScreenText
{
    public static async Task<List<(string Text, RectangleF Bounds)>> LinesAsync()
    {
        try
        {
            var b = ScreenCapture.Bounds;
            if (b.Width <= 0 || b.Height <= 0) return new();

            using var bmp = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
            ScreenCapture.CopyScreenClean(bmp, b);

            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) return new();

            var rect = new Rectangle(0, 0, b.Width, b.Height);
            var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            byte[] bgra = new byte[b.Width * b.Height * 4];
            try
            {
                for (int y = 0; y < b.Height; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, bgra, y * b.Width * 4, b.Width * 4);
            }
            finally
            {
                bmp.UnlockBits(data);
            }

            using var sb = SoftwareBitmap.CreateCopyFromBuffer(
                System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bgra),
                BitmapPixelFormat.Bgra8,
                b.Width,
                b.Height,
                BitmapAlphaMode.Premultiplied);

            var result = await engine.RecognizeAsync(sb);
            var lines = new List<(string, RectangleF)>();
            foreach (var line in result.Lines)
            {
                if (line.Words.Count == 0) continue;
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                foreach (var w in line.Words)
                {
                    var r = w.BoundingRect;
                    minX = Math.Min(minX, r.X);
                    minY = Math.Min(minY, r.Y);
                    maxX = Math.Max(maxX, r.X + r.Width);
                    maxY = Math.Max(maxY, r.Y + r.Height);
                }
                lines.Add((line.Text, new RectangleF((float)(b.Left + minX), (float)(b.Top + minY), (float)(maxX - minX), (float)(maxY - minY))));
            }
            return lines;
        }
        catch
        {
            return new();
        }
    }
}
