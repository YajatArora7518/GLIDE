using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Glide.Audio;
using Glide.Core;
using Glide.Live;
using NAudio.Wave;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using ComboBox = System.Windows.Controls.ComboBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.Windows.Shapes.Path;
using Rectangle = System.Windows.Shapes.Rectangle;
using TextBox = System.Windows.Controls.TextBox;

namespace Glide.UI;

public partial class DashboardWindow : Window
{
    public enum PageKind { Home, Character, Voice, Talking, Activity, Connection, Settings }

    private static readonly Color OrangeColor = Color.FromRgb(0xFF, 0x62, 0x24);
    private static readonly Color DarkInkColor = Color.FromRgb(0x17, 0x12, 0x0D);
    private static readonly Color DimColor = Color.FromRgb(0xB8, 0xAB, 0xA1);
    private static readonly Color CardColor = Color.FromRgb(0x1D, 0x18, 0x15);
    private static readonly Color GreenColor = Color.FromRgb(0x59, 0xE6, 0x99);

    private static readonly SolidColorBrush OrangeBrush = Freeze(new SolidColorBrush(OrangeColor));
    private static readonly SolidColorBrush OrangeTintBrush = Freeze(new SolidColorBrush(Color.FromArgb(41, 0xFF, 0x62, 0x24)));
    private static readonly SolidColorBrush OrangeCardBrush = Freeze(new SolidColorBrush(Color.FromArgb(33, 0xFF, 0x62, 0x24)));
    private static readonly SolidColorBrush DarkInkBrush = Freeze(new SolidColorBrush(DarkInkColor));
    private static readonly SolidColorBrush DimBrush = Freeze(new SolidColorBrush(DimColor));
    private static readonly SolidColorBrush CardBrush = Freeze(new SolidColorBrush(CardColor));
    private static readonly SolidColorBrush LineBrush = Freeze(new SolidColorBrush(Color.FromArgb(14, 255, 255, 255)));
    private static readonly SolidColorBrush SubtleBorderBrush = Freeze(new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)));
    private static readonly SolidColorBrush GreenBrush = Freeze(new SolidColorBrush(GreenColor));

    private static readonly (PageKind Kind, string Title, string IconData)[] NavItems =
    {
        (PageKind.Home, "Home", "M1,8 L8,2 L15,8 L15,14.5 C15,15 14.5,15.5 14,15.5 L10,15.5 L10,10.5 L6,10.5 L6,15.5 L2,15.5 C1.5,15.5 1,15 1,14.5 Z"),
        (PageKind.Character, "Character", "M2,3 L7.5,2 L7.5,9 C7.5,12 4.8,14 2,12.5 Z M8.5,5 L14,4 L14,11 C14,14 11.3,16 8.5,14.5 Z"),
        (PageKind.Voice, "Voice", "M2,6 L2,10 M5,3 L5,13 M8,1 L8,15 M11,4 L11,12 M14,6 L14,10"),
        (PageKind.Talking, "Talking", "M8,1.5 C6.6,1.5 5.5,2.6 5.5,4 L5.5,8 C5.5,9.4 6.6,10.5 8,10.5 C9.4,10.5 10.5,9.4 10.5,8 L10.5,4 C10.5,2.6 9.4,1.5 8,1.5 Z M3.5,7.5 C3.5,10 5.5,12 8,12 C10.5,12 12.5,10 12.5,7.5 M8,12 L8,14.5 M5,14.5 L11,14.5"),
        (PageKind.Activity, "Activity", "M8,2 A6,6 0 1 1 2.4,10.3 M2,6 L2,10.5 L6.5,10.5 M8,4.8 L8,8.2 L10.5,9.8"),
        (PageKind.Connection, "Connection", "M6.5,10.5 L4.5,12.5 C3.4,13.6 1.6,13.6 0.5,12.5 C-0.6,11.4 -0.6,9.6 0.5,8.5 L3.5,5.5 C4.6,4.4 6.4,4.4 7.5,5.5 M9.5,5.5 L11.5,3.5 C12.6,2.4 14.4,2.4 15.5,3.5 C16.6,4.6 16.6,6.4 15.5,7.5 L12.5,10.5 C11.4,11.6 9.6,11.6 8.5,10.5"),
        (PageKind.Settings, "Settings", "M1,4 L15,4 M1,8 L15,8 M1,12 L15,12 M5,2.5 L5,5.5 M11,6.5 L11,9.5 M7,10.5 L7,13.5"),
    };

    private static readonly (string Name, string Desc)[] Voices =
    {
        ("Charon", "Deep, calm male · the Jarvis pick"),
        ("Orus", "Firm, steady male"),
        ("Puck", "Upbeat, friendly male"),
        ("Fenrir", "Lively, energetic male"),
        ("Kore", "Firm, clear female"),
        ("Aoede", "Light, breezy female"),
        ("Leda", "Young, bright female"),
        ("Zephyr", "Soft, bright female"),
    };

    private static readonly (string Id, string Label)[] Models =
    {
        ("gemini-4-live", "Gemini 4 Live · newest, best at tasks"),
        ("gemini-3.8-live", "Gemini 3.8 Live · a little cheaper"),
        ("gemini-2.5-flash-native-audio-latest", "Gemini 2.5 Flash audio · cheapest"),
    };

    private readonly SessionController _c;
    private readonly Action _resetPosition;
    private PageKind _page = PageKind.Home;
    private string _taskDraft = "";
    private string _keyDraft = "";
    private bool _keyReveal;
    private string _keyNote = "";
    private CharacterMood _previewMood = CharacterMood.Speaking;
    private string _interruptionResult = "";
    private WpfCharacterView? _homeCharView;
    private WpfCharacterView? _charSelectedView;
    private TextBlock? _homeStatInr;
    private TextBlock? _homeStatTokens;
    private TextBlock? _homeStatReqs;
    private Border? _homeLiveBanner;
    private TextBlock? _homeLiveTitle;
    private TextBlock? _homeLiveSub;
    private Border? _homeConfirmBanner;
    private TextBlock? _homeConfirmText;
    private Button? _homeRetryBtn;

    public DashboardWindow(SessionController controller, Action resetPosition)
    {
        _c = controller;
        _resetPosition = resetPosition;
        InitializeComponent();

        Closing += (_, e) =>
        {
            e.Cancel = true;
            Hide();
            GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
        };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            int pref = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int));
        };
        _c.StateChanged += OnControllerChanged;
        VoicePreviewService.Shared.StateChanged += OnVoicePreviewChanged;
        AppSettings.Changed += OnSettingsChanged;

        BuildSidebar();
        RefreshTopBar();
        RenderPage();
    }

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public void NavigateTo(PageKind p)
    {
        _page = p;
        BuildSidebar();
        RenderPage();
    }

    private void OnControllerChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            RefreshTopBar();
            if (_page == PageKind.Home)
            {
                if (_homeCharView != null)
                {
                    _homeCharView.Mood = _c.Phase;
                    _homeCharView.Level = _c.Level;
                    _homeCharView.OutputLevel = _c.OutputLevel;
                    _homeCharView.AnimationSpeed = AppSettings.Read(d => d.AnimationSpeed);
                    _homeCharView.Skin = _c.Skin;
                }
                UpdateHomeLiveStatus();
            }
            if (_charSelectedView != null && _page == PageKind.Character)
            {
                _charSelectedView.Level = _c.Phase == CharacterMood.Listening ? Math.Max(0.45f, _c.Level) : 0.45f;
                _charSelectedView.OutputLevel = _previewMood == CharacterMood.Speaking ? Math.Max(0.65f, _c.OutputLevel) : _c.OutputLevel;
                _charSelectedView.AnimationSpeed = AppSettings.Read(d => d.AnimationSpeed);
            }
            if (_page == PageKind.Activity && !_c.On)
                RenderPage();
            else if (_page == PageKind.Connection && !_c.On)
                RenderPage();
        });
    }

    private void OnVoicePreviewChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_page == PageKind.Voice) RenderPage();
        });
    }

    private void OnSettingsChanged(string prop)
    {
        Dispatcher.BeginInvoke(() =>
        {
            RefreshTopBar();
            BuildSidebarModeToggle();
            if (prop is "Skin" or "CharacterMode" or "HotKey" or "Voice" or "Model"
                or "AutoVoicePreset" or "WakeWordEnabled" or "LiveTranscription"
                or "MonitorMode" or "ConfirmSensitiveActions" or "EnablePersistentMemory"
                or "AllowScreenHistory" or "NoiseSuppression" or "MicDevice" or "SpeakerDevice")
            {
                RenderPage();
            }
            else if (prop is "AnimationSpeed" or "CharacterScale")
            {
                if (_homeCharView != null && _page == PageKind.Home)
                    _homeCharView.AnimationSpeed = AppSettings.Read(d => d.AnimationSpeed);
                if (_charSelectedView != null && _page == PageKind.Character)
                    _charSelectedView.AnimationSpeed = AppSettings.Read(d => d.AnimationSpeed);
            }
            else if (prop is "usage" or "history" or "sessions")
            {
                if (_page == PageKind.Activity) RenderPage();
                else if (_page == PageKind.Home) RefreshHomeStats();
            }
        });
    }

    private void UpdateHomeLiveStatus()
    {
        if (_homeLiveBanner != null && _homeLiveTitle != null && _homeLiveSub != null)
        {
            bool show = _c.On || _c.Phase is CharacterMood.Done or CharacterMood.Error or CharacterMood.Cancelled or CharacterMood.Reconnecting;
            _homeLiveBanner.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                string step = _c.StepTotal > 1 && _c.StepIndex > 0 ? $" · Step {Math.Clamp(_c.StepIndex, 1, _c.StepTotal)}/{_c.StepTotal}" : "";
                _homeLiveTitle.Text = $"{_c.Phase.StateLabel()}{step}";
                _homeLiveTitle.Foreground = _c.Phase == CharacterMood.Error
                    ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B))
                    : (_c.Phase == CharacterMood.Done ? GreenBrush : OrangeBrush);
                _homeLiveSub.Text = !string.IsNullOrEmpty(_c.Problem) ? _c.Problem
                    : !string.IsNullOrEmpty(_c.ActionText) ? _c.ActionText
                    : !string.IsNullOrEmpty(_c.Said) ? _c.Said
                    : !string.IsNullOrEmpty(_c.Heard) ? $"“{_c.Heard}”" : "";
                _homeLiveSub.Visibility = string.IsNullOrEmpty(_homeLiveSub.Text) ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        if (_homeConfirmBanner != null && _homeConfirmText != null)
        {
            bool confirm = !string.IsNullOrEmpty(_c.PendingConfirmation);
            _homeConfirmBanner.Visibility = confirm ? Visibility.Visible : Visibility.Collapsed;
            if (confirm) _homeConfirmText.Text = _c.PendingConfirmation!;
        }
        if (_homeRetryBtn != null)
        {
            bool canRetry = !_c.On && !string.IsNullOrEmpty(_c.LastFailedTask) && _c.HasKey;
            _homeRetryBtn.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
            if (canRetry) _homeRetryBtn.Content = $"Retry: {(_c.LastFailedTask!.Length > 34 ? _c.LastFailedTask[..34] + "…" : _c.LastFailedTask)}";
        }
    }

    private void RefreshHomeStats()
    {
        if (_homeStatInr == null || _homeStatTokens == null || _homeStatReqs == null) return;
        var d = UsageStore.Day();
        long total = d.GetValueOrDefault("total");
        long mine = Math.Max(0, total - d.GetValueOrDefault("test_total"));
        double share = total > 0 ? (double)mine / total : 0;
        int todayCount = UsageStore.AllHistory().Count(r => r.At.Date == DateTime.Today);
        _homeStatInr.Text = $"₹{UsageStore.Inr(d) * share:F1}";
        _homeStatTokens.Text = mine.ToString("N0");
        _homeStatReqs.Text = todayCount.ToString();
    }

    private void RefreshTopBar()
    {
        TopModelTitle.Text = LiveClient.ModelTitle(_c.Model);
        StatusChipText.Text = _c.On
            ? (_c.Phase is CharacterMood.Connecting or CharacterMood.Reconnecting or CharacterMood.Looking or CharacterMood.Working or CharacterMood.Speaking
                ? _c.Phase.StateLabel()
                : (_c.Mode == SessionMode.HandsFree ? "Hands-free" : "Push to talk"))
            : (_c.Phase is CharacterMood.Error or CharacterMood.Cancelled ? _c.Phase.StateLabel() : "Off");
        StatusChipText.Foreground = _c.On ? GreenBrush : (_c.Phase == CharacterMood.Error ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)) : DimBrush);
        StatusChip.BorderBrush = _c.On ? new SolidColorBrush(Color.FromArgb(115, 0x59, 0xE6, 0x99)) : new SolidColorBrush(Color.FromArgb(112, 0xB8, 0xAB, 0xA1));

        bool micLive = _c.MicOpen && _c.On;
        MicStatusText.Text = micLive ? "Mic on" : "Mic off";
        MicStatusText.Foreground = micLive ? OrangeBrush : DimBrush;
        MicStatusIcon.Stroke = micLive ? OrangeBrush : DimBrush;

        TopStopButton.IsEnabled = _c.On;
        TopStopSquare.Background = _c.On ? Brushes.White : DimBrush;
        TopStopLabel.Foreground = _c.On ? Brushes.White : DimBrush;
    }

    private void BuildSidebar()
    {
        NavPanel.Children.Clear();
        foreach (var (kind, title, iconData) in NavItems)
        {
            bool active = _page == kind;
            var btn = new Button { Style = (Style)FindResource("PlainButton"), Margin = new Thickness(0, 1, 0, 1) };
            System.Windows.Automation.AutomationProperties.SetName(btn, title);

            var grid = new Grid();
            var bg = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = active ? OrangeTintBrush : Brushes.Transparent,
                Padding = new Thickness(12, 9, 12, 9)
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Path
            {
                Data = Geometry.Parse(iconData),
                Stroke = active ? Brushes.White : DimBrush,
                StrokeThickness = 1.5,
                Width = 17,
                Height = 16,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            row.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium,
                Foreground = active ? Brushes.White : DimBrush,
                VerticalAlignment = VerticalAlignment.Center
            });
            bg.Child = row;
            grid.Children.Add(bg);

            if (active)
            {
                grid.Children.Add(new Border
                {
                    Width = 3,
                    Height = 18,
                    CornerRadius = new CornerRadius(1.5),
                    Background = OrangeBrush,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            btn.Content = grid;
            var captured = kind;
            btn.Click += (_, _) => NavigateTo(captured);
            NavPanel.Children.Add(btn);
        }

        BuildSidebarModeToggle();
    }

    private void BuildSidebarModeToggle()
    {
        SidebarModeGrid.Children.Clear();
        var cur = AppSettings.Read(d => d.CharacterMode);
        var opts = new[] { ("always", "Always"), ("talking", "Talking"), ("hidden", "Hidden") };
        for (int i = 0; i < opts.Length; i++)
        {
            var (id, label) = opts[i];
            bool selected = cur == id;
            var btn = new Button
            {
                Style = (Style)FindResource("PlainButton"),
                Content = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Background = selected ? OrangeBrush : Brushes.Transparent,
                    Padding = new Thickness(0, 6, 0, 6),
                    Child = new TextBlock
                    {
                        Text = label,
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = selected ? DarkInkBrush : DimBrush,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            };
            var cid = id;
            btn.Click += (_, _) => AppSettings.Update("CharacterMode", d => d.CharacterMode = cid);
            Grid.SetColumn(btn, i);
            SidebarModeGrid.Children.Add(btn);
        }

        SidebarModeHint.Text = cur switch
        {
            "always" => "Stays on screen. Drag it anywhere.",
            "hidden" => "Never shown. Glide still talks and works.",
            _ => "Shows up when you talk, hides 4 s after."
        };
    }

    private void RenderPage()
    {
        _homeCharView = null;
        _charSelectedView = null;
        _homeStatInr = null;
        _homeStatTokens = null;
        _homeStatReqs = null;
        _homeLiveBanner = null;
        _homeLiveTitle = null;
        _homeLiveSub = null;
        _homeConfirmBanner = null;
        _homeConfirmText = null;
        _homeRetryBtn = null;
        PageHost.Content = _page switch
        {
            PageKind.Home => BuildHomePage(),
            PageKind.Character => BuildCharacterPage(),
            PageKind.Voice => BuildVoicePage(),
            PageKind.Talking => BuildTalkingPage(),
            PageKind.Activity => BuildActivityPage(),
            PageKind.Connection => BuildConnectionPage(),
            PageKind.Settings => BuildSettingsPage(),
            _ => BuildHomePage()
        };
    }

    // MARK: - Home Page

    private UIElement BuildHomePage()
    {
        var root = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };

        _homeCharView = new WpfCharacterView
        {
            Skin = _c.Skin,
            Mood = _c.Phase,
            Level = _c.Level,
            OutputLevel = _c.OutputLevel,
            AnimationSpeed = AppSettings.Read(d => d.AnimationSpeed),
            ArtHeight = 110,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 20, 0, 18)
        };
        root.Children.Add(_homeCharView);

        var name = string.IsNullOrWhiteSpace(_c.CallMe) ? "Sir" : _c.CallMe;
        root.Children.Add(new TextBlock
        {
            Text = $"What shall we do today, {name}?",
            FontSize = 30,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        root.Children.Add(new TextBlock
        {
            Text = $"Hold {HotKeyManager.CurrentLabel} and speak, or type a task.",
            FontSize = 14,
            Foreground = DimBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 18)
        });

        // Rounded task bar
        var barBorder = new Border
        {
            Width = 620,
            CornerRadius = new CornerRadius(28),
            Background = CardBrush,
            BorderBrush = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(20, 8, 8, 8),
            Margin = new Thickness(0, 0, 0, 16)
        };
        var barGrid = new Grid();
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var inputGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        var placeholder = new TextBlock
        {
            Text = "Tell Glide what to do…",
            FontSize = 16,
            Foreground = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)),
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = string.IsNullOrEmpty(_taskDraft) ? Visibility.Visible : Visibility.Collapsed
        };
        var tb = new TextBox
        {
            Text = _taskDraft,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brushes.White,
            CaretBrush = OrangeBrush,
            FontSize = 16,
            VerticalAlignment = VerticalAlignment.Center
        };
        var sendCircle = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(20),
            Background = string.IsNullOrWhiteSpace(_taskDraft) ? new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)) : OrangeBrush
        };
        var sendBtn = new Button { Style = (Style)FindResource("PlainButton"), Content = sendCircle, IsEnabled = !string.IsNullOrWhiteSpace(_taskDraft) && _c.HasKey };
        sendCircle.Child = new Path
        {
            Data = Geometry.Parse("M8,13 L8,3 M3.5,7.5 L8,3 L12.5,7.5"),
            Stroke = DarkInkBrush,
            StrokeThickness = 2,
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform
        };

        void SendTask()
        {
            var t = tb.Text.Trim();
            if (string.IsNullOrEmpty(t) || !_c.HasKey) return;
            _taskDraft = "";
            tb.Text = "";
            _c.Typed(t);
        }

        tb.TextChanged += (_, _) =>
        {
            _taskDraft = tb.Text;
            placeholder.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
            bool ok = !string.IsNullOrWhiteSpace(tb.Text);
            sendCircle.Background = ok ? OrangeBrush : new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
            sendBtn.IsEnabled = ok && _c.HasKey;
        };
        tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) SendTask(); };
        sendBtn.Click += (_, _) => SendTask();

        inputGrid.Children.Add(placeholder);
        inputGrid.Children.Add(tb);
        Grid.SetColumn(inputGrid, 0);
        barGrid.Children.Add(inputGrid);

        var micBtn = new Button
        {
            Style = (Style)FindResource("PlainButton"),
            Margin = new Thickness(6, 0, 6, 0),
            ToolTip = _c.On ? "Stop listening" : "Start hands-free",
            Content = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(20),
                Background = _c.On ? new SolidColorBrush(Color.FromArgb(64, 0xFF, 0x62, 0x24)) : new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                Child = new Path
                {
                    Data = Geometry.Parse("M8,1.5 C6.6,1.5 5.5,2.6 5.5,4 L5.5,8 C5.5,9.4 6.6,10.5 8,10.5 C9.4,10.5 10.5,9.4 10.5,8 L10.5,4 C10.5,2.6 9.4,1.5 8,1.5 Z M3.5,7.5 C3.5,10 5.5,12 8,12 C10.5,12 12.5,10 12.5,7.5 M8,12 L8,14.5 M5,14.5 L11,14.5"),
                    Stroke = _c.On ? OrangeBrush : Brushes.White,
                    StrokeThickness = 1.6,
                    Width = 15,
                    Height = 16,
                    Stretch = Stretch.Uniform
                }
            }
        };
        micBtn.Click += (_, _) => _c.Toggle();
        Grid.SetColumn(micBtn, 1);
        barGrid.Children.Add(micBtn);

        Grid.SetColumn(sendBtn, 2);
        barGrid.Children.Add(sendBtn);
        barBorder.Child = barGrid;
        root.Children.Add(barBorder);

        // Quick idea pills
        var ideasRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) };
        foreach (var idea in new[] { "Pause YouTube", "Milk and bread in my Flipkart cart", "Flights Indore to Delhi tomorrow" })
        {
            var pill = new Button
            {
                Style = (Style)FindResource("PlainButton"),
                Margin = new Thickness(4, 0, 4, 0),
                Content = new Border
                {
                    CornerRadius = new CornerRadius(14),
                    BorderBrush = SubtleBorderBrush,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(12, 7, 12, 7),
                    Child = new TextBlock { Text = idea, FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = new SolidColorBrush(Color.FromArgb(217, 255, 255, 255)) }
                }
            };
            var captured = idea;
            pill.Click += (_, _) => { tb.Text = captured; tb.CaretIndex = captured.Length; tb.Focus(); };
            ideasRow.Children.Add(pill);
        }
        root.Children.Add(ideasRow);

        if (!_c.HasKey)
        {
            var cta = new Button { Content = "Add your Gemini key to start", Style = (Style)FindResource("OrangeBtn"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 16) };
            cta.Click += (_, _) => NavigateTo(PageKind.Connection);
            root.Children.Add(cta);
        }

        // Live task progress & safe retry
        _homeLiveTitle = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = OrangeBrush };
        _homeLiveSub = new TextBlock { FontSize = 12, Foreground = DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        var liveStack = new StackPanel();
        liveStack.Children.Add(_homeLiveTitle);
        liveStack.Children.Add(_homeLiveSub);
        _homeLiveBanner = new Border
        {
            Width = 620,
            CornerRadius = new CornerRadius(12),
            Background = CardBrush,
            BorderBrush = OrangeTintBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 9, 14, 9),
            Margin = new Thickness(0, 0, 0, 12),
            Child = liveStack
        };
        root.Children.Add(_homeLiveBanner);

        // Inline confirmation bar
        _homeConfirmText = new TextBlock { FontSize = 13, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var confirmActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
        var allowBtn = new Button { Content = "Allow", Style = (Style)FindResource("OrangeBtn"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 0) };
        allowBtn.Click += (_, _) => _c.ResolveConfirmation(true);
        var denyBtn = new Button { Content = "Deny", Style = (Style)FindResource("SubtleBtn"), Padding = new Thickness(12, 5, 12, 5) };
        denyBtn.Click += (_, _) => _c.ResolveConfirmation(false);
        confirmActions.Children.Add(allowBtn);
        confirmActions.Children.Add(denyBtn);
        var confirmDock = new DockPanel();
        DockPanel.SetDock(confirmActions, Dock.Right);
        confirmDock.Children.Add(confirmActions);
        confirmDock.Children.Add(_homeConfirmText);
        _homeConfirmBanner = new Border
        {
            Width = 620,
            CornerRadius = new CornerRadius(12),
            Background = OrangeCardBrush,
            BorderBrush = OrangeBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 12),
            Child = confirmDock
        };
        root.Children.Add(_homeConfirmBanner);

        _homeRetryBtn = new Button
        {
            Style = (Style)FindResource("SubtleBtn"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 12)
        };
        _homeRetryBtn.Click += (_, _) => _c.RetryLastTask();
        root.Children.Add(_homeRetryBtn);

        UpdateHomeLiveStatus();

        var latest = UsageStore.AllHistory().FirstOrDefault();
        if (latest != null)
        {
            string badge = latest.Status switch { "error" => "Failed", "cancelled" => "Cancelled", _ => "Done" };
            string dur = latest.DurationMs > 0 ? $" · {latest.DurationMs / 1000.0:F1}s" : "";
            root.Children.Add(new TextBlock
            {
                Text = $"Last task: {(string.IsNullOrEmpty(latest.Text) ? "(voice)" : latest.Text)} · {badge}{dur}",
                FontSize = 12,
                Foreground = DimBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            });
        }

        // Today mini-stats
        var d = UsageStore.Day();
        long total = d.GetValueOrDefault("total");
        long mine = Math.Max(0, total - d.GetValueOrDefault("test_total"));
        double share = total > 0 ? (double)mine / total : 0;
        int todayCount = UsageStore.AllHistory().Count(r => r.At.Date == DateTime.Today);

        var statsRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 16) };
        statsRow.Children.Add(MiniStat($"₹{UsageStore.Inr(d) * share:F1}", "your use today (estimate)", 28, out _homeStatInr));
        statsRow.Children.Add(MiniStat(mine.ToString("N0"), "your tokens today", 28, out _homeStatTokens));
        statsRow.Children.Add(MiniStat(todayCount.ToString(), "requests today", 0, out _homeStatReqs));
        root.Children.Add(statsRow);

        var linkBtn = new Button
        {
            Style = (Style)FindResource("PlainButton"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Content = new TextBlock { Text = "See activity and costs", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0x9F, 0xFF)) }
        };
        linkBtn.Click += (_, _) => NavigateTo(PageKind.Activity);
        root.Children.Add(linkBtn);

        return root;
    }

    // MARK: - Character Page

    private UIElement BuildCharacterPage()
    {
        var root = new StackPanel();
        root.Children.Add(PageTitle("Character", "Who sits on your screen and how they talk."));

        var cardsGrid = new System.Windows.Controls.Primitives.UniformGrid
        {
            Columns = 3,
            Margin = new Thickness(-7, 0, -7, 10)
        };

        var currentSkin = _c.Skin;
        float animSpeed = (float)AppSettings.Read(d => d.AnimationSpeed);
        for (int i = 0; i < SkinCatalog.All.Length; i++)
        {
            var k = SkinCatalog.All[i];
            bool on = currentSkin == k;
            var card = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = on ? OrangeCardBrush : CardBrush,
                BorderBrush = on ? OrangeBrush : LineBrush,
                BorderThickness = new Thickness(on ? 2 : 1),
                Padding = new Thickness(12),
                MinHeight = 196
            };

            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var previewView = new WpfCharacterView
            {
                Skin = k,
                IsAnimated = on,
                Mood = on ? _previewMood : CharacterMood.Idle,
                Level = (on && _previewMood == CharacterMood.Listening) ? 0.65f : 0f,
                OutputLevel = (on && _previewMood == CharacterMood.Speaking) ? 0.78f : 0f,
                AnimationSpeed = animSpeed,
                ArtHeight = 76,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (on) _charSelectedView = previewView;
            stack.Children.Add(new Border
            {
                Height = 88,
                Child = previewView
            });
            stack.Children.Add(new TextBlock
            {
                Text = k.Title(),
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 3)
            });
            stack.Children.Add(new TextBlock
            {
                Text = k.Blurb(),
                FontSize = 11.5,
                Foreground = DimBrush,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            stack.Children.Add(new TextBlock
            {
                Text = $"Voice: {k.DefaultVoice()}",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = OrangeBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            });

            card.Child = stack;
            var btn = new Button
            {
                Style = (Style)FindResource("PlainButton"),
                Content = card,
                Margin = new Thickness(7)
            };
            System.Windows.Automation.AutomationProperties.SetName(btn, k.Title());
            var ck = k;
            btn.Click += (_, _) =>
            {
                AppSettings.Update("Skin", d =>
                {
                    d.Skin = ck.Key();
                    if (d.AutoVoicePreset) d.Voice = ck.DefaultVoice();
                });
            };
            cardsGrid.Children.Add(btn);
        }
        root.Children.Add(cardsGrid);

        // Live 11-state preview bar
        var stateWrap = new System.Windows.Controls.WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var st in SkinCatalog.AllStates)
        {
            bool active = _previewMood == st;
            var chip = new Button
            {
                Style = (Style)FindResource("PlainButton"),
                Margin = new Thickness(0, 0, 6, 6),
                Content = new Border
                {
                    CornerRadius = new CornerRadius(12),
                    Background = active ? OrangeBrush : new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                    BorderBrush = active ? OrangeBrush : SubtleBorderBrush,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 5, 10, 5),
                    Child = new TextBlock
                    {
                        Text = st.StateLabel(),
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = active ? DarkInkBrush : Brushes.White
                    }
                }
            };
            var cst = st;
            chip.Click += (_, _) => { _previewMood = cst; RenderPage(); };
            stateWrap.Children.Add(chip);
        }
        var previewStack = new StackPanel();
        previewStack.Children.Add(stateWrap);
        previewStack.Children.Add(new TextBlock
        {
            Text = $"Previewing “{_previewMood.StateLabel()}” on {currentSkin.Title()}.",
            FontSize = 12,
            Foreground = DimBrush
        });
        root.Children.Add(Card("State preview", previewStack));

        // Character size & animation speed sliders
        var motionStack = new StackPanel();
        motionStack.Children.Add(SliderRow("Character size", 0.7, 1.5, AppSettings.Read(d => d.CharacterScale),
            v => $"{v:F2}×", v => AppSettings.Update("CharacterScale", d => d.CharacterScale = (float)v)));
        motionStack.Children.Add(SliderRow("Animation speed", 0.5, 2.0, AppSettings.Read(d => d.AnimationSpeed),
            v => $"{v:F2}×", v => AppSettings.Update("AnimationSpeed", d => d.AnimationSpeed = (float)v)));
        root.Children.Add(Card("Size and motion", motionStack));

        var onScreen = new StackPanel();
        var curMode = AppSettings.Read(d => d.CharacterMode);
        onScreen.Children.Add(SegmentedControl(
            new[] { ("always", "Always on screen"), ("talking", "Only while talking"), ("hidden", "Hidden (voice only)") },
            curMode,
            val => AppSettings.Update("CharacterMode", d => d.CharacterMode = val)));
        onScreen.Children.Add(IconRow("Drag the character to any spot on any screen. Glide remembers it."));
        onScreen.Children.Add(IconRow("Click the character to start or stop hands-free."));
        onScreen.Children.Add(IconRow("The arrow in the system tray can also switch this."));

        var resetBtn = new Button
        {
            Content = "Put it back at the top",
            Style = (Style)FindResource("SubtleBtn"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0)
        };
        resetBtn.Click += (_, _) => _resetPosition();
        onScreen.Children.Add(resetBtn);
        root.Children.Add(Card("On screen", onScreen));

        return root;
    }

    // MARK: - Voice Page

    private UIElement BuildVoicePage()
    {
        var root = new StackPanel();
        root.Children.Add(PageTitle("Voice", "Press ▶ to hear a voice right here. Nothing else starts."));

        var voicesStack = new StackPanel();
        var curVoice = _c.Voice;
        var vp = VoicePreviewService.Shared;

        foreach (var (vName, vDesc) in Voices)
        {
            bool on = curVoice == vName;
            bool isLoading = vp.Loading == vName;
            bool isPlaying = vp.Playing == vName;

            var rowBg = new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = on ? new SolidColorBrush(Color.FromArgb(30, 0xFF, 0x62, 0x24)) : Brushes.Transparent,
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 2, 0, 2)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var radio = new Grid { Width = 16, Height = 16, Margin = new Thickness(0, 0, 12, 0) };
            radio.Children.Add(new Ellipse
            {
                Stroke = on ? OrangeBrush : new SolidColorBrush(Color.FromArgb(128, 0xB8, 0xAB, 0xA1)),
                StrokeThickness = 2
            });
            if (on) radio.Children.Add(new Ellipse { Fill = OrangeBrush, Margin = new Thickness(4) });
            left.Children.Add(radio);
            left.Children.Add(new TextBlock { Text = vName, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Width = 72 });
            left.Children.Add(new TextBlock { Text = vDesc, FontSize = 13, Foreground = DimBrush });

            var pickBtn = new Button { Style = (Style)FindResource("PlainButton"), Content = left };
            var cv = vName;
            pickBtn.Click += (_, _) => AppSettings.Update("Voice", d => d.Voice = cv);
            Grid.SetColumn(pickBtn, 0);
            grid.Children.Add(pickBtn);

            var testBtn = new Button
            {
                Style = (Style)FindResource("PlainButton"),
                IsEnabled = _c.HasKey,
                Content = new Border
                {
                    CornerRadius = new CornerRadius(14),
                    Background = new SolidColorBrush(Color.FromArgb(isLoading || isPlaying ? (byte)32 : (byte)18, 255, 255, 255)),
                    Padding = new Thickness(11, 5, 11, 5),
                    Child = new TextBlock
                    {
                        Text = isLoading ? "Loading…" : (isPlaying ? "■ Stop" : "▶ Test voice"),
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = (isLoading || isPlaying) ? OrangeBrush : Brushes.White
                    }
                }
            };
            testBtn.Click += (_, _) => vp.Play(cv, _c.Skin.Key(), _c.CallMe);
            Grid.SetColumn(testBtn, 1);
            grid.Children.Add(testBtn);

            rowBg.Child = grid;
            voicesStack.Children.Add(rowBg);
        }

        if (!string.IsNullOrEmpty(vp.Problem))
            voicesStack.Children.Add(new TextBlock { Text = vp.Problem, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x55, 0x55)), Margin = new Thickness(0, 6, 0, 0) });

        voicesStack.Children.Add(new TextBlock
        {
            Text = "Each voice says a line as your current character. The first play of a voice costs about 200 tokens (under ₹0.01); after that it is saved on this PC.",
            FontSize = 12,
            Foreground = DimBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        });
        root.Children.Add(Card("Voices", voicesStack));

        // Audio devices, noise suppression & voice interruption check
        var audioStack = new StackPanel();
        var micCombo = new ComboBox { Style = (Style)FindResource("DarkComboBox"), Width = 260 };
        var mics = AudioEngine.ListMicDevices();
        micCombo.Items.Add(new ComboBoxItem { Content = "System default microphone", Tag = "" });
        foreach (var m in mics) micCombo.Items.Add(new ComboBoxItem { Content = m.Name, Tag = m.Id });
        var curMic = AppSettings.Read(d => d.MicDevice);
        micCombo.SelectedIndex = Math.Max(0, mics.FindIndex(m => m.Id == curMic) + 1);
        micCombo.SelectionChanged += (_, _) =>
        {
            if (micCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string id)
                AppSettings.Update("MicDevice", d => d.MicDevice = id);
        };
        audioStack.Children.Add(LabeledRow("Microphone input", micCombo));

        var spkCombo = new ComboBox { Style = (Style)FindResource("DarkComboBox"), Width = 260 };
        var spks = AudioEngine.ListSpeakerDevices();
        spkCombo.Items.Add(new ComboBoxItem { Content = "System default speaker", Tag = "" });
        foreach (var s in spks) spkCombo.Items.Add(new ComboBoxItem { Content = s.Name, Tag = s.Id });
        var curSpk = AppSettings.Read(d => d.SpeakerDevice);
        spkCombo.SelectedIndex = Math.Max(0, spks.FindIndex(s => s.Id == curSpk) + 1);
        spkCombo.SelectionChanged += (_, _) =>
        {
            if (spkCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string id)
                AppSettings.Update("SpeakerDevice", d => d.SpeakerDevice = id);
        };
        audioStack.Children.Add(LabeledRow("Speaker output", spkCombo));

        var noiseSwitch = new CheckBox { Style = (Style)FindResource("DarkSwitch"), IsChecked = AppSettings.Read(d => d.NoiseSuppression) };
        noiseSwitch.Checked += (_, _) => AppSettings.Update("NoiseSuppression", d => d.NoiseSuppression = true);
        noiseSwitch.Unchecked += (_, _) => AppSettings.Update("NoiseSuppression", d => d.NoiseSuppression = false);
        audioStack.Children.Add(LabeledRow("Background noise suppression & high-pass filter", noiseSwitch));

        var presetSwitch = new CheckBox { Style = (Style)FindResource("DarkSwitch"), IsChecked = AppSettings.Read(d => d.AutoVoicePreset) };
        presetSwitch.Checked += (_, _) => AppSettings.Update("AutoVoicePreset", d => d.AutoVoicePreset = true);
        presetSwitch.Unchecked += (_, _) => AppSettings.Update("AutoVoicePreset", d => d.AutoVoicePreset = false);
        audioStack.Children.Add(LabeledRow("Switch voice automatically when changing character", presetSwitch));

        var testInterruptBtn = new Button { Content = "Test voice interruption", Style = (Style)FindResource("SubtleBtn") };
        var interruptOut = new TextBlock
        {
            Text = string.IsNullOrEmpty(_interruptionResult) ? "Plays a brief test tone and checks whether your mic interrupts it cleanly." : _interruptionResult,
            FontSize = 12,
            Foreground = DimBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        };
        testInterruptBtn.Click += async (_, _) =>
        {
            testInterruptBtn.IsEnabled = false;
            interruptOut.Text = "Playing test tone… speak now to test barge-in interruption…";
            _interruptionResult = await _c.RunInterruptionTestAsync();
            interruptOut.Text = _interruptionResult;
            testInterruptBtn.IsEnabled = true;
        };
        audioStack.Children.Add(LabeledRow("Full-duplex interruption check", testInterruptBtn));
        audioStack.Children.Add(interruptOut);
        root.Children.Add(Card("Audio devices & quality", audioStack));

        // How Glide talks to you
        var talkStack = new StackPanel();
        var callTb = new TextBox { Style = (Style)FindResource("DarkTextBox"), Text = _c.CallMe, Width = 160 };
        callTb.TextChanged += (_, _) => AppSettings.Update("CallMe", d => d.CallMe = callTb.Text);
        talkStack.Children.Add(LabeledRow("Call me", callTb));

        var langCombo = new ComboBox { Style = (Style)FindResource("DarkComboBox"), Width = 200 };
        var langs = new[] { ("auto", "Match my language"), ("english", "Always English"), ("hinglish", "Always Hinglish") };
        foreach (var (id, lbl) in langs) langCombo.Items.Add(new ComboBoxItem { Content = lbl, Tag = id });
        langCombo.SelectedIndex = Math.Max(0, Array.FindIndex(langs, x => x.Item1 == _c.ReplyLanguage));
        langCombo.SelectionChanged += (_, _) =>
        {
            if (langCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string tag)
                AppSettings.Update("ReplyLanguage", d => d.ReplyLanguage = tag);
        };
        talkStack.Children.Add(LabeledRow("Reply language", langCombo));

        talkStack.Children.Add(new TextBlock { Text = "My accounts", Foreground = DimBrush, FontSize = 13, Margin = new Thickness(0, 6, 0, 4) });
        var accTb = new TextBox { Style = (Style)FindResource("DarkTextBox"), Text = AppSettings.Read(d => d.MyAccounts) };
        accTb.TextChanged += (_, _) => AppSettings.Update("MyAccounts", d => d.MyAccounts = accTb.Text);
        talkStack.Children.Add(accTb);
        talkStack.Children.Add(new TextBlock { Text = "So “my channel” or “my reels” goes to the right place.", FontSize = 12, Foreground = DimBrush, Margin = new Thickness(0, 4, 0, 4) });
        talkStack.Children.Add(new TextBlock { Text = "Changes apply to the next session.", FontSize = 12, Foreground = DimBrush });
        root.Children.Add(Card("How Glide talks to you", talkStack));

        return root;
    }

    // MARK: - Talking Page

    private UIElement BuildTalkingPage()
    {
        var root = new StackPanel();
        root.Children.Add(PageTitle("Talking", "How you start, stop and hand over the mic."));

        var shortcutStack = new StackPanel();
        var hkCombo = new ComboBox { Style = (Style)FindResource("DarkComboBox"), Width = 200 };
        foreach (var opt in HotKeyManager.Options)
            hkCombo.Items.Add(new ComboBoxItem { Content = opt.Label, Tag = opt.Id });
        var curHk = AppSettings.Read(d => d.HotKey);
        hkCombo.SelectedIndex = Math.Max(0, Array.FindIndex(HotKeyManager.Options, o => o.Id == curHk));
        hkCombo.SelectionChanged += (_, _) =>
        {
            if (hkCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string id)
                AppSettings.Update("HotKey", d => d.HotKey = id);
        };

        shortcutStack.Children.Add(LabeledRow("Talk key", hkCombo));
        shortcutStack.Children.Add(IconRow($"Hold {HotKeyManager.CurrentLabel}: talk, let go to send. The mic is off otherwise."));

        var tapSwitch = new CheckBox { Style = (Style)FindResource("DarkSwitch"), IsChecked = AppSettings.Read(d => d.TapHandsFree) };
        tapSwitch.Checked += (_, _) => AppSettings.Update("TapHandsFree", d => d.TapHandsFree = true);
        tapSwitch.Unchecked += (_, _) => AppSettings.Update("TapHandsFree", d => d.TapHandsFree = false);
        shortcutStack.Children.Add(LabeledRow($"Tap {HotKeyManager.CurrentLabel} for hands-free (tap again to stop)", tapSwitch));
        root.Children.Add(Card("Shortcut", shortcutStack));

        var wakeStack = new StackPanel();
        var wakeSwitch = new CheckBox { Style = (Style)FindResource("DarkSwitch"), IsChecked = AppSettings.Read(d => d.WakeWordEnabled) };
        wakeSwitch.Checked += (_, _) => AppSettings.Update("WakeWordEnabled", d => d.WakeWordEnabled = true);
        wakeSwitch.Unchecked += (_, _) => AppSettings.Update("WakeWordEnabled", d => d.WakeWordEnabled = false);
        wakeStack.Children.Add(LabeledRow("Wake word activation (hands-free)", wakeSwitch));

        var wakeTb = new TextBox { Style = (Style)FindResource("DarkTextBox"), Text = AppSettings.Read(d => d.WakeWord), Width = 200 };
        wakeTb.TextChanged += (_, _) => AppSettings.Update("WakeWord", d => d.WakeWord = wakeTb.Text);
        wakeStack.Children.Add(LabeledRow("Wake phrase", wakeTb));

        wakeStack.Children.Add(SliderRow("Microphone sensitivity", 0.4, 3.0, AppSettings.Read(d => d.MicSensitivity),
            v => $"{v:F2}×", v => AppSettings.Update("MicSensitivity", d => d.MicSensitivity = (float)v)));

        var transcriptSwitch = new CheckBox { Style = (Style)FindResource("DarkSwitch"), IsChecked = AppSettings.Read(d => d.LiveTranscription) };
        transcriptSwitch.Checked += (_, _) => AppSettings.Update("LiveTranscription", d => d.LiveTranscription = true);
        transcriptSwitch.Unchecked += (_, _) => AppSettings.Update("LiveTranscription", d => d.LiveTranscription = false);
        wakeStack.Children.Add(LabeledRow("Show live speech transcription in pill", transcriptSwitch));
        root.Children.Add(Card("Wake word & sensitivity", wakeStack));

        var stopStack = new StackPanel();
        var stopTb = new TextBox { Style = (Style)FindResource("DarkTextBox"), Text = AppSettings.Read(d => d.StopWords) };
        stopTb.TextChanged += (_, _) => AppSettings.Update("StopWords", d => d.StopWords = stopTb.Text);
        stopStack.Children.Add(stopTb);
        stopStack.Children.Add(new TextBlock
        {
            Text = "Say any of these (comma separated) and Glide says goodbye and turns the mic off. The stop button on the character and in this window stops everything at once.",
            FontSize = 12,
            Foreground = DimBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 6)
        });
        var resetStopBtn = new Button
        {
            Style = (Style)FindResource("PlainButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = new TextBlock { Text = "Reset to default", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0x9F, 0xFF)) }
        };
        resetStopBtn.Click += (_, _) =>
        {
            AppSettings.Update("StopWords", d => d.StopWords = AppSettingsData.DefaultStopWords);
            stopTb.Text = AppSettingsData.DefaultStopWords;
        };
        stopStack.Children.Add(resetStopBtn);
        root.Children.Add(Card("Stop words", stopStack));

        var quietStack = new StackPanel();
        var curIdle = AppSettings.Read(d => d.IdleClose).ToString();
        quietStack.Children.Add(LabeledRow("Close a push-to-talk session after",
            SegmentedControl(
                new[] { ("30", "30 s"), ("45", "45 s"), ("90", "90 s"), ("180", "3 min") },
                curIdle,
                v => { if (int.TryParse(v, out int sec)) AppSettings.Update("IdleClose", d => d.IdleClose = sec); },
                width: 260)));
        quietStack.Children.Add(new TextBlock
        {
            Text = "A new session starts with an empty memory, which keeps every request cheap. Hands-free closes after 3 quiet minutes.",
            FontSize = 12,
            Foreground = DimBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        });
        root.Children.Add(Card("Quiet time", quietStack));

        return root;
    }

    // MARK: - Activity Page

    private UIElement BuildActivityPage()
    {
        var root = new StackPanel();
        var d = UsageStore.Day();
        long total = d.GetValueOrDefault("total");
        long test = d.GetValueOrDefault("test_total");

        root.Children.Add(PageTitle("Activity", "What Glide did and what it cost, on this PC only."));

        var todayStack = new StackPanel();
        var headline = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        headline.Children.Add(MiniStat($"₹{UsageStore.Inr(d):F1}", "estimated cost", 30));
        headline.Children.Add(MiniStat(total.ToString("N0"), "tokens", 30));
        headline.Children.Add(MiniStat(_c.TodaySessions.ToString(), "sessions", 0));
        todayStack.Children.Add(headline);

        if (test > 0)
        {
            int pct = total > 0 ? (int)(test * 100 / total) : 0;
            todayStack.Children.Add(new TextBlock
            {
                Text = $"{test:N0} of these tokens ({pct}%) were automated test runs, not your own use.",
                FontSize = 13,
                Foreground = OrangeBrush,
                Margin = new Thickness(0, 0, 0, 10)
            });
        }

        foreach (var (k, name) in UsageStore.Names)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });

            var t0 = new TextBlock { Text = name, FontSize = 13, Foreground = DimBrush };
            var t1 = new TextBlock { Text = d.GetValueOrDefault(k).ToString("N0"), FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right };
            var t2 = new TextBlock { Text = $"₹{UsageStore.Inr(d, k):F2}", FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(t0, 0); Grid.SetColumn(t1, 1); Grid.SetColumn(t2, 2);
            g.Children.Add(t0); g.Children.Add(t1); g.Children.Add(t2);
            todayStack.Children.Add(g);
        }

        todayStack.Children.Add(new TextBlock
        {
            Text = $"Why it adds up: every turn resends the whole conversation (instructions, page text, screenshots) to Gemini, so one 5-task request is about 20,000 tokens (≈₹1.5). Estimate at Google's paid Live rates: $0.75/M text in, $1/M images, $3/M voice in, $4.50/M text out, $12/M voice out, ₹{(int)UsageStore.InrPerUsd}/$. Your Google AI Studio billing page is the exact figure.",
            FontSize = 12,
            Foreground = DimBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        });
        root.Children.Add(Card("Today", todayStack));

        // 7-day chart
        var week = UsageStore.Week();
        double top = Math.Max(week.Max(w => w.Inr), 1.0);
        var chartGrid = new Grid { Height = 125 };
        for (int i = 0; i < week.Count; i++)
            chartGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (int i = 0; i < week.Count; i++)
        {
            var (label, inr, _) = week[i];
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center };
            col.Children.Add(new TextBlock
            {
                Text = inr > 0 ? $"₹{inr:F0}" : "",
                FontSize = 10.5,
                Foreground = DimBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            });
            col.Children.Add(new Border
            {
                Width = 44,
                Height = Math.Max(3, 86 * inr / top),
                CornerRadius = new CornerRadius(4),
                Background = label == "Today" ? OrangeBrush : new SolidColorBrush(Color.FromArgb(115, 0xFF, 0x62, 0x24))
            });
            col.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = DimBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 0)
            });
            Grid.SetColumn(col, i);
            chartGrid.Children.Add(col);
        }
        root.Children.Add(Card("Last 7 days", chartGrid));

        // History
        var histStack = new StackPanel();
        var history = UsageStore.AllHistory();
        if (history.Count == 0)
        {
            histStack.Children.Add(new TextBlock { Text = "Nothing yet. Requests show up here after Glide answers.", Foreground = DimBrush, FontSize = 13 });
        }
        else
        {
            foreach (var r in history.Take(30))
            {
                var item = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
                var topLine = new Grid();
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var timeTxt = new TextBlock { Text = r.At.ToShortTimeString(), FontSize = 11.5, Foreground = DimBrush, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                var reqTxt = new TextBlock { Text = string.IsNullOrEmpty(r.Text) ? "(voice)" : r.Text, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
                string durText = r.DurationMs > 0 ? $" · {r.DurationMs / 1000.0:F1}s" : "";
                string stText = string.IsNullOrEmpty(r.Status) ? "" : $" · {r.Status}";
                var metaTxt = new TextBlock
                {
                    Text = $"{r.Tools.Count} actions{durText}{stText} · {r.Tokens:N0} tok",
                    FontSize = 11.5,
                    Foreground = r.Status == "error" ? new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x7A)) : DimBrush,
                    VerticalAlignment = VerticalAlignment.Center
                };

                Grid.SetColumn(timeTxt, 0); Grid.SetColumn(reqTxt, 1); Grid.SetColumn(metaTxt, 2);
                topLine.Children.Add(timeTxt); topLine.Children.Add(reqTxt); topLine.Children.Add(metaTxt);
                item.Children.Add(topLine);

                if (r.Traces.Count > 0)
                {
                    item.Children.Add(new TextBlock
                    {
                        Text = "Trace: " + string.Join(" → ", r.Traces.Take(5)),
                        FontSize = 11.5,
                        Foreground = OrangeBrush,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                }

                if (!string.IsNullOrEmpty(r.Said))
                {
                    item.Children.Add(new TextBlock
                    {
                        Text = $"“{r.Said}”",
                        FontSize = 12.5,
                        Foreground = DimBrush,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(0, 3, 0, 0)
                    });
                }
                histStack.Children.Add(item);
                histStack.Children.Add(new Rectangle { Height = 1, Fill = LineBrush });
            }

            int okCount = history.Count(r => r.Status != "error" && r.Status != "cancelled");
            int errCount = history.Count(r => r.Status == "error");
            int canCount = history.Count(r => r.Status == "cancelled");
            int rate = history.Count > 0 ? okCount * 100 / history.Count : 100;
            histStack.Children.Add(new TextBlock
            {
                Text = $"Verified outcomes: {okCount} done · {errCount} failed · {canCount} cancelled ({rate}% success rate)",
                FontSize = 12,
                Foreground = DimBrush,
                Margin = new Thickness(0, 8, 0, 0)
            });

            var clearBtn = new Button { Content = "Clear history", Style = (Style)FindResource("SubtleBtn"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            clearBtn.Click += (_, _) => { UsageStore.ClearHistory(); RenderPage(); };
            histStack.Children.Add(clearBtn);
        }
        root.Children.Add(Card("Recent requests", histStack));

        var privacyStack = new StackPanel();
        var histSwitch = new CheckBox { Style = (Style)FindResource("DarkSwitch"), IsChecked = AppSettings.Read(d => d.AllowScreenHistory) };
        histSwitch.Checked += (_, _) => AppSettings.Update("AllowScreenHistory", d => d.AllowScreenHistory = true);
        histSwitch.Unchecked += (_, _) => AppSettings.Update("AllowScreenHistory", d => d.AllowScreenHistory = false);
        privacyStack.Children.Add(LabeledRow("Record action traces in local history", histSwitch));

        var memSwitch = new CheckBox { Style = (Style)FindResource("DarkSwitch"), IsChecked = AppSettings.Read(d => d.EnablePersistentMemory) };
        memSwitch.Checked += (_, _) => AppSettings.Update("EnablePersistentMemory", d => d.EnablePersistentMemory = true);
        memSwitch.Unchecked += (_, _) => AppSettings.Update("EnablePersistentMemory", d => d.EnablePersistentMemory = false);
        privacyStack.Children.Add(LabeledRow($"Allow persistent local memory ({MemoryStore.All().Count} saved)", memSwitch));

        var clearMemBtn = new Button { Content = "Clear local memory", Style = (Style)FindResource("SubtleBtn"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        clearMemBtn.Click += (_, _) => { MemoryStore.Clear(); RenderPage(); };
        privacyStack.Children.Add(clearMemBtn);
        root.Children.Add(Card("Privacy controls", privacyStack));

        return root;
    }

    // MARK: - Connection Page

    private UIElement BuildConnectionPage()
    {
        var root = new StackPanel();
        root.Children.Add(PageTitle("Connection", "Your AI provider and key. The key stays in Windows Credential Manager."));

        var connStack = new StackPanel();
        var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        statusRow.Children.Add(new Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = _c.Phase == CharacterMood.Error ? new SolidColorBrush(Color.FromRgb(0xFF, 0x55, 0x55))
                : (_c.HasKey ? new SolidColorBrush(Color.FromRgb(0x38, 0xD9, 0x6B)) : OrangeBrush),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        string liveDesc = !_c.HasKey ? "No key yet"
            : _c.Phase switch
            {
                CharacterMood.Connecting => "Connecting to Gemini Live…",
                CharacterMood.Reconnecting => $"Reconnecting (attempt {_c.ReconnectAttempts}/3)…",
                CharacterMood.Error => "Disconnected (retrying/reset)",
                _ when _c.On => "Connected · Gemini Live active",
                _ => "Google Gemini · key saved · ready"
            };
        statusRow.Children.Add(new TextBlock
        {
            Text = liveDesc,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White
        });
        connStack.Children.Add(statusRow);

        connStack.Children.Add(new TextBlock
        {
            Text = _c.LastLatencyMs > 0
                ? $"Measured connect latency: {_c.LastLatencyMs} ms · Automatic backoff recovery active"
                : "Latency is measured on session start · Automatic exponential backoff enabled",
            FontSize = 12,
            Foreground = DimBrush,
            Margin = new Thickness(0, 0, 0, 10)
        });

        var modelCombo = new ComboBox { Style = (Style)FindResource("DarkComboBox"), Width = 310 };
        foreach (var (id, desc) in Models) modelCombo.Items.Add(new ComboBoxItem { Content = desc, Tag = id });
        modelCombo.SelectedIndex = Math.Max(0, Array.FindIndex(Models, m => m.Item1 == _c.Model));
        modelCombo.SelectionChanged += (_, _) =>
        {
            if (modelCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string id)
                AppSettings.Update("Model", d => d.Model = id);
        };
        connStack.Children.Add(LabeledRow("Live model", modelCombo));
        root.Children.Add(Card("Current connection", connStack));

        // API key card
        var keyStack = new StackPanel();
        var inputRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var keyInputGrid = new Grid();
        var keyHint = new TextBlock
        {
            Text = "Gemini API key (starts with AIza…)",
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromArgb(105, 255, 255, 255)),
            Margin = new Thickness(11, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = string.IsNullOrEmpty(_keyDraft) ? Visibility.Visible : Visibility.Collapsed
        };

        if (_keyReveal)
        {
            var plainTb = new TextBox { Style = (Style)FindResource("DarkTextBox"), Text = _keyDraft };
            System.Windows.Automation.AutomationProperties.SetName(plainTb, "Gemini API key");
            plainTb.TextChanged += (_, _) =>
            {
                _keyDraft = plainTb.Text;
                keyHint.Visibility = string.IsNullOrEmpty(_keyDraft) ? Visibility.Visible : Visibility.Collapsed;
            };
            keyInputGrid.Children.Add(plainTb);
        }
        else
        {
            var pwdBox = new PasswordBox { Style = (Style)FindResource("DarkPasswordBox"), Password = _keyDraft };
            System.Windows.Automation.AutomationProperties.SetName(pwdBox, "Gemini API key");
            pwdBox.PasswordChanged += (_, _) =>
            {
                _keyDraft = pwdBox.Password;
                keyHint.Visibility = string.IsNullOrEmpty(_keyDraft) ? Visibility.Visible : Visibility.Collapsed;
            };
            keyInputGrid.Children.Add(pwdBox);
        }

        keyInputGrid.Children.Add(keyHint);
        Grid.SetColumn(keyInputGrid, 0);
        inputRow.Children.Add(keyInputGrid);

        var eyeBtn = new Button
        {
            Style = (Style)FindResource("SubtleBtn"),
            Content = _keyReveal ? "Hide" : "Show",
            Margin = new Thickness(8, 0, 0, 0)
        };
        eyeBtn.Click += (_, _) => { _keyReveal = !_keyReveal; RenderPage(); };
        Grid.SetColumn(eyeBtn, 1);
        inputRow.Children.Add(eyeBtn);
        keyStack.Children.Add(inputRow);

        var btnRow = new DockPanel();
        var leftBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var pasteBtn = new Button { Content = "Paste", Style = (Style)FindResource("SubtleBtn"), Margin = new Thickness(0, 0, 8, 0) };
        pasteBtn.Click += (_, _) =>
        {
            var clip = System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText().Trim() : "";
            _keyDraft = clip;
            _keyNote = string.IsNullOrEmpty(clip) ? "The clipboard has no text." : $"Pasted {clip.Length} characters. Click Save key.";
            RenderPage();
        };

        var saveBtn = new Button { Content = "Save key", Style = (Style)FindResource("OrangeBtn") };
        saveBtn.Click += (_, _) =>
        {
            var k = _keyDraft.Trim();
            if (string.IsNullOrEmpty(k))
            {
                _keyNote = "The field is empty. Click Paste, or press Ctrl+V in the field.";
                RenderPage();
                return;
            }
            if (CredentialStore.Save(SessionController.KeyAccount, k))
            {
                _keyDraft = "";
                _keyNote = $"Saved. Press {HotKeyManager.CurrentLabel} and talk." + (k.StartsWith("AIza") ? "" : " (Gemini keys usually start with AIza.)");
                TraceLog.Log("key_saved", new Dictionary<string, object?> { ["length"] = k.Length });
            }
            else
            {
                _keyNote = "Couldn't save to Windows Credential Manager. Try again.";
            }
            RenderPage();
        };
        leftBtns.Children.Add(pasteBtn);
        leftBtns.Children.Add(saveBtn);

        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var getKeyLink = new Button
        {
            Style = (Style)FindResource("PlainButton"),
            Margin = new Thickness(0, 0, 12, 0),
            Content = new TextBlock { Text = "Get a key at Google AI Studio", FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0x9F, 0xFF)), VerticalAlignment = VerticalAlignment.Center }
        };
        getKeyLink.Click += (_, _) => Process.Start(new ProcessStartInfo("https://aistudio.google.com/apikey") { UseShellExecute = true });

        var removeBtn = new Button { Content = "Remove", Style = (Style)FindResource("SubtleBtn") };
        removeBtn.Click += (_, _) => { CredentialStore.Delete(SessionController.KeyAccount); _keyNote = "Key removed."; RenderPage(); };
        rightBtns.Children.Add(getKeyLink);
        rightBtns.Children.Add(removeBtn);

        DockPanel.SetDock(rightBtns, Dock.Right);
        btnRow.Children.Add(rightBtns);
        btnRow.Children.Add(leftBtns);
        keyStack.Children.Add(btnRow);

        if (!string.IsNullOrEmpty(_keyNote))
            keyStack.Children.Add(new TextBlock { Text = _keyNote, FontSize = 12, Foreground = DimBrush, Margin = new Thickness(0, 8, 0, 0) });

        root.Children.Add(Card("Gemini API key", keyStack));

        var safetyStack = new StackPanel();
        safetyStack.Children.Add(IconRow("Glide never places an order or pays. It fills the cart and stops."));
        safetyStack.Children.Add(IconRow("It asks before sending a message, posting or deleting. Emails are saved as drafts."));
        safetyStack.Children.Add(IconRow("It only says something is done when it has seen it on screen."));
        safetyStack.Children.Add(IconRow("Screen and voice go only to Google, only while a session runs."));
        root.Children.Add(Card("Safety", safetyStack));

        return root;
    }

    // MARK: - Settings Page

    private UIElement BuildSettingsPage()
    {
        var root = new StackPanel();
        root.Children.Add(PageTitle("Settings", "Permissions, logs and version."));

        var permStack = new StackPanel();
        bool hasMic = WaveInEvent.DeviceCount > 0;
        permStack.Children.Add(PermRow("Microphone", "to hear you", hasMic, () =>
            Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true })));
        permStack.Children.Add(PermRow("UI Automation", "to click and type across apps", true, null));
        permStack.Children.Add(PermRow("Screen Capture", "to look at the screen", true, null));
        root.Children.Add(Card("Permissions", permStack));

        var logsRow = new DockPanel();
        var showBtn = new Button { Content = "Show trace", Style = (Style)FindResource("SubtleBtn") };
        showBtn.Click += (_, _) =>
        {
            if (File.Exists(TraceLog.FilePath))
                Process.Start("explorer.exe", $"/select,\"{TraceLog.FilePath}\"");
            else
                Process.Start("explorer.exe", System.IO.Path.GetDirectoryName(TraceLog.FilePath)!);
        };
        DockPanel.SetDock(showBtn, Dock.Right);
        logsRow.Children.Add(showBtn);
        logsRow.Children.Add(new TextBlock { Text = "Every request, action, result and timing, on this PC only.", Foreground = DimBrush, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(Card("Logs", logsRow));

        var displayStack = new StackPanel();
        displayStack.Children.Add(new TextBlock { Text = "Active display for screen capture & cursor", Foreground = DimBrush, FontSize = 13, Margin = new Thickness(0, 0, 0, 6) });
        displayStack.Children.Add(SegmentedControl(
            new[] { ("primary", "Primary screen"), ("cursor", "Cursor screen"), ("foreground", "Active app screen") },
            AppSettings.Read(d => d.MonitorMode),
            val => AppSettings.Update("MonitorMode", d => d.MonitorMode = val)));
        displayStack.Children.Add(SliderRow("Floating pill opacity", 0.4, 1.0, AppSettings.Read(d => d.OverlayOpacity),
            v => $"{(int)Math.Round(v * 100)}%", v => AppSettings.Update("OverlayOpacity", d => d.OverlayOpacity = (float)v)));
        root.Children.Add(Card("Display & overlay", displayStack));

        var safetyCfgStack = new StackPanel();
        var confirmSwitch = new CheckBox { Style = (Style)FindResource("DarkSwitch"), IsChecked = AppSettings.Read(d => d.ConfirmSensitiveActions) };
        confirmSwitch.Checked += (_, _) => AppSettings.Update("ConfirmSensitiveActions", d => d.ConfirmSensitiveActions = true);
        confirmSwitch.Unchecked += (_, _) => AppSettings.Update("ConfirmSensitiveActions", d => d.ConfirmSensitiveActions = false);
        safetyCfgStack.Children.Add(LabeledRow("Confirm before posting public comments or sensitive actions", confirmSwitch));

        var memCfgSwitch = new CheckBox { Style = (Style)FindResource("DarkSwitch"), IsChecked = AppSettings.Read(d => d.EnablePersistentMemory) };
        memCfgSwitch.Checked += (_, _) => AppSettings.Update("EnablePersistentMemory", d => d.EnablePersistentMemory = true);
        memCfgSwitch.Unchecked += (_, _) => AppSettings.Update("EnablePersistentMemory", d => d.EnablePersistentMemory = false);
        safetyCfgStack.Children.Add(LabeledRow($"Allow persistent local memory ({MemoryStore.All().Count} facts)", memCfgSwitch));

        var clearMemSettingsBtn = new Button { Content = "Clear saved memory", Style = (Style)FindResource("SubtleBtn"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        clearMemSettingsBtn.Click += (_, _) => { MemoryStore.Clear(); RenderPage(); };
        safetyCfgStack.Children.Add(clearMemSettingsBtn);
        root.Children.Add(Card("Privacy & confirmations", safetyCfgStack));

        var aboutStack = new StackPanel();
        aboutStack.Children.Add(new TextBlock { Text = "Glide 1.0.0 · AI Desktop Agent · Your desktop, in motion. · Created by Yajat Arora", Foreground = Brushes.White, FontSize = 13 });
        if (AppSettings.Read(d => d.DevInbox))
            aboutStack.Children.Add(new TextBlock { Text = "Developer test inbox is on (used for automated tests).", FontSize = 12, Foreground = OrangeBrush, Margin = new Thickness(0, 6, 0, 0) });
        root.Children.Add(Card("About", aboutStack));

        return root;
    }

    // MARK: - Helpers

    private static UIElement PageTitle(string title, string sub)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        sp.Children.Add(new TextBlock { Text = title, FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
        sp.Children.Add(new TextBlock { Text = sub, FontSize = 14, Foreground = DimBrush, Margin = new Thickness(0, 4, 0, 0) });
        return sp;
    }

    private static UIElement Card(string title, UIElement content)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 12) });
        sp.Children.Add(content);
        return new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = CardBrush,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18),
            Margin = new Thickness(0, 0, 0, 14),
            Child = sp
        };
    }

    private static UIElement LabeledRow(string label, UIElement control)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        DockPanel.SetDock(control, Dock.Right);
        dp.Children.Add(control);
        dp.Children.Add(new TextBlock { Text = label, Foreground = DimBrush, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        return dp;
    }

    private static UIElement SliderRow(string label, double min, double max, double value, Func<double, string> format, Action<double> onChanged)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        var valTxt = new TextBlock
        {
            Text = format(value),
            Foreground = Brushes.White,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Width = 48,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var slider = new System.Windows.Controls.Slider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            Width = 170,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        slider.ValueChanged += (_, e) =>
        {
            valTxt.Text = format(e.NewValue);
            onChanged(e.NewValue);
        };
        DockPanel.SetDock(valTxt, Dock.Right);
        DockPanel.SetDock(slider, Dock.Right);
        dp.Children.Add(valTxt);
        dp.Children.Add(slider);
        dp.Children.Add(new TextBlock { Text = label, Foreground = DimBrush, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        return dp;
    }

    private static UIElement IconRow(string text)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        sp.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = OrangeBrush, Margin = new Thickness(4, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = text, FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(217, 255, 255, 255)), TextWrapping = TextWrapping.Wrap });
        return sp;
    }

    private UIElement PermRow(string title, string why, bool ok, Action? fix)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
        if (!ok && fix != null)
        {
            var btn = new Button { Content = "Allow", Style = (Style)FindResource("SubtleBtn") };
            btn.Click += (_, _) => fix();
            DockPanel.SetDock(btn, Dock.Right);
            dp.Children.Add(btn);
        }
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = ok ? new SolidColorBrush(Color.FromRgb(0x38, 0xD9, 0x6B)) : OrangeBrush, Margin = new Thickness(0, 0, 10, 0) });
        sp.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 13, Margin = new Thickness(0, 0, 8, 0) });
        sp.Children.Add(new TextBlock { Text = why, Foreground = DimBrush, FontSize = 13 });
        dp.Children.Add(sp);
        return dp;
    }

    private static UIElement MiniStat(string big, string small, double rightMargin) =>
        MiniStat(big, small, rightMargin, out _);

    private static UIElement MiniStat(string big, string small, double rightMargin, out TextBlock bigBlock)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, rightMargin, 0) };
        bigBlock = new TextBlock { Text = big, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
        sp.Children.Add(bigBlock);
        sp.Children.Add(new TextBlock { Text = small, FontSize = 12, Foreground = DimBrush });
        return sp;
    }

    private UIElement SegmentedControl((string Id, string Label)[] options, string current, Action<string> onPick, double? width = null)
    {
        var grid = new Grid();
        for (int i = 0; i < options.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (id, lbl) = options[i];
            bool active = current == id;
            var btn = new Button
            {
                Style = (Style)FindResource("PlainButton"),
                Content = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Background = active ? OrangeBrush : Brushes.Transparent,
                    Padding = new Thickness(10, 6, 10, 6),
                    Child = new TextBlock
                    {
                        Text = lbl,
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = active ? DarkInkBrush : DimBrush,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            };
            var cid = id;
            btn.Click += (_, _) => { onPick(cid); RenderPage(); };
            Grid.SetColumn(btn, i);
            grid.Children.Add(btn);
        }
        var border = new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(15, 255, 255, 255)),
            Padding = new Thickness(3),
            Margin = new Thickness(0, 0, 0, 8),
            Child = grid
        };
        if (width.HasValue) border.Width = width.Value;
        return border;
    }

    private void StopButton_Click(object sender, RoutedEventArgs e) => _c.Stop();
    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Hide();

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
