using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Glide.Audio;
using Glide.Automation;
using Glide.Core;
using Glide.Live;
using Glide.Overlay;
using Glide.UI;
using Forms = System.Windows.Forms;

namespace Glide;

public partial class App : System.Windows.Application
{
    private Forms.NotifyIcon? _tray;
    private HotKeyManager? _hotKey;
    private SessionController? _controller;
    private PillOverlayWindow? _pill;
    private DashboardWindow? _dashboard;
    private DispatcherTimer? _devInboxTimer;
    private Icon? _idleIcon;
    private Icon? _activeIcon;
    private bool _safeMode;
    private bool _overlaysDisabled;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    protected override void OnStartup(StartupEventArgs e)
    {
        Timeline.DesiredFrameRateProperty.OverrideMetadata(
            typeof(Timeline),
            new FrameworkPropertyMetadata { DefaultValue = 240 });

        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, args) =>
        {
            TraceLog.Log("ui_exception", new Dictionary<string, object?> { ["error"] = args.Exception.ToString() });
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            TraceLog.Log("unhandled_exception", new Dictionary<string, object?> { ["error"] = args.ExceptionObject?.ToString() });
        };

        _safeMode = e.Args.Any(a => a.Equals("--safe-mode", StringComparison.OrdinalIgnoreCase) ||
                                    a.Equals("/safe-mode", StringComparison.OrdinalIgnoreCase) ||
                                    a.Equals("--safe", StringComparison.OrdinalIgnoreCase));

        TraceLog.Log("app_start", new Dictionary<string, object?>
        {
            ["version"] = "1.0.0",
            ["platform"] = "windows",
            ["safe_mode"] = _safeMode
        });

        _controller = new SessionController();
        _controller.RequestOpenSettings += () => Dispatcher.BeginInvoke(ShowDashboard);
        _controller.StateChanged += UpdateTrayIcon;

        // Phase 3 fail-safe startup: Launch the Dashboard independently FIRST before optional overlays or hooks.
        ShowDashboard();
        TraceLog.Log("component_init", new Dictionary<string, object?> { ["component"] = "dashboard", ["ok"] = true });

        InitializeTray();

        if (_safeMode)
        {
            _overlaysDisabled = true;
            TraceLog.Log("safe_mode_active", new Dictionary<string, object?> { ["overlays"] = false, ["hooks"] = false });
            return;
        }

        // Optional overlays & hooks wrapped individually so failures cannot break Windows or the dashboard.
        try
        {
            _pill = new PillOverlayWindow(_controller);
            _pill.Initialize();
            TraceLog.Log("component_init", new Dictionary<string, object?> { ["component"] = "pill_overlay", ["ok"] = true });
        }
        catch (Exception ex)
        {
            _pill?.Dispose();
            _pill = null;
            TraceLog.Log("component_init", new Dictionary<string, object?> { ["component"] = "pill_overlay", ["ok"] = false, ["error"] = ex.Message });
        }

        // Cursor overlay swapchain (full VirtualScreen) is created lazily on first FlyTo/FlyDrag to keep idle RAM/VRAM minimal.
        TraceLog.Log("component_init", new Dictionary<string, object?> { ["component"] = "cursor_overlay", ["ok"] = true, ["deferred"] = true });

        try
        {
            _hotKey = new HotKeyManager(
                at => _controller.HotDown(at),
                at => _controller.HotUp(at),
                EmergencyDisable,
                _controller.FastPreInterrupt);
            TraceLog.Log("component_init", new Dictionary<string, object?> { ["component"] = "hotkey_manager", ["ok"] = true });
        }
        catch (Exception ex)
        {
            TraceLog.Log("component_init", new Dictionary<string, object?> { ["component"] = "hotkey_manager", ["ok"] = false, ["error"] = ex.Message });
        }

        AppSettings.Changed += prop =>
        {
            if (prop is "CharacterMode" or "HotKey")
                Dispatcher.BeginInvoke(RebuildTrayMenu);
        };

        StartDevInbox();
    }

    private void InitializeTray()
    {
        try
        {
            _idleIcon = CreateGlideTrayIcon(active: false);
            _activeIcon = CreateGlideTrayIcon(active: true);
            _tray = new Forms.NotifyIcon
            {
                Icon = _idleIcon,
                Text = _safeMode ? "Glide (Safe Mode)" : "Glide",
                Visible = true,
                ContextMenuStrip = new Forms.ContextMenuStrip()
            };
            _tray.DoubleClick += (_, _) => ShowDashboard();
            RebuildTrayMenu();
            TraceLog.Log("component_init", new Dictionary<string, object?> { ["component"] = "tray", ["ok"] = true });
        }
        catch (Exception ex)
        {
            TraceLog.Log("component_init", new Dictionary<string, object?> { ["component"] = "tray", ["ok"] = false, ["error"] = ex.Message });
        }
    }

    /// Emergency fail-safe (Ctrl+Alt+Shift+Esc): immediately stops sessions, hides/disposes overlays,
    /// releases all hooks and mouse capture, while keeping the Dashboard accessible.
    public void EmergencyDisable()
    {
        _overlaysDisabled = true;
        try { ReleaseCapture(); } catch { }
        try { _controller?.Stop(silent: true); } catch { }
        try { _pill?.ForceHide(); _pill?.Dispose(); _pill = null; } catch { }
        try { CursorOverlayWindow.Shared.HideImmediately(); CursorOverlayWindow.Shared.Dispose(); } catch { }
        try { _hotKey?.Dispose(); _hotKey = null; } catch { }
        if (_tray != null)
        {
            _tray.Text = "Glide (Overlays Disabled)";
            RebuildTrayMenu();
        }
        ShowDashboard();
        TraceLog.Log("emergency_disable", new Dictionary<string, object?> { ["ok"] = true });
    }

    private void UpdateTrayIcon()
    {
        if (_tray == null || _controller == null) return;
        bool active = _controller.Phase is not CharacterMood.Idle
            and not CharacterMood.Error
            and not CharacterMood.Cancelled;
        var next = active ? _activeIcon : _idleIcon;
        if (next != null && _tray.Icon != next) _tray.Icon = next;
    }

    private void RebuildTrayMenu()
    {
        if (_tray == null || _controller == null) return;
        var menu = new Forms.ContextMenuStrip();
        if (!_safeMode && !_overlaysDisabled)
        {
            menu.Items.Add($"Talk / Stop  ({HotKeyManager.CurrentLabel})", null, (_, _) => _controller.Toggle());
            menu.Items.Add(new Forms.ToolStripSeparator());

            var header = new Forms.ToolStripMenuItem("Character") { Enabled = false };
            menu.Items.Add(header);

            var curMode = CharacterModeExtensions.Parse(AppSettings.Read(d => d.CharacterMode));
            foreach (var mode in new[] { CharacterMode.Always, CharacterMode.Talking, CharacterMode.Hidden })
            {
                var item = new Forms.ToolStripMenuItem("   " + mode.Title()) { Checked = mode == curMode };
                var m = mode;
                item.Click += (_, _) => AppSettings.Update("CharacterMode", d => d.CharacterMode = m.Key());
                menu.Items.Add(item);
            }
            menu.Items.Add("   Put it back at the top", null, (_, _) => _pill?.ResetPosition());
            menu.Items.Add("Disable overlays && hooks (Ctrl+Alt+Shift+Esc)", null, (_, _) => EmergencyDisable());
            menu.Items.Add(new Forms.ToolStripSeparator());
        }

        menu.Items.Add("Open Glide…", null, (_, _) => ShowDashboard());
        menu.Items.Add("Show trace log", null, (_, _) =>
        {
            if (File.Exists(TraceLog.FilePath))
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{TraceLog.FilePath}\"");
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit Glide", null, (_, _) => Shutdown());

        var old = _tray.ContextMenuStrip;
        _tray.ContextMenuStrip = menu;
        old?.Dispose();
    }

    private void ShowDashboard()
    {
        if (_controller == null) return;
        _dashboard ??= new DashboardWindow(_controller, () => _pill?.ResetPosition());
        _dashboard.Show();
        if (_dashboard.WindowState == WindowState.Minimized)
            _dashboard.WindowState = WindowState.Normal;
        _dashboard.Topmost = true;
        _dashboard.Activate();
        _dashboard.Topmost = false;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(_dashboard).Handle;
        AppsManager.ForceForeground(hwnd);
    }

    private void StartDevInbox()
    {
        if (!AppSettings.Read(d => d.DevInbox)) return;
        var inbox = Path.Combine(AppSettings.DataDirectory, "inbox.txt");
        TraceLog.Log("dev_inbox_on");
        _devInboxTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _devInboxTimer.Tick += async (_, _) =>
        {
            if (!File.Exists(inbox) || _controller == null) return;
            string line;
            try
            {
                line = File.ReadAllText(inbox).Trim();
                File.Delete(inbox);
            }
            catch { return; }
            if (string.IsNullOrEmpty(line)) return;

            if (line == "!down") _controller.HotDown();
            else if (line == "!up") _controller.HotUp();
            else if (line == "!interrupt") _controller.InterruptActiveTurn("dev_interrupt");
            else if (line == "!audio_check")
            {
                var summary = await Task.Run(() => _controller.RunAudioSelfTest());
                TraceLog.Log("dev_audio_check", new Dictionary<string, object?> { ["summary"] = summary });
            }
            else if (line == "!test_mta")
            {
                var cts = new CancellationTokenSource();
                var swHang = System.Diagnostics.Stopwatch.StartNew();
                bool isolated = false;
                long fastMs = -1;
                try
                {
                    await MainDispatcher.RunAsync(() => { Thread.Sleep(3500); return 1; }, cts.Token, timeoutMs: 120);
                }
                catch (TimeoutException)
                {
                    var swFast = System.Diagnostics.Stopwatch.StartNew();
                    int val = await MainDispatcher.RunAsync(() => 42, CancellationToken.None, timeoutMs: 1000);
                    swFast.Stop();
                    fastMs = swFast.ElapsedMilliseconds;
                    isolated = val == 42 && fastMs < 200;
                }
                TraceLog.Log("dev_mta_isolation", new Dictionary<string, object?>
                {
                    ["timeout_elapsed_ms"] = swHang.ElapsedMilliseconds,
                    ["followup_ms"] = fastMs,
                    ["isolated"] = isolated
                });
            }
            else if (line == "!toggle") _controller.Toggle();
            else if (line == "!stop") _controller.Stop();
            else if (line == "!dash") ShowDashboard();
            else if (line == "!emergency") EmergencyDisable();
            else if (line.StartsWith("!state ") && Enum.TryParse<CharacterMood>(line[7..].Trim(), true, out var dm))
                _controller.SetDevState(dm);
            else if (line == "!clearstate")
                _controller.SetDevState(null);
            else if (line.StartsWith("!skin "))
            {
                var sk = SkinCatalog.Parse(line[6..].Trim());
                AppSettings.Update("Skin", d => d.Skin = sk.Key());
            }
            else if (line.StartsWith("!confirm "))
                _controller.SetDevConfirmation(line[9..].Trim());
            else if (line == "!retry")
                _controller.RetryLastTask();
            else if (line.StartsWith("!page ") && Enum.TryParse<DashboardWindow.PageKind>(line[6..].Trim(), true, out var pk))
            {
                ShowDashboard();
                _dashboard?.NavigateTo(pk);
            }
            else if (line.StartsWith("!voice "))
                VoicePreviewService.Shared.Play(line[7..], _controller.Skin.Key(), _controller.CallMe);
            else if (line.StartsWith("!fly "))
            {
                var parts = line[5..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && int.TryParse(parts[0], out int fx) && int.TryParse(parts[1], out int fy))
                    CursorOverlayWindow.Shared.FlyTo(fx, fy, "Subscribe");
            }
            else if (line.StartsWith("!tool "))
            {
                var rest = line[6..];
                int sp = rest.IndexOf(' ');
                var name = sp > 0 ? rest[..sp] : rest;
                var json = sp > 0 ? rest[(sp + 1)..].Trim() : "{}";
                var args = new Dictionary<string, JsonElement>();
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    foreach (var p in doc.RootElement.EnumerateObject()) args[p.Name] = p.Value.Clone();
                }
                catch { }
                var res = await Tools.RunAsync(name, args);
                TraceLog.Log("dev_tool", new Dictionary<string, object?> { ["name"] = name, ["result"] = res.Text });
            }
            else
            {
                _controller.IsTest = true;
                _controller.Typed(line);
            }
        };
        _devInboxTimer.Start();
    }

    private static Icon CreateGlideTrayIcon(bool active)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            try
            {
                var uri = new Uri("pack://application:,,,/Resources/glide-logo.png", UriKind.Absolute);
                var sri = GetResourceStream(uri);
                if (sri != null)
                {
                    using var stream = sri.Stream;
                    using var src = new Bitmap(stream);
                    g.DrawImage(src, 0, 0, 32, 32);
                }
            }
            catch { }

            if (active)
            {
                using var dot = new SolidBrush(Color.FromArgb(255, 120, 61));
                using var rim = new Pen(Color.FromArgb(28, 28, 28), 1.5f);
                g.FillEllipse(dot, 21, 21, 9, 9);
                g.DrawEllipse(rim, 21, 21, 9, 9);
            }
        }
        var hIcon = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(hIcon).Clone();
        DestroyIcon(hIcon);
        return icon;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { ReleaseCapture(); } catch { }
        _devInboxTimer?.Stop();
        _hotKey?.Dispose();
        _pill?.Dispose();
        CursorOverlayWindow.Shared.Dispose();
        _controller?.Dispose();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _idleIcon?.Dispose();
        _activeIcon?.Dispose();
        base.OnExit(e);
    }
}
