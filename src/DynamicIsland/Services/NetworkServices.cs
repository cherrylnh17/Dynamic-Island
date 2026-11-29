using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

public enum HealthStatus { Unknown, Up, Warning, Down }

public static class HealthColors
{
    public static string For(HealthStatus s) => s switch
    {
        HealthStatus.Up => Palette.Green,
        HealthStatus.Warning => Palette.Orange,
        HealthStatus.Down => Palette.Red,
        _ => Palette.Gray,
    };
}

// ============================================================================ Ping perangkat

public sealed class PingItem : ObservableObject
{
    public string Key { get; init; } = "";

    private string _name = "";
    public string Name { get => _name; set => SetProperty(ref _name, value); }

    private string _host = "";
    public string Host { get => _host; set => SetProperty(ref _host, value); }

    private HealthStatus _status;
    public HealthStatus Status { get => _status; set { if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(StatusColor)); } }

    public string StatusColor => HealthColors.For(Status);

    private string _detail = L.T("Menunggu…");
    public string Detail { get => _detail; set => SetProperty(ref _detail, value); }

    internal int Failures;
    internal DateTime? DownSinceUtc;
}

public sealed class PingService : IslandService
{
    public PingService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Ping";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Ping;

    public ObservableCollection<PingItem> Items { get; } = new();

    private bool _hasItems;
    public bool HasItems { get => _hasItems; private set => SetProperty(ref _hasItems, value); }

    protected override void OnStart()
    {
        SyncItems();
        RunLoop(PollAsync, () => TimeSpan.FromSeconds(Settings.PingIntervalSeconds), TimeSpan.FromSeconds(2));
    }

    protected override void OnStop()
    {
        Items.Clear();
        HasItems = false;
        Activities.Remove("ping.down");
    }

    public override void OnSettingsChanged() => SyncItems();

    private static string KeyOf(PingTarget t) => (t.Host ?? "").Trim().ToLowerInvariant();

    private void SyncItems()
    {
        var targets = Settings.PingTargets.Where(t => t.Enabled && !string.IsNullOrWhiteSpace(t.Host)).ToList();
        var keys = targets.Select(KeyOf).ToHashSet();
        foreach (var old in Items.Where(i => !keys.Contains(i.Key)).ToList()) Items.Remove(old);
        foreach (var t in targets)
        {
            var item = Items.FirstOrDefault(i => i.Key == KeyOf(t));
            if (item == null)
            {
                item = new PingItem { Key = KeyOf(t) };
                Items.Add(item);
            }
            item.Name = string.IsNullOrWhiteSpace(t.Name) ? t.Host : t.Name;
            item.Host = t.Host.Trim();
        }
        HasItems = Items.Count > 0;
        UpdateAlert(raise: false);
    }

    private async Task PollAsync(CancellationToken ct)
    {
        var st = Settings;
        var targets = st.PingTargets.Where(t => t.Enabled && !string.IsNullOrWhiteSpace(t.Host)).ToList();
        if (targets.Count == 0) return;
        int timeout = st.PingTimeoutMs;
        var results = await Task.WhenAll(targets.Select(async t =>
        {
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(t.Host.Trim(), TimeSpan.FromMilliseconds(timeout), null, null, ct).ConfigureAwait(false);
                return (Key: KeyOf(t), Ok: reply.Status == IPStatus.Success, Ms: reply.RoundtripTime, Error: reply.Status.ToString());
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                return (Key: KeyOf(t), Ok: false, Ms: 0L, Error: ex is PingException pe && pe.InnerException != null ? pe.InnerException.Message : ex.Message);
            }
        })).ConfigureAwait(false);
        Ui.Post(() => Apply(results));
    }

    private void Apply((string Key, bool Ok, long Ms, string Error)[] results)
    {
        if (!IsRunning) return;
        int threshold = Settings.PingFailThreshold;
        bool newlyDown = false;
        foreach (var r in results)
        {
            var item = Items.FirstOrDefault(i => i.Key == r.Key);
            if (item == null) continue;
            if (r.Ok)
            {
                if (item.Status == HealthStatus.Down)
                {
                    var down = item.DownSinceUtc.HasValue ? DateTime.UtcNow - item.DownSinceUtc.Value : TimeSpan.Zero;
                    Flash("ping.up." + item.Key, a =>
                    {
                        a.Kind = ActivityKind.Generic;
                        a.Glyph = Glyphs.Network;
                        a.Title = L.T("Kembali online");
                        a.Subtitle = L.F("{0} • mati {1}", item.Name, Fmt.Duration(down));
                        a.RightText = $"{r.Ms} ms";
                        a.Accent = Palette.Green;
                    }, 5);
                }
                item.Failures = 0;
                item.DownSinceUtc = null;
                item.Status = r.Ms > 300 ? HealthStatus.Warning : HealthStatus.Up;
                item.Detail = $"{r.Ms} ms";
            }
            else
            {
                item.Failures++;
                item.Detail = PrettyError(r.Error);
                if (item.Failures >= threshold && item.Status != HealthStatus.Down && !Ctx.InNetworkGrace)
                {
                    item.Status = HealthStatus.Down;
                    item.DownSinceUtc = DateTime.UtcNow;
                    newlyDown = true;
                    Log.Info($"Ping: {item.Name} ({item.Host}) down");
                }
                else if (item.Status == HealthStatus.Unknown)
                {
                    item.Status = HealthStatus.Warning;
                }
            }
        }
        UpdateAlert(newlyDown);
    }

    private static string PrettyError(string e) => e switch
    {
        "TimedOut" => "Timeout",
        "DestinationHostUnreachable" => L.T("Host tidak terjangkau"),
        "DestinationNetworkUnreachable" => L.T("Jaringan tidak terjangkau"),
        _ => e.Length > 40 ? e.Substring(0, 40) + "…" : e,
    };

    private void UpdateAlert(bool raise)
    {
        var down = Items.Where(i => i.Status == HealthStatus.Down).ToList();
        if (down.Count == 0)
        {
            Activities.Remove("ping.down");
            return;
        }
        Activities.Show("ping.down", ActivityLevel.Emergency, a =>
        {
            a.Source = Name;
            a.Kind = ActivityKind.Generic;
            a.Glyph = Glyphs.Network;
            a.Title = down.Count == 1 ? L.T("Perangkat tidak merespons") : L.P("{0} perangkat down", down.Count);
            a.Subtitle = string.Join(", ", down.Select(d => down.Count == 1 ? $"{d.Name} ({d.Host})" : d.Name));
            a.RightText = null;
            a.Accent = Palette.Red;
            a.Clicked = () => Ctx.OpenPanel?.Invoke("network");
        }, raise: raise);
    }
}

// ============================================================================ Kecepatan unggah/unduh

public sealed class NetSpeedService : IslandService
{
    private long _lastRx = -1, _lastTx = -1;
    private DateTime _lastTime;
    private List<NetworkInterface> _nics = new();
    private DateTime _nicsRefreshedUtc;

    public NetSpeedService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Kecepatan jaringan";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.NetSpeed;

    private string _downText = "0 B/s";
    public string DownText { get => _downText; private set => SetProperty(ref _downText, value); }

    private string _upText = "0 B/s";
    public string UpText { get => _upText; private set => SetProperty(ref _upText, value); }

    private double _downBps;
    public double DownBps { get => _downBps; private set => SetProperty(ref _downBps, value); }

    private double _upBps;
    public double UpBps { get => _upBps; private set => SetProperty(ref _upBps, value); }

    /// <summary>Recent download samples (0..1 normalized) for a sparkline.</summary>
    public ObservableCollection<double> History { get; } = new();

    private readonly Queue<double> _raw = new();

    protected override void OnStart()
    {
        _lastRx = _lastTx = -1;
        NetworkChange.NetworkAddressChanged += OnChanged;
        RunLoop(_ => { Sample(); return Task.CompletedTask; }, () => TimeSpan.FromSeconds(1));
    }

    protected override void OnStop()
    {
        NetworkChange.NetworkAddressChanged -= OnChanged;
        DownText = UpText = "0 B/s";
    }

    private void OnChanged(object? sender, EventArgs e) => _nicsRefreshedUtc = DateTime.MinValue;

    private void Sample()
    {
        if (DateTime.UtcNow - _nicsRefreshedUtc > TimeSpan.FromSeconds(30))
        {
            _nics = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                            && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel
                            && !IsVirtual(n))
                .ToList();
            _nicsRefreshedUtc = DateTime.UtcNow;
            _lastRx = _lastTx = -1;
        }

        long rx = 0, tx = 0;
        foreach (var n in _nics)
        {
            try
            {
                var s = n.GetIPStatistics();
                rx += s.BytesReceived;
                tx += s.BytesSent;
            }
            catch { /* adapter vanished */ }
        }
        var now = DateTime.UtcNow;
        if (_lastRx >= 0)
        {
            double secs = Math.Max(0.2, (now - _lastTime).TotalSeconds);
            double down = Math.Max(0, rx - _lastRx) / secs;
            double up = Math.Max(0, tx - _lastTx) / secs;
            Ui.Post(() =>
            {
                if (!IsRunning) return;
                DownBps = down;
                UpBps = up;
                DownText = Fmt.Rate(down);
                UpText = Fmt.Rate(up);
                _raw.Enqueue(down);
                while (_raw.Count > 40) _raw.Dequeue();
                double max = Math.Max(1, _raw.Max());
                History.Clear();
                foreach (var v in _raw) History.Add(v / max);
            });
        }
        _lastRx = rx;
        _lastTx = tx;
        _lastTime = now;
    }

    private static bool IsVirtual(NetworkInterface n)
    {
        var d = (n.Description + " " + n.Name).ToLowerInvariant();
        return d.Contains("virtual") || d.Contains("hyper-v") || d.Contains("vmware") || d.Contains("virtualbox")
               || d.Contains("pseudo") || d.Contains("wan miniport") || d.Contains("npcap") || d.Contains("vethernet")
               || d.Contains("filter") || d.Contains("wi-fi direct");
    }
}

// ============================================================================ Cek situs, LMS & masa berlaku SSL

public sealed class SiteItem : ObservableObject
{
    public string Key { get; init; } = "";

    private string _name = "";
    public string Name { get => _name; set => SetProperty(ref _name, value); }

    private string _url = "";
    public string Url { get => _url; set => SetProperty(ref _url, value); }

    private HealthStatus _status;
    public HealthStatus Status { get => _status; set { if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(StatusColor)); } }

    public string StatusColor => HealthColors.For(Status);

    private string _detail = L.T("Menunggu…");
    public string Detail { get => _detail; set => SetProperty(ref _detail, value); }

    private string _sslText = "";
    public string SslText { get => _sslText; set => SetProperty(ref _sslText, value); }

    internal int Failures;
    internal DateTime? DownSinceUtc;
    internal DateTime LastSslWarnUtc = DateTime.MinValue;
    internal bool SslAlert;
}

public sealed class WebsiteService : IslandService
{
    public WebsiteService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Cek situs";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Websites;

    public ObservableCollection<SiteItem> Items { get; } = new();

    private bool _hasItems;
    public bool HasItems { get => _hasItems; private set => SetProperty(ref _hasItems, value); }

    protected override void OnStart()
    {
        SyncItems();
        RunLoop(PollAsync, () => TimeSpan.FromSeconds(Settings.WebsiteIntervalSeconds), TimeSpan.FromSeconds(4));
    }

    protected override void OnStop()
    {
        Items.Clear();
        HasItems = false;
        Activities.Remove("site.down");
        Activities.RemoveWhere(a => a.Id.StartsWith("site.ssl.", StringComparison.Ordinal));
    }

    public override void OnSettingsChanged() => SyncItems();

    private void SyncItems()
    {
        var targets = Settings.Websites.Where(w => w.Enabled && !string.IsNullOrWhiteSpace(w.Url)).ToList();
        var keys = targets.Select(t => SiteProbe.Normalize(t.Url).ToLowerInvariant()).ToHashSet();
        foreach (var old in Items.Where(i => !keys.Contains(i.Key)).ToList()) Items.Remove(old);
        foreach (var t in targets)
        {
            var key = SiteProbe.Normalize(t.Url).ToLowerInvariant();
            var item = Items.FirstOrDefault(i => i.Key == key);
            if (item == null)
            {
                item = new SiteItem { Key = key };
                Items.Add(item);
            }
            item.Url = SiteProbe.Normalize(t.Url);
            item.Name = string.IsNullOrWhiteSpace(t.Name) ? SiteProbe.HostOf(item.Url) : t.Name;
        }
        HasItems = Items.Count > 0;
        UpdateDownAlert(false);
    }

    private async Task PollAsync(CancellationToken ct)
    {
        var targets = Settings.Websites.Where(w => w.Enabled && !string.IsNullOrWhiteSpace(w.Url)).ToList();
        if (targets.Count == 0) return;
        var results = await Task.WhenAll(targets.Select(t => SiteProbe.CheckAsync(t, ct))).ConfigureAwait(false);
        Ui.Post(() => Apply(results));
    }

    private void Apply(SiteProbe.Result[] results)
    {
        if (!IsRunning) return;
        var st = Settings;
        bool newlyDown = false;
        foreach (var r in results)
        {
            var item = Items.FirstOrDefault(i => i.Key == r.Key);
            if (item == null) continue;

            if (r.Up)
            {
                if (item.Status == HealthStatus.Down)
                {
                    var down = item.DownSinceUtc.HasValue ? DateTime.UtcNow - item.DownSinceUtc.Value : TimeSpan.Zero;
                    Flash("site.up." + item.Key, a =>
                    {
                        a.Kind = ActivityKind.Generic;
                        a.Glyph = Glyphs.Globe;
                        a.Title = L.T("Situs kembali normal");
                        a.Subtitle = L.F("{0} • mati {1}", item.Name, Fmt.Duration(down));
                        a.RightText = null;
                        a.Accent = Palette.Green;
                    }, 5);
                }
                item.Failures = 0;
                item.DownSinceUtc = null;
                item.Status = r.Warn ? HealthStatus.Warning : HealthStatus.Up;
            }
            else
            {
                item.Failures++;
                if (item.Failures >= st.WebsiteFailThreshold && item.Status != HealthStatus.Down && !Ctx.InNetworkGrace)
                {
                    item.Status = HealthStatus.Down;
                    item.DownSinceUtc = DateTime.UtcNow;
                    newlyDown = true;
                    Log.Info($"Situs down: {item.Url} ({r.Detail})");
                }
                else if (item.Status == HealthStatus.Unknown)
                {
                    item.Status = HealthStatus.Warning;
                }
            }
            item.Detail = r.Detail;

            // SSL
            if (r.CheckedSsl && r.CertNotAfterUtc.HasValue)
            {
                int days = (int)Math.Floor((r.CertNotAfterUtc.Value - DateTime.UtcNow).TotalDays);
                item.SslText = days < 0 ? L.T("SSL kedaluwarsa") : L.P("SSL {0} hari", days);
                bool problem = days < 0 || r.CertInvalid || days <= st.SslWarnDays;
                string id = "site.ssl." + item.Key;
                if (problem)
                {
                    bool due = DateTime.UtcNow - item.LastSslWarnUtc > TimeSpan.FromHours(24);
                    if (due) item.LastSslWarnUtc = DateTime.UtcNow;
                    bool bad = days < 0 || r.CertInvalid;
                    Activities.Show(id, ActivityLevel.Emergency, a =>
                    {
                        a.Source = Name;
                        a.Kind = ActivityKind.Generic;
                        a.Glyph = Glyphs.Shield;
                        a.Title = days < 0 ? L.T("Sertifikat SSL kedaluwarsa") : r.CertInvalid ? L.T("Sertifikat SSL bermasalah") : L.P("SSL habis dalam {0} hari", days);
                        a.Subtitle = item.Name + " • " + SiteProbe.HostOf(item.Url);
                        a.RightText = null;
                        a.Accent = bad ? Palette.Red : Palette.Orange;
                        a.Clicked = () => Ctx.OpenPanel?.Invoke("network");
                    }, raise: due);
                    // Re-raise at most once a day: if not due and newly created it still shows once.
                    item.SslAlert = true;
                }
                else if (item.SslAlert)
                {
                    item.SslAlert = false;
                    Activities.Remove(id);
                }
            }
            else if (!r.CheckedSsl)
            {
                item.SslText = "";
            }
        }
        UpdateDownAlert(newlyDown);
    }

    private void UpdateDownAlert(bool raise)
    {
        var down = Items.Where(i => i.Status == HealthStatus.Down).ToList();
        if (down.Count == 0)
        {
            Activities.Remove("site.down");
            return;
        }
        Activities.Show("site.down", ActivityLevel.Emergency, a =>
        {
            a.Source = Name;
            a.Kind = ActivityKind.Generic;
            a.Glyph = Glyphs.Globe;
            a.Title = down.Count == 1 ? L.T("Situs tidak bisa diakses") : L.P("{0} situs down", down.Count);
            a.Subtitle = down.Count == 1 ? $"{down[0].Name} • {down[0].Detail}" : string.Join(", ", down.Select(d => d.Name));
            a.RightText = null;
            a.Accent = Palette.Red;
            a.Clicked = () => Ctx.OpenPanel?.Invoke("network");
        }, raise: raise);
    }
}

// ============================================================================ MikroTik monitoring

public sealed class RouterItem : ObservableObject
{
    public string Id { get; init; } = "";

    private string _name = "";
    public string Name { get => _name; set => SetProperty(ref _name, value); }

    private string _identity = "";
    public string Identity { get => _identity; set => SetProperty(ref _identity, value); }

    private HealthStatus _status;
    public HealthStatus Status { get => _status; set { if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(StatusColor)); } }

    public string StatusColor => HealthColors.For(Status);

    private string _detail = L.T("Menghubungkan…");
    public string Detail { get => _detail; set => SetProperty(ref _detail, value); }

    private double _cpu;
    public double Cpu { get => _cpu; set => SetProperty(ref _cpu, value); }

    private double _ram;
    public double Ram { get => _ram; set => SetProperty(ref _ram, value); }

    private string _cpuText = "–";
    public string CpuText { get => _cpuText; set => SetProperty(ref _cpuText, value); }

    private string _ramText = "–";
    public string RamText { get => _ramText; set => SetProperty(ref _ramText, value); }

    private string _trafficText = "";
    public string TrafficText { get => _trafficText; set => SetProperty(ref _trafficText, value); }

    private string _uptimeText = "";
    public string UptimeText { get => _uptimeText; set => SetProperty(ref _uptimeText, value); }

    internal int Failures;
    internal int CpuHigh;
    internal bool InterfaceDown;
}

public sealed class MikroTikService : IslandService
{
    private readonly Dictionary<string, MikroTikClient> _clients = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public MikroTikService(IslandContext ctx) : base(ctx) { }

    public override string Name => "MikroTik";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.MikroTik;

    public ObservableCollection<RouterItem> Items { get; } = new();

    private bool _hasItems;
    public bool HasItems { get => _hasItems; private set => SetProperty(ref _hasItems, value); }

    protected override void OnStart()
    {
        SyncItems();
        RunLoop(PollAsync, () => TimeSpan.FromSeconds(Settings.RouterIntervalSeconds), TimeSpan.FromSeconds(3));
    }

    protected override void OnStop()
    {
        foreach (var c in _clients.Values) c.Dispose();
        _clients.Clear();
        Items.Clear();
        HasItems = false;
        Activities.RemoveWhere(a => a.Id.StartsWith("router.", StringComparison.Ordinal));
    }

    public override void OnSettingsChanged()
    {
        SyncItems();
        // Credentials may have changed: reconnect everything on the next poll.
        _ = Task.Run(async () =>
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                foreach (var c in _clients.Values) c.Dispose();
                _clients.Clear();
            }
            finally { _gate.Release(); }
        });
    }

    private void SyncItems()
    {
        var routers = Settings.Routers.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Host)).ToList();
        var ids = routers.Select(r => r.Id).ToHashSet();
        foreach (var old in Items.Where(i => !ids.Contains(i.Id)).ToList())
        {
            Items.Remove(old);
            Activities.RemoveWhere(a => a.Id.StartsWith("router." + old.Id, StringComparison.Ordinal));
        }
        foreach (var r in routers)
        {
            var item = Items.FirstOrDefault(i => i.Id == r.Id);
            if (item == null)
            {
                item = new RouterItem { Id = r.Id };
                Items.Add(item);
            }
            item.Name = string.IsNullOrWhiteSpace(r.Name) ? r.Host : r.Name;
        }
        HasItems = Items.Count > 0;
    }

    private sealed record RouterReading(string Id, bool Ok, string Error, bool AuthError, string Identity,
        double Cpu, double Ram, string Ram2, TimeSpan Uptime, string Version, string Board,
        bool? IfRunning, double Rx, double Tx);

    private async Task PollAsync(CancellationToken ct)
    {
        var routers = Settings.Routers.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Host)).ToList();
        if (routers.Count == 0) return;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var readings = await Task.WhenAll(routers.Select(r => ReadAsync(r, ct))).ConfigureAwait(false);
            Ui.Post(() => Apply(readings));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<RouterReading> ReadAsync(MikroTikRouter r, CancellationToken ct)
    {
        MikroTikClient? client = null;
        lock (_clients) _clients.TryGetValue(r.Id, out client);
        try
        {
            if (client == null || !client.Connected)
            {
                client?.Dispose();
                client = new MikroTikClient();
                await client.ConnectAsync(r.Host.Trim(), r.Port, r.UseSsl, r.AllowInvalidCertificate, ct).ConfigureAwait(false);
                await client.LoginAsync(r.Username, SecretProtector.Unprotect(r.PasswordProtected), ct).ConfigureAwait(false);
                lock (_clients) _clients[r.Id] = client;
            }
            return await ReadAllAsync(client, r, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            client?.Dispose();
            lock (_clients) _clients.Remove(r.Id);
            bool auth = ex is MikroTikException me && (me.Message.Contains("invalid user", StringComparison.OrdinalIgnoreCase)
                                                       || me.Message.Contains("password", StringComparison.OrdinalIgnoreCase)
                                                       || me.Message.Contains("cannot log in", StringComparison.OrdinalIgnoreCase));
            string err = ex switch
            {
                MikroTikException m => m.Message,
                SocketException s => s.SocketErrorCode == SocketError.ConnectionRefused ? L.T("Port API ditolak (aktifkan /ip service api)") : L.T("Tidak bisa terhubung"),
                OperationCanceledException => "Timeout",
                IOException => L.T("Koneksi terputus"),
                System.Security.Authentication.AuthenticationException => L.T("TLS gagal (cek sertifikat api-ssl)"),
                _ => ex.Message,
            };
            return new RouterReading(r.Id, false, err, auth, "", 0, 0, "", TimeSpan.Zero, "", "", null, 0, 0);
        }
    }

    private static double Num(Dictionary<string, string> d, string key)
        => d.TryGetValue(key, out var v) && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static async Task<RouterReading> ReadAllAsync(MikroTikClient c, MikroTikRouter r, CancellationToken ct)
    {
        var res = (await c.CommandAsync(new[] { "/system/resource/print" }, ct).ConfigureAwait(false)).FirstOrDefault() ?? new();
        var idRows = await c.CommandAsync(new[] { "/system/identity/print" }, ct).ConfigureAwait(false);
        string identity = idRows.FirstOrDefault(d => d.ContainsKey("name"))?["name"] ?? "";
        double cpu = Num(res, "cpu-load");
        double total = Num(res, "total-memory"), free = Num(res, "free-memory");
        double ram = total > 0 ? (total - free) / total : 0;
        string ram2 = total > 0 ? $"{Fmt.Bytes(total - free)} / {Fmt.Bytes(total)}" : "";
        var uptime = RouterOsProtocol.ParseUptime(res.TryGetValue("uptime", out var up) ? up : "");
        string version = res.TryGetValue("version", out var ver) ? ver : "";
        string board = res.TryGetValue("board-name", out var b) ? b : "";

        bool? running = null;
        double rx = 0, tx = 0;
        var iface = (r.Interface ?? "").Trim();
        if (iface.Length > 0)
        {
            try
            {
                var rows = await c.CommandAsync(new[] { "/interface/print", "?name=" + iface, "=.proplist=name,running,disabled" }, ct).ConfigureAwait(false);
                var row = rows.FirstOrDefault(d => d.ContainsKey("name"));
                if (row != null) running = row.TryGetValue("running", out var rn) && rn == "true";
                var tr = (await c.CommandAsync(new[] { "/interface/monitor-traffic", "=interface=" + iface, "=once=" }, ct).ConfigureAwait(false))
                    .FirstOrDefault(d => d.ContainsKey("rx-bits-per-second"));
                if (tr != null)
                {
                    rx = Num(tr, "rx-bits-per-second");
                    tx = Num(tr, "tx-bits-per-second");
                }
            }
            catch (MikroTikException)
            {
                // Interface name not found: keep going with resource data.
            }
        }
        return new RouterReading(r.Id, true, "", false, identity, cpu, ram, ram2, uptime, version, board, running, rx, tx);
    }

    private void Apply(RouterReading[] readings)
    {
        if (!IsRunning) return;
        var st = Settings;
        foreach (var rd in readings)
        {
            var item = Items.FirstOrDefault(i => i.Id == rd.Id);
            var cfg = st.Routers.FirstOrDefault(r => r.Id == rd.Id);
            if (item == null || cfg == null) continue;
            string baseId = "router." + rd.Id;

            if (!rd.Ok)
            {
                item.Failures++;
                item.Detail = rd.Error;
                if (rd.AuthError)
                {
                    item.Status = HealthStatus.Warning;
                    Activities.Show(baseId + ".auth", ActivityLevel.Emergency, a =>
                    {
                        a.Source = Name;
                        a.Kind = ActivityKind.Generic;
                        a.Glyph = Glyphs.Lock;
                        a.Title = L.T("Login MikroTik gagal");
                        a.Subtitle = L.F("{0} • cek username/password", item.Name);
                        a.RightText = null;
                        a.Accent = Palette.Orange;
                        a.Clicked = () => Ctx.OpenSettings?.Invoke("mikrotik");
                    });
                }
                else if (item.Failures >= 3 && !Ctx.InNetworkGrace)
                {
                    bool isNew = item.Status != HealthStatus.Down;
                    item.Status = HealthStatus.Down;
                    Activities.Show(baseId + ".down", ActivityLevel.Emergency, a =>
                    {
                        a.Source = Name;
                        a.Kind = ActivityKind.Generic;
                        a.Glyph = Glyphs.Server;
                        a.Title = L.T("Router tidak bisa dihubungi");
                        a.Subtitle = $"{item.Name} • {rd.Error}";
                        a.RightText = null;
                        a.Accent = Palette.Red;
                        a.Clicked = () => Ctx.OpenPanel?.Invoke("network");
                    }, raise: isNew);
                }
                else if (item.Status == HealthStatus.Unknown)
                {
                    item.Status = HealthStatus.Warning;
                }
                continue;
            }

            if (item.Status == HealthStatus.Down)
            {
                Flash(baseId + ".up", a =>
                {
                    a.Kind = ActivityKind.Generic;
                    a.Glyph = Glyphs.Server;
                    a.Title = L.T("Router kembali terhubung");
                    a.Subtitle = item.Name;
                    a.RightText = null;
                    a.Accent = Palette.Green;
                }, 5);
            }
            item.Failures = 0;
            Activities.Remove(baseId + ".down");
            Activities.Remove(baseId + ".auth");

            item.Identity = string.IsNullOrEmpty(rd.Identity) ? item.Name : rd.Identity;
            item.Cpu = rd.Cpu / 100.0;
            item.Ram = rd.Ram;
            item.CpuText = $"{rd.Cpu:0}%";
            item.RamText = Fmt.Percent(rd.Ram);
            item.UptimeText = rd.Uptime > TimeSpan.Zero ? L.T("Uptime ") + Fmt.Duration(rd.Uptime) : "";
            item.TrafficText = (cfg.Interface ?? "").Trim().Length > 0
                ? $"{cfg.Interface}: ↓ {Fmt.Bits(rd.Rx)}  ↑ {Fmt.Bits(rd.Tx)}" + (rd.IfRunning == false ? " (DOWN)" : "")
                : "";
            item.Detail = string.Join(" • ", new[] { rd.Board, string.IsNullOrEmpty(rd.Version) ? "" : "v" + rd.Version }.Where(s => s.Length > 0));

            // CPU high for 3 polls in a row
            if (rd.Cpu >= st.RouterCpuWarnPercent) item.CpuHigh++;
            else item.CpuHigh = 0;
            if (item.CpuHigh >= 3)
            {
                Activities.Show(baseId + ".cpu", ActivityLevel.Emergency, a =>
                {
                    a.Source = Name;
                    a.Kind = ActivityKind.Level;
                    a.Glyph = Glyphs.Processor;
                    a.Title = L.T("CPU router tinggi");
                    a.Subtitle = item.Name;
                    a.Value = rd.Cpu / 100.0;
                    a.RightText = $"{rd.Cpu:0}%";
                    a.Accent = Palette.Orange;
                    a.Clicked = () => Ctx.OpenPanel?.Invoke("network");
                }, raise: item.CpuHigh == 3);
            }
            else
            {
                Activities.Remove(baseId + ".cpu");
            }

            // Interface down
            if (cfg.AlertInterfaceDown && rd.IfRunning == false)
            {
                bool isNew = !item.InterfaceDown;
                item.InterfaceDown = true;
                Activities.Show(baseId + ".iface", ActivityLevel.Emergency, a =>
                {
                    a.Source = Name;
                    a.Kind = ActivityKind.Generic;
                    a.Glyph = Glyphs.Ethernet;
                    a.Title = L.F("Interface {0} down", cfg.Interface);
                    a.Subtitle = item.Name;
                    a.RightText = null;
                    a.Accent = Palette.Red;
                    a.Clicked = () => Ctx.OpenPanel?.Invoke("network");
                }, raise: isNew);
            }
            else if (rd.IfRunning == true || !cfg.AlertInterfaceDown)
            {
                if (item.InterfaceDown && rd.IfRunning == true)
                {
                    Flash(baseId + ".iface.up", a =>
                    {
                        a.Kind = ActivityKind.Generic;
                        a.Glyph = Glyphs.Ethernet;
                        a.Title = L.F("Interface {0} kembali UP", cfg.Interface);
                        a.Subtitle = item.Name;
                        a.RightText = null;
                        a.Accent = Palette.Green;
                    }, 5);
                }
                item.InterfaceDown = false;
                Activities.Remove(baseId + ".iface");
            }

            item.Status = item.InterfaceDown || item.CpuHigh >= 3 ? HealthStatus.Warning : HealthStatus.Up;
        }
    }

    /// <summary>Used by the settings window "Tes koneksi" button.</summary>
    public static async Task<string> TestAsync(MikroTikRouter r, string password, CancellationToken ct)
    {
        using var c = new MikroTikClient();
        await c.ConnectAsync(r.Host.Trim(), r.Port, r.UseSsl, r.AllowInvalidCertificate, ct).ConfigureAwait(false);
        await c.LoginAsync(r.Username, password, ct).ConfigureAwait(false);
        var rd = await ReadAllAsync(c, r, ct).ConfigureAwait(false);
        return L.F("Berhasil: {0} • {1} • RouterOS {2} • CPU {3:0}%", rd.Identity, rd.Board, rd.Version, rd.Cpu);
    }
}
