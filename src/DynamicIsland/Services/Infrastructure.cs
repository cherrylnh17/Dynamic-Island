using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

/// <summary>UI-thread helpers. Every service posts its results here.</summary>
public static class Ui
{
    private static Dispatcher? _dispatcher;

    public static Dispatcher Dispatcher => _dispatcher ?? throw new InvalidOperationException("Ui belum diinisialisasi");

    public static void Init(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public static bool IsUiThread => _dispatcher != null && _dispatcher.CheckAccess();

    /// <summary>Runs on the UI thread asynchronously. Exceptions are logged, never thrown.</summary>
    public static void Post(Action action)
    {
        var d = _dispatcher;
        if (d == null || d.HasShutdownStarted) return;
        d.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            try { action(); }
            catch (Exception ex) { Log.Error("Kesalahan di UI thread", ex); }
        }));
    }

    public static void Run(Action action)
    {
        if (IsUiThread)
        {
            try { action(); }
            catch (Exception ex) { Log.Error("Kesalahan di UI thread", ex); }
        }
        else Post(action);
    }
}

/// <summary>Short sound effects (respects the "PlaySounds" setting).</summary>
public static class Sounds
{
    public static Func<bool> Enabled { get; set; } = () => true;

    public static void Alert() => Play(SystemSounds.Exclamation);

    public static void Soft() => Play(SystemSounds.Asterisk);

    /// <summary>Alarm for timers and reminders.</summary>
    public static void Alarm()
    {
        if (!Enabled()) return;
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
            if (File.Exists(path))
            {
                var player = new SoundPlayer(path);
                player.Play();
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Gagal memutar suara alarm", ex);
        }
        Play(SystemSounds.Asterisk);
    }

    private static void Play(SystemSound sound)
    {
        if (!Enabled()) return;
        try { sound.Play(); } catch { /* ignore */ }
    }
}

/// <summary>
/// Hidden top-level window that receives broadcast messages (device changes, clipboard updates).
/// Message-only windows do not get broadcasts, so this is a normal (never shown) popup window.
/// </summary>
public sealed class MessageWindow : IDisposable
{
    private readonly HwndSource _source;
    private readonly List<Func<int, IntPtr, IntPtr, bool>> _handlers = new();

    public MessageWindow()
    {
        var p = new HwndSourceParameters("DynamicIsland.MessageWindow")
        {
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, not visible
            ExtendedWindowStyle = (int)Win32.WS_EX_TOOLWINDOW,
            ParentWindow = IntPtr.Zero,
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    public IntPtr Handle => _source.Handle;

    /// <summary>Handler gets (msg, wParam, lParam) and returns true when handled.</summary>
    public void Subscribe(Func<int, IntPtr, IntPtr, bool> handler) => _handlers.Add(handler);

    public void Unsubscribe(Func<int, IntPtr, IntPtr, bool> handler) => _handlers.Remove(handler);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_DEVICECHANGE || msg == Win32.WM_CLIPBOARDUPDATE)
        {
            foreach (var h in _handlers.ToArray())
            {
                try
                {
                    if (h(msg, wParam, lParam)) handled = true;
                }
                catch (Exception ex)
                {
                    Log.Error("Penanganan pesan jendela gagal", ex);
                }
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        try { _source.RemoveHook(WndProc); _source.Dispose(); } catch { /* ignore */ }
    }
}

/// <summary>Base class for features. Start/Stop are always called on the UI thread and never throw.</summary>
public abstract class IslandService : ObservableObject, IDisposable
{
    protected IslandService(IslandContext ctx) => Ctx = ctx;

    protected IslandContext Ctx { get; }
    protected ActivityManager Activities => Ctx.Activities;
    protected AppSettings Settings => Ctx.Settings.Current;

    public abstract string Name { get; }

    /// <summary>True when the feature's toggle is on.</summary>
    public abstract bool IsEnabledInSettings(FeatureToggles f);

    private bool _isRunning;
    public bool IsRunning { get => _isRunning; private set => SetProperty(ref _isRunning, value); }

    private CancellationTokenSource? _cts;
    protected CancellationToken StopToken => _cts?.Token ?? CancellationToken.None;

    public void Start()
    {
        if (IsRunning) return;
        try
        {
            _cts = new CancellationTokenSource();
            OnStart();
            IsRunning = true;
            Log.Info($"Fitur aktif: {Name}");
        }
        catch (Exception ex)
        {
            Log.Error($"Fitur {Name} gagal dijalankan", ex);
            try { _cts?.Cancel(); } catch { /* ignore */ }
        }
    }

    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { OnStop(); }
        catch (Exception ex) { Log.Error($"Fitur {Name} gagal dihentikan", ex); }
        _cts?.Dispose();
        _cts = null;
        Log.Info($"Fitur nonaktif: {Name}");
    }

    protected abstract void OnStart();

    protected virtual void OnStop() { }

    /// <summary>Called on the UI thread after the settings window saved.</summary>
    public virtual void OnSettingsChanged() { }

    /// <summary>Runs <paramref name="body"/> repeatedly on the thread pool until stopped.</summary>
    protected void RunLoop(Func<CancellationToken, Task> body, Func<TimeSpan> interval, TimeSpan? initialDelay = null)
    {
        var ct = StopToken;
        _ = Task.Run(async () =>
        {
            try
            {
                if (initialDelay.HasValue) await Task.Delay(initialDelay.Value, ct).ConfigureAwait(false);
                while (!ct.IsCancellationRequested)
                {
                    try { await body(ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                    catch (Exception ex) { Log.Error($"Loop {Name} error", ex); }
                    await Task.Delay(interval(), ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { /* stopped */ }
            catch (Exception ex) { Log.Error($"Loop {Name} berhenti", ex); }
        }, ct);
    }

    /// <summary>Shows a transient activity with the configured duration.</summary>
    protected void Flash(string id, Action<Activity> configure, double? seconds = null)
        => Activities.Show(id, ActivityLevel.Transient, a => { a.Source = Name; configure(a); },
            TimeSpan.FromSeconds(seconds ?? Settings.TransientSeconds));

    public void Dispose() => Stop();
}
