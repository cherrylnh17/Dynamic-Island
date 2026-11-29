using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;
using DynamicIsland.Interop;

namespace DynamicIsland;

public static class Program
{
    private const string MutexName = @"Local\DevLohYa.DynamicIsland.Instance";
    private const string SignalName = @"Local\DevLohYa.DynamicIsland.Signal";

    [STAThread]
    public static int Main(string[] args)
    {
        // The manifest already asks for Per-Monitor V2; this is a fallback when the exe has no embedded manifest.
        try { Win32.SetProcessDpiAwarenessContext(Win32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); }
        catch { /* older Windows */ }

        // After an update the new exe is started by the old one: wait until the old process has exited
        // (it still owns the single-instance mutex for a moment).
        int waitPid = ArgValue(args, "--wait-pid") is { } pidText && int.TryParse(pidText, out var pid) ? pid : 0;
        if (waitPid > 0)
        {
            try
            {
                using var old = Process.GetProcessById(waitPid);
                old.WaitForExit(20000);
            }
            catch { /* already gone */ }
        }

        Mutex mutex;
        bool createdNew;
        int attempts = 0;
        while (true)
        {
            mutex = new Mutex(true, MutexName, out createdNew);
            if (createdNew || waitPid == 0 || ++attempts > 40) break;
            mutex.Dispose();
            Thread.Sleep(250);
        }
        using var instanceMutex = mutex;
        if (!createdNew)
        {
            // Already running: ask the first instance to show itself.
            try
            {
                using var existing = EventWaitHandle.OpenExisting(SignalName);
                existing.Set();
            }
            catch { /* ignore */ }
            return 0;
        }

        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
        var app = new App();
        app.InitializeComponent();

        var listener = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    signal.WaitOne();
                    app.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(app.OnSecondInstance));
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch
                {
                    Thread.Sleep(500);
                }
            }
        })
        { IsBackground = true, Name = "SingleInstanceListener" };
        listener.Start();

        return app.Run();
    }

    /// <summary>Value after a command-line switch, e.g. ArgValue(args, "--wait-pid").</summary>
    public static string? ArgValue(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }
}
