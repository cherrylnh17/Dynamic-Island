using System.Collections.ObjectModel;
using DynamicIsland.Core;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

/// <summary>DataContext of the island window: exposes every feature for the expanded panel.</summary>
public sealed class IslandViewModel : ObservableObject
{
    public IslandViewModel(IslandContext ctx, FeatureSet f)
    {
        Ctx = ctx;
        Battery = f.Battery;
        Audio = f.Audio;
        Brightness = f.Brightness;
        Connectivity = f.Connectivity;
        Bluetooth = f.Bluetooth;
        Usb = f.Usb;
        LockKeys = f.LockKeys;
        Visualizer = f.Visualizer;
        Media = f.Media;
        Timer = f.Timer;
        Reminders = f.Reminders;
        Clipboard = f.Clipboard;
        FileTray = f.FileTray;
        Launcher = f.Launcher;
        Ping = f.Ping;
        NetSpeed = f.NetSpeed;
        Websites = f.Websites;
        MikroTik = f.MikroTik;
        SystemInfo = f.SystemInfo;
        Privacy = f.Privacy;
        Notifications = f.Notifications;

        DismissCommand = new RelayCommand(p => { if (p is Activity a) Ctx.Activities.Dismiss(a.Id); });
        OpenSettingsCommand = new RelayCommand(() => Ctx.OpenSettings?.Invoke("general"));
        RefreshFeatureFlags();
    }

    public IslandContext Ctx { get; }

    public BatteryService Battery { get; }
    public AudioService Audio { get; }
    public BrightnessService Brightness { get; }
    public ConnectivityService Connectivity { get; }
    public BluetoothService Bluetooth { get; }
    public UsbService Usb { get; }
    public LockKeysService LockKeys { get; }
    public VisualizerService Visualizer { get; }
    public MediaService Media { get; }
    public TimerService Timer { get; }
    public ReminderService Reminders { get; }
    public ClipboardService Clipboard { get; }
    public FileTrayService FileTray { get; }
    public LauncherService Launcher { get; }
    public PingService Ping { get; }
    public NetSpeedService NetSpeed { get; }
    public WebsiteService Websites { get; }
    public MikroTikService MikroTik { get; }
    public SystemMonitorService SystemInfo { get; }
    public PrivacyService Privacy { get; }
    public NotificationService Notifications { get; }

    /// <summary>All live activities for the panel's "Aktivitas" list.</summary>
    public ObservableCollection<Activity> ActivityList { get; } = new();

    public RelayCommand DismissCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }

    private bool _hasActivities;
    public bool HasActivities { get => _hasActivities; private set => SetProperty(ref _hasActivities, value); }

    // Tab visibility (follows feature toggles)
    private bool _showTimer, _showAgenda, _showClipboard, _showTray, _showApps, _showNetwork, _showSystem, _showMedia;
    public bool ShowTimerTab { get => _showTimer; private set => SetProperty(ref _showTimer, value); }
    public bool ShowAgendaTab { get => _showAgenda; private set => SetProperty(ref _showAgenda, value); }
    public bool ShowClipboardTab { get => _showClipboard; private set => SetProperty(ref _showClipboard, value); }
    public bool ShowTrayTab { get => _showTray; private set => SetProperty(ref _showTray, value); }
    public bool ShowAppsTab { get => _showApps; private set => SetProperty(ref _showApps, value); }
    public bool ShowNetworkTab { get => _showNetwork; private set => SetProperty(ref _showNetwork, value); }
    public bool ShowSystemTab { get => _showSystem; private set => SetProperty(ref _showSystem, value); }
    public bool ShowMedia { get => _showMedia; private set => SetProperty(ref _showMedia, value); }

    private bool _showNetSpeed, _showPing, _showSites, _showRouters, _showTemps, _showPrivacy, _showNotifications;
    public bool ShowNetSpeed { get => _showNetSpeed; private set => SetProperty(ref _showNetSpeed, value); }
    public bool ShowPing { get => _showPing; private set => SetProperty(ref _showPing, value); }
    public bool ShowSites { get => _showSites; private set => SetProperty(ref _showSites, value); }
    public bool ShowRouters { get => _showRouters; private set => SetProperty(ref _showRouters, value); }
    public bool ShowTemps { get => _showTemps; private set => SetProperty(ref _showTemps, value); }
    public bool ShowPrivacy { get => _showPrivacy; private set => SetProperty(ref _showPrivacy, value); }
    public bool ShowNotifications { get => _showNotifications; private set => SetProperty(ref _showNotifications, value); }

    public void RefreshFeatureFlags()
    {
        var f = Ctx.Settings.Current.Features;
        ShowMedia = f.Media;
        ShowTimerTab = f.Timer;
        ShowAgendaTab = f.Reminders;
        ShowClipboardTab = f.Clipboard;
        ShowTrayTab = f.FileTray;
        ShowAppsTab = f.Launcher;
        ShowNetworkTab = f.Ping || f.NetSpeed || f.Websites || f.MikroTik || f.Wifi;
        ShowSystemTab = f.SystemMonitor || f.Temperature || f.PrivacyIndicator;
        ShowNetSpeed = f.NetSpeed;
        ShowPing = f.Ping;
        ShowSites = f.Websites;
        ShowRouters = f.MikroTik;
        ShowTemps = f.Temperature;
        ShowPrivacy = f.PrivacyIndicator;
        ShowNotifications = f.Notifications;
    }

    public void RefreshActivityList()
    {
        var ordered = Ctx.Activities.Ordered();
        // Rebuild only when the set/order changed (keeps the list from flickering).
        bool same = ordered.Count == ActivityList.Count;
        for (int i = 0; same && i < ordered.Count; i++) same = ReferenceEquals(ordered[i], ActivityList[i]);
        if (!same)
        {
            ActivityList.Clear();
            foreach (var a in ordered) ActivityList.Add(a);
        }
        HasActivities = ActivityList.Count > 0;
    }
}

/// <summary>All feature services, created once by the app.</summary>
public sealed class FeatureSet
{
    public FeatureSet(IslandContext ctx)
    {
        Battery = new BatteryService(ctx);
        Audio = new AudioService(ctx);
        Brightness = new BrightnessService(ctx);
        Connectivity = new ConnectivityService(ctx);
        Bluetooth = new BluetoothService(ctx);
        Usb = new UsbService(ctx);
        LockKeys = new LockKeysService(ctx);
        Visualizer = new VisualizerService(ctx);
        Media = new MediaService(ctx, Visualizer);
        Timer = new TimerService(ctx);
        Reminders = new ReminderService(ctx);
        Clipboard = new ClipboardService(ctx);
        FileTray = new FileTrayService(ctx);
        Launcher = new LauncherService(ctx);
        Ping = new PingService(ctx);
        NetSpeed = new NetSpeedService(ctx);
        Websites = new WebsiteService(ctx);
        MikroTik = new MikroTikService(ctx);
        SystemInfo = new SystemMonitorService(ctx);
        Privacy = new PrivacyService(ctx);
        Notifications = new NotificationService(ctx);

        ctx.Services.AddRange(new IslandService[]
        {
            Battery, Audio, Brightness, Connectivity, Bluetooth, Usb, LockKeys,
            Visualizer, Media, Timer, Reminders, Clipboard, FileTray, Launcher,
            Ping, NetSpeed, Websites, MikroTik, SystemInfo, Privacy, Notifications,
        });
    }

    public BatteryService Battery { get; }
    public AudioService Audio { get; }
    public BrightnessService Brightness { get; }
    public ConnectivityService Connectivity { get; }
    public BluetoothService Bluetooth { get; }
    public UsbService Usb { get; }
    public LockKeysService LockKeys { get; }
    public VisualizerService Visualizer { get; }
    public MediaService Media { get; }
    public TimerService Timer { get; }
    public ReminderService Reminders { get; }
    public ClipboardService Clipboard { get; }
    public FileTrayService FileTray { get; }
    public LauncherService Launcher { get; }
    public PingService Ping { get; }
    public NetSpeedService NetSpeed { get; }
    public WebsiteService Websites { get; }
    public MikroTikService MikroTik { get; }
    public SystemMonitorService SystemInfo { get; }
    public PrivacyService Privacy { get; }
    public NotificationService Notifications { get; }
}
