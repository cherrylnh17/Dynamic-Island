using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Activity = DynamicIsland.Core.Activity;
using ActivityKind = DynamicIsland.Core.ActivityKind;

namespace DynamicIsland.Services;

// ============================================================================ Baterai & charger

public sealed class BatteryService : IslandService
{
    private DispatcherTimer? _timer;
    private bool _initialized;
    private bool _lastAc;
    private bool _lowShown;
    private bool _fullShown;

    public BatteryService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Baterai";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Battery;

    private bool _hasBattery;
    public bool HasBattery { get => _hasBattery; private set => SetProperty(ref _hasBattery, value); }

    private int _percent;
    public int Percent { get => _percent; private set => SetProperty(ref _percent, value); }

    private bool _isCharging;
    public bool IsCharging { get => _isCharging; private set => SetProperty(ref _isCharging, value); }

    private string _text = "";
    public string Text { get => _text; private set => SetProperty(ref _text, value); }

    private string _glyph = Glyphs.Battery10;
    public string Glyph { get => _glyph; private set => SetProperty(ref _glyph, value); }

    protected override void OnStart()
    {
        _initialized = false;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Poll();
    }

    protected override void OnStop()
    {
        _timer?.Stop();
        _timer = null;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        Activities.Remove("battery.critical");
        HasBattery = false;
        Text = L.T("Pemantauan baterai nonaktif");
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e) => Ui.Post(Poll);

    public static string GlyphFor(int percent, bool charging)
    {
        if (charging) return Glyphs.BatteryCharging;
        if (percent >= 95) return Glyphs.Battery10;
        return ((char)(0xE850 + Math.Clamp(percent / 10, 0, 9))).ToString();
    }

    private void Poll()
    {
        if (!IsRunning && _timer == null) return;
        if (!Win32.GetSystemPowerStatus(out var s)) return;

        bool noBattery = (s.BatteryFlag & 128) != 0 || (s.BatteryFlag == 255 && s.BatteryLifePercent == 255);
        HasBattery = !noBattery;
        if (noBattery)
        {
            Text = L.T("Tidak ada (PC desktop)");
            Glyph = Glyphs.Battery10;
            return;
        }

        int pct = s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : Percent;
        bool ac = s.ACLineStatus == 1;
        bool charging = (s.BatteryFlag & 8) != 0 || (ac && pct < 100);
        Percent = pct;
        IsCharging = charging;
        Glyph = GlyphFor(pct, charging);
        string remaining = !ac && s.BatteryLifeTime > 0 ? " • ±" + Fmt.Duration(TimeSpan.FromSeconds(s.BatteryLifeTime)) : "";
        Text = $"{pct}%" + (charging ? L.T(" • mengisi") : ac ? L.T(" • terhubung") : remaining);

        var st = Settings;
        if (!_initialized)
        {
            _initialized = true;
            _lastAc = ac;
            _fullShown = pct >= 100;
            UpdateCritical(pct, ac, st, raise: true);
            return;
        }

        if (_lastAc != ac)
        {
            _lastAc = ac;
            _lowShown = false;
            if (ac)
            {
                Flash("battery", a =>
                {
                    a.Kind = ActivityKind.Level;
                    a.Glyph = Glyphs.BatteryCharging;
                    a.Title = L.T("Mengisi daya");
                    a.Subtitle = null;
                    a.Value = pct / 100.0;
                    a.RightText = $"{pct}%";
                    a.Accent = Palette.Green;
                });
            }
            else
            {
                Flash("battery", a =>
                {
                    a.Kind = ActivityKind.Level;
                    a.Glyph = GlyphFor(pct, false);
                    a.Title = L.T("Memakai baterai");
                    a.Subtitle = s.BatteryLifeTime > 0 ? L.T("Sisa ±") + Fmt.Duration(TimeSpan.FromSeconds(s.BatteryLifeTime)) : null;
                    a.Value = pct / 100.0;
                    a.RightText = $"{pct}%";
                    a.Accent = pct <= st.BatteryLowPercent ? Palette.Orange : Palette.Gray;
                });
            }
        }

        if (!ac && pct <= st.BatteryLowPercent && pct > st.BatteryCriticalPercent && !_lowShown)
        {
            _lowShown = true;
            Flash("battery.low", a =>
            {
                a.Kind = ActivityKind.Level;
                a.Glyph = GlyphFor(pct, false);
                a.Title = L.T("Baterai lemah");
                a.Subtitle = L.T("Sambungkan charger");
                a.Value = pct / 100.0;
                a.RightText = $"{pct}%";
                a.Accent = Palette.Orange;
            }, 6);
        }

        if (ac && pct >= 100 && !_fullShown)
        {
            _fullShown = true;
            Flash("battery.full", a =>
            {
                a.Kind = ActivityKind.Level;
                a.Glyph = Glyphs.Battery10;
                a.Title = L.T("Baterai penuh");
                a.Subtitle = L.T("Charger boleh dicabut");
                a.Value = 1;
                a.RightText = "100%";
                a.Accent = Palette.Green;
            }, 5);
        }
        if (pct < 95) _fullShown = false;

        UpdateCritical(pct, ac, st, raise: false);
    }

    private void UpdateCritical(int pct, bool ac, AppSettings st, bool raise)
    {
        if (!ac && pct <= st.BatteryCriticalPercent)
        {
            bool isNew = !Activities.Contains("battery.critical");
            Activities.Show("battery.critical", ActivityLevel.Emergency, a =>
            {
                a.Source = Name;
                a.Kind = ActivityKind.Level;
                a.Glyph = GlyphFor(pct, false);
                a.Title = L.T("Baterai kritis");
                a.Subtitle = L.T("Segera sambungkan charger");
                a.Value = pct / 100.0;
                a.RightText = $"{pct}%";
                a.Accent = Palette.Red;
            }, raise: isNew || raise);
        }
        else
        {
            Activities.Remove("battery.critical");
        }
    }
}

// ============================================================================ Volume & perangkat audio

public sealed class AudioService : IslandService, IMMNotificationClient, IAudioEndpointVolumeCallback
{
    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _device;
    private IAudioEndpointVolume? _volume;
    private DateTime _ignoreUntilUtc;
    private DispatcherTimer? _deviceDebounce;
    private string? _pendingDeviceId;

    public AudioService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Volume";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Volume;

    private double _level;
    public double Level { get => _level; private set => SetProperty(ref _level, value); }

    private bool _muted;
    public bool Muted { get => _muted; private set => SetProperty(ref _muted, value); }

    private string _deviceName = "";
    public string DeviceName { get => _deviceName; private set => SetProperty(ref _deviceName, value); }

    protected override void OnStart()
    {
        _enumerator = CoreAudio.CreateEnumerator();
        _enumerator.RegisterEndpointNotificationCallback(this);
        Bind();
    }

    protected override void OnStop()
    {
        Unbind();
        if (_enumerator != null)
        {
            try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { /* ignore */ }
            try { Marshal.ReleaseComObject(_enumerator); } catch { /* ignore */ }
            _enumerator = null;
        }
        _deviceDebounce?.Stop();
    }

    private void Bind()
    {
        Unbind();
        if (_enumerator == null) return;
        if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var dev) < 0 || dev == null)
        {
            DeviceName = "";
            return;
        }
        _device = dev;
        DeviceName = CoreAudio.GetFriendlyName(dev);
        _volume = CoreAudio.Activate<IAudioEndpointVolume>(dev, CoreAudio.IID_IAudioEndpointVolume);
        _ignoreUntilUtc = DateTime.UtcNow.AddMilliseconds(800);
        if (_volume.GetMasterVolumeLevelScalar(out float v) >= 0) Level = v;
        if (_volume.GetMute(out bool m) >= 0) Muted = m;
        _volume.RegisterControlChangeNotify(this);
    }

    private void Unbind()
    {
        if (_volume != null)
        {
            try { _volume.UnregisterControlChangeNotify(this); } catch { /* ignore */ }
            try { Marshal.ReleaseComObject(_volume); } catch { /* ignore */ }
            _volume = null;
        }
        if (_device != null)
        {
            try { Marshal.ReleaseComObject(_device); } catch { /* ignore */ }
            _device = null;
        }
    }

    // Called by Windows on an audio thread.
    int IAudioEndpointVolumeCallback.OnNotify(IntPtr notifyData)
    {
        try
        {
            if (notifyData == IntPtr.Zero) return 0;
            bool muted = Marshal.ReadInt32(notifyData, 16) != 0;
            float level = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(notifyData, 20));
            Ui.Post(() => OnVolumeChanged(level, muted));
        }
        catch { /* never throw into native code */ }
        return 0;
    }

    private void OnVolumeChanged(float level, bool muted)
    {
        if (!IsRunning) return;
        bool changed = Math.Abs(level - Level) > 0.004 || muted != Muted;
        Level = level;
        Muted = muted;
        if (!changed || DateTime.UtcNow < _ignoreUntilUtc) return;
        ShowVolume();
    }

    public void ShowVolume()
    {
        double v = Level;
        string glyph = Muted ? Glyphs.Mute : v <= 0.001 ? Glyphs.Volume0 : v < 0.34 ? Glyphs.Volume1 : v < 0.67 ? Glyphs.Volume2 : Glyphs.Volume3;
        Flash("volume", a =>
        {
            a.Kind = ActivityKind.Level;
            a.Glyph = glyph;
            a.Title = L.T("Volume");
            a.Subtitle = null;
            a.Value = Muted ? 0 : v;
            a.RightText = Muted ? L.T("Senyap") : Fmt.Percent(v);
            a.Accent = Muted ? Palette.Gray : Palette.White;
        }, Math.Max(1.5, Settings.TransientSeconds - 1));
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId)
    {
        if (flow != EDataFlow.eRender || role != ERole.eMultimedia) return;
        Ui.Post(() =>
        {
            if (!IsRunning) return;
            _pendingDeviceId = defaultDeviceId;
            _deviceDebounce ??= CreateDebounce();
            _deviceDebounce.Stop();
            _deviceDebounce.Start();
        });
    }

    private DispatcherTimer CreateDebounce()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (!IsRunning) return;
            try
            {
                Bind();
                if (_pendingDeviceId != null && !string.IsNullOrEmpty(DeviceName))
                {
                    Flash("audio.device", a =>
                    {
                        a.Kind = ActivityKind.Generic;
                        a.Glyph = Glyphs.Headphone;
                        a.Title = L.T("Output audio");
                        a.Subtitle = DeviceName;
                        a.RightText = null;
                        a.Accent = Palette.Teal;
                    });
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Gagal mengikat perangkat audio baru", ex);
            }
        };
        return t;
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, uint newState) { }
    void IMMNotificationClient.OnDeviceAdded(string deviceId) { }
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) { }
    void IMMNotificationClient.OnPropertyValueChanged(string deviceId, PROPERTYKEY key) { }
}

// ============================================================================ Kecerahan layar (WMI)

public sealed class BrightnessService : IslandService
{
    private Thread? _thread;
    private int _last = -1;

    public BrightnessService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Kecerahan";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Brightness;

    private bool _available;
    public bool Available { get => _available; private set => SetProperty(ref _available, value); }

    protected override void OnStart()
    {
        var ct = StopToken;
        _thread = new Thread(() => Worker(ct)) { IsBackground = true, Name = "BrightnessWmi" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    protected override void OnStop() => _thread = null;

    private void Worker(CancellationToken ct)
    {
        int failures = 0;
        while (!ct.IsCancellationRequested)
        {
            bool reachedLoop = false;
            try
            {
                RunSession(ct, ref reachedLoop);
            }
            catch (NotSupportedException)
            {
                Log.Info("Kecerahan: layar ini tidak mendukung kontrol kecerahan (biasanya PC desktop).");
                Ui.Post(() => Available = false);
                return;
            }
            catch (Exception ex)
            {
                if (failures == 0) Log.Warn("Kecerahan: WMI gagal", ex);
            }
            if (ct.IsCancellationRequested) return;
            failures = reachedLoop ? 1 : failures + 1;
            if (failures > 4) return;
            ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
        }
    }

    private void RunSession(CancellationToken ct, ref bool reachedLoop)
    {
        IWbemLocator? locator = null;
        IWbemServices? svc = null;
        IEnumWbemClassObject? query = null;
        IEnumWbemClassObject? events = null;
        try
        {
            locator = (IWbemLocator)new WbemLocatorComObject();
            int hr = locator.ConnectServer(@"root\WMI", null, null, null, 0, null, IntPtr.Zero, out svc);
            if (hr < 0 || svc == null) throw new COMException("ConnectServer gagal", hr);
            Wmi.SetBlanket<IWbemServices>(svc);

            const int flags = Wmi.WBEM_FLAG_RETURN_IMMEDIATELY | Wmi.WBEM_FLAG_FORWARD_ONLY;
            hr = svc.ExecQuery("WQL", "SELECT CurrentBrightness FROM WmiMonitorBrightness", flags, IntPtr.Zero, out query);
            if (hr < 0 || query == null) throw new NotSupportedException();
            Wmi.SetBlanket<IEnumWbemClassObject>(query);
            hr = query.Next(5000, 1, out var first, out uint n);
            if (hr < 0 || n == 0 || first == null) throw new NotSupportedException();
            try
            {
                if (first.Get("CurrentBrightness", 0, out var v, out _, out _) >= 0 && v != null)
                    _last = Convert.ToInt32(v);
            }
            finally
            {
                Marshal.ReleaseComObject(first);
            }
            Ui.Post(() => Available = true);

            hr = svc.ExecNotificationQuery("WQL", "SELECT * FROM WmiMonitorBrightnessEvent", flags, IntPtr.Zero, out events);
            if (hr < 0 || events == null) throw new COMException("ExecNotificationQuery gagal", hr);
            Wmi.SetBlanket<IEnumWbemClassObject>(events);
            reachedLoop = true;

            while (!ct.IsCancellationRequested)
            {
                hr = events.Next(1000, 1, out var ev, out n);
                if (hr < 0) throw new COMException("Next gagal", hr);
                if (n == 0 || ev == null) continue;
                int value = -1;
                try
                {
                    if (ev.Get("Brightness", 0, out var v, out _, out _) >= 0 && v != null)
                        value = Convert.ToInt32(v);
                }
                finally
                {
                    Marshal.ReleaseComObject(ev);
                }
                if (value < 0 || value == _last) continue;
                _last = value;
                int shown = value;
                Ui.Post(() => Show(shown));
            }
        }
        finally
        {
            foreach (var o in new object?[] { events, query, svc, locator })
                if (o != null) try { Marshal.ReleaseComObject(o); } catch { /* ignore */ }
        }
    }

    private void Show(int value)
    {
        if (!IsRunning) return;
        Flash("brightness", a =>
        {
            a.Kind = ActivityKind.Level;
            a.Glyph = Glyphs.Brightness;
            a.Title = L.T("Kecerahan");
            a.Subtitle = null;
            a.Value = value / 100.0;
            a.RightText = $"{value}%";
            a.Accent = Palette.Yellow;
        }, Math.Max(1.5, Settings.TransientSeconds - 1));
    }
}

// ============================================================================ Wi-Fi, LAN & internet

public sealed class ConnectivityService : IslandService
{
    private sealed record NetState(bool WifiUp, string WifiName, bool LanUp, string LanName, bool Internet);

    private NetState? _last;
    private int _internetLossCount;
    private bool _lossShown;
    private int _kickPending;
    private INetworkListManager? _nlm;
    private readonly object _gate = new();

    public ConnectivityService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Wi-Fi";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Wifi;

    private string _summary = L.T("Memeriksa jaringan…");
    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }

    private string _glyph = Glyphs.Globe;
    public string Glyph { get => _glyph; private set => SetProperty(ref _glyph, value); }

    protected override void OnStart()
    {
        _last = null;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
        RunLoop(_ => { Check(); return Task.CompletedTask; }, () => TimeSpan.FromSeconds(12));
    }

    protected override void OnStop()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
        Summary = L.T("Pemantauan jaringan nonaktif");
        Glyph = Glyphs.Globe;
        lock (_gate)
        {
            if (_nlm != null) try { Marshal.ReleaseComObject(_nlm); } catch { /* ignore */ }
            _nlm = null;
        }
    }

    private void OnAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) => Kick();

    private void OnNetworkChanged(object? sender, EventArgs e) => Kick();

    private void Kick()
    {
        if (Interlocked.Exchange(ref _kickPending, 1) == 1) return;
        var ct = StopToken;
        Task.Delay(1800, ct).ContinueWith(_ =>
        {
            Interlocked.Exchange(ref _kickPending, 0);
            if (!ct.IsCancellationRequested) Check();
        }, TaskScheduler.Default);
    }

    private static bool IsVirtual(NetworkInterface n)
    {
        var d = (n.Description + " " + n.Name).ToLowerInvariant();
        return d.Contains("virtual") || d.Contains("hyper-v") || d.Contains("vmware") || d.Contains("virtualbox")
               || d.Contains("pseudo") || d.Contains("tap-") || d.Contains("wan miniport") || d.Contains("bluetooth")
               || d.Contains("loopback") || d.Contains("npcap") || d.Contains("wi-fi direct") || d.Contains("vethernet");
    }

    private void Check()
    {
        NetState state;
        lock (_gate)
        {
            try
            {
                state = Read();
            }
            catch (Exception ex)
            {
                Log.Warn("Gagal membaca status jaringan", ex);
                return;
            }
        }
        Ui.Post(() => Apply(state));
    }

    private NetState Read()
    {
        var nics = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && !IsVirtual(n))
            .ToList();
        var wifi = nics.FirstOrDefault(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
        var lan = nics.FirstOrDefault(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx
            or NetworkInterfaceType.Ethernet3Megabit);

        var names = new Dictionary<Guid, string>();
        bool internet = false;
        try
        {
            _nlm ??= (INetworkListManager)new NetworkListManagerComObject();
            if (_nlm.GetConnectivity(out int conn) >= 0)
                internet = (conn & (Nlm.NLM_CONNECTIVITY_IPV4_INTERNET | Nlm.NLM_CONNECTIVITY_IPV6_INTERNET)) != 0;
            if (_nlm.GetNetworkConnections(out var en) >= 0 && en != null)
            {
                try
                {
                    for (int guard = 0; guard < 64; guard++)
                    {
                        if (en.Next(1, out var c, out uint fetched) != 0 || fetched == 0 || c == null) break;
                        try
                        {
                            if (c.GetAdapterId(out var adapter) >= 0 && c.GetNetwork(out var net) >= 0 && net != null)
                            {
                                try
                                {
                                    if (net.GetName(out var name) >= 0 && !string.IsNullOrWhiteSpace(name)) names[adapter] = name;
                                }
                                finally { Marshal.ReleaseComObject(net); }
                            }
                        }
                        finally { Marshal.ReleaseComObject(c); }
                    }
                }
                finally { Marshal.ReleaseComObject(en); }
            }
        }
        catch (Exception ex)
        {
            if (_nlm != null) try { Marshal.ReleaseComObject(_nlm); } catch { /* ignore */ }
            _nlm = null;
            Log.Warn("Network List Manager gagal", ex);
            internet = NetworkInterface.GetIsNetworkAvailable();
        }

        string NameOf(NetworkInterface? n)
        {
            if (n == null) return "";
            if (Guid.TryParse(n.Id, out var g) && names.TryGetValue(g, out var nm)) return nm;
            return n.Name;
        }

        return new NetState(wifi != null, NameOf(wifi), lan != null, NameOf(lan), internet);
    }

    private void Apply(NetState now)
    {
        if (!IsRunning) return;

        Summary = now.WifiUp ? L.F("Wi-Fi: {0}", now.WifiName) : now.LanUp ? L.F("LAN: {0}", now.LanName) : L.T("Tidak tersambung");
        if (!now.Internet && (now.WifiUp || now.LanUp)) Summary += L.T(" (tanpa internet)");
        Glyph = now.WifiUp ? Glyphs.Wifi : now.LanUp ? Glyphs.Ethernet : Glyphs.Warning;

        var prev = _last;
        _last = now;
        if (prev == null) return;

        if (!prev.WifiUp && now.WifiUp)
            Notify(L.T("Wi-Fi tersambung"), now.WifiName, Glyphs.Wifi, Palette.Accent);
        else if (prev.WifiUp && !now.WifiUp)
            Notify(L.T("Wi-Fi terputus"), prev.WifiName, Glyphs.Wifi, Palette.Orange);
        else if (now.WifiUp && prev.WifiName != now.WifiName && !string.IsNullOrEmpty(now.WifiName))
            Notify(L.T("Pindah Wi-Fi"), now.WifiName, Glyphs.Wifi, Palette.Accent);

        if (!prev.LanUp && now.LanUp)
            Notify(L.T("Kabel LAN tersambung"), now.LanName, Glyphs.Ethernet, Palette.Accent);
        else if (prev.LanUp && !now.LanUp)
            Notify(L.T("Kabel LAN terputus"), prev.LanName, Glyphs.Ethernet, Palette.Orange);

        if (!now.Internet && (now.WifiUp || now.LanUp))
        {
            _internetLossCount++;
            if (_internetLossCount >= 2 && !_lossShown && !Ctx.InNetworkGrace)
            {
                _lossShown = true;
                Notify(L.T("Tidak ada akses internet"), now.WifiUp ? now.WifiName : now.LanName, Glyphs.Warning, Palette.Orange, 6);
            }
        }
        else if (now.Internet)
        {
            if (_lossShown) Notify(L.T("Internet tersambung kembali"), now.WifiUp ? now.WifiName : now.LanName, Glyphs.Globe, Palette.Green);
            _internetLossCount = 0;
            _lossShown = false;
        }
    }

    private void Notify(string title, string? subtitle, string glyph, string accent, double? seconds = null)
        => Flash("net.change", a =>
        {
            a.Kind = ActivityKind.Generic;
            a.Glyph = glyph;
            a.Title = title;
            a.Subtitle = string.IsNullOrWhiteSpace(subtitle) ? null : subtitle;
            a.RightText = null;
            a.Accent = accent;
        }, seconds);
}

// ============================================================================ Bluetooth

public sealed class BluetoothService : IslandService
{
    private Dictionary<ulong, string>? _last;

    public BluetoothService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Bluetooth";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Bluetooth;

    private string _connected = "";
    public string Connected { get => _connected; private set => SetProperty(ref _connected, value); }

    protected override void OnStart()
    {
        _last = null;
        RunLoop(_ => { Poll(); return Task.CompletedTask; }, () => TimeSpan.FromSeconds(4));
    }

    private void Poll()
    {
        Dictionary<ulong, string> now;
        try
        {
            now = ReadConnected();
        }
        catch (DllNotFoundException)
        {
            Log.Info("Bluetooth API tidak tersedia di PC ini");
            return;
        }
        catch (Exception ex)
        {
            Log.Warn("Gagal membaca perangkat Bluetooth", ex);
            return;
        }
        Ui.Post(() => Apply(now));
    }

    private static Dictionary<ulong, string> ReadConnected()
    {
        var result = new Dictionary<ulong, string>();
        var p = new Bluetooth.BLUETOOTH_DEVICE_SEARCH_PARAMS
        {
            dwSize = (uint)Marshal.SizeOf<Bluetooth.BLUETOOTH_DEVICE_SEARCH_PARAMS>(),
            fReturnAuthenticated = 1,
            fReturnRemembered = 1,
            fReturnConnected = 1,
            fReturnUnknown = 0,
            fIssueInquiry = 0,
            cTimeoutMultiplier = 0,
            hRadio = IntPtr.Zero,
        };
        var info = new Bluetooth.BLUETOOTH_DEVICE_INFO { dwSize = (uint)Marshal.SizeOf<Bluetooth.BLUETOOTH_DEVICE_INFO>(), szName = "" };
        var find = Bluetooth.BluetoothFindFirstDevice(ref p, ref info);
        if (find == IntPtr.Zero) return result;
        try
        {
            int guard = 0;
            do
            {
                if (info.fConnected != 0)
                    result[info.Address] = string.IsNullOrWhiteSpace(info.szName) ? L.T("Perangkat Bluetooth") : info.szName.Trim();
                info = new Bluetooth.BLUETOOTH_DEVICE_INFO { dwSize = (uint)Marshal.SizeOf<Bluetooth.BLUETOOTH_DEVICE_INFO>(), szName = "" };
            } while (guard++ < 256 && Bluetooth.BluetoothFindNextDevice(find, ref info));
        }
        finally
        {
            Bluetooth.BluetoothFindDeviceClose(find);
        }
        return result;
    }

    private void Apply(Dictionary<ulong, string> now)
    {
        if (!IsRunning) return;
        Connected = now.Count == 0 ? L.T("Tidak ada perangkat tersambung") : string.Join(", ", now.Values);
        var prev = _last;
        _last = now;
        if (prev == null) return;

        foreach (var kv in now.Where(kv => !prev.ContainsKey(kv.Key)))
            Flash("bt." + kv.Key.ToString("X"), a =>
            {
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Bluetooth;
                a.Title = L.T("Bluetooth tersambung");
                a.Subtitle = kv.Value;
                a.RightText = null;
                a.Accent = Palette.Accent;
            });

        foreach (var kv in prev.Where(kv => !now.ContainsKey(kv.Key)))
            Flash("bt." + kv.Key.ToString("X"), a =>
            {
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Bluetooth;
                a.Title = L.T("Bluetooth terputus");
                a.Subtitle = kv.Value;
                a.RightText = null;
                a.Accent = Palette.Gray;
            });
    }
}

// ============================================================================ USB & flashdisk

public sealed class UsbService : IslandService
{
    private static readonly Guid GUID_DEVINTERFACE_USB_DEVICE = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");

    private IntPtr _notifyHandle;
    private DispatcherTimer? _debounce;
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(bool Arrived, string Name)> _pendingDevices = new();
    private readonly List<(bool Arrived, char Letter)> _pendingVolumes = new();
    private readonly Func<int, IntPtr, IntPtr, bool> _handler;

    public UsbService(IslandContext ctx) : base(ctx) => _handler = OnMessage;

    public override string Name => "USB";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Usb;

    protected override void OnStart()
    {
        var filter = new Win32.DEV_BROADCAST_DEVICEINTERFACE_FILTER
        {
            dbcc_size = Marshal.SizeOf<Win32.DEV_BROADCAST_DEVICEINTERFACE_FILTER>(),
            dbcc_devicetype = Win32.DBT_DEVTYP_DEVICEINTERFACE,
            dbcc_classguid = GUID_DEVINTERFACE_USB_DEVICE,
        };
        var buf = Marshal.AllocHGlobal(filter.dbcc_size);
        try
        {
            Marshal.StructureToPtr(filter, buf, false);
            _notifyHandle = Win32.RegisterDeviceNotificationW(Ctx.Messages.Handle, buf, Win32.DEVICE_NOTIFY_WINDOW_HANDLE);
            if (_notifyHandle == IntPtr.Zero) Log.Warn("RegisterDeviceNotification gagal: " + Marshal.GetLastWin32Error());
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
        Ctx.Messages.Subscribe(_handler);
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _debounce.Tick += (_, _) => Flush();
    }

    protected override void OnStop()
    {
        Ctx.Messages.Unsubscribe(_handler);
        if (_notifyHandle != IntPtr.Zero) Win32.UnregisterDeviceNotification(_notifyHandle);
        _notifyHandle = IntPtr.Zero;
        _debounce?.Stop();
        _pendingDevices.Clear();
        _pendingVolumes.Clear();
    }

    private bool OnMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg != Win32.WM_DEVICECHANGE || lParam == IntPtr.Zero || !IsRunning) return false;
        int ev = (int)(long)wParam;
        if (ev != Win32.DBT_DEVICEARRIVAL && ev != Win32.DBT_DEVICEREMOVECOMPLETE) return false;
        bool arrived = ev == Win32.DBT_DEVICEARRIVAL;
        int type = Marshal.ReadInt32(lParam, 4);

        if (type == Win32.DBT_DEVTYP_DEVICEINTERFACE)
        {
            var cls = Marshal.PtrToStructure<Guid>(lParam + 12);
            if (cls != GUID_DEVINTERFACE_USB_DEVICE) return false;
            var path = Marshal.PtrToStringUni(lParam + 28) ?? "";
            var id = InstanceIdFromPath(path);
            string? name = null;
            if (arrived || !_names.TryGetValue(id, out name))
            {
                name = CfgMgr.GetString(id, CfgMgr.BusReportedDeviceDesc)
                       ?? CfgMgr.GetString(id, CfgMgr.FriendlyName)
                       ?? CfgMgr.GetString(id, CfgMgr.DeviceDesc);
                if (name != null) _names[id] = name;
            }
            name ??= L.T("Perangkat USB");
            if (name.Contains("hub", StringComparison.OrdinalIgnoreCase)) return false;
            _pendingDevices.Add((arrived, name));
        }
        else if (type == Win32.DBT_DEVTYP_VOLUME)
        {
            uint mask = (uint)Marshal.ReadInt32(lParam, 12);
            ushort flags = (ushort)Marshal.ReadInt16(lParam, 16);
            if ((flags & 0x2) != 0) return false; // DBTF_NET: network drive
            for (int i = 0; i < 26; i++)
                if ((mask & (1u << i)) != 0) _pendingVolumes.Add((arrived, (char)('A' + i)));
        }
        else
        {
            return false;
        }

        _debounce?.Stop();
        _debounce?.Start();
        return false;
    }

    /// <summary>\\?\USB#VID_0781&amp;PID_5567#SERIAL#{guid} → USB\VID_0781&amp;PID_5567\SERIAL</summary>
    public static string InstanceIdFromPath(string path)
    {
        var s = path;
        if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) s = s.Substring(4);
        int last = s.LastIndexOf('#');
        if (last > 0 && s.IndexOf('{', last) == last + 1) s = s.Substring(0, last);
        return s.Replace('#', '\\');
    }

    private static readonly string[] GenericNames = { "usb mass storage device", "usb composite device", "usb input device", "perangkat usb", "usb device", "usb attached scsi" };

    private void Flush()
    {
        _debounce?.Stop();
        if (!IsRunning) return;

        var arrivedVolumes = _pendingVolumes.Where(v => v.Arrived).Select(v => v.Letter).Distinct().ToList();
        var removedVolumes = _pendingVolumes.Where(v => !v.Arrived).Select(v => v.Letter).Distinct().ToList();
        var arrivedDevices = _pendingDevices.Where(d => d.Arrived).Select(d => d.Name).Distinct().ToList();
        var removedDevices = _pendingDevices.Where(d => !d.Arrived).Select(d => d.Name).Distinct().ToList();
        _pendingVolumes.Clear();
        _pendingDevices.Clear();

        string? Specific(List<string> names)
            => names.FirstOrDefault(n => !GenericNames.Contains(n.ToLowerInvariant())) ?? names.FirstOrDefault();

        if (arrivedVolumes.Count > 0)
        {
            char letter = arrivedVolumes[0];
            string label = L.T("Flashdisk"), size = "";
            try
            {
                var di = new DriveInfo(letter + ":\\");
                if (di.IsReady)
                {
                    if (!string.IsNullOrWhiteSpace(di.VolumeLabel)) label = di.VolumeLabel;
                    size = " • " + Fmt.Bytes(di.TotalSize);
                }
            }
            catch { /* drive not ready yet */ }
            Flash("usb", a =>
            {
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Usb;
                a.Title = L.T("Flashdisk terpasang");
                a.Subtitle = $"{label} ({letter}:){size}";
                a.RightText = L.T("Buka");
                a.Accent = Palette.Teal;
                a.Clicked = () => OpenDrive(letter);
            }, Math.Max(4, Settings.TransientSeconds));
            return;
        }

        if (removedVolumes.Count > 0)
        {
            Flash("usb", a =>
            {
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Usb;
                a.Title = L.T("Flashdisk dilepas");
                a.Subtitle = string.Join(", ", removedVolumes.Select(l => l + ":"));
                a.RightText = null;
                a.Accent = Palette.Gray;
                a.Clicked = null;
            });
            return;
        }

        if (arrivedDevices.Count > 0)
        {
            Flash("usb", a =>
            {
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Usb;
                a.Title = L.T("USB tersambung");
                a.Subtitle = arrivedDevices.Count > 1 ? $"{Specific(arrivedDevices)} +{arrivedDevices.Count - 1}" : Specific(arrivedDevices);
                a.RightText = null;
                a.Accent = Palette.Teal;
                a.Clicked = null;
            });
        }
        else if (removedDevices.Count > 0)
        {
            Flash("usb", a =>
            {
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Usb;
                a.Title = L.T("USB dilepas");
                a.Subtitle = Specific(removedDevices);
                a.RightText = null;
                a.Accent = Palette.Gray;
                a.Clicked = null;
            });
        }
    }

    private static void OpenDrive(char letter)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", letter + ":\\") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Gagal membuka drive", ex); }
    }
}

// ============================================================================ Caps Lock / Num Lock

public sealed class LockKeysService : IslandService
{
    private DispatcherTimer? _timer;
    private bool _caps, _num, _initialized;

    public LockKeysService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Caps/Num Lock";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.LockKeys;

    protected override void OnStart()
    {
        _initialized = false;
        _timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
    }

    protected override void OnStop()
    {
        _timer?.Stop();
        _timer = null;
    }

    private void Poll()
    {
        bool caps = (Win32.GetKeyState(Win32.VK_CAPITAL) & 1) != 0;
        bool num = (Win32.GetKeyState(Win32.VK_NUMLOCK) & 1) != 0;
        if (!_initialized)
        {
            _initialized = true;
            _caps = caps;
            _num = num;
            return;
        }
        if (caps != _caps)
        {
            _caps = caps;
            Show("Caps Lock", caps);
        }
        if (num != _num)
        {
            _num = num;
            Show("Num Lock", num);
        }
    }

    private void Show(string key, bool on)
        => Flash("lockkey", a =>
        {
            a.Kind = ActivityKind.Generic;
            a.Glyph = on ? Glyphs.Lock : Glyphs.Keyboard;
            a.Title = key;
            a.Subtitle = on ? L.T("Aktif") : L.T("Mati");
            a.RightText = on ? "ON" : "OFF";
            a.Accent = on ? Palette.Green : Palette.Gray;
        }, Math.Max(1.5, Settings.TransientSeconds - 1));
}
