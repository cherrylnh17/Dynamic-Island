using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace DynamicIsland.Core;

/// <summary>Tiny thread-safe file logger (one file per day, keeps 7 days).</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _dir;
    private static int _linesToday;
    private static int _day = -1;

    public static string Directory
    {
        get
        {
            if (_dir != null) return _dir;
            _dir = Path.Combine(AppPaths.DataDirectory, "logs");
            try { System.IO.Directory.CreateDirectory(_dir); } catch { /* ignore */ }
            return _dir;
        }
    }

    public static void Init()
    {
        try
        {
            foreach (var f in new DirectoryInfo(Directory).GetFiles("app-*.log")
                         .Where(f => f.LastWriteTime < DateTime.Now.AddDays(-7)))
                f.Delete();
        }
        catch { /* ignore */ }
        Info("==== Dynamic Island dimulai, versi " + AppPaths.Version + " ====");
    }

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [t{Thread.CurrentThread.ManagedThreadId}] {message}";
            if (ex != null) line += Environment.NewLine + "    " + ex;
            System.Diagnostics.Debug.WriteLine(line);
            lock (Gate)
            {
                // Hard cap per day to avoid filling the disk if something loops.
                if (_day != DateTime.Now.DayOfYear) { _day = DateTime.Now.DayOfYear; _linesToday = 0; }
                if (++_linesToday > 20000) return;
                File.AppendAllText(Path.Combine(Directory, $"app-{DateTime.Now:yyyyMMdd}.log"), line + Environment.NewLine);
            }
        }
        catch { /* logging must never throw */ }
    }
}
