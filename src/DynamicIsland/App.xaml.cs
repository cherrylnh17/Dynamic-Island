using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using DynamicIsland.Core;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

public partial class App : Application
{
    private SettingsStore _store = null!;
    private ActivityManager _activities = null!;
    private MessageWindow _messages = null!;
    private IslandContext _ctx = null!;
    private FeatureSet _features = null!;
    private IslandViewModel _vm = null!;
    private IslandWindow _island = null!;
    private UpdateService _updates = null!;
    private Forms.NotifyIcon? _tray;
    private Forms.ToolStripMenuItem? _hideItem, _dndOff, _dndEmergency, _dndHide, _updateItem;
    private SettingsWindow? _settingsWindow;
    private DateTime _settingsOpenedAt;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Log.Init();
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log.Error("Unhandled (fatal)", ex.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ex) => { Log.Warn("Unobserved task", ex.Exception); ex.SetObserved(); };

        Ui.Init(Dispatcher);
        _store = new SettingsStore();
        _store.Load();
        _store.Dispatch = a => Ui.Post(a);
        Loc.Instance.SetLanguage(_store.Current.Language);
        Log.Info($"Versi {AppPaths.Version}, bahasa {Loc.Instance.Code}");
        Sounds.Enabled = () => _store.Current.PlaySounds;

        _activities = new ActivityManager { DefaultTransientDuration = TimeSpan.FromSeconds(_store.Current.TransientSeconds) };
        _messages = new MessageWindow();
        _ctx = new IslandContext(_store, _activities, _messages) { OpenSettings = tab => Ui.Post(() => OpenSettings(tab)) };
        _features = new FeatureSet(_ctx);
        _features.Reminders.ShowAddDialog = () => Ui.Post(ShowReminderDialog);
        _vm = new IslandViewModel(_ctx, _features);

        _island = new IslandWindow(_ctx, _vm);
        _island.Show();
        Theme.SystemThemeChanged += () => _island.ApplyAppearance();
        Loc.Instance.LanguageChanged += OnLanguageChanged;

        _updates = new UpdateService(_ctx) { RequestExit = () => Ui.Post(ExitApp) };
        _updates.StatusChanged += UpdateTrayChecks;

        CreateTrayIcon();
        SyncServices();
        StartupRegistration.Apply(_store.Current.StartWithWindows);
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionEnding += (_, _) => Ui.Post(() => _store.Save());

        _updates.OnStartup(Program.ArgValue(Environment.GetCommandLineArgs(), "--updated-from"));
        _updates.Start();

        if (!_store.Current.FirstRunDone)
        {
            _store.Current.FirstRunDone = true;
            _store.SaveSoon();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                _activities.Show("welcome", ActivityLevel.Transient, a =>
                {
                    a.Source = "App";
                    a.Kind = ActivityKind.Generic;
                    a.Glyph = Core.Glyphs.Lightbulb;
                    a.Title = L.T("Dynamic Island aktif");
                    a.Subtitle = L.T("Arahkan kursor ke pulau • klik kanan untuk pengaturan");
                    a.Accent = Palette.Accent;
                }, TimeSpan.FromSeconds(7))));
        }
        Log.Info("Startup selesai");
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Kesalahan UI tidak tertangani", e.Exception);
        e.Handled = true; // keep the island alive; the error is in the log
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _ctx.NetworkGraceUntilUtc = DateTime.UtcNow.AddSeconds(45);
            Ui.Post(() => _island.Reposition());
        }
    }

    /// <summary>Starts/stops each feature according to its toggle.</summary>
    private void SyncServices()
    {
        var f = _store.Current.Features;
        foreach (var s in _ctx.Services)
        {
            bool want = s.IsEnabledInSettings(f);
            if (want && !s.IsRunning) s.Start();
            else if (!want && s.IsRunning) s.Stop();
            else if (want && s.IsRunning)
            {
                try { s.OnSettingsChanged(); }
                catch (Exception ex) { Log.Warn($"{s.Name}: gagal menerapkan pengaturan", ex); }
            }
        }
    }

    // ------------------------------------------------------------------ settings

    public void OpenSettings(string? tab)
    {
        if (_exiting) return;
        if (_settingsWindow != null)
        {
            if (tab != null) _settingsWindow.SelectTab(tab);
            _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }
        _settingsOpenedAt = DateTime.Now;
        _settingsWindow = new SettingsWindow(_store.Current, ApplyNewSettings, _updates, tab);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ApplyNewSettings(AppSettings incoming)
    {
        var cur = _store.Current;

        // Values owned by the running app (may have changed while the window was open).
        incoming.FileTray = cur.FileTray.ToList();
        incoming.LastTimerMinutes = cur.LastTimerMinutes;
        incoming.FirstRunDone = cur.FirstRunDone;
        incoming.LastUpdateCheckUtc = cur.LastUpdateCheckUtc;
        incoming.SkippedVersion = cur.SkippedVersion;
        foreach (var r in incoming.Reminders)
        {
            var c = cur.Reminders.FirstOrDefault(x => x.Id == r.Id);
            if (c != null && c.At == r.At && c.Repeat == r.Repeat)
            {
                r.LastFired = c.LastFired;
                r.LeadNotifiedFor = c.LeadNotifiedFor;
                r.CreatedAt = c.CreatedAt;
            }
        }
        foreach (var added in cur.Reminders.Where(c => c.CreatedAt > _settingsOpenedAt && incoming.Reminders.All(r => r.Id != c.Id)))
            incoming.Reminders.Add(added);

        bool languageChanged = !string.Equals(cur.Language, incoming.Language, StringComparison.OrdinalIgnoreCase);
        _store.Replace(incoming);
        if (languageChanged) Loc.Instance.SetLanguage(incoming.Language);
        _activities.DefaultTransientDuration = TimeSpan.FromSeconds(incoming.TransientSeconds);
        StartupRegistration.Apply(incoming.StartWithWindows);
        SyncServices();
        _island.ApplySettings();
        UpdateTrayChecks();
        Log.Info("Pengaturan diterapkan");
    }

    private void ShowReminderDialog()
    {
        if (_exiting) return;
        var dlg = new ReminderDialog();
        if (dlg.ShowDialog() == true)
            _features.Reminders.Add(dlg.ReminderTitle, dlg.ReminderAt, dlg.ReminderRepeat);
    }

    /// <summary>Called when the user starts the exe again while it is already running.</summary>
    public void OnSecondInstance()
    {
        if (_island.UserHidden) _island.SetUserHidden(false);
        OpenSettings("general");
    }

    // ------------------------------------------------------------------ tray icon

    private void CreateTrayIcon()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DynamicIsland.island.ico");
            var icon = stream != null ? new System.Drawing.Icon(stream) : System.Drawing.SystemIcons.Application;
            _tray = new Forms.NotifyIcon
            {
                Icon = icon,
                Text = "Dynamic Island",
                ContextMenuStrip = BuildTrayMenu(),
                Visible = true,
            };
            _tray.MouseClick += (_, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left) Ui.Post(() => _island.OpenPanel("home", force: true));
            };
            _tray.DoubleClick += (_, _) => Ui.Post(() => OpenSettings("general"));
            UpdateTrayChecks();
        }
        catch (Exception ex)
        {
            Log.Error("Ikon tray gagal dibuat", ex);
        }
    }

    private Forms.ContextMenuStrip BuildTrayMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(L.T("Buka panel"), null, (_, _) => Ui.Post(() => _island.OpenPanel("home", force: true)));
        menu.Items.Add(L.T("Pengaturan…"), null, (_, _) => Ui.Post(() => OpenSettings("general")));
        menu.Items.Add(new Forms.ToolStripSeparator());
        _hideItem = new Forms.ToolStripMenuItem(L.T("Sembunyikan pulau"), null, (_, _) => Ui.Post(() =>
        {
            _island.SetUserHidden(!_island.UserHidden);
            UpdateTrayChecks();
        }));
        menu.Items.Add(_hideItem);
        var dnd = new Forms.ToolStripMenuItem(L.T("Jangan ganggu"));
        _dndOff = new Forms.ToolStripMenuItem(L.T("Mati"), null, (_, _) => SetDnd(DndMode.Off));
        _dndEmergency = new Forms.ToolStripMenuItem(L.T("Hanya darurat"), null, (_, _) => SetDnd(DndMode.EmergencyOnly));
        _dndHide = new Forms.ToolStripMenuItem(L.T("Sembunyikan semua"), null, (_, _) => SetDnd(DndMode.HideAll));
        dnd.DropDownItems.AddRange(new Forms.ToolStripItem[] { _dndOff, _dndEmergency, _dndHide });
        menu.Items.Add(dnd);
        menu.Items.Add(new Forms.ToolStripSeparator());
        _updateItem = new Forms.ToolStripMenuItem(L.T("Periksa pembaruan"), null, (_, _) => Ui.Post(() =>
        {
            if (_updates.HasUpdate) OpenSettings("about");
            else _ = _updates.CheckAsync(manual: true);
        }));
        menu.Items.Add(_updateItem);
        menu.Items.Add(L.T("Folder data & log"), null, (_, _) => Shell.Open(AppPaths.DataDirectory));
        menu.Items.Add(L.T("Keluar"), null, (_, _) => Ui.Post(ExitApp));
        return menu;
    }

    private void OnLanguageChanged()
    {
        if (_tray != null)
        {
            var old = _tray.ContextMenuStrip;
            _tray.ContextMenuStrip = BuildTrayMenu();
            old?.Dispose();
            UpdateTrayChecks();
        }
        // Lists in the settings window (combo boxes) are built once: reopen it on the same tab.
        if (_settingsWindow != null)
        {
            var tab = _settingsWindow.CurrentTab;
            Ui.Post(() =>
            {
                if (_settingsWindow == null) return;
                var w = _settingsWindow;
                _settingsWindow = null;
                w.Close();
                OpenSettings(tab);
            });
        }
        _island.Refresh(force: true);
    }

    private void SetDnd(DndMode mode)
    {
        Ui.Post(() =>
        {
            _store.Current.DoNotDisturb = mode;
            _store.SaveSoon();
            _island.Refresh(force: true);
            UpdateTrayChecks();
        });
    }

    private void UpdateTrayChecks()
    {
        if (_hideItem == null) return;
        _hideItem.Text = _island.UserHidden ? L.T("Tampilkan pulau") : L.T("Sembunyikan pulau");
        if (_updateItem != null)
        {
            _updateItem.Text = _updates.HasUpdate ? L.F("Perbarui ke versi {0}…", _updates.AvailableVersion) : L.T("Periksa pembaruan");
            _updateItem.Enabled = !_updates.IsBusy;
        }
        var d = _store.Current.DoNotDisturb;
        if (_dndOff != null) _dndOff.Checked = d == DndMode.Off;
        if (_dndEmergency != null) _dndEmergency.Checked = d == DndMode.EmergencyOnly;
        if (_dndHide != null) _dndHide.Checked = d == DndMode.HideAll;
    }

    // ------------------------------------------------------------------ exit

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        Log.Info("Keluar");
        try { _updates.Stop(); } catch { /* ignore */ }
        try { _settingsWindow?.Close(); } catch { /* ignore */ }
        foreach (var s in _ctx.Services) s.Stop();
        _store.Save();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _island.CloseForExit();
        _messages.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_exiting)
        {
            try
            {
                foreach (var s in _ctx.Services) s.Stop();
                _store.Save();
                if (_tray != null) _tray.Visible = false;
            }
            catch { /* ignore */ }
        }
        base.OnExit(e);
    }
}

/// <summary>"Jalankan saat Windows menyala" (HKCU Run key, no admin needed).</summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DynamicIsland";

    public static void Apply(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (key == null) return;
            if (enable)
            {
                var value = $"\"{AppPaths.ExecutablePath}\" --startup";
                if (!string.Equals(key.GetValue(ValueName) as string, value, StringComparison.OrdinalIgnoreCase))
                    key.SetValue(ValueName, value);
            }
            else if (key.GetValue(ValueName) != null)
            {
                key.DeleteValue(ValueName, false);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Gagal mengatur autostart", ex);
        }
    }
}
