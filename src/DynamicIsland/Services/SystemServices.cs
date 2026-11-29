using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

// ============================================================================ CPU, RAM, disk, suhu, GPU

public sealed class MeterItem : ObservableObject
{
    private string _name = "";
    public string Name { get => _name; set => SetProperty(ref _name, value); }

    private double _value;
    public double Value { get => _value; set => SetProperty(ref _value, value); }

    private string _text = "";
    public string Text { get => _text; set => SetProperty(ref _text, value); }

    private string _color = Palette.Accent;
    public string Color { get => _color; set => SetProperty(ref _color, value); }
}

public sealed class SystemMonitorService : IslandService
{
    private IntPtr _cpuQuery, _cpuCounter;
    private IntPtr _tempQuery, _tempCounter;
    private bool _tempUnavailable;
    private long _prevIdle, _prevKernel, _prevUser;
    private int _tick;
    private int _hotCount, _gpuHotCount;
    private bool _nvmlTried, _nvmlOk;
    private IntPtr _gpu;
    private string _gpuName = "";

    public SystemMonitorService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Monitor sistem";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.SystemMonitor || f.Temperature;

    private double _cpu;
    public double Cpu { get => _cpu; private set => SetProperty(ref _cpu, value); }

    private string _cpuText = "–";
    public string CpuText { get => _cpuText; private set => SetProperty(ref _cpuText, value); }

    private double _ram;
    public double Ram { get => _ram; private set => SetProperty(ref _ram, value); }

    private string _ramText = "–";
    public string RamText { get => _ramText; private set => SetProperty(ref _ramText, value); }

    private string _ramDetail = "";
    public string RamDetail { get => _ramDetail; private set => SetProperty(ref _ramDetail, value); }

    public ObservableCollection<MeterItem> Disks { get; } = new();
    public ObservableCollection<MeterItem> Temperatures { get; } = new();

    private string _temperatureNote = L.T("Membaca sensor…");
    public string TemperatureNote { get => _temperatureNote; private set => SetProperty(ref _temperatureNote, value); }

    private bool _hasGpu;
    public bool HasGpu { get => _hasGpu; private set => SetProperty(ref _hasGpu, value); }

    private string _gpuText = "";
    public string GpuText { get => _gpuText; private set => SetProperty(ref _gpuText, value); }

    private double _gpuLoad;
    public double GpuLoad { get => _gpuLoad; private set => SetProperty(ref _gpuLoad, value); }

    protected override void OnStart()
    {
        _tick = 0;
        RunLoop(_ => { Sample(); return Task.CompletedTask; }, () => TimeSpan.FromSeconds(2));
    }

    protected override void OnStop()
    {
        if (_cpuQuery != IntPtr.Zero) Pdh.PdhCloseQuery(_cpuQuery);
        if (_tempQuery != IntPtr.Zero) Pdh.PdhCloseQuery(_tempQuery);
        _cpuQuery = _tempQuery = IntPtr.Zero;
        if (_nvmlOk) try { Nvml.Shutdown(); } catch { /* ignore */ }
        _nvmlTried = _nvmlOk = false;
        Activities.Remove("system.temp");
        Activities.Remove("system.gpu.temp");
    }

    private void Sample()
    {
        var f = Settings.Features;
        _tick++;
        double cpu = ReadCpu();
        var mem = new Win32.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Win32.MEMORYSTATUSEX>() };
        bool memOk = Win32.GlobalMemoryStatusEx(ref mem);

        List<(string Name, double Used, string Text)>? disks = null;
        if (_tick % 15 == 1)
        {
            disks = new();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize <= 0) continue;
                    double used = 1 - (double)d.TotalFreeSpace / d.TotalSize;
                    var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.Name.TrimEnd('\\') : $"{d.Name.TrimEnd('\\')} {d.VolumeLabel}";
                    disks.Add((label, used, L.F("{0} kosong dari {1}", Fmt.Bytes(d.TotalFreeSpace), Fmt.Bytes(d.TotalSize))));
                }
                catch { /* not ready */ }
            }
        }

        List<(string Name, double C)>? temps = null;
        string? gpuText = null;
        double gpuLoad = 0, gpuTemp = -1;
        if (f.Temperature && _tick % 3 == 1)
        {
            temps = ReadThermalZones();
            ReadGpu(out gpuText, out gpuLoad, out gpuTemp);
        }

        Ui.Post(() =>
        {
            if (!IsRunning) return;
            Cpu = cpu / 100.0;
            CpuText = $"{cpu:0}%";
            if (memOk)
            {
                double used = mem.ullTotalPhys == 0 ? 0 : 1 - (double)mem.ullAvailPhys / mem.ullTotalPhys;
                Ram = used;
                RamText = Fmt.Percent(used);
                RamDetail = $"{Fmt.Bytes(mem.ullTotalPhys - mem.ullAvailPhys)} / {Fmt.Bytes(mem.ullTotalPhys)}";
            }
            if (disks != null) Sync(Disks, disks.Select(d => (d.Name, d.Used, d.Text, d.Used > 0.9 ? Palette.Red : d.Used > 0.8 ? Palette.Orange : Palette.Accent)));
            if (temps != null) ApplyTemps(temps);
            if (gpuText != null)
            {
                HasGpu = true;
                GpuText = gpuText;
                GpuLoad = gpuLoad / 100.0;
                ApplyGpuTemp(gpuTemp);
            }
        });
    }

    private static void Sync(ObservableCollection<MeterItem> target, IEnumerable<(string Name, double Value, string Text, string Color)> items)
    {
        var list = items.ToList();
        while (target.Count > list.Count) target.RemoveAt(target.Count - 1);
        for (int i = 0; i < list.Count; i++)
        {
            if (i >= target.Count) target.Add(new MeterItem());
            target[i].Name = list[i].Name;
            target[i].Value = list[i].Value;
            target[i].Text = list[i].Text;
            target[i].Color = list[i].Color;
        }
    }

    private bool _cpuPdhFailed;
    private bool _cpuTimesPrimed;

    private double ReadCpu()
    {
        if (!_cpuPdhFailed)
        {
            try
            {
                if (_cpuQuery == IntPtr.Zero)
                {
                    bool ok = Pdh.PdhOpenQueryW(null, IntPtr.Zero, out _cpuQuery) == 0
                              && (Pdh.PdhAddEnglishCounterW(_cpuQuery, @"\Processor Information(_Total)\% Processor Utility", IntPtr.Zero, out _cpuCounter) == 0
                                  || Pdh.PdhAddEnglishCounterW(_cpuQuery, @"\Processor(_Total)\% Processor Time", IntPtr.Zero, out _cpuCounter) == 0);
                    if (!ok)
                    {
                        if (_cpuQuery != IntPtr.Zero) Pdh.PdhCloseQuery(_cpuQuery);
                        _cpuQuery = IntPtr.Zero;
                        _cpuPdhFailed = true;
                    }
                    else
                    {
                        Pdh.PdhCollectQueryData(_cpuQuery); // first sample is only a baseline
                        return Cpu * 100;
                    }
                }
                if (_cpuQuery != IntPtr.Zero)
                {
                    if (Pdh.PdhCollectQueryData(_cpuQuery) == 0
                        && Pdh.PdhGetFormattedCounterValue(_cpuCounter, Pdh.PDH_FMT_DOUBLE | Pdh.PDH_FMT_NOCAP100, out _, out var v) == 0
                        && v.CStatus <= 1)
                        return Math.Clamp(v.doubleValue, 0, 100);
                    return Cpu * 100;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("PDH CPU gagal, memakai GetSystemTimes", ex);
                _cpuPdhFailed = true;
                _cpuQuery = IntPtr.Zero;
            }
        }

        if (!Win32.GetSystemTimes(out long idle, out long kernel, out long user)) return 0;
        long di = idle - _prevIdle, dk = kernel - _prevKernel, du = user - _prevUser;
        _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
        if (!_cpuTimesPrimed) { _cpuTimesPrimed = true; return 0; }
        long total = dk + du;
        return total <= 0 ? 0 : Math.Clamp((total - di) * 100.0 / total, 0, 100);
    }

    private List<(string Name, double C)>? ReadThermalZones()
    {
        if (_tempUnavailable) return new();
        try
        {
            if (_tempQuery == IntPtr.Zero)
            {
                if (Pdh.PdhOpenQueryW(null, IntPtr.Zero, out _tempQuery) != 0 ||
                    Pdh.PdhAddEnglishCounterW(_tempQuery, @"\Thermal Zone Information(*)\Temperature", IntPtr.Zero, out _tempCounter) != 0)
                {
                    if (_tempQuery != IntPtr.Zero) Pdh.PdhCloseQuery(_tempQuery);
                    _tempQuery = IntPtr.Zero;
                    _tempUnavailable = true;
                    return new();
                }
            }
            if (Pdh.PdhCollectQueryData(_tempQuery) != 0) return new();
            uint size = 0;
            uint hr = Pdh.PdhGetFormattedCounterArrayW(_tempCounter, Pdh.PDH_FMT_DOUBLE, ref size, out uint count, IntPtr.Zero);
            if (hr != Pdh.PDH_MORE_DATA || size == 0) return new();
            var buf = Marshal.AllocHGlobal((int)size);
            try
            {
                hr = Pdh.PdhGetFormattedCounterArrayW(_tempCounter, Pdh.PDH_FMT_DOUBLE, ref size, out count, buf);
                if (hr != 0) return new();
                var result = new List<(string, double)>();
                int stride = IntPtr.Size == 8 ? 24 : 16;
                for (int i = 0; i < count; i++)
                {
                    var p = buf + i * stride;
                    var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)) ?? L.F("Zona {0}", i + 1);
                    uint status = (uint)Marshal.ReadInt32(p, IntPtr.Size);
                    double kelvin = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, IntPtr.Size == 8 ? 16 : 8));
                    if (status > 1 || kelvin < 200 || kelvin > 420) continue;
                    var pretty = name.Replace(@"\_TZ.", "").Replace("_TZ.", "").Trim('\\', '.', ' ');
                    result.Add((L.T("Zona ") + (pretty.Length > 0 ? pretty : (i + 1).ToString()), kelvin - 273.15));
                }
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Sensor suhu tidak bisa dibaca", ex);
            _tempUnavailable = true;
            return new();
        }
    }

    private void ReadGpu(out string? text, out double load, out double temp)
    {
        text = null;
        load = 0;
        temp = -1;
        try
        {
            if (!_nvmlTried)
            {
                _nvmlTried = true;
                if (!NativeLibrary.TryLoad("nvml.dll", typeof(SystemMonitorService).Assembly, DllImportSearchPath.System32, out _))
                {
                    var alt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll");
                    if (!File.Exists(alt) || !NativeLibrary.TryLoad(alt, out _)) return;
                }
                _nvmlOk = Nvml.Init() == 0 && Nvml.DeviceGetCount(out uint n) == 0 && n > 0 && Nvml.DeviceGetHandleByIndex(0, out _gpu) == 0;
                if (_nvmlOk)
                {
                    var nameBuf = new byte[96];
                    if (Nvml.DeviceGetName(_gpu, nameBuf, (uint)nameBuf.Length) == 0)
                        _gpuName = Encoding.ASCII.GetString(nameBuf).TrimEnd('\0').Replace("NVIDIA ", "");
                    Log.Info("GPU NVIDIA terdeteksi: " + _gpuName);
                }
            }
            if (!_nvmlOk) return;
            uint t = 0;
            if (Nvml.DeviceGetTemperature(_gpu, 0, out t) == 0) temp = t;
            if (Nvml.DeviceGetUtilizationRates(_gpu, out var u) == 0) load = u.gpu;
            string memText = Nvml.DeviceGetMemoryInfo(_gpu, out var m) == 0 && m.total > 0 ? $" • VRAM {Fmt.Bytes(m.used)}/{Fmt.Bytes(m.total)}" : "";
            text = $"{_gpuName}: {load:0}%" + (temp >= 0 ? $" • {temp:0}°C" : "") + memText;
        }
        catch (Exception ex)
        {
            if (_nvmlOk) Log.Warn("NVML gagal", ex);
            _nvmlOk = false;
        }
    }

    private void ApplyTemps(List<(string Name, double C)> temps)
    {
        int warn = Settings.TemperatureWarnC;
        Sync(Temperatures, temps.Select(t => (t.Name, Math.Clamp(t.C / 110.0, 0, 1), $"{t.C:0}°C",
            t.C >= warn ? Palette.Red : t.C >= warn - 15 ? Palette.Orange : Palette.Green)));
        TemperatureNote = temps.Count == 0 && !HasGpu
            ? L.T("Sensor suhu tidak tersedia di PC ini (Windows hanya membuka zona termal ACPI).")
            : "";
        if (temps.Count == 0) { Activities.Remove("system.temp"); return; }

        var max = temps.OrderByDescending(t => t.C).First();
        if (max.C >= warn) _hotCount++;
        else if (max.C < warn - 5) _hotCount = 0;
        if (_hotCount >= 2)
        {
            Activities.Show("system.temp", ActivityLevel.Emergency, a =>
            {
                a.Source = Name;
                a.Kind = ActivityKind.Level;
                a.Glyph = Glyphs.Temperature;
                a.Title = L.T("Suhu tinggi");
                a.Subtitle = max.Name;
                a.Value = Math.Clamp(max.C / 110.0, 0, 1);
                a.RightText = $"{max.C:0}°C";
                a.Accent = Palette.Red;
                a.Clicked = () => Ctx.OpenPanel?.Invoke("system");
            }, raise: _hotCount == 2);
        }
        else if (_hotCount == 0)
        {
            Activities.Remove("system.temp");
        }
    }

    private void ApplyGpuTemp(double temp)
    {
        if (temp < 0) return;
        int warn = Settings.GpuTemperatureWarnC;
        if (temp >= warn) _gpuHotCount++;
        else if (temp < warn - 5) _gpuHotCount = 0;
        if (_gpuHotCount >= 2)
        {
            Activities.Show("system.gpu.temp", ActivityLevel.Emergency, a =>
            {
                a.Source = Name;
                a.Kind = ActivityKind.Level;
                a.Glyph = Glyphs.Temperature;
                a.Title = L.T("Suhu GPU tinggi");
                a.Subtitle = _gpuName;
                a.Value = Math.Clamp(temp / 110.0, 0, 1);
                a.RightText = $"{temp:0}°C";
                a.Accent = Palette.Red;
                a.Clicked = () => Ctx.OpenPanel?.Invoke("system");
            }, raise: _gpuHotCount == 2);
        }
        else if (_gpuHotCount == 0)
        {
            Activities.Remove("system.gpu.temp");
        }
    }
}

// ============================================================================ Indikator mikrofon & kamera

public sealed class PrivacyService : IslandService
{
    private const string Root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    private string _ownExe = "";

    public PrivacyService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Privasi";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.PrivacyIndicator;

    private string _micApps = "";
    public string MicApps { get => _micApps; private set => SetProperty(ref _micApps, value); }

    private string _camApps = "";
    public string CamApps { get => _camApps; private set => SetProperty(ref _camApps, value); }

    private bool _micInUse;
    public bool MicInUse { get => _micInUse; private set => SetProperty(ref _micInUse, value); }

    private bool _camInUse;
    public bool CamInUse { get => _camInUse; private set => SetProperty(ref _camInUse, value); }

    protected override void OnStart()
    {
        _ownExe = AppPaths.ExecutablePath.Replace('\\', '#');
        RunLoop(_ => { Poll(); return Task.CompletedTask; }, () => TimeSpan.FromMilliseconds(1500));
    }

    protected override void OnStop()
    {
        Activities.Remove("privacy.mic");
        Activities.Remove("privacy.cam");
        MicInUse = CamInUse = false;
    }

    private void Poll()
    {
        var mic = InUse("microphone");
        var cam = InUse("webcam");
        Ui.Post(() => Apply(mic, cam));
    }

    private List<string> InUse(string capability)
    {
        var apps = new List<string>();
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(Root + capability);
                if (key == null) continue;
                foreach (var name in key.GetSubKeyNames())
                {
                    if (name.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase))
                    {
                        using var np = key.OpenSubKey(name);
                        if (np == null) continue;
                        foreach (var exe in np.GetSubKeyNames())
                        {
                            if (exe.Equals(_ownExe, StringComparison.OrdinalIgnoreCase)) continue;
                            using var k = np.OpenSubKey(exe);
                            if (IsActive(k)) apps.Add(PrettyExe(exe));
                        }
                    }
                    else
                    {
                        using var k = key.OpenSubKey(name);
                        if (IsActive(k)) apps.Add(ToastParser.PrettyAppName(name));
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Gagal membaca status " + capability, ex);
            }
        }
        return apps.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsActive(RegistryKey? k)
    {
        if (k == null) return false;
        var start = k.GetValue("LastUsedTimeStart");
        var stop = k.GetValue("LastUsedTimeStop");
        long s = start is long l1 ? l1 : 0, e = stop is long l2 ? l2 : 0;
        return s > 0 && e == 0;
    }

    private static string PrettyExe(string encodedPath)
    {
        var path = encodedPath.Replace('#', '\\');
        var name = Path.GetFileNameWithoutExtension(path);
        return ToastParser.PrettyAppName(name);
    }

    private void Apply(List<string> mic, List<string> cam)
    {
        if (!IsRunning) return;
        MicInUse = mic.Count > 0;
        CamInUse = cam.Count > 0;
        MicApps = mic.Count > 0 ? string.Join(", ", mic) : L.T("Tidak dipakai");
        CamApps = cam.Count > 0 ? string.Join(", ", cam) : L.T("Tidak dipakai");

        if (cam.Count > 0)
            Activities.Show("privacy.cam", ActivityLevel.Ongoing, a =>
            {
                a.Source = Name;
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Camera;
                a.Title = L.T("Kamera aktif");
                a.Subtitle = string.Join(", ", cam);
                a.RightText = null;
                a.Accent = Palette.Green;
            });
        else Activities.Remove("privacy.cam");

        if (mic.Count > 0)
            Activities.Show("privacy.mic", ActivityLevel.Ongoing, a =>
            {
                a.Source = Name;
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Microphone;
                a.Title = L.T("Mikrofon aktif");
                a.Subtitle = string.Join(", ", mic);
                a.RightText = null;
                a.Accent = Palette.Orange;
            });
        else Activities.Remove("privacy.mic");
    }
}

// ============================================================================ Notifikasi aplikasi lain

public sealed class NotificationItem
{
    public string App { get; init; } = "";
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
    public DateTime Time { get; init; } = DateTime.Now;
    public string TimeText => Fmt.Time(Time, true);
}

/// <summary>
/// Mirrors toast notifications of other apps. Windows keeps them in
/// %LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db (SQLite); we read it with the
/// winsqlite3.dll that ships with Windows, read-only.
/// </summary>
public sealed class NotificationService : IslandService
{
    private IntPtr _db;
    private long _lastRowId = -1;
    private bool _copyMode;
    private DateTime _lastCopySourceTime;
    private bool _broken;
    private int _errors;
    private readonly string _dbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Notifications", "wpndatabase.db");
    private readonly string _copyPath = Path.Combine(Path.GetTempPath(), "DynamicIsland-wpn", "wpndatabase.db");
    private readonly Dictionary<string, DateTime> _recentKeys = new();

    public NotificationService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Notifikasi";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Notifications;

    public ObservableCollection<NotificationItem> Recent { get; } = new();

    private string _status = "";
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    protected override void OnStart()
    {
        _broken = false;
        _lastRowId = -1;
        _errors = 0;
        RunLoop(_ => { Poll(); return Task.CompletedTask; }, () => TimeSpan.FromSeconds(_copyMode ? 3 : 2), TimeSpan.FromSeconds(3));
    }

    protected override void OnStop()
    {
        Close();
        Activities.Remove("notification");
    }

    private void Close()
    {
        if (_db != IntPtr.Zero)
        {
            try { Sqlite.sqlite3_close_v2(_db); } catch { /* ignore */ }
            _db = IntPtr.Zero;
        }
    }

    private bool Open(string path, bool readOnly)
    {
        Close();
        int flags = readOnly ? Sqlite.SQLITE_OPEN_READONLY : Sqlite.SQLITE_OPEN_READWRITE;
        int rc = Sqlite.sqlite3_open_v2(Sqlite.Utf8z(path), out _db, flags, IntPtr.Zero);
        if (rc != Sqlite.SQLITE_OK)
        {
            Close();
            return false;
        }
        Sqlite.sqlite3_busy_timeout(_db, 400);
        return true;
    }

    private void Poll()
    {
        if (_broken) return;
        if (!File.Exists(_dbPath))
        {
            if (_errors++ == 0)
            {
                Log.Info("Database notifikasi Windows tidak ditemukan: " + _dbPath);
                Ui.Post(() => Status = L.T("Database notifikasi Windows tidak ditemukan."));
            }
            return;
        }

        try
        {
            if (_copyMode)
            {
                if (!RefreshCopy()) return;
            }
            else if (_db == IntPtr.Zero && !Open(_dbPath, readOnly: true))
            {
                SwitchToCopyMode("buka langsung gagal");
                return;
            }

            if (_lastRowId < 0)
            {
                _lastRowId = Scalar("SELECT IFNULL(MAX(rowid), 0) FROM Notification");
                Log.Info($"Notifikasi: siap (mode {(_copyMode ? "salinan" : "langsung")}), rowid awal {_lastRowId}");
                Ui.Post(() => Status = "");
                return;
            }

            var items = ReadNew();
            if (_copyMode) Close();
            _errors = 0;
            if (items.Count > 0) Ui.Post(() => Show(items));
        }
        catch (Exception ex)
        {
            _errors++;
            Close();
            if (_errors == 1) Log.Warn("Notifikasi: gagal membaca database", ex);
            if (!_copyMode && _errors >= 2) SwitchToCopyMode(ex.Message);
            else if (_errors >= 6)
            {
                _broken = true;
                Log.Warn("Notifikasi: fitur dinonaktifkan sementara karena database tidak bisa dibaca.");
                Ui.Post(() => Status = L.T("Notifikasi Windows tidak bisa dibaca di PC ini."));
            }
        }
    }

    private void SwitchToCopyMode(string reason)
    {
        Log.Info("Notifikasi: beralih ke mode salinan (" + reason + ")");
        _copyMode = true;
        _errors = 0;
        Close();
    }

    private bool RefreshCopy()
    {
        var wal = _dbPath + "-wal";
        var stamp = File.GetLastWriteTimeUtc(File.Exists(wal) ? wal : _dbPath);
        if (stamp == _lastCopySourceTime && _lastRowId >= 0) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(_copyPath)!);
        CopyShared(_dbPath, _copyPath);
        if (File.Exists(wal)) CopyShared(wal, _copyPath + "-wal");
        else if (File.Exists(_copyPath + "-wal")) File.Delete(_copyPath + "-wal");
        if (File.Exists(_copyPath + "-shm")) File.Delete(_copyPath + "-shm");
        _lastCopySourceTime = stamp;
        if (!Open(_copyPath, readOnly: false)) throw new IOException("Salinan database tidak bisa dibuka");
        return true;
    }

    private static void CopyShared(string from, string to)
    {
        using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var dst = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        src.CopyTo(dst);
    }

    private long Scalar(string sql)
    {
        int rc = Sqlite.sqlite3_prepare_v2(_db, Sqlite.Utf8z(sql), -1, out var stmt, IntPtr.Zero);
        if (rc != Sqlite.SQLITE_OK) throw new IOException("SQLite prepare gagal: " + Sqlite.ErrorMessage(_db));
        try
        {
            rc = Sqlite.sqlite3_step(stmt);
            if (rc == Sqlite.SQLITE_ROW) return Sqlite.sqlite3_column_int64(stmt, 0);
            if (rc == Sqlite.SQLITE_DONE) return 0;
            throw new IOException("SQLite step gagal: " + Sqlite.ErrorMessage(_db));
        }
        finally
        {
            Sqlite.sqlite3_finalize(stmt);
        }
    }

    private List<NotificationItem> ReadNew()
    {
        const string sql =
            "SELECT n.rowid, n.Payload, n.ArrivalTime, IFNULL(h.PrimaryId, '') " +
            "FROM Notification n LEFT JOIN NotificationHandler h ON h.RecordId = n.HandlerId " +
            "WHERE n.rowid > ?1 AND n.Type = 'toast' ORDER BY n.rowid ASC LIMIT 25";
        var list = new List<NotificationItem>();
        int rc = Sqlite.sqlite3_prepare_v2(_db, Sqlite.Utf8z(sql), -1, out var stmt, IntPtr.Zero);
        if (rc != Sqlite.SQLITE_OK) throw new IOException("SQLite prepare gagal: " + Sqlite.ErrorMessage(_db));
        try
        {
            Sqlite.sqlite3_bind_int64(stmt, 1, _lastRowId);
            var blocked = (Settings.NotificationBlockedApps ?? "")
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            while (true)
            {
                rc = Sqlite.sqlite3_step(stmt);
                if (rc == Sqlite.SQLITE_DONE) break;
                if (rc != Sqlite.SQLITE_ROW) throw new IOException("SQLite step gagal: " + Sqlite.ErrorMessage(_db));
                long rowId = Sqlite.sqlite3_column_int64(stmt, 0);
                _lastRowId = Math.Max(_lastRowId, rowId);
                var payload = ToastParser.DecodePayload(Sqlite.ColumnBlob(stmt, 1));
                long arrival = Sqlite.sqlite3_column_int64(stmt, 2);
                var appId = Sqlite.ColumnText(stmt, 3) ?? "";
                if (!ToastParser.TryParse(payload, out var title, out var body)) continue;
                DateTime when = DateTime.Now;
                try { if (arrival > 0) when = DateTime.FromFileTimeUtc(arrival).ToLocalTime(); } catch { /* ignore */ }
                if ((DateTime.Now - when).TotalMinutes > 10) continue; // stale row
                var app = ToastParser.PrettyAppName(appId);
                if (blocked.Contains(app) || blocked.Contains(appId)) continue;
                // Apps that update the same toast (progress, re-delivery) replace the row; show it once a minute at most.
                var key = appId + "\u0001" + title + "\u0001" + body;
                var now = DateTime.UtcNow;
                if (_recentKeys.TryGetValue(key, out var seen) && now - seen < TimeSpan.FromSeconds(60)) continue;
                _recentKeys[key] = now;
                if (_recentKeys.Count > 200)
                    foreach (var old in _recentKeys.Where(kv => now - kv.Value > TimeSpan.FromMinutes(5)).Select(kv => kv.Key).ToList())
                        _recentKeys.Remove(old);
                list.Add(new NotificationItem { App = app, Title = title, Body = body, Time = when });
            }
        }
        finally
        {
            Sqlite.sqlite3_finalize(stmt);
        }
        return list;
    }

    private void Show(List<NotificationItem> items)
    {
        if (!IsRunning) return;
        foreach (var n in items)
        {
            Recent.Insert(0, n);
        }
        while (Recent.Count > 20) Recent.RemoveAt(Recent.Count - 1);

        var latest = items[^1];
        bool hide = Settings.NotificationHideContent;
        Flash("notification", a =>
        {
            a.Kind = ActivityKind.Notification;
            a.Glyph = Glyphs.Notification;
            a.Image = null;
            a.Title = hide ? latest.App : $"{latest.App} • {latest.Title}";
            a.Subtitle = hide ? L.T("Notifikasi baru") : (string.IsNullOrWhiteSpace(latest.Body) ? latest.Title : latest.Body);
            a.RightText = items.Count > 1 ? $"+{items.Count - 1}" : null;
            a.Accent = Palette.Indigo;
            a.Clicked = () => Ctx.OpenPanel?.Invoke("home");
        }, Settings.NotificationSeconds);
    }
}
