using System;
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

        using var mutex = new Mutex(true, MutexName, out bool createdNew);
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
}
