using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using AlphaMode = Vortice.DXGI.AlphaMode;

namespace Glide.Overlay;

/// Reusable Win32 + Direct3D11 + Direct2D1 + DirectComposition GPU swapchain window.
/// Renders via DXGI FlipSequential + VSync Present(1, 0) at native monitor refresh rate (144+ Hz)
/// with per-pixel premultiplied alpha, true cross-process click-through, and clean capture exclusion.
public sealed class GpuSurfaceHost : IDisposable
{
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    private const int WM_NCHITTEST = 0x0084;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_CANCELMODE = 0x001F;
    private const int WM_CAPTURECHANGED = 0x0215;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_MOUSELEAVE = 0x02A3;
    private const int WM_APP_AFFINITY = 0x8001;
    private const int WM_APP_VISIBILITY = 0x8002;
    private const int WM_APP_REGION = 0x8003;
    private const int HTTRANSPARENT = -1;
    private const int HTCLIENT = 1;
    private const int MA_NOACTIVATE = 3;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT
    {
        public uint cbSize;
        public uint dwFlags;
        public IntPtr hwndTrack;
        public uint dwHoverTime;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hWnd, ref Point lpPoint);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT lpEventTrack);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr hInstance, int lpCursorName);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr hrgnDest, IntPtr hrgnSrc1, IntPtr hrgnSrc2, int fnCombineMode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? lpModuleName);

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_HIDEWINDOW = 0x0080;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const int RGN_OR = 2;

    private readonly WndProcDelegate _wndProc;
    private readonly IntPtr _hwnd;
    private readonly bool _clickThrough;
    private readonly object _renderLock = new();
    private readonly ManualResetEventSlim _wakeEvent = new(false);
    private readonly Thread _renderThread;
    private volatile bool _disposed;
    private volatile bool _visible;
    private volatile bool _active = true;
    private bool _trackingMouse;
    private string _lastRegionKey = "";
    private readonly object _regionLock = new();
    private Rectangle[] _pendingRegionRects = Array.Empty<Rectangle>();

    private int _width;
    private int _height;
    private int _x;
    private int _y;

    private ID3D11Device? _d3dDevice;
    private ID3D11DeviceContext? _d3dContext;
    private ID2D1Factory1? _d2dFactory;
    private ID2D1Device? _d2dDevice;
    private ID2D1DeviceContext? _d2dContext;
    private IDWriteFactory? _dwriteFactory;
    private IDCompositionDevice? _dcompDevice;
    private IDCompositionTarget? _dcompTarget;
    private IDCompositionVisual? _dcompVisual;
    private IDXGISwapChain1? _swapChain;
    private ID2D1Bitmap1? _targetBitmap;

    public Func<int, int, bool>? HitTest { get; set; }
    public Action<int, int>? MouseDown { get; set; }
    public Action<int, int>? MouseMove { get; set; }
    public Action<int, int>? MouseUp { get; set; }
    public Action? MouseLeave { get; set; }
    public Action? CaptureLost { get; set; }
    public Action<ID2D1DeviceContext, IDWriteFactory, double>? RenderFrame { get; set; }
    public Action<ID2D1DeviceContext, IDWriteFactory>? InitializeResources { get; set; }

    public int X => _x;
    public int Y => _y;
    public int Width => _width;
    public int Height => _height;
    public bool Visible => _visible;

    private static readonly List<GpuSurfaceHost> ActiveHosts = new();

    public static bool SetAllExcludeFromCapture(bool exclude)
    {
        GpuSurfaceHost[] snapshot;
        lock (ActiveHosts) snapshot = ActiveHosts.ToArray();
        bool anyVisible = false;
        foreach (var h in snapshot)
        {
            if (!h._disposed && h._hwnd != IntPtr.Zero && h._visible)
            {
                anyVisible = true;
                SendMessageTimeout(h._hwnd, WM_APP_AFFINITY, exclude ? (IntPtr)1 : IntPtr.Zero, IntPtr.Zero, 2 /* SMTO_ABORTIFHUNG */, 80, out _);
            }
        }
        return anyVisible;
    }

    public GpuSurfaceHost(string title, int x, int y, int width, int height, bool clickThrough)
    {
        _x = x; _y = y; _width = Math.Max(1, width); _height = Math.Max(1, height);
        _clickThrough = clickThrough;
        _wndProc = WindowProc;

        var cls = "GlideGpu_" + Guid.NewGuid().ToString("N");
        var hInst = GetModuleHandle(null);
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = hInst,
            hCursor = LoadCursor(IntPtr.Zero, 32512 /* IDC_ARROW */),
            lpszClassName = cls
        };
        if (RegisterClassEx(ref wc) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        // WS_EX_LAYERED + WS_EX_TRANSPARENT is REQUIRED for true cross-process click-through in Win32.
        // Without WS_EX_LAYERED, WS_EX_TRANSPARENT does not bypass hit-testing for other processes.
        // WS_EX_NOREDIRECTIONBITMAP ensures DirectComposition handles per-pixel alpha directly without GDI layered calls.
        int exStyle = WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_NOREDIRECTIONBITMAP;
        if (clickThrough) exStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT;

        _hwnd = CreateWindowEx(exStyle, cls, title, WS_POPUP, _x, _y, _width, _height, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        lock (ActiveHosts) ActiveHosts.Add(this);
        InitDirectX();

        _renderThread = new Thread(RenderLoop)
        {
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal,
            Name = $"GpuRender_{title}"
        };
        _renderThread.Start();
    }

    private void InitDirectX()
    {
        _d3dDevice = D3D11.D3D11CreateDevice(
            DriverType.Hardware,
            DeviceCreationFlags.BgraSupport,
            Vortice.Direct3D.FeatureLevel.Level_11_1,
            Vortice.Direct3D.FeatureLevel.Level_11_0,
            Vortice.Direct3D.FeatureLevel.Level_10_1);
        _d3dContext = _d3dDevice.ImmediateContext;

        using var dxgiDevice = _d3dDevice!.QueryInterface<IDXGIDevice>();
        _d2dFactory = D2D1.D2D1CreateFactory<ID2D1Factory1>(Vortice.Direct2D1.FactoryType.MultiThreaded);
        _d2dDevice = D2D1.D2D1CreateDevice(dxgiDevice);
        _d2dContext = _d2dDevice.CreateDeviceContext(DeviceContextOptions.None);
        _dwriteFactory = DWrite.DWriteCreateFactory<IDWriteFactory>();

        _dcompDevice = DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgiDevice);
        _dcompDevice.CreateTargetForHwnd(_hwnd, true, out _dcompTarget);
        _dcompVisual = _dcompDevice.CreateVisual();

        using var adapter = dxgiDevice.GetAdapter();
        using var dxgiFactory = adapter.GetParent<IDXGIFactory2>();

        var scDesc = new SwapChainDescription1
        {
            Width = (uint)_width,
            Height = (uint)_height,
            Format = Format.B8G8R8A8_UNorm,
            Stereo = false,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = AlphaMode.Premultiplied
        };

        _swapChain = dxgiFactory.CreateSwapChainForComposition(_d3dDevice, scDesc);
        BindSwapChainTarget();

        _dcompVisual.SetContent(_swapChain);
        _dcompTarget.SetRoot(_dcompVisual);
        _dcompDevice.Commit();

        InitializeResources?.Invoke(_d2dContext, _dwriteFactory);
    }

    private void BindSwapChainTarget()
    {
        _d2dContext!.Target = null;
        _targetBitmap?.Dispose();
        using var backBuffer = _swapChain!.GetBuffer<IDXGISurface>(0);
        var props = new BitmapProperties1(
            new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            96f, 96f,
            BitmapOptions.Target | BitmapOptions.CannotDraw);
        _targetBitmap = _d2dContext.CreateBitmapFromDxgiSurface(backBuffer, props);
        _d2dContext.Target = _targetBitmap;
    }

    public void Show()
    {
        if (_disposed) return;
        _visible = true;
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        Wake();
    }

    public void Hide()
    {
        if (_disposed) return;
        _visible = false;
        if (GetCapture() == _hwnd) ReleaseCapture();
        SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOZORDER | SWP_HIDEWINDOW);
    }

    /// Thread-safe show/hide request usable from the render thread without deadlocking.
    public void RequestVisibility(bool show)
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        _visible = show;
        PostMessage(_hwnd, WM_APP_VISIBILITY, show ? (IntPtr)1 : IntPtr.Zero, IntPtr.Zero);
    }

    public void SetPosition(int x, int y)
    {
        _x = x; _y = y;
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// Restricts interactive windows (like the floating Pill) to ONLY the union of visible rects,
    /// so transparent areas outside the character/bubble pass clicks cleanly across all processes.
    /// Dispatched asynchronously via PostMessage to avoid any cross-thread deadlock with _renderLock.
    public void SetInteractiveRegion(params Rectangle[] rects)
    {
        if (_disposed || _hwnd == IntPtr.Zero || _clickThrough) return;
        var key = string.Join(";", rects.Select(r => $"{r.Left},{r.Top},{r.Right},{r.Bottom}"));
        lock (_regionLock)
        {
            if (key == _lastRegionKey) return;
            _lastRegionKey = key;
            _pendingRegionRects = rects;
        }
        PostMessage(_hwnd, WM_APP_REGION, IntPtr.Zero, IntPtr.Zero);
    }

    private void ApplyInteractiveRegion()
    {
        Rectangle[] rects;
        lock (_regionLock) rects = _pendingRegionRects;
        if (rects.Length == 0)
        {
            var empty = CreateRectRgn(0, 0, 0, 0);
            if (SetWindowRgn(_hwnd, empty, true) == 0) DeleteObject(empty);
            return;
        }

        IntPtr combined = CreateRectRgn(rects[0].Left, rects[0].Top, rects[0].Right, rects[0].Bottom);
        for (int i = 1; i < rects.Length; i++)
        {
            IntPtr next = CreateRectRgn(rects[i].Left, rects[i].Top, rects[i].Right, rects[i].Bottom);
            CombineRgn(combined, combined, next, RGN_OR);
            DeleteObject(next);
        }
        if (SetWindowRgn(_hwnd, combined, true) == 0)
            DeleteObject(combined);
    }

    public void SetActive(bool active)
    {
        _active = active;
        if (active) Wake();
    }

    public void Wake() => _wakeEvent.Set();

    private void RenderLoop()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long frameCount = 0;
        double fpsWindowStart = 0;
        double lastFrameAt = 0;
        var frameDeltas = new List<double>(400);
        int droppedFrames = 0;
        bool warmed = false;
        while (!_disposed)
        {
            if (!_visible || !_active)
            {
                _wakeEvent.Wait(200);
                _wakeEvent.Reset();
                warmed = false;
                frameCount = 0;
                frameDeltas.Clear();
                droppedFrames = 0;
                continue;
            }

            lock (_renderLock)
            {
                if (_disposed || _d2dContext == null || _dwriteFactory == null || _swapChain == null) continue;
                try
                {
                    _d2dContext.BeginDraw();
                    _d2dContext.Clear(new Color4(0, 0, 0, 0));
                    RenderFrame?.Invoke(_d2dContext, _dwriteFactory, sw.Elapsed.TotalSeconds);
                    _d2dContext.EndDraw();
                    _swapChain.Present(1, PresentFlags.None);

                    double now = sw.Elapsed.TotalSeconds;
                    if (!warmed)
                    {
                        warmed = true;
                        fpsWindowStart = now;
                        lastFrameAt = now;
                        frameCount = 0;
                        frameDeltas.Clear();
                        droppedFrames = 0;
                        continue;
                    }
                    double dtMs = (now - lastFrameAt) * 1000.0;
                    lastFrameAt = now;
                    frameDeltas.Add(dtMs);
                    if (dtMs > 12.0) droppedFrames++;
                    frameCount++;
                    if (now - fpsWindowStart >= 2.0)
                    {
                        double fps = frameCount / (now - fpsWindowStart);
                        frameDeltas.Sort();
                        int n = frameDeltas.Count;
                        double p50 = n > 0 ? frameDeltas[n / 2] : 0;
                        double p95 = n > 0 ? frameDeltas[Math.Min(n - 1, (int)(n * 0.95))] : 0;
                        double maxMs = n > 0 ? frameDeltas[n - 1] : 0;
                        Glide.Core.TraceLog.Log("gpu_fps", new Dictionary<string, object?>
                        {
                            ["fps"] = Math.Round(fps, 1),
                            ["frames"] = frameCount,
                            ["p50_ms"] = Math.Round(p50, 2),
                            ["p95_ms"] = Math.Round(p95, 2),
                            ["max_ms"] = Math.Round(maxMs, 2),
                            ["dropped"] = droppedFrames
                        });
                        fpsWindowStart = now;
                        frameCount = 0;
                        frameDeltas.Clear();
                        droppedFrames = 0;
                    }
                }
                catch { }
            }
        }
    }

    private IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE:
                return (IntPtr)MA_NOACTIVATE;

            case WM_NCHITTEST:
            {
                if (_clickThrough || HitTest == null) return (IntPtr)HTTRANSPARENT;
                int sx = (short)(lParam.ToInt64() & 0xFFFF);
                int sy = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                var pt = new Point(sx, sy);
                ScreenToClient(hwnd, ref pt);
                return HitTest(pt.X, pt.Y) ? (IntPtr)HTCLIENT : (IntPtr)HTTRANSPARENT;
            }

            case WM_LBUTTONDOWN:
            {
                if (_clickThrough) return IntPtr.Zero;
                SetCapture(hwnd);
                int x = (short)(lParam.ToInt64() & 0xFFFF);
                int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                MouseDown?.Invoke(x, y);
                return IntPtr.Zero;
            }

            case WM_MOUSEMOVE:
            {
                if (_clickThrough) return IntPtr.Zero;
                if (!_trackingMouse)
                {
                    _trackingMouse = true;
                    var tme = new TRACKMOUSEEVENT { cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = 2 /* TME_LEAVE */, hwndTrack = hwnd };
                    TrackMouseEvent(ref tme);
                }
                int x = (short)(lParam.ToInt64() & 0xFFFF);
                int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                MouseMove?.Invoke(x, y);
                return IntPtr.Zero;
            }

            case WM_LBUTTONUP:
            {
                if (GetCapture() == hwnd) ReleaseCapture();
                int x = (short)(lParam.ToInt64() & 0xFFFF);
                int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                MouseUp?.Invoke(x, y);
                return IntPtr.Zero;
            }

            case WM_CANCELMODE:
            case WM_CAPTURECHANGED:
                CaptureLost?.Invoke();
                return IntPtr.Zero;

            case WM_MOUSELEAVE:
                _trackingMouse = false;
                MouseLeave?.Invoke();
                return IntPtr.Zero;

            case WM_APP_AFFINITY:
                SetWindowDisplayAffinity(hwnd, wParam != IntPtr.Zero ? WDA_EXCLUDEFROMCAPTURE : 0u);
                return IntPtr.Zero;

            case WM_APP_VISIBILITY:
                if (wParam != IntPtr.Zero)
                    SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                else
                {
                    if (GetCapture() == hwnd) ReleaseCapture();
                    SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOZORDER | SWP_HIDEWINDOW);
                }
                return IntPtr.Zero;

            case WM_APP_REGION:
                ApplyInteractiveRegion();
                return IntPtr.Zero;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (ActiveHosts) ActiveHosts.Remove(this);
        _wakeEvent.Set();
        try { _renderThread.Join(500); } catch { }

        if (_hwnd != IntPtr.Zero && GetCapture() == _hwnd) ReleaseCapture();

        lock (_renderLock)
        {
            _targetBitmap?.Dispose();
            _swapChain?.Dispose();
            _dcompVisual?.Dispose();
            _dcompTarget?.Dispose();
            _dcompDevice?.Dispose();
            _dwriteFactory?.Dispose();
            _d2dContext?.Dispose();
            _d2dDevice?.Dispose();
            _d2dFactory?.Dispose();
            _d3dContext?.Dispose();
            _d3dDevice?.Dispose();
        }
        if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
        _wakeEvent.Dispose();
    }
}
