using System;
using System.Collections.Generic;

namespace DynamicIsland.Core;

public enum FullscreenBehavior
{
    /// <summary>Sembunyikan pulau saat ada aplikasi layar penuh.</summary>
    Hide,
    /// <summary>Hanya tampilkan peringatan darurat.</summary>
    EmergencyOnly,
    /// <summary>Tetap tampil seperti biasa.</summary>
    Show,
}

public enum DndMode
{
    Off,
    EmergencyOnly,
    HideAll,
}

public enum IslandStyle
{
    /// <summary>Melayang dengan jarak dari tepi atas.</summary>
    Floating,
    /// <summary>Menempel di tepi atas (seperti notch).</summary>
    Notch,
}

public enum ThemeMode
{
    /// <summary>Pulau hitam klasik.</summary>
    Dark,
    /// <summary>Pulau terang.</summary>
    Light,
    /// <summary>Ikuti mode aplikasi Windows (gelap/terang).</summary>
    System,
}

public enum RepeatMode
{
    None,
    Daily,
    Weekdays,
    Weekly,
}

/// <summary>Feature on/off switches.</summary>
public sealed class FeatureToggles
{
    // Dasar
    public bool Battery { get; set; } = true;
    public bool Volume { get; set; } = true;
    public bool Brightness { get; set; } = true;
    public bool Bluetooth { get; set; } = true;
    public bool Wifi { get; set; } = true;
    public bool Usb { get; set; } = true;
    public bool LockKeys { get; set; } = true;
    // Media
    public bool Media { get; set; } = true;
    public bool Visualizer { get; set; } = true;
    // Produktivitas
    public bool Timer { get; set; } = true;
    public bool Reminders { get; set; } = true;
    public bool Clipboard { get; set; } = true;
    public bool FileTray { get; set; } = true;
    public bool Launcher { get; set; } = true;
    // Jaringan & server
    public bool Ping { get; set; } = true;
    public bool NetSpeed { get; set; } = true;
    public bool MikroTik { get; set; } = true;
    public bool Websites { get; set; } = true;
    // Sistem
    public bool SystemMonitor { get; set; } = true;
    public bool Temperature { get; set; } = true;
    public bool PrivacyIndicator { get; set; } = true;
    // Lanjutan
    public bool Notifications { get; set; } = true;
}

public sealed class PingTarget
{
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
}

public sealed class WebsiteTarget
{
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public bool CheckSsl { get; set; } = true;
}

public sealed class MikroTikRouter
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = "Router";
    public string Host { get; set; } = "192.168.88.1";
    public int Port { get; set; } = 8728;
    public bool UseSsl { get; set; }
    public bool AllowInvalidCertificate { get; set; } = true;
    public string Username { get; set; } = "admin";
    /// <summary>Password encrypted with Windows DPAPI (current user), base64.</summary>
    public string PasswordProtected { get; set; } = "";
    /// <summary>Interface to watch, e.g. ether1 (WAN). Empty = none.</summary>
    public string Interface { get; set; } = "ether1";
    /// <summary>Raise an alert when the interface is not running.</summary>
    public bool AlertInterfaceDown { get; set; } = true;
}

public sealed class Reminder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; } = true;
    public string Title { get; set; } = "";
    /// <summary>Local date+time of the first occurrence.</summary>
    public DateTime At { get; set; } = DateTime.Now.AddHours(1);
    public RepeatMode Repeat { get; set; } = RepeatMode.None;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? LastFired { get; set; }
    public DateTime? LeadNotifiedFor { get; set; }
}

public sealed class LauncherItem
{
    public string Name { get; set; } = "";
    /// <summary>Executable, document, folder, shortcut (.lnk) or URL.</summary>
    public string Path { get; set; } = "";
    public string Arguments { get; set; } = "";
}

public sealed class PomodoroSettings
{
    public int WorkMinutes { get; set; } = 25;
    public int ShortBreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;
    public int CyclesBeforeLongBreak { get; set; } = 4;
}

public sealed class AppSettings
{
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;
    public bool FirstRunDone { get; set; }

    // ---- Bahasa: "auto" (ikuti Windows), "id", "en", atau kode file bahasa lain
    public string Language { get; set; } = Loc.Auto;

    // ---- Umum
    public bool StartWithWindows { get; set; }
    public bool ExpandOnHover { get; set; } = true;
    public int HoverDelayMs { get; set; } = 350;
    public FullscreenBehavior Fullscreen { get; set; } = FullscreenBehavior.EmergencyOnly;
    public DndMode DoNotDisturb { get; set; } = DndMode.Off;
    public bool PlaySounds { get; set; } = true;
    public double TransientSeconds { get; set; } = 3;
    public bool Clock24h { get; set; } = true;
    public bool IdleShowDate { get; set; } = true;
    public bool IdleShowBattery { get; set; } = true;
    public bool IdleShowNetSpeed { get; set; }

    // ---- Tampilan
    public IslandStyle Style { get; set; } = IslandStyle.Floating;
    /// <summary>-1 = monitor utama.</summary>
    public int MonitorIndex { get; set; } = -1;
    public double TopMargin { get; set; } = 8;
    public double HorizontalOffset { get; set; }
    public double Scale { get; set; } = 1.0;
    public ThemeMode Theme { get; set; } = ThemeMode.Dark;
    /// <summary>Kosong = warna bawaan tema (hitam/terang). Diisi = warna latar sendiri.</summary>
    public string BackgroundColor { get; set; } = "";
    public double BackgroundOpacity { get; set; } = 1.0;
    public bool UseWindowsAccent { get; set; }
    public string AccentColor { get; set; } = Palette.Blue;

    // ---- Pembaruan (GitHub Releases)
    public bool CheckForUpdates { get; set; } = true;
    public bool IncludePrereleases { get; set; }
    /// <summary>Versi yang dipilih pengguna untuk dilewati ("Lewati versi ini").</summary>
    public string SkippedVersion { get; set; } = "";
    public DateTime? LastUpdateCheckUtc { get; set; }

    // ---- Fitur
    public FeatureToggles Features { get; set; } = new();

    // ---- Ambang batas
    public int BatteryLowPercent { get; set; } = 20;
    public int BatteryCriticalPercent { get; set; } = 10;
    public int TemperatureWarnC { get; set; } = 90;
    public int GpuTemperatureWarnC { get; set; } = 85;

    // ---- Jaringan
    public List<PingTarget> PingTargets { get; set; } = new();
    public int PingIntervalSeconds { get; set; } = 10;
    public int PingTimeoutMs { get; set; } = 1500;
    public int PingFailThreshold { get; set; } = 3;

    public List<WebsiteTarget> Websites { get; set; } = new();
    public int WebsiteIntervalSeconds { get; set; } = 60;
    public int WebsiteFailThreshold { get; set; } = 2;
    public int SslWarnDays { get; set; } = 14;

    public List<MikroTikRouter> Routers { get; set; } = new();
    public int RouterIntervalSeconds { get; set; } = 5;
    public int RouterCpuWarnPercent { get; set; } = 85;

    // ---- Produktivitas
    public List<Reminder> Reminders { get; set; } = new();
    public int ReminderLeadMinutes { get; set; } = 5;
    public List<LauncherItem> Launcher { get; set; } = new();
    public List<string> FileTray { get; set; } = new();
    public int ClipboardMaxItems { get; set; } = 30;
    public bool ClipboardPersist { get; set; }
    public PomodoroSettings Pomodoro { get; set; } = new();
    public int LastTimerMinutes { get; set; } = 5;

    // ---- Notifikasi
    public bool NotificationHideContent { get; set; }
    public double NotificationSeconds { get; set; } = 5;
    /// <summary>Nama aplikasi yang notifikasinya diabaikan (dipisah koma).</summary>
    public string NotificationBlockedApps { get; set; } = "";

    public static AppSettings CreateDefault()
    {
        var s = new AppSettings();
        s.PingTargets.Add(new PingTarget { Name = "DNS Google", Host = "8.8.8.8" });
        s.Websites.Add(new WebsiteTarget { Name = "Google", Url = "https://www.google.com" });
        s.Launcher.Add(new LauncherItem { Name = "File Explorer", Path = "explorer.exe" });
        s.Launcher.Add(new LauncherItem { Name = "Task Manager", Path = "taskmgr.exe" });
        s.Launcher.Add(new LauncherItem { Name = "Terminal", Path = "cmd.exe" });
        s.Launcher.Add(new LauncherItem { Name = L.T("Kalkulator"), Path = "calc.exe" });
        s.Launcher.Add(new LauncherItem { Name = L.T("Pengaturan"), Path = "ms-settings:" });
        return s;
    }
}
