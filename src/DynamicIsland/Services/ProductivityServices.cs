using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;
using Activity = DynamicIsland.Core.Activity;
using ActivityKind = DynamicIsland.Core.ActivityKind;

namespace DynamicIsland.Services;

// ============================================================================ Timer, stopwatch, Pomodoro

public enum PomodoroPhase { Idle, Focus, ShortBreak, LongBreak }

public sealed class TimerService : IslandService
{
    private DispatcherTimer? _tick;

    // countdown
    private DateTime? _countdownEndUtc;
    private TimeSpan _countdownRemaining;
    private TimeSpan _countdownTotal;

    // stopwatch
    private DateTime? _stopwatchStartUtc;
    private TimeSpan _stopwatchAccumulated;

    // pomodoro
    private DateTime? _pomodoroEndUtc;
    private TimeSpan _pomodoroTotal;
    private int _pomodoroCycle;

    public TimerService(IslandContext ctx) : base(ctx)
    {
        StartCountdownCommand = new RelayCommand(p =>
        {
            if (p != null && int.TryParse(p.ToString(), out int m)) StartCountdown(m);
            else StartCountdown(Settings.LastTimerMinutes);
        });
        AddMinuteCommand = new RelayCommand(() => AdjustCountdown(1));
        SubtractMinuteCommand = new RelayCommand(() => AdjustCountdown(-1));
        CountdownPauseCommand = new RelayCommand(ToggleCountdownPause);
        CountdownStopCommand = new RelayCommand(StopCountdown);
        StopwatchToggleCommand = new RelayCommand(ToggleStopwatch);
        StopwatchResetCommand = new RelayCommand(ResetStopwatch);
        PomodoroStartCommand = new RelayCommand(StartPomodoro);
        PomodoroSkipCommand = new RelayCommand(SkipPomodoroPhase);
        PomodoroStopCommand = new RelayCommand(StopPomodoro);
    }

    public override string Name => "Timer";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Timer;

    public RelayCommand StartCountdownCommand { get; }
    public RelayCommand AddMinuteCommand { get; }
    public RelayCommand SubtractMinuteCommand { get; }
    public RelayCommand CountdownPauseCommand { get; }
    public RelayCommand CountdownStopCommand { get; }
    public RelayCommand StopwatchToggleCommand { get; }
    public RelayCommand StopwatchResetCommand { get; }
    public RelayCommand PomodoroStartCommand { get; }
    public RelayCommand PomodoroSkipCommand { get; }
    public RelayCommand PomodoroStopCommand { get; }

    // ---- observable state for the panel
    private string _countdownText = "0:00";
    public string CountdownText { get => _countdownText; private set => SetProperty(ref _countdownText, value); }

    private bool _countdownActive;
    public bool CountdownActive { get => _countdownActive; private set => SetProperty(ref _countdownActive, value); }

    private bool _countdownPaused;
    public bool CountdownPaused { get => _countdownPaused; private set { if (SetProperty(ref _countdownPaused, value)) OnPropertyChanged(nameof(CountdownPauseGlyph)); } }

    public string CountdownPauseGlyph => CountdownPaused ? Glyphs.Play : Glyphs.Pause;

    private double _countdownProgress;
    public double CountdownProgress { get => _countdownProgress; private set => SetProperty(ref _countdownProgress, value); }

    private string _stopwatchText = "0:00";
    public string StopwatchText { get => _stopwatchText; private set => SetProperty(ref _stopwatchText, value); }

    private bool _stopwatchRunning;
    public bool StopwatchRunning { get => _stopwatchRunning; private set { if (SetProperty(ref _stopwatchRunning, value)) OnPropertyChanged(nameof(StopwatchGlyph)); } }

    public string StopwatchGlyph => StopwatchRunning ? Glyphs.Pause : Glyphs.Play;

    private string _pomodoroText = "25:00";
    public string PomodoroText { get => _pomodoroText; private set => SetProperty(ref _pomodoroText, value); }

    private string _pomodoroLabel = "Pomodoro";
    public string PomodoroLabel { get => _pomodoroLabel; private set => SetProperty(ref _pomodoroLabel, value); }

    private bool _pomodoroActive;
    public bool PomodoroActive { get => _pomodoroActive; private set => SetProperty(ref _pomodoroActive, value); }

    private PomodoroPhase _phase;
    public PomodoroPhase Phase { get => _phase; private set => SetProperty(ref _phase, value); }

    protected override void OnStart()
    {
        _tick = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += (_, _) => Tick();
        PomodoroText = Fmt.Clock(TimeSpan.FromMinutes(Settings.Pomodoro.WorkMinutes));
    }

    protected override void OnStop()
    {
        _tick?.Stop();
        _tick = null;
        StopCountdown();
        ResetStopwatch();
        StopPomodoro();
    }

    private void EnsureTicking()
    {
        if (_tick == null) return;
        bool any = _countdownEndUtc.HasValue || _stopwatchStartUtc.HasValue || _pomodoroEndUtc.HasValue;
        if (any && !_tick.IsEnabled) _tick.Start();
        else if (!any && _tick.IsEnabled) _tick.Stop();
    }

    // ---------------------------------------------------------------- countdown

    public void StartCountdown(int minutes)
    {
        if (!IsRunning) return;
        minutes = Math.Clamp(minutes, 1, 600);
        Settings.LastTimerMinutes = minutes;
        Ctx.Settings.SaveSoon();
        _countdownTotal = TimeSpan.FromMinutes(minutes);
        _countdownRemaining = _countdownTotal;
        _countdownEndUtc = DateTime.UtcNow + _countdownTotal;
        CountdownActive = true;
        CountdownPaused = false;
        Activities.Remove("timer.done");
        UpdateCountdown(DateTime.UtcNow);
        EnsureTicking();
    }

    private void AdjustCountdown(int minutes)
    {
        if (!CountdownActive) { StartCountdown(Math.Max(1, minutes)); return; }
        var delta = TimeSpan.FromMinutes(minutes);
        if (_countdownEndUtc.HasValue)
        {
            var remaining = _countdownEndUtc.Value - DateTime.UtcNow + delta;
            if (remaining < TimeSpan.FromSeconds(5)) remaining = TimeSpan.FromSeconds(5);
            _countdownEndUtc = DateTime.UtcNow + remaining;
        }
        else
        {
            _countdownRemaining += delta;
            if (_countdownRemaining < TimeSpan.FromSeconds(5)) _countdownRemaining = TimeSpan.FromSeconds(5);
        }
        _countdownTotal += delta;
        if (_countdownTotal < TimeSpan.FromMinutes(1)) _countdownTotal = TimeSpan.FromMinutes(1);
        UpdateCountdown(DateTime.UtcNow);
    }

    private void ToggleCountdownPause()
    {
        if (!CountdownActive) { StartCountdown(Settings.LastTimerMinutes); return; }
        if (_countdownEndUtc.HasValue)
        {
            _countdownRemaining = _countdownEndUtc.Value - DateTime.UtcNow;
            _countdownEndUtc = null;
            CountdownPaused = true;
        }
        else
        {
            _countdownEndUtc = DateTime.UtcNow + _countdownRemaining;
            CountdownPaused = false;
        }
        UpdateCountdown(DateTime.UtcNow);
        EnsureTicking();
    }

    public void StopCountdown()
    {
        _countdownEndUtc = null;
        CountdownActive = false;
        CountdownPaused = false;
        CountdownText = "0:00";
        CountdownProgress = 0;
        Activities.Remove("timer.countdown");
        EnsureTicking();
    }

    private void UpdateCountdown(DateTime now)
    {
        if (!CountdownActive) return;
        var remaining = _countdownEndUtc.HasValue ? _countdownEndUtc.Value - now : _countdownRemaining;
        if (remaining <= TimeSpan.Zero && _countdownEndUtc.HasValue)
        {
            FinishCountdown();
            return;
        }
        CountdownText = Fmt.Clock(remaining + TimeSpan.FromMilliseconds(999));
        CountdownProgress = _countdownTotal.Ticks > 0 ? 1 - remaining.TotalSeconds / _countdownTotal.TotalSeconds : 0;
        Activities.Show("timer.countdown", ActivityLevel.Ongoing, a =>
        {
            a.Source = Name;
            a.Kind = ActivityKind.Timer;
            a.Glyph = Glyphs.Timer;
            a.Title = CountdownPaused ? L.T("Timer dijeda") : "Timer";
            a.Subtitle = L.P("{0} menit", (int)_countdownTotal.TotalMinutes);
            a.RightText = CountdownText;
            a.Value = Math.Clamp(CountdownProgress, 0, 1);
            a.Accent = Palette.Orange;
            a.Clicked = () => Ctx.OpenPanel?.Invoke("timer");
        });
    }

    private void FinishCountdown()
    {
        int minutes = (int)Math.Round(_countdownTotal.TotalMinutes);
        StopCountdown();
        Sounds.Alarm();
        Activities.Show("timer.done", ActivityLevel.Emergency, a =>
        {
            a.Source = Name;
            a.Kind = ActivityKind.Generic;
            a.Glyph = Glyphs.Timer;
            a.Title = L.T("Timer selesai");
            a.Subtitle = L.P("{0} menit sudah habis", minutes);
            a.RightText = null;
            a.Accent = Palette.Orange;
            a.Dismissable = true;
            a.Clicked = () => Activities.Remove("timer.done");
        }, TimeSpan.FromSeconds(60), raise: true);
    }

    // ---------------------------------------------------------------- stopwatch

    private void ToggleStopwatch()
    {
        if (!IsRunning) return;
        if (_stopwatchStartUtc.HasValue)
        {
            _stopwatchAccumulated += DateTime.UtcNow - _stopwatchStartUtc.Value;
            _stopwatchStartUtc = null;
            StopwatchRunning = false;
        }
        else
        {
            _stopwatchStartUtc = DateTime.UtcNow;
            StopwatchRunning = true;
        }
        UpdateStopwatch(DateTime.UtcNow);
        EnsureTicking();
    }

    private void ResetStopwatch()
    {
        _stopwatchStartUtc = null;
        _stopwatchAccumulated = TimeSpan.Zero;
        StopwatchRunning = false;
        StopwatchText = "0:00";
        Activities.Remove("timer.stopwatch");
        EnsureTicking();
    }

    private void UpdateStopwatch(DateTime now)
    {
        var elapsed = _stopwatchAccumulated + (_stopwatchStartUtc.HasValue ? now - _stopwatchStartUtc.Value : TimeSpan.Zero);
        StopwatchText = Fmt.Clock(elapsed);
        if (!_stopwatchStartUtc.HasValue && elapsed == TimeSpan.Zero)
        {
            Activities.Remove("timer.stopwatch");
            return;
        }
        Activities.Show("timer.stopwatch", ActivityLevel.Ongoing, a =>
        {
            a.Source = Name;
            a.Kind = ActivityKind.Timer;
            a.Glyph = Glyphs.Stopwatch;
            a.Title = StopwatchRunning ? "Stopwatch" : L.T("Stopwatch dijeda");
            a.Subtitle = null;
            a.RightText = StopwatchText;
            a.Value = null;
            a.Accent = Palette.Yellow;
            a.Clicked = () => Ctx.OpenPanel?.Invoke("timer");
        });
    }

    // ---------------------------------------------------------------- pomodoro

    private void StartPomodoro()
    {
        if (!IsRunning) return;
        _pomodoroCycle = 1;
        BeginPhase(PomodoroPhase.Focus);
    }

    private void BeginPhase(PomodoroPhase phase)
    {
        var p = Settings.Pomodoro;
        Phase = phase;
        _pomodoroTotal = TimeSpan.FromMinutes(phase switch
        {
            PomodoroPhase.ShortBreak => p.ShortBreakMinutes,
            PomodoroPhase.LongBreak => p.LongBreakMinutes,
            _ => p.WorkMinutes,
        });
        _pomodoroEndUtc = DateTime.UtcNow + _pomodoroTotal;
        PomodoroActive = true;
        UpdatePomodoro(DateTime.UtcNow);
        EnsureTicking();
    }

    private void SkipPomodoroPhase()
    {
        if (!PomodoroActive) { StartPomodoro(); return; }
        AdvancePomodoro(silent: true);
    }

    private void StopPomodoro()
    {
        _pomodoroEndUtc = null;
        PomodoroActive = false;
        Phase = PomodoroPhase.Idle;
        PomodoroLabel = "Pomodoro";
        PomodoroText = Fmt.Clock(TimeSpan.FromMinutes(Settings.Pomodoro.WorkMinutes));
        Activities.Remove("timer.pomodoro");
        EnsureTicking();
    }

    private void AdvancePomodoro(bool silent)
    {
        var p = Settings.Pomodoro;
        PomodoroPhase next;
        if (Phase == PomodoroPhase.Focus)
        {
            next = _pomodoroCycle % Math.Max(1, p.CyclesBeforeLongBreak) == 0 ? PomodoroPhase.LongBreak : PomodoroPhase.ShortBreak;
        }
        else
        {
            next = PomodoroPhase.Focus;
            _pomodoroCycle++;
        }
        if (!silent)
        {
            Sounds.Alarm();
            Flash("timer.pomodoro.phase", a =>
            {
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Timer;
                a.Title = next == PomodoroPhase.Focus ? L.T("Kembali fokus") : L.T("Waktunya istirahat");
                a.Subtitle = next switch
                {
                    PomodoroPhase.LongBreak => L.P("Istirahat panjang {0} menit", p.LongBreakMinutes),
                    PomodoroPhase.ShortBreak => L.P("Istirahat {0} menit", p.ShortBreakMinutes),
                    _ => L.P("Sesi {0} • {1} menit", p.WorkMinutes, _pomodoroCycle, p.WorkMinutes),
                };
                a.RightText = null;
                a.Accent = next == PomodoroPhase.Focus ? Palette.Red : Palette.Green;
            }, 8);
        }
        BeginPhase(next);
    }

    private void UpdatePomodoro(DateTime now)
    {
        if (!PomodoroActive || !_pomodoroEndUtc.HasValue) return;
        var remaining = _pomodoroEndUtc.Value - now;
        if (remaining <= TimeSpan.Zero)
        {
            AdvancePomodoro(silent: false);
            return;
        }
        var p = Settings.Pomodoro;
        PomodoroText = Fmt.Clock(remaining + TimeSpan.FromMilliseconds(999));
        PomodoroLabel = Phase == PomodoroPhase.Focus
            ? L.F("Fokus {0}/{1}", (_pomodoroCycle - 1) % Math.Max(1, p.CyclesBeforeLongBreak) + 1, p.CyclesBeforeLongBreak)
            : Phase == PomodoroPhase.LongBreak ? L.T("Istirahat panjang") : L.T("Istirahat");
        double progress = 1 - remaining.TotalSeconds / Math.Max(1, _pomodoroTotal.TotalSeconds);
        Activities.Show("timer.pomodoro", ActivityLevel.Ongoing, a =>
        {
            a.Source = Name;
            a.Kind = ActivityKind.Timer;
            a.Glyph = Glyphs.Timer;
            a.Title = PomodoroLabel;
            a.Subtitle = "Pomodoro";
            a.RightText = PomodoroText;
            a.Value = Math.Clamp(progress, 0, 1);
            a.Accent = Phase == PomodoroPhase.Focus ? Palette.Red : Palette.Green;
            a.Clicked = () => Ctx.OpenPanel?.Invoke("timer");
        });
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        UpdateCountdown(now);
        if (_stopwatchStartUtc.HasValue) UpdateStopwatch(now);
        UpdatePomodoro(now);
    }
}

// ============================================================================ Pengingat & agenda

public sealed class AgendaItem
{
    public string Title { get; init; } = "";
    public string When { get; init; } = "";
    public string Repeat { get; init; } = "";
    public bool IsToday { get; init; }
}

public sealed class ReminderService : IslandService
{
    private DispatcherTimer? _timer;

    public ReminderService(IslandContext ctx) : base(ctx)
    {
        AddCommand = new RelayCommand(() => Ctx.OpenSettings?.Invoke("reminders"));
    }

    public override string Name => "Pengingat";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Reminders;

    public ObservableCollection<AgendaItem> Upcoming { get; } = new();

    public RelayCommand AddCommand { get; }

    /// <summary>Set by the app to open the quick "add reminder" dialog.</summary>
    public Action? ShowAddDialog { get; set; }

    private bool _hasUpcoming;
    public bool HasUpcoming { get => _hasUpcoming; private set => SetProperty(ref _hasUpcoming, value); }

    protected override void OnStart()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += (_, _) => Check();
        _timer.Start();
        Check();
    }

    protected override void OnStop()
    {
        _timer?.Stop();
        _timer = null;
        Upcoming.Clear();
        HasUpcoming = false;
    }

    public override void OnSettingsChanged() => Check();

    public void Add(string title, DateTime at, RepeatMode repeat)
    {
        Settings.Reminders.Add(new Reminder
        {
            Title = string.IsNullOrWhiteSpace(title) ? L.T("Pengingat") : title.Trim(),
            At = at,
            Repeat = repeat,
            CreatedAt = DateTime.Now,
        });
        Ctx.Settings.SaveSoon();
        Check();
        Flash("reminder.added", a =>
        {
            a.Kind = ActivityKind.Generic;
            a.Glyph = Glyphs.Calendar;
            a.Title = L.T("Pengingat disimpan");
            a.Subtitle = $"{title} • {Fmt.FriendlyWhen(at, DateTime.Now, Settings.Clock24h)}";
            a.RightText = null;
            a.Accent = Palette.Purple;
        });
    }

    private void Check()
    {
        if (!IsRunning && _timer == null) return;
        var now = DateTime.Now;
        var st = Settings;
        bool dirty = false;

        foreach (var r in st.Reminders.ToList())
        {
            var before = r.LastFired;
            var due = ReminderSchedule.TakeDue(r, now, TimeSpan.FromMinutes(15));
            if (r.LastFired != before) dirty = true;
            if (due.HasValue) Fire(r, due.Value);

            if (st.ReminderLeadMinutes > 0 && r.Enabled)
            {
                var next = ReminderSchedule.NextOccurrence(r, r.LastFired ?? r.CreatedAt.AddSeconds(-1));
                if (next.HasValue && next.Value > now && next.Value - now <= TimeSpan.FromMinutes(st.ReminderLeadMinutes)
                    && r.LeadNotifiedFor != next.Value && (next.Value - r.CreatedAt).TotalMinutes > st.ReminderLeadMinutes)
                {
                    r.LeadNotifiedFor = next.Value;
                    dirty = true;
                    int mins = Math.Max(1, (int)Math.Ceiling((next.Value - now).TotalMinutes));
                    Flash("reminder.lead." + r.Id, a =>
                    {
                        a.Kind = ActivityKind.Generic;
                        a.Glyph = Glyphs.Calendar;
                        a.Title = L.P("Dalam {0} menit", mins);
                        a.Subtitle = r.Title;
                        a.RightText = Fmt.Time(next.Value, st.Clock24h);
                        a.Accent = Palette.Purple;
                    }, 8);
                }
            }
        }

        // Clean up one-time reminders that are over a week old.
        int removed = st.Reminders.RemoveAll(r => r.Repeat == RepeatMode.None && r.At < now.AddDays(-7));
        if (removed > 0 || dirty) Ctx.Settings.SaveSoon();

        var items = ReminderSchedule.Upcoming(st.Reminders, now, TimeSpan.FromDays(7), 30)
            .Select(x => new AgendaItem
            {
                Title = x.Reminder.Title,
                When = Fmt.FriendlyWhen(x.When, now, st.Clock24h),
                Repeat = ReminderSchedule.RepeatLabel(x.Reminder.Repeat),
                IsToday = x.When.Date == now.Date,
            })
            .ToList();
        bool same = items.Count == Upcoming.Count && items.Zip(Upcoming).All(p => p.First.Title == p.Second.Title && p.First.When == p.Second.When);
        if (!same)
        {
            Upcoming.Clear();
            foreach (var i in items) Upcoming.Add(i);
        }
        HasUpcoming = Upcoming.Count > 0;
    }

    private void Fire(Reminder r, DateTime when)
    {
        Sounds.Alarm();
        Flash("reminder." + r.Id, a =>
        {
            a.Kind = ActivityKind.Generic;
            a.Glyph = Glyphs.Calendar;
            a.Title = r.Title;
            a.Subtitle = L.T("Pengingat • ") + Fmt.Time(when, Settings.Clock24h);
            a.RightText = null;
            a.Accent = Palette.Purple;
        }, 15);
    }
}

// ============================================================================ Riwayat clipboard

public enum ClipKind { Text, Image, Files }

public sealed class ClipItem : ObservableObject
{
    public ClipKind Kind { get; init; }
    public string Text { get; init; } = "";
    public string[] Files { get; init; } = Array.Empty<string>();
    public BitmapSource? Image { get; init; }
    public BitmapSource? Thumbnail { get; init; }
    public DateTime Time { get; set; } = DateTime.Now;

    private bool _pinned;
    public bool Pinned { get => _pinned; set { if (SetProperty(ref _pinned, value)) OnPropertyChanged(nameof(PinGlyph)); } }

    public string PinGlyph => Pinned ? Glyphs.Unpin : Glyphs.Pin;

    public string Preview => Kind switch
    {
        ClipKind.Image => L.T("Gambar"),
        ClipKind.Files => Files.Length == 1 ? Path.GetFileName(Files[0]) : L.P("{0} file", Files.Length),
        _ => Fmt.OneLine(Text, 160),
    };

    public string Glyph => Kind switch
    {
        ClipKind.Image => Glyphs.Photo,
        ClipKind.Files => Glyphs.Document,
        _ => Glyphs.Paste,
    };

    public bool HasThumbnail => Thumbnail != null;

    public string TimeText => Fmt.Ago(Time, DateTime.Now);

    public void RefreshTime() => OnPropertyChanged(nameof(TimeText));
}

public sealed class ClipboardService : IslandService
{
    private sealed class Persisted
    {
        public string Text { get; set; } = "";
        public bool Pinned { get; set; }
        public DateTime Time { get; set; }
    }

    private readonly Func<int, IntPtr, IntPtr, bool> _handler;
    private DispatcherTimer? _readDelay;
    private DateTime _ignoreUntilUtc;
    private bool _listening;

    public ClipboardService(IslandContext ctx) : base(ctx)
    {
        _handler = OnMessage;
        CopyCommand = new RelayCommand(p => { if (p is ClipItem i) CopyBack(i); });
        PinCommand = new RelayCommand(p => { if (p is ClipItem i) { i.Pinned = !i.Pinned; Persist(); } });
        DeleteCommand = new RelayCommand(p => { if (p is ClipItem i) { Items.Remove(i); Persist(); } });
        ClearCommand = new RelayCommand(() =>
        {
            foreach (var i in Items.Where(i => !i.Pinned).ToList()) Items.Remove(i);
            Persist();
        });
    }

    public override string Name => "Clipboard";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Clipboard;

    public ObservableCollection<ClipItem> Items { get; } = new();

    public RelayCommand CopyCommand { get; }
    public RelayCommand PinCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand ClearCommand { get; }

    protected override void OnStart()
    {
        Load();
        _listening = Win32.AddClipboardFormatListener(Ctx.Messages.Handle);
        if (!_listening) Log.Warn("AddClipboardFormatListener gagal: " + Marshal.GetLastWin32Error());
        Ctx.Messages.Subscribe(_handler);
        _readDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _readDelay.Tick += (_, _) => { _readDelay.Stop(); ReadClipboard(attempt: 0); };
    }

    protected override void OnStop()
    {
        Ctx.Messages.Unsubscribe(_handler);
        if (_listening) Win32.RemoveClipboardFormatListener(Ctx.Messages.Handle);
        _listening = false;
        _readDelay?.Stop();
        Persist();
        Items.Clear();
    }

    public override void OnSettingsChanged()
    {
        Trim();
        Persist();
    }

    public void RefreshTimes()
    {
        foreach (var i in Items) i.RefreshTime();
    }

    private bool OnMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg != Win32.WM_CLIPBOARDUPDATE || !IsRunning) return false;
        if (DateTime.UtcNow < _ignoreUntilUtc) return false;
        _readDelay?.Stop();
        _readDelay?.Start();
        return false;
    }

    private void ReadClipboard(int attempt)
    {
        try
        {
            var data = Clipboard.GetDataObject();
            if (data == null) return;
            if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore"))
                return;
            if (data.GetDataPresent("CanIncludeInClipboardHistory") && data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms)
            {
                var b = ms.ToArray();
                if (b.Length >= 4 && BitConverter.ToInt32(b, 0) == 0) return;
            }

            if (data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text))
            {
                var text = data.GetData(DataFormats.UnicodeText) as string ?? data.GetData(DataFormats.Text) as string;
                if (!string.IsNullOrWhiteSpace(text) && text.Length <= 200_000) AddText(text, DateTime.Now, false);
                return;
            }
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                Add(new ClipItem { Kind = ClipKind.Files, Files = files });
                return;
            }
            if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img != null)
                {
                    if (img.CanFreeze) img.Freeze();
                    Add(new ClipItem { Kind = ClipKind.Image, Image = img, Thumbnail = MakeThumb(img) });
                }
            }
        }
        catch (Exception ex) when (ex is COMException or ExternalException)
        {
            // Clipboard busy (another app holds it). Retry a few times.
            if (attempt < 4)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80 * (attempt + 1)) };
                t.Tick += (_, _) => { t.Stop(); ReadClipboard(attempt + 1); };
                t.Start();
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Gagal membaca clipboard", ex);
        }
    }

    private static BitmapSource? MakeThumb(BitmapSource img)
    {
        try
        {
            double scale = Math.Min(1.0, 72.0 / Math.Max(1, img.PixelHeight));
            var t = new TransformedBitmap(img, new ScaleTransform(scale, scale));
            var wb = new WriteableBitmap(t);
            wb.Freeze();
            return wb;
        }
        catch
        {
            return null;
        }
    }

    private void AddText(string text, DateTime time, bool pinned)
    {
        var existing = Items.FirstOrDefault(i => i.Kind == ClipKind.Text && i.Text == text);
        if (existing != null)
        {
            Items.Remove(existing);
            pinned |= existing.Pinned;
        }
        Add(new ClipItem { Kind = ClipKind.Text, Text = text, Time = time, Pinned = pinned });
    }

    private void Add(ClipItem item)
    {
        Items.Insert(0, item);
        Trim();
        Persist();
    }

    private void Trim()
    {
        // Keep at most 4 images (they are big) and the configured number of unpinned items.
        foreach (var old in Items.Where(i => i.Kind == ClipKind.Image).Skip(4).ToList()) Items.Remove(old);
        int max = Settings.ClipboardMaxItems;
        var unpinned = Items.Where(i => !i.Pinned).ToList();
        foreach (var old in unpinned.Skip(max)) Items.Remove(old);
    }

    private void CopyBack(ClipItem item)
    {
        _ignoreUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                switch (item.Kind)
                {
                    case ClipKind.Text:
                        Clipboard.SetText(item.Text);
                        break;
                    case ClipKind.Image when item.Image != null:
                        Clipboard.SetImage(item.Image);
                        break;
                    case ClipKind.Files:
                        var list = new System.Collections.Specialized.StringCollection();
                        list.AddRange(item.Files);
                        Clipboard.SetFileDropList(list);
                        break;
                }
                Items.Remove(item);
                item.Time = DateTime.Now;
                Items.Insert(0, item);
                item.RefreshTime();
                Persist();
                Flash("clipboard.copied", a =>
                {
                    a.Kind = ActivityKind.Generic;
                    a.Glyph = Glyphs.Copy;
                    a.Title = L.T("Disalin");
                    a.Subtitle = item.Preview;
                    a.RightText = null;
                    a.Accent = Palette.Green;
                }, 1.6);
                return;
            }
            catch (Exception ex) when (ex is COMException or ExternalException)
            {
                System.Threading.Thread.Sleep(40);
            }
            catch (Exception ex)
            {
                Log.Warn("Gagal menyalin ke clipboard", ex);
                return;
            }
        }
    }

    private void Load()
    {
        Items.Clear();
        if (!Settings.ClipboardPersist) return;
        try
        {
            if (!File.Exists(AppPaths.ClipboardFile)) return;
            var list = JsonSerializer.Deserialize<List<Persisted>>(File.ReadAllText(AppPaths.ClipboardFile)) ?? new();
            foreach (var p in list.Where(p => !string.IsNullOrEmpty(p.Text)))
                Items.Add(new ClipItem { Kind = ClipKind.Text, Text = p.Text, Pinned = p.Pinned, Time = p.Time });
        }
        catch (Exception ex)
        {
            Log.Warn("Gagal memuat riwayat clipboard", ex);
        }
    }

    private void Persist()
    {
        try
        {
            if (!Settings.ClipboardPersist)
            {
                if (File.Exists(AppPaths.ClipboardFile)) File.Delete(AppPaths.ClipboardFile);
                return;
            }
            var list = Items.Where(i => i.Kind == ClipKind.Text)
                .Select(i => new Persisted { Text = i.Text, Pinned = i.Pinned, Time = i.Time })
                .ToList();
            File.WriteAllText(AppPaths.ClipboardFile, JsonSerializer.Serialize(list));
        }
        catch (Exception ex)
        {
            Log.Warn("Gagal menyimpan riwayat clipboard", ex);
        }
    }
}

// ============================================================================ File tray

public sealed class TrayFile : ObservableObject
{
    public string Path { get; init; } = "";
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Path;
    public bool IsFolder => Directory.Exists(Path);
    public bool Exists => File.Exists(Path) || Directory.Exists(Path);

    private ImageSource? _icon;
    public ImageSource? Icon { get => _icon ??= ShellIcons.Get(Path); }

    public string Info
    {
        get
        {
            try
            {
                if (Directory.Exists(Path)) return L.T("Folder");
                if (File.Exists(Path)) return Fmt.Bytes(new FileInfo(Path).Length);
            }
            catch { /* ignore */ }
            return L.T("Tidak ditemukan");
        }
    }
}

public sealed class FileTrayService : IslandService
{
    public FileTrayService(IslandContext ctx) : base(ctx)
    {
        OpenCommand = new RelayCommand(p => { if (p is TrayFile f) Shell.Open(f.Path); });
        RevealCommand = new RelayCommand(p => { if (p is TrayFile f) Shell.Reveal(f.Path); });
        RemoveCommand = new RelayCommand(p => { if (p is TrayFile f) { Items.Remove(f); Save(); } });
        ClearCommand = new RelayCommand(() => { Items.Clear(); Save(); });
    }

    public override string Name => "File tray";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.FileTray;

    public ObservableCollection<TrayFile> Items { get; } = new();

    public RelayCommand OpenCommand { get; }
    public RelayCommand RevealCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand ClearCommand { get; }

    protected override void OnStart()
    {
        Items.Clear();
        foreach (var p in Settings.FileTray.Distinct(StringComparer.OrdinalIgnoreCase))
            Items.Add(new TrayFile { Path = p });
    }

    protected override void OnStop() => Items.Clear();

    public void AddPaths(IEnumerable<string> paths)
    {
        if (!IsRunning) return;
        int added = 0;
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p) || !(File.Exists(p) || Directory.Exists(p))) continue;
            var existing = Items.FirstOrDefault(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase));
            if (existing != null) Items.Remove(existing);
            Items.Insert(0, new TrayFile { Path = p });
            added++;
        }
        while (Items.Count > 100) Items.RemoveAt(Items.Count - 1);
        if (added > 0)
        {
            Save();
            Flash("tray.added", a =>
            {
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Folder;
                a.Title = L.T("Masuk file tray");
                a.Subtitle = added == 1 ? Items[0].Name : L.P("{0} item", added);
                a.RightText = null;
                a.Accent = Palette.Teal;
            }, 2);
        }
    }

    private void Save()
    {
        Settings.FileTray = Items.Select(i => i.Path).ToList();
        Ctx.Settings.SaveSoon();
    }
}

// ============================================================================ Peluncur aplikasi

public sealed class LauncherEntry
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public string Arguments { get; init; } = "";
    public ImageSource? Icon { get; init; }
    public string Glyph { get; init; } = Glyphs.Apps;
    public bool HasIcon => Icon != null;
}

public sealed class LauncherService : IslandService
{
    public LauncherService(IslandContext ctx) : base(ctx)
    {
        LaunchCommand = new RelayCommand(p => { if (p is LauncherEntry e) Launch(e); });
        ManageCommand = new RelayCommand(() => Ctx.OpenSettings?.Invoke("apps"));
    }

    public override string Name => "Peluncur";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Launcher;

    public ObservableCollection<LauncherEntry> Items { get; } = new();

    public RelayCommand LaunchCommand { get; }
    public RelayCommand ManageCommand { get; }

    protected override void OnStart() => Reload();

    protected override void OnStop() => Items.Clear();

    public override void OnSettingsChanged() => Reload();

    private void Reload()
    {
        Items.Clear();
        foreach (var l in Settings.Launcher)
        {
            bool isUri = Shell.IsUri(l.Path);
            Items.Add(new LauncherEntry
            {
                Name = string.IsNullOrWhiteSpace(l.Name) ? System.IO.Path.GetFileNameWithoutExtension(l.Path) : l.Name,
                Path = l.Path,
                Arguments = l.Arguments ?? "",
                Icon = isUri ? null : ShellIcons.Get(Shell.Resolve(l.Path)),
                Glyph = l.Path.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ? Glyphs.Settings : isUri ? Glyphs.Globe : Glyphs.Apps,
            });
        }
    }

    public void AddPaths(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            if (Settings.Launcher.Any(l => string.Equals(l.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
            Settings.Launcher.Add(new LauncherItem { Name = System.IO.Path.GetFileNameWithoutExtension(p), Path = p });
            added++;
        }
        if (added == 0) return;
        Ctx.Settings.SaveSoon();
        Reload();
    }

    private void Launch(LauncherEntry e)
    {
        if (Shell.Start(e.Path, e.Arguments))
        {
            Flash("launcher", a =>
            {
                a.Kind = ActivityKind.Generic;
                a.Glyph = Glyphs.Apps;
                a.Image = e.Icon;
                a.Title = L.T("Membuka");
                a.Subtitle = e.Name;
                a.RightText = null;
                a.Accent = Palette.Accent;
            }, 1.5);
        }
    }
}

// ============================================================================ Shell helpers

public static class Shell
{
    public static bool IsUri(string path)
        => path.Contains("://", StringComparison.Ordinal)
           || (path.EndsWith(':') && !path.Contains('\\'))
           || path.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)
           || path.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);

    /// <summary>"cmd.exe" → C:\Windows\System32\cmd.exe (for icons).</summary>
    public static string Resolve(string path)
    {
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(path);
            if (System.IO.Path.IsPathRooted(expanded)) return expanded;
            foreach (var dir in new[] { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) })
            {
                var candidate = System.IO.Path.Combine(dir, expanded);
                if (File.Exists(candidate)) return candidate;
            }
            return expanded;
        }
        catch
        {
            return path;
        }
    }

    public static bool Start(string path, string? args = null)
    {
        try
        {
            var psi = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(path)) { UseShellExecute = true };
            if (!string.IsNullOrWhiteSpace(args)) psi.Arguments = args;
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Gagal membuka " + path, ex);
            return false;
        }
    }

    public static void Open(string path) => Start(path);

    public static void Reveal(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Gagal membuka lokasi file", ex); }
    }
}

public static class ShellIcons
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Get(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (Cache.TryGetValue(path, out var cached)) return cached;
        ImageSource? result = null;
        try
        {
            var info = new Win32.SHFILEINFO { szDisplayName = "", szTypeName = "" };
            bool exists = File.Exists(path) || Directory.Exists(path);
            uint flags = Win32.SHGFI_ICON | Win32.SHGFI_LARGEICON | (exists ? 0 : Win32.SHGFI_USEFILEATTRIBUTES);
            var r = Win32.SHGetFileInfoW(path, 0x80 /* FILE_ATTRIBUTE_NORMAL */, ref info, (uint)Marshal.SizeOf<Win32.SHFILEINFO>(), flags);
            if (r != IntPtr.Zero && info.hIcon != IntPtr.Zero)
            {
                try
                {
                    var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    result = src;
                }
                finally
                {
                    Win32.DestroyIcon(info.hIcon);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Gagal mengambil ikon " + path, ex);
        }
        if (Cache.Count > 500) Cache.Clear();
        Cache[path] = result;
        return result;
    }
}
