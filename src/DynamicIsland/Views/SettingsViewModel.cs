using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Forms = System.Windows.Forms;

namespace DynamicIsland.Views;

public sealed record Option<T>(T Value, string Label);

/// <summary>Editable copy of a reminder (date and time as separate fields).</summary>
public sealed class ReminderEdit : ObservableObject
{
    public ReminderEdit(Reminder source)
    {
        Source = source;
        _title = source.Title;
        _date = source.At.Date;
        _time = source.At.ToString("HH:mm", CultureInfo.InvariantCulture);
        _repeat = source.Repeat;
        _enabled = source.Enabled;
    }

    public Reminder Source { get; }

    private string _title;
    public string Title { get => _title; set { if (SetProperty(ref _title, value)) OnPropertyChanged(nameof(Summary)); } }

    private DateTime? _date;
    public DateTime? Date { get => _date; set { if (SetProperty(ref _date, value)) OnPropertyChanged(nameof(Summary)); } }

    private string _time;
    public string Time { get => _time; set { if (SetProperty(ref _time, value)) OnPropertyChanged(nameof(Summary)); } }

    private RepeatMode _repeat;
    public RepeatMode Repeat { get => _repeat; set { if (SetProperty(ref _repeat, value)) OnPropertyChanged(nameof(Summary)); } }

    private bool _enabled;
    public bool Enabled { get => _enabled; set { if (SetProperty(ref _enabled, value)) OnPropertyChanged(nameof(Summary)); } }

    public string Summary
    {
        get
        {
            var at = ComputeAt();
            var when = at.HasValue ? at.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) : L.T("waktu tidak valid");
            return $"{(Enabled ? "" : "[nonaktif] ")}{(string.IsNullOrWhiteSpace(Title) ? "(tanpa judul)" : Title)} — {when} • {ReminderSchedule.RepeatLabel(Repeat)}";
        }
    }

    public static bool TryParseTime(string? text, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim().Replace('.', ':');
        return TimeSpan.TryParseExact(t, new[] { @"h\:mm", @"hh\:mm", @"h\:m" }, CultureInfo.InvariantCulture, out time)
               && time >= TimeSpan.Zero && time < TimeSpan.FromDays(1);
    }

    public DateTime? ComputeAt()
    {
        if (!Date.HasValue || !TryParseTime(Time, out var t)) return null;
        return Date.Value.Date + t;
    }

    public Reminder ToReminder()
    {
        var at = ComputeAt() ?? Source.At;
        bool changed = at != Source.At || Repeat != Source.Repeat || Enabled && !Source.Enabled;
        return new Reminder
        {
            Id = Source.Id,
            Title = string.IsNullOrWhiteSpace(Title) ? L.T("Pengingat") : Title.Trim(),
            At = at,
            Repeat = Repeat,
            Enabled = Enabled,
            CreatedAt = changed ? DateTime.Now : Source.CreatedAt,
            LastFired = changed ? null : Source.LastFired,
            LeadNotifiedFor = changed ? null : Source.LeadNotifiedFor,
        };
    }
}

public sealed class SettingsViewModel : ObservableObject
{
    public SettingsViewModel(AppSettings current, UpdateService? updates = null)
    {
        S = SettingsStore.Clone(current);
        Updates = updates;
        LanguageOptions.Add(new Option<string>(Loc.Auto, L.F("Ikuti Windows ({0})", LanguageName(Loc.Instance.ResolveCode(Loc.Auto)))));
        foreach (var lang in Loc.Instance.Available)
            LanguageOptions.Add(new Option<string>(lang.Code, lang.Name));
        if (LanguageOptions.All(o => !string.Equals(o.Value, S.Language, StringComparison.OrdinalIgnoreCase))) S.Language = Loc.Auto;
        PingTargets = new ObservableCollection<PingTarget>(S.PingTargets);
        Websites = new ObservableCollection<WebsiteTarget>(S.Websites);
        Routers = new ObservableCollection<MikroTikRouter>(S.Routers);
        Reminders = new ObservableCollection<ReminderEdit>(S.Reminders.OrderBy(r => r.At).Select(r => new ReminderEdit(r)));
        Launcher = new ObservableCollection<LauncherItem>(S.Launcher);

        var screens = Forms.Screen.AllScreens;
        Monitors.Add(new Option<int>(-1, L.T("Monitor utama (otomatis)")));
        for (int i = 0; i < screens.Length; i++)
            Monitors.Add(new Option<int>(i, L.F("Monitor {0} — {1}×{2}", i + 1, screens[i].Bounds.Width, screens[i].Bounds.Height) + (screens[i].Primary ? L.T(" (utama)") : "")));
        if (S.MonitorIndex >= screens.Length) S.MonitorIndex = -1;

        AddPingCommand = new RelayCommand(() => PingTargets.Add(new PingTarget { Name = L.T("Perangkat baru"), Host = "192.168.1.1" }));
        RemovePingCommand = new RelayCommand(p => { if (p is PingTarget t) PingTargets.Remove(t); });
        AddWebsiteCommand = new RelayCommand(() => Websites.Add(new WebsiteTarget { Name = L.T("Situs baru"), Url = "https://" }));
        RemoveWebsiteCommand = new RelayCommand(p => { if (p is WebsiteTarget t) Websites.Remove(t); });
        AddRouterCommand = new RelayCommand(() =>
        {
            var r = new MikroTikRouter { Name = L.F("Router {0}", Routers.Count + 1) };
            Routers.Add(r);
            SelectedRouter = r;
        });
        RemoveRouterCommand = new RelayCommand(() =>
        {
            if (SelectedRouter == null) return;
            Routers.Remove(SelectedRouter);
            SelectedRouter = Routers.FirstOrDefault();
        });
        AddReminderCommand = new RelayCommand(() =>
        {
            var r = new ReminderEdit(new Reminder { Title = L.T("Pengingat baru"), At = DateTime.Today.AddDays(1).AddHours(8), CreatedAt = DateTime.Now });
            Reminders.Add(r);
            SelectedReminder = r;
        });
        RemoveReminderCommand = new RelayCommand(() =>
        {
            if (SelectedReminder == null) return;
            Reminders.Remove(SelectedReminder);
            SelectedReminder = Reminders.FirstOrDefault();
        });
        AddUrlCommand = new RelayCommand(() => Launcher.Add(new LauncherItem { Name = "Web", Path = "https://" }));
        RemoveLauncherCommand = new RelayCommand(p => { if (p is LauncherItem l) Launcher.Remove(l); });
        MoveLauncherUpCommand = new RelayCommand(p => Move(p as LauncherItem, -1));
        MoveLauncherDownCommand = new RelayCommand(p => Move(p as LauncherItem, +1));

        SelectedRouter = Routers.FirstOrDefault();
        SelectedReminder = Reminders.FirstOrDefault();
    }

    /// <summary>Working copy; written back to the store on save.</summary>
    public AppSettings S { get; }

    public ObservableCollection<PingTarget> PingTargets { get; }
    public ObservableCollection<WebsiteTarget> Websites { get; }
    public ObservableCollection<MikroTikRouter> Routers { get; }
    public ObservableCollection<ReminderEdit> Reminders { get; }
    public ObservableCollection<LauncherItem> Launcher { get; }

    public List<Option<int>> Monitors { get; } = new();

    public UpdateService? Updates { get; }

    public List<Option<string>> LanguageOptions { get; } = new();

    private static string LanguageName(string code)
        => Loc.Instance.Available.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase))?.Name ?? code;

    public List<Option<ThemeMode>> ThemeOptions { get; } = new()
    {
        new(ThemeMode.Dark, L.T("Gelap (pulau hitam klasik)")),
        new(ThemeMode.Light, L.T("Terang")),
        new(ThemeMode.System, L.T("Ikuti Windows (gelap/terang)")),
    };

    /// <summary>Off = background follows the theme (BackgroundColor empty).</summary>
    public bool CustomBackground
    {
        get => !string.IsNullOrWhiteSpace(S.BackgroundColor);
        set
        {
            if (value == CustomBackground) return;
            S.BackgroundColor = value ? (Theme.ResolveDark(S.Theme) ? "#1C1C1E" : "#FFFFFF") : "";
            OnPropertyChanged();
            OnPropertyChanged(nameof(S));
        }
    }

    public List<Option<FullscreenBehavior>> FullscreenOptions { get; } = new()
    {
        new(FullscreenBehavior.Hide, L.T("Sembunyikan pulau")),
        new(FullscreenBehavior.EmergencyOnly, L.T("Hanya tampilkan peringatan darurat")),
        new(FullscreenBehavior.Show, L.T("Tetap tampil")),
    };

    public List<Option<DndMode>> DndOptions { get; } = new()
    {
        new(DndMode.Off, L.T("Mati")),
        new(DndMode.EmergencyOnly, L.T("Hanya darurat")),
        new(DndMode.HideAll, L.T("Sembunyikan semua")),
    };

    public List<Option<IslandStyle>> StyleOptions { get; } = new()
    {
        new(IslandStyle.Floating, L.T("Melayang (pulau)")),
        new(IslandStyle.Notch, L.T("Menempel di tepi atas (notch)")),
    };

    /// <summary>New list on every call so the labels follow the current language.</summary>
    public static List<Option<RepeatMode>> RepeatChoices => new()
    {
        new(RepeatMode.None, L.T("Sekali")),
        new(RepeatMode.Daily, L.T("Setiap hari")),
        new(RepeatMode.Weekdays, L.T("Hari kerja (Sen–Jum)")),
        new(RepeatMode.Weekly, L.T("Setiap minggu")),
    };

    public List<Option<RepeatMode>> RepeatOptions => RepeatChoices;

    public List<string> BackgroundPresets { get; } = new() { "#000000", "#1C1C1E", "#0B1A33", "#1B102B", "#10241A", "#FFFFFF", "#F2EDE4", "#E6F0FF" };

    public List<string> AccentPresets { get; } = new()
    {
        Palette.Blue, Palette.Indigo, Palette.Purple, Palette.Pink, Palette.Red, Palette.Orange, Palette.Yellow, Palette.Green, Palette.Teal, "#8E8E93",
    };

    private MikroTikRouter? _selectedRouter;
    public MikroTikRouter? SelectedRouter
    {
        get => _selectedRouter;
        set { if (SetProperty(ref _selectedRouter, value)) OnPropertyChanged(nameof(HasSelectedRouter)); }
    }

    public bool HasSelectedRouter => SelectedRouter != null;

    private ReminderEdit? _selectedReminder;
    public ReminderEdit? SelectedReminder
    {
        get => _selectedReminder;
        set { if (SetProperty(ref _selectedReminder, value)) OnPropertyChanged(nameof(HasSelectedReminder)); }
    }

    public bool HasSelectedReminder => SelectedReminder != null;

    public RelayCommand AddPingCommand { get; }
    public RelayCommand RemovePingCommand { get; }
    public RelayCommand AddWebsiteCommand { get; }
    public RelayCommand RemoveWebsiteCommand { get; }
    public RelayCommand AddRouterCommand { get; }
    public RelayCommand RemoveRouterCommand { get; }
    public RelayCommand AddReminderCommand { get; }
    public RelayCommand RemoveReminderCommand { get; }
    public RelayCommand AddUrlCommand { get; }
    public RelayCommand RemoveLauncherCommand { get; }
    public RelayCommand MoveLauncherUpCommand { get; }
    public RelayCommand MoveLauncherDownCommand { get; }

    public string Version => AppPaths.Version;
    public string DataFolder => AppPaths.DataDirectory;

    private void Move(LauncherItem? item, int delta)
    {
        if (item == null) return;
        int i = Launcher.IndexOf(item);
        int j = i + delta;
        if (i < 0 || j < 0 || j >= Launcher.Count) return;
        Launcher.Move(i, j);
    }

    /// <summary>Validates and returns a list of problems (empty when OK).</summary>
    public List<string> Validate()
    {
        var problems = new List<string>();
        foreach (var r in Reminders.Where(r => r.ComputeAt() == null))
            problems.Add(L.F("Jam pengingat \"{0}\" tidak valid (pakai format HH:mm, misal 07:30).", r.Title));
        foreach (var w in Websites.Where(w => w.Enabled))
        {
            var url = (w.Url ?? "").Trim();
            if (!url.Contains("://")) url = "https://" + url;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
                problems.Add(L.F("Alamat situs \"{0}\" tidak valid: {1}", w.Name, w.Url));
        }
        foreach (var r in Routers.Where(r => r.Enabled && string.IsNullOrWhiteSpace(r.Host)))
            problems.Add(L.F("Router \"{0}\" belum diisi alamat IP/host.", r.Name));
        foreach (var c in new[] { S.BackgroundColor, S.AccentColor }.Where(c => !string.IsNullOrWhiteSpace(c) || c == S.AccentColor))
            if (!IsColor(c)) problems.Add(L.F("Warna \"{0}\" tidak valid (contoh: #000000).", c));
        return problems;
    }

    private static bool IsColor(string? hex)
    {
        try { return !string.IsNullOrWhiteSpace(hex) && System.Windows.Media.ColorConverter.ConvertFromString(hex.Trim()) is System.Windows.Media.Color; }
        catch { return false; }
    }

    public AppSettings BuildResult()
    {
        S.PingTargets = PingTargets.Where(p => !string.IsNullOrWhiteSpace(p.Host)).ToList();
        S.Websites = Websites.Where(w => !string.IsNullOrWhiteSpace(w.Url) && w.Url.Trim() != "https://").ToList();
        S.Routers = Routers.ToList();
        S.Reminders = Reminders.Select(r => r.ToReminder()).ToList();
        S.Launcher = Launcher.Where(l => !string.IsNullOrWhiteSpace(l.Path) && l.Path.Trim() != "https://").ToList();
        S.BackgroundColor = (S.BackgroundColor ?? "").Trim();
        S.AccentColor = S.AccentColor.Trim();
        return S;
    }
}
