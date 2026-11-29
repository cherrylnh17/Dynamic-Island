using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace DynamicIsland.Core;

/// <summary>Loads/saves <see cref="AppSettings"/> as JSON in %APPDATA%\DynamicIsland.</summary>
public sealed class SettingsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private Timer? _saveTimer;
    private readonly object _gate = new();

    public SettingsStore(string? path = null)
    {
        _path = path ?? AppPaths.SettingsFile;
        Current = new AppSettings();
    }

    public AppSettings Current { get; private set; }

    /// <summary>True when no settings file existed (first run).</summary>
    public bool IsNew { get; private set; }

    /// <summary>Raised (on the caller's thread) after <see cref="Replace"/>.</summary>
    public event Action? Changed;

    /// <summary>Used by <see cref="SaveSoon"/> to run the save on the UI thread (avoids racing list edits).</summary>
    public Action<Action>? Dispatch { get; set; }

    public void Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = File.ReadAllText(_path);
                Current = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? AppSettings.CreateDefault();
                Normalize(Current);
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Gagal membaca settings.json, memakai pengaturan bawaan", ex);
            try { File.Copy(_path, _path + ".rusak-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); } catch { /* ignore */ }
        }
        IsNew = true;
        Current = AppSettings.CreateDefault();
        Save();
    }

    /// <summary>Fixes out-of-range values from hand-edited files.</summary>
    public static void Normalize(AppSettings s)
    {
        s.Features ??= new FeatureToggles();
        s.Pomodoro ??= new PomodoroSettings();
        s.PingTargets ??= new();
        s.Websites ??= new();
        s.Routers ??= new();
        s.Reminders ??= new();
        s.Launcher ??= new();
        s.FileTray ??= new();
        if (s.Version < 2)
        {
            // v1 always stored black; in v2 empty means "theme default" so the light theme works.
            if (string.Equals(s.BackgroundColor?.Trim(), "#000000", StringComparison.OrdinalIgnoreCase)) s.BackgroundColor = "";
            s.Version = AppSettings.CurrentVersion;
        }
        s.BackgroundColor = s.BackgroundColor?.Trim() ?? "";
        s.Language = string.IsNullOrWhiteSpace(s.Language) ? Loc.Auto : s.Language.Trim();
        s.SkippedVersion ??= "";
        s.AccentColor = string.IsNullOrWhiteSpace(s.AccentColor) ? Palette.Blue : s.AccentColor;
        s.NotificationBlockedApps ??= "";
        s.Scale = Math.Clamp(s.Scale, 0.7, 1.6);
        s.TopMargin = Math.Clamp(s.TopMargin, 0, 40);
        s.HorizontalOffset = Math.Clamp(s.HorizontalOffset, -2000, 2000);
        s.BackgroundOpacity = Math.Clamp(s.BackgroundOpacity, 0.4, 1.0);
        s.TransientSeconds = Math.Clamp(s.TransientSeconds, 1, 15);
        s.NotificationSeconds = Math.Clamp(s.NotificationSeconds, 2, 20);
        s.HoverDelayMs = Math.Clamp(s.HoverDelayMs, 0, 2000);
        s.BatteryLowPercent = Math.Clamp(s.BatteryLowPercent, 5, 50);
        s.BatteryCriticalPercent = Math.Clamp(s.BatteryCriticalPercent, 2, s.BatteryLowPercent);
        s.TemperatureWarnC = Math.Clamp(s.TemperatureWarnC, 50, 110);
        s.GpuTemperatureWarnC = Math.Clamp(s.GpuTemperatureWarnC, 50, 110);
        s.PingIntervalSeconds = Math.Clamp(s.PingIntervalSeconds, 2, 3600);
        s.PingTimeoutMs = Math.Clamp(s.PingTimeoutMs, 200, 10000);
        s.PingFailThreshold = Math.Clamp(s.PingFailThreshold, 1, 20);
        s.WebsiteIntervalSeconds = Math.Clamp(s.WebsiteIntervalSeconds, 10, 86400);
        s.WebsiteFailThreshold = Math.Clamp(s.WebsiteFailThreshold, 1, 20);
        s.SslWarnDays = Math.Clamp(s.SslWarnDays, 1, 120);
        s.RouterIntervalSeconds = Math.Clamp(s.RouterIntervalSeconds, 2, 600);
        s.RouterCpuWarnPercent = Math.Clamp(s.RouterCpuWarnPercent, 10, 100);
        s.ReminderLeadMinutes = Math.Clamp(s.ReminderLeadMinutes, 0, 240);
        s.ClipboardMaxItems = Math.Clamp(s.ClipboardMaxItems, 5, 200);
        s.LastTimerMinutes = Math.Clamp(s.LastTimerMinutes, 1, 600);
        s.Pomodoro.WorkMinutes = Math.Clamp(s.Pomodoro.WorkMinutes, 1, 180);
        s.Pomodoro.ShortBreakMinutes = Math.Clamp(s.Pomodoro.ShortBreakMinutes, 1, 60);
        s.Pomodoro.LongBreakMinutes = Math.Clamp(s.Pomodoro.LongBreakMinutes, 1, 120);
        s.Pomodoro.CyclesBeforeLongBreak = Math.Clamp(s.Pomodoro.CyclesBeforeLongBreak, 1, 12);
        foreach (var r in s.Routers)
        {
            r.Id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N") : r.Id;
            r.Port = r.Port is > 0 and < 65536 ? r.Port : (r.UseSsl ? 8729 : 8728);
            r.Name ??= "Router"; r.Host ??= ""; r.Username ??= ""; r.PasswordProtected ??= ""; r.Interface ??= "";
        }
        foreach (var r in s.Reminders)
        {
            r.Id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N") : r.Id;
            r.Title ??= "";
        }
        s.PingTargets.RemoveAll(p => p == null);
        s.Websites.RemoveAll(w => w == null);
        s.Launcher.RemoveAll(l => l == null || string.IsNullOrWhiteSpace(l.Path));
        s.FileTray.RemoveAll(string.IsNullOrWhiteSpace);
    }

    public static AppSettings Clone(AppSettings s)
    {
        var json = JsonSerializer.Serialize(s, JsonOptions);
        return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
    }

    /// <summary>Swaps in a new settings object (from the settings window) and saves.</summary>
    public void Replace(AppSettings settings)
    {
        Normalize(settings);
        Current = settings;
        Save();
        Changed?.Invoke();
    }

    public void Save()
    {
        lock (_gate)
        {
            try
            {
                var json = JsonSerializer.Serialize(Current, JsonOptions);
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, _path, true);
            }
            catch (Exception ex)
            {
                Log.Error("Gagal menyimpan pengaturan", ex);
            }
        }
    }

    /// <summary>Saves ~1.5 s later (coalesces bursts of small changes).</summary>
    public void SaveSoon()
    {
        lock (_gate)
        {
            _saveTimer ??= new Timer(_ =>
            {
                var d = Dispatch;
                if (d != null) d(Save); else Save();
            });
            _saveTimer.Change(1500, Timeout.Infinite);
        }
    }
}
