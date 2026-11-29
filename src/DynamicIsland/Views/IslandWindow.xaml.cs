using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using DynamicIsland.Services;
using Forms = System.Windows.Forms;

namespace DynamicIsland.Views;

/// <summary>
/// The pill at the top of the screen. It morphs between three shapes:
/// idle (clock), compact (the activity that wins the priority) and the expanded panel.
/// </summary>
public partial class IslandWindow : Window
{
    private const double BaseWidth = 640, BaseHeight = 460;
    private const double IdleHeight = 36, CompactHeight = 44, EmergencyHeight = 58;
    private const double PanelWidth = 590, PanelHeight = 410;

    private enum Mode { Idle, Compact, Panel }

    private readonly IslandContext _ctx;
    private readonly IslandViewModel _vm;
    private readonly DispatcherTimer _hoverTimer, _collapseTimer, _clockTimer, _fastTimer, _envTimer, _tickTimer, _resizeTimer;
    private readonly List<ScaleTransform> _compactBars = new(), _panelBars = new();
    private readonly List<Rectangle> _compactBarRects = new(), _panelBarRects = new();

    private IntPtr _hwnd;
    private Mode _mode = Mode.Idle;
    private Activity? _shown;
    private ActivityLevel _shownLevel;
    private bool _panelOpen;
    private string _tab = "home";
    private bool _isFullscreen;
    private bool _userHidden;
    private bool _dragging, _dragOut;
    private bool _refreshQueued;
    private bool _repositioning;
    private bool _glowOn;
    private string _glowColor = "";
    private double _targetWidth, _targetHeight;
    private int _envTick, _fastTick;
    private string _lastMinute = "";
    private Point _dragStart;
    private TrayFile? _dragItem;
    private bool _allowClose;

    public static readonly DependencyProperty IslandRadiusProperty = DependencyProperty.Register(
        nameof(IslandRadius), typeof(double), typeof(IslandWindow),
        new PropertyMetadata(18.0, (d, e) => ((IslandWindow)d).ApplyRadius((double)e.NewValue)));

    public double IslandRadius
    {
        get => (double)GetValue(IslandRadiusProperty);
        set => SetValue(IslandRadiusProperty, value);
    }

    public IslandWindow(IslandContext ctx, IslandViewModel vm)
    {
        InitializeComponent();
        _ctx = ctx;
        _vm = vm;
        DataContext = vm;

        BuildBars(CompactBars, 5, _compactBars, _compactBarRects, 18);
        BuildBars(PanelBars, 16, _panelBars, _panelBarRects, 22);

        _hoverTimer = NewTimer(350, OnHoverTimer);
        _collapseTimer = NewTimer(500, OnCollapseTimer);
        _resizeTimer = NewTimer(140, () => { _resizeTimer!.Stop(); ResizeCompactIfNeeded(); });
        _clockTimer = NewTimer(1000, OnClockTick);
        _fastTimer = NewTimer(33, OnFastTick);
        _envTimer = NewTimer(1000, OnEnvTick);
        _tickTimer = NewTimer(250, () => _ctx.Activities.Tick());

        _ctx.Activities.Changed += QueueRefresh;
        _ctx.Activities.EmergencyRaised += _ => { if (IsVisible || CurrentFilter() != DisplayFilter.Nothing) Sounds.Alert(); };
        _ctx.OpenPanel = tab => Ui.Post(() => OpenPanel(tab, force: true));

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) => Refresh(force: true);
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Reposition));
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        Island.SizeChanged += (_, _) => UpdateClip();
        Closing += OnClosing;

        ApplyAppearance();
        _clockTimer.Start();
        _envTimer.Start();
        _tickTimer.Start();
    }

    private AppSettings Settings => _ctx.Settings.Current;

    private DispatcherTimer NewTimer(int ms, Action tick)
    {
        var t = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) =>
        {
            try { tick(); }
            catch (Exception ex) { Log.Error("Timer pulau error", ex); }
        };
        return t;
    }

    private static void BuildBars(Panel host, int count, List<ScaleTransform> scales, List<Rectangle> rects, double height)
    {
        for (int i = 0; i < count; i++)
        {
            var st = new ScaleTransform(1, 0.15);
            var r = new Rectangle
            {
                Width = 3,
                Height = height,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0),
                Fill = Brushes.White,
                RenderTransformOrigin = new Point(0.5, 1),
                RenderTransform = st,
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            scales.Add(st);
            rects.Add(r);
            host.Children.Add(r);
        }
    }

    // =================================================================== window plumbing

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        ex |= Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
        ex &= ~Win32.WS_EX_APPWINDOW;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex));
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        Reposition();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(Win32.MA_NOACTIVATE);
        }
        return IntPtr.Zero;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Ui.Post(Reposition);

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose) e.Cancel = true;
    }

    public void CloseForExit()
    {
        _allowClose = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        foreach (var t in new[] { _hoverTimer, _collapseTimer, _clockTimer, _fastTimer, _envTimer, _tickTimer, _resizeTimer }) t.Stop();
        Close();
    }

    /// <summary>Places the window at the top-center of the chosen monitor (physical pixels, DPI-aware).</summary>
    public void Reposition()
    {
        if (_hwnd == IntPtr.Zero || _repositioning) return;
        _repositioning = true;
        try
        {
            var st = Settings;
            var screens = Forms.Screen.AllScreens;
            var screen = st.MonitorIndex >= 0 && st.MonitorIndex < screens.Length
                ? screens[st.MonitorIndex]
                : Forms.Screen.PrimaryScreen ?? screens[0];
            var b = screen.Bounds;
            var wa = screen.WorkingArea;

            uint dpi = 96;
            try
            {
                var mon = Win32.MonitorFromPoint(new Win32.POINT(b.Left + b.Width / 2, b.Top + b.Height / 2), Win32.MONITOR_DEFAULTTONEAREST);
                if (Win32.GetDpiForMonitor(mon, 0, out var dx, out _) == 0 && dx > 0) dpi = dx;
            }
            catch { /* Windows 8.1+ only; fall back to 96 */ }

            double k = dpi / 96.0;
            Width = BaseWidth * st.Scale;
            Height = BaseHeight * st.Scale;
            int w = (int)Math.Ceiling(BaseWidth * st.Scale * k);
            int h = (int)Math.Ceiling(BaseHeight * st.Scale * k);
            int x = b.Left + (b.Width - w) / 2 + (int)Math.Round(st.HorizontalOffset * k);
            int y = st.Style == IslandStyle.Notch ? b.Top : wa.Top;
            Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, x, y, w, h, Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
        }
        catch (Exception ex)
        {
            Log.Warn("Gagal memposisikan pulau", ex);
        }
        finally
        {
            _repositioning = false;
        }
    }

    /// <summary>Applies colors, size, style. Called at start and after settings change.</summary>
    public void ApplyAppearance()
    {
        var st = Settings;
        RootScale.ScaleX = RootScale.ScaleY = st.Scale;

        var bg = ImageHelper.ParseColor(st.BackgroundColor, Colors.Black);
        bg.A = (byte)Math.Clamp(st.BackgroundOpacity * 255, 100, 255);
        var bgBrush = new SolidColorBrush(bg);
        bgBrush.Freeze();
        Island.Background = bgBrush;
        GlowBorder.Background = bgBrush;
        Island.Margin = new Thickness(0, st.Style == IslandStyle.Notch ? 0 : st.TopMargin, 0, 0);

        var accent = ImageHelper.ParseColor(st.AccentColor, Color.FromRgb(0x0A, 0x84, 0xFF));
        Application.Current.Resources["AccentBrush"] = new SolidColorBrush(accent);

        _hoverTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, st.HoverDelayMs));
        ApplyRadius(IslandRadius);
        Reposition();
    }

    public void ApplySettings()
    {
        _vm.RefreshFeatureFlags();
        ApplyAppearance();
        if (_panelOpen && !IsTabEnabled(_tab)) SelectTab("home");
        Refresh(force: true);
    }

    public void SetUserHidden(bool hidden)
    {
        _userHidden = hidden;
        if (hidden && _panelOpen) ClosePanel();
        Refresh(force: true);
    }

    public bool UserHidden => _userHidden;

    // =================================================================== shape & animation

    private void ApplyRadius(double r)
    {
        var cr = Settings.Style == IslandStyle.Notch ? new CornerRadius(0, 0, r, r) : new CornerRadius(r);
        Island.CornerRadius = cr;
        GlowBorder.CornerRadius = cr;
        UpdateClip();
    }

    private void UpdateClip()
    {
        double w = Island.ActualWidth, h = Island.ActualHeight;
        if (w <= 0 || h <= 0) return;
        double r = Math.Min(IslandRadius, Math.Min(w, h) / 2);
        bool notch = Settings.Style == IslandStyle.Notch;
        Island.Clip = RoundedRect(w, h, notch ? 0 : r, notch ? 0 : r, r, r);
    }

    private static Geometry RoundedRect(double w, double h, double tl, double tr, double br, double bl)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(tl, 0), true, true);
            c.LineTo(new Point(w - tr, 0), false, false);
            if (tr > 0) c.ArcTo(new Point(w, tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(w, h - br), false, false);
            if (br > 0) c.ArcTo(new Point(w - br, h), new Size(br, br), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(bl, h), false, false);
            if (bl > 0) c.ArcTo(new Point(0, h - bl), new Size(bl, bl), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(0, tl), false, false);
            if (tl > 0) c.ArcTo(new Point(tl, 0), new Size(tl, tl), 0, false, SweepDirection.Clockwise, false, false);
        }
        g.Freeze();
        return g;
    }

    private void AnimateTo(double w, double h, double radius, bool bounce)
    {
        _targetWidth = w;
        _targetHeight = h;
        var dur = TimeSpan.FromMilliseconds(bounce ? 480 : 280);
        IEasingFunction ease = bounce
            ? new BackEase { Amplitude = 0.32, EasingMode = EasingMode.EaseOut }
            : new CubicEase { EasingMode = EasingMode.EaseOut };
        Island.BeginAnimation(WidthProperty, new DoubleAnimation(w, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        Island.BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        BeginAnimation(IslandRadiusProperty, new DoubleAnimation(radius, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }, HandoffBehavior.SnapshotAndReplace);
    }

    private void ShowView(FrameworkElement view)
    {
        foreach (var v in new FrameworkElement[] { IdleView, CompactView, PanelView })
        {
            if (v == view) continue;
            v.BeginAnimation(OpacityProperty, null);
            v.Visibility = Visibility.Collapsed;
        }
        bool wasVisible = view.Visibility == Visibility.Visible;
        view.Visibility = Visibility.Visible;
        if (!wasVisible)
        {
            view.Opacity = 0;
            view.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(110) });
        }
        else if (view == CompactView)
        {
            // Same layout, different activity: a quick cross-fade so the swap does not look abrupt.
            view.BeginAnimation(OpacityProperty, new DoubleAnimation(0.15, 1, TimeSpan.FromMilliseconds(240)));
        }
    }

    private void UpdateGlow(Activity? a)
    {
        bool on = a != null && a.Level == ActivityLevel.Emergency && !a.Dismissed && !_panelOpen && _mode == Mode.Compact;
        if (on)
        {
            if (_glowOn && _glowColor == a!.Accent) return;
            _glowOn = true;
            _glowColor = a!.Accent;
            GlowEffect.Color = ImageHelper.ParseColor(a.Accent, Color.FromRgb(0xFF, 0x45, 0x3A));
            var pulse = new DoubleAnimation(0.35, 0.95, TimeSpan.FromMilliseconds(1100))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            GlowBorder.BeginAnimation(OpacityProperty, pulse);
        }
        else if (_glowOn)
        {
            _glowOn = false;
            _glowColor = "";
            GlowBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)));
        }
    }

    // =================================================================== state machine

    private void QueueRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _refreshQueued = false;
            Refresh();
        }));
    }

    private DisplayFilter CurrentFilter()
    {
        var st = Settings;
        if (_userHidden || st.DoNotDisturb == DndMode.HideAll) return DisplayFilter.Nothing;
        if (_isFullscreen && st.Fullscreen == FullscreenBehavior.Hide) return DisplayFilter.Nothing;
        if (st.DoNotDisturb == DndMode.EmergencyOnly || (_isFullscreen && st.Fullscreen == FullscreenBehavior.EmergencyOnly))
            return DisplayFilter.EmergencyOnly;
        return DisplayFilter.All;
    }

    private void UpdateWindowVisibility(DisplayFilter filter)
    {
        bool visible = _panelOpen
                       || filter == DisplayFilter.All
                       || (filter == DisplayFilter.EmergencyOnly && _ctx.Activities.VisibleEmergencyCount > 0);
        if (visible && !IsVisible)
        {
            Show();
            Reposition();
        }
        else if (!visible && IsVisible)
        {
            Hide();
        }
    }

    public void Refresh(bool force = false)
    {
        if (!IsLoaded && !force) return;
        var filter = CurrentFilter();
        if (filter == DisplayFilter.Nothing && _panelOpen && _userHidden) _panelOpen = false;
        UpdateWindowVisibility(filter);
        _vm.RefreshActivityList();
        UpdateIdleExtras();
        if (_panelOpen) return;

        var current = _ctx.Activities.SelectCurrent(filter);
        if (current == null)
        {
            if (_mode != Mode.Idle || force) GoIdle();
        }
        else if (force || _mode != Mode.Compact || !ReferenceEquals(current, _shown) || current.Level != _shownLevel)
        {
            GoCompact(current);
        }
        UpdateGlow(_mode == Mode.Compact ? _shown : null);
    }

    private void GoIdle()
    {
        Unsubscribe();
        _mode = Mode.Idle;
        _shown = null;
        ShowView(IdleView);
        UpdateIdleTexts();
        AnimateTo(MeasureIdleWidth(), IdleHeight, Settings.Style == IslandStyle.Notch ? 14 : IdleHeight / 2, bounce: true);
        UpdateGlow(null);
    }

    private void GoCompact(Activity a)
    {
        Unsubscribe();
        _mode = Mode.Compact;
        _shown = a;
        _shownLevel = a.Level;
        a.PropertyChanged += OnShownPropertyChanged;

        CompactView.DataContext = a;
        bool emergency = a.Level == ActivityLevel.Emergency;
        double h = emergency ? EmergencyHeight : CompactHeight;
        CompactTitle.FontSize = emergency ? 14 : 13;
        CompactSubtitle.FontSize = emergency ? 12 : 11.5;
        CompactRight.FontSize = a.Kind == ActivityKind.Timer ? 16 : 13;
        double textMax = a.Kind == ActivityKind.Notification || emergency ? 300 : 240;
        CompactTitle.MaxWidth = CompactSubtitle.MaxWidth = textMax;
        ColorBars(_compactBarRects, a.Accent);

        ShowView(CompactView);
        AnimateTo(MeasureCompactWidth(h), h, Settings.Style == IslandStyle.Notch ? Math.Min(20, h / 2) : h / 2, bounce: true);
        if (a.ShowVisualizer) _fastTimer.Start();
    }

    private void Unsubscribe()
    {
        if (_shown != null) _shown.PropertyChanged -= OnShownPropertyChanged;
    }

    private void OnShownPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_mode != Mode.Compact || sender != _shown) return;
        switch (e.PropertyName)
        {
            case nameof(Activity.Title):
            case nameof(Activity.Subtitle):
            case nameof(Activity.RightText):
            case nameof(Activity.Kind):
            case nameof(Activity.Image):
                _resizeTimer.Stop();
                _resizeTimer.Start();
                break;
            case nameof(Activity.ShowVisualizer):
                if (_shown!.ShowVisualizer) _fastTimer.Start();
                _resizeTimer.Stop();
                _resizeTimer.Start();
                break;
            case nameof(Activity.Accent):
                ColorBars(_compactBarRects, _shown!.Accent);
                break;
        }
    }

    private void ResizeCompactIfNeeded()
    {
        if (_mode != Mode.Compact || _shown == null) return;
        double h = _shown.Level == ActivityLevel.Emergency ? EmergencyHeight : CompactHeight;
        double w = MeasureCompactWidth(h);
        if (Math.Abs(w - _targetWidth) > 6) AnimateTo(w, h, Settings.Style == IslandStyle.Notch ? Math.Min(20, h / 2) : h / 2, bounce: false);
    }

    private double MeasureIdleWidth()
    {
        IdlePanel.Measure(new Size(double.PositiveInfinity, IdleHeight));
        return Math.Max(96, IdlePanel.DesiredSize.Width + 2);
    }

    private double MeasureCompactWidth(double h)
    {
        CompactView.Measure(new Size(double.PositiveInfinity, h));
        return Math.Clamp(CompactView.DesiredSize.Width + 6, 190, 520);
    }

    private static void ColorBars(List<Rectangle> rects, string accentHex)
    {
        var c = ImageHelper.ParseColor(accentHex, Colors.White);
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        foreach (var r in rects) r.Fill = brush;
    }

    // =================================================================== idle content

    private void UpdateIdleTexts()
    {
        var now = DateTime.Now;
        var st = Settings;
        IdleClock.Text = Fmt.Time(now, st.Clock24h);
        IdleDate.Text = Fmt.ShortDate(now);
        IdleDate.Visibility = st.IdleShowDate ? Visibility.Visible : Visibility.Collapsed;
        UpdateIdleExtras();
    }

    private void UpdateIdleExtras()
    {
        var st = Settings;
        bool showBattery = st.IdleShowBattery && st.Features.Battery && _vm.Battery.HasBattery;
        IdleBattery.Visibility = showBattery ? Visibility.Visible : Visibility.Collapsed;
        if (showBattery)
        {
            IdleBatteryGlyph.Text = _vm.Battery.Glyph;
            IdleBatteryGlyph.Foreground = _vm.Battery.IsCharging ? new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58))
                : _vm.Battery.Percent <= st.BatteryLowPercent ? new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)) : Brushes.White;
            IdleBatteryText.Text = $"{_vm.Battery.Percent}%";
        }
        bool showNet = st.IdleShowNetSpeed && st.Features.NetSpeed;
        IdleNet.Visibility = showNet ? Visibility.Visible : Visibility.Collapsed;
        if (showNet) IdleNet.Text = $"↓{_vm.NetSpeed.DownText}";

        int dismissed = _ctx.Activities.DismissedEmergencyCount;
        IdleDot.Visibility = dismissed > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleDot.ToolTip = dismissed > 0 ? $"{dismissed} peringatan masih aktif" : null;

        // Ongoing activities hidden by "Jangan ganggu: hanya darurat" while an emergency was dismissed.
        int waiting = _ctx.Activities.All.Count(a => a.Level == ActivityLevel.Ongoing);
        bool showWaiting = _mode == Mode.Idle && waiting > 0 && CurrentFilter() == DisplayFilter.EmergencyOnly;
        IdleWaiting.Visibility = showWaiting ? Visibility.Visible : Visibility.Collapsed;
        if (showWaiting) IdleWaitingText.Text = $"+{waiting}";
    }

    private void OnClockTick()
    {
        if (_mode == Mode.Idle && !_panelOpen)
        {
            var minute = Fmt.Time(DateTime.Now, Settings.Clock24h);
            UpdateIdleTexts();
            double w = MeasureIdleWidth();
            if (minute != _lastMinute || Math.Abs(w - _targetWidth) > 4)
            {
                _lastMinute = minute;
                if (Math.Abs(w - _targetWidth) > 4) AnimateTo(w, IdleHeight, Settings.Style == IslandStyle.Notch ? 14 : IdleHeight / 2, bounce: false);
            }
        }
        if (_panelOpen && _tab == "clipboard" && DateTime.Now.Second % 30 == 0) _vm.Clipboard.RefreshTimes();
    }

    // =================================================================== fast timer: visualizer + media timeline

    private void OnFastTick()
    {
        bool compactBars = _mode == Mode.Compact && _shown != null && _shown.ShowVisualizer && !_panelOpen;
        bool panelHome = _panelOpen && _tab == "home" && _vm.Media.State.HasSession;
        if (!compactBars && !panelHome)
        {
            _fastTimer.Stop();
            return;
        }
        var lv = _vm.Visualizer.Levels;
        if (compactBars)
        {
            int[] map = { 1, 3, 6, 9, 12 };
            for (int i = 0; i < _compactBars.Count; i++)
            {
                int b = map[i % map.Length];
                double v = lv.Length > b + 1 ? Math.Max(lv[b], lv[b + 1]) : 0;
                _compactBars[i].ScaleY = 0.15 + 0.85 * v;
            }
        }
        if (panelHome)
        {
            for (int i = 0; i < _panelBars.Count; i++)
                _panelBars[i].ScaleY = 0.08 + 0.92 * (i < lv.Length ? lv[i] : 0);
            if (++_fastTick % 15 == 0) _vm.Media.State.UpdateTimeline(DateTime.UtcNow);
        }
    }

    // =================================================================== environment: fullscreen + topmost

    private void OnEnvTick()
    {
        bool fs = DetectFullscreen();
        if (fs != _isFullscreen)
        {
            _isFullscreen = fs;
            Refresh();
        }
        if (IsVisible && _hwnd != IntPtr.Zero && ++_envTick % 3 == 0)
            Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
    }

    private bool DetectFullscreen()
    {
        try
        {
            if (Win32.SHQueryUserNotificationState(out int q) == 0 &&
                (q == Win32.QUNS_RUNNING_D3D_FULL_SCREEN || q == Win32.QUNS_PRESENTATION_MODE))
                return true;

            var fg = Win32.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == _hwnd || fg == Win32.GetShellWindow() || fg == Win32.GetDesktopWindow()) return false;
            var cls = Win32.GetClassName(fg);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow") return false;
            Win32.GetWindowThreadProcessId(fg, out uint pid);
            if (pid == (uint)Environment.ProcessId) return false;
            if (!Win32.GetWindowRect(fg, out var r)) return false;

            var fgMon = Win32.MonitorFromWindow(fg, Win32.MONITOR_DEFAULTTONEAREST);
            if (_hwnd != IntPtr.Zero && fgMon != Win32.MonitorFromWindow(_hwnd, Win32.MONITOR_DEFAULTTONEAREST)) return false;
            var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
            if (!Win32.GetMonitorInfoW(fgMon, ref mi)) return false;
            return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
        }
        catch
        {
            return false;
        }
    }

    // =================================================================== panel

    private static readonly string[] TabOrder = { "home", "timer", "agenda", "clipboard", "tray", "apps", "network", "system" };

    private bool IsTabEnabled(string tab) => tab switch
    {
        "timer" => _vm.ShowTimerTab,
        "agenda" => _vm.ShowAgendaTab,
        "clipboard" => _vm.ShowClipboardTab,
        "tray" => _vm.ShowTrayTab,
        "apps" => _vm.ShowAppsTab,
        "network" => _vm.ShowNetworkTab,
        "system" => _vm.ShowSystemTab,
        _ => true,
    };

    private string DefaultTabFor(Activity? a)
    {
        if (a == null) return "home";
        if (a.Id.StartsWith("timer", StringComparison.Ordinal)) return "timer";
        if (a.Id.StartsWith("ping", StringComparison.Ordinal) || a.Id.StartsWith("site", StringComparison.Ordinal)
            || a.Id.StartsWith("router", StringComparison.Ordinal) || a.Id.StartsWith("net", StringComparison.Ordinal)) return "network";
        if (a.Id.StartsWith("system", StringComparison.Ordinal) || a.Id.StartsWith("privacy", StringComparison.Ordinal)) return "system";
        if (a.Id.StartsWith("reminder", StringComparison.Ordinal)) return "agenda";
        if (a.Id.StartsWith("tray", StringComparison.Ordinal)) return "tray";
        if (a.Id.StartsWith("clipboard", StringComparison.Ordinal)) return "clipboard";
        return "home";
    }

    public void OpenPanel(string tab, bool force = false)
    {
        if (CurrentFilter() == DisplayFilter.Nothing && !force) return;
        if (force && _userHidden) _userHidden = false;
        _hoverTimer.Stop();
        _collapseTimer.Stop();
        bool wasOpen = _panelOpen;
        _panelOpen = true;
        Unsubscribe();
        _mode = Mode.Panel;
        _shown = null;
        SelectTab(IsTabEnabled(tab) ? tab : "home");
        _vm.RefreshActivityList();
        UpdateWindowVisibility(CurrentFilter());
        if (!wasOpen)
        {
            ShowView(PanelView);
            AnimateTo(PanelWidth, PanelHeight, Settings.Style == IslandStyle.Notch ? 26 : 30, bounce: true);
        }
        UpdateGlow(null);
        _vm.Media.State.UpdateTimeline(DateTime.UtcNow);
        _fastTimer.Start();
        if (force && !Island.IsMouseOver) _collapseTimer.Interval = TimeSpan.FromSeconds(6);
        if (force && !Island.IsMouseOver) _collapseTimer.Start();
    }

    public void ClosePanel()
    {
        if (!_panelOpen) return;
        _panelOpen = false;
        _collapseTimer.Stop();
        _mode = Mode.Idle; // force re-evaluation
        Refresh(force: true);
    }

    private void SelectTab(string tab)
    {
        _tab = tab;
        var map = new Dictionary<string, (RadioButton Tab, UIElement Page)>
        {
            ["home"] = (TabHome, PageHome),
            ["timer"] = (TabTimer, PageTimer),
            ["agenda"] = (TabAgenda, PageAgenda),
            ["clipboard"] = (TabClipboard, PageClipboard),
            ["tray"] = (TabTray, PageTray),
            ["apps"] = (TabApps, PageApps),
            ["network"] = (TabNetwork, PageNetwork),
            ["system"] = (TabSystem, PageSystem),
        };
        foreach (var kv in map)
        {
            bool on = kv.Key == tab;
            kv.Value.Page.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on && kv.Value.Tab.IsChecked != true) kv.Value.Tab.IsChecked = true;
        }
        if (tab == "home") _fastTimer.Start();
        if (tab == "clipboard") _vm.Clipboard.RefreshTimes();
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string t && t != _tab) SelectTab(t);
    }

    private void OnHoverTimer()
    {
        _hoverTimer.Stop();
        if (!_panelOpen && Island.IsMouseOver) OpenPanel(DefaultTabFor(_shown));
    }

    private void OnCollapseTimer()
    {
        _collapseTimer.Stop();
        if (_panelOpen && !Island.IsMouseOver && !_dragging && !_dragOut) ClosePanel();
    }

    // =================================================================== mouse

    private void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();
        if (!_panelOpen && Settings.ExpandOnHover)
        {
            _hoverTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Settings.HoverDelayMs));
            _hoverTimer.Start();
        }
    }

    private void Island_MouseLeave(object sender, MouseEventArgs e)
    {
        _hoverTimer.Stop();
        if (_panelOpen && !_dragging && !_dragOut)
        {
            _collapseTimer.Interval = TimeSpan.FromMilliseconds(Settings.ExpandOnHover ? 450 : 1200);
            _collapseTimer.Start();
        }
    }

    private void Island_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_panelOpen) return;
        _hoverTimer.Stop();
        var a = _shown;
        if (_mode == Mode.Compact && a?.Clicked != null)
        {
            try { a.Clicked(); }
            catch (Exception ex) { Log.Warn("Aksi klik gagal", ex); }
            return;
        }
        OpenPanel(DefaultTabFor(a));
    }

    private void Island_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _ctx.OpenSettings?.Invoke("general");
    }

    private void CompactDismiss_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_shown != null) _ctx.Activities.Dismiss(_shown.Id);
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => _ctx.OpenSettings?.Invoke("general");

    private void ClosePanel_Click(object sender, RoutedEventArgs e) => ClosePanel();

    private void AddReminder_Click(object sender, RoutedEventArgs e) => _vm.Reminders.ShowAddDialog?.Invoke();

    private void ClipList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is ClipItem item)
            _vm.Clipboard.CopyCommand.Execute(item);
    }

    // =================================================================== drag & drop

    private static string[]? DroppedFiles(DragEventArgs e)
        => e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;

    private void Island_DragEnter(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_dragOut || DroppedFiles(e) == null)
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        e.Effects = DragDropEffects.Copy;
        _dragging = true;
        _collapseTimer.Stop();
        if (!_panelOpen)
        {
            var f = Settings.Features;
            OpenPanel(f.FileTray ? "tray" : f.Launcher ? "apps" : "home", force: true);
            _collapseTimer.Stop();
        }
    }

    private void Island_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = !_dragOut && DroppedFiles(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void Island_DragLeave(object sender, DragEventArgs e)
    {
        _dragging = false;
        if (_panelOpen)
        {
            _collapseTimer.Interval = TimeSpan.FromMilliseconds(900);
            _collapseTimer.Start();
        }
    }

    private void Island_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        _dragging = false;
        if (_dragOut) return;
        var files = DroppedFiles(e);
        if (files == null || files.Length == 0) return;
        if (_tab == "apps" && Settings.Features.Launcher)
        {
            _vm.Launcher.AddPaths(files);
        }
        else if (Settings.Features.FileTray)
        {
            _vm.FileTray.AddPaths(files);
            if (_tab != "tray") SelectTab("tray");
        }
    }

    private void TrayList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        _dragItem = (e.OriginalSource as FrameworkElement)?.DataContext as TrayFile;
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) _dragItem = null;
    }

    private void TrayList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragItem == null || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _dragStart.X) < 6 && Math.Abs(p.Y - _dragStart.Y) < 6) return;
        var item = _dragItem;
        _dragItem = null;
        if (!item.Exists) return;
        _dragOut = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { item.Path });
            var result = DragDrop.DoDragDrop(TrayList, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            if (result == DragDropEffects.Move && !item.Exists) _vm.FileTray.RemoveCommand.Execute(item);
        }
        catch (Exception ex)
        {
            Log.Warn("Drag keluar gagal", ex);
        }
        finally
        {
            _dragOut = false;
        }
        if (!Island.IsMouseOver && _panelOpen)
        {
            _collapseTimer.Interval = TimeSpan.FromMilliseconds(700);
            _collapseTimer.Start();
        }
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        var d = child;
        for (int i = 0; d != null && i < 30; i++)
        {
            if (d is T t) return t;
            d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }
}
