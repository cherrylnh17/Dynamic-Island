using System;
using System.IO;
using System.Reflection;

namespace DynamicIsland.Core;

public static class AppPaths
{
    public const string AppName = "DynamicIsland";

    private static string? _dataDir;

    /// <summary>%APPDATA%\DynamicIsland (outside the repo, so personal settings are never pushed).</summary>
    public static string DataDirectory
    {
        get
        {
            if (_dataDir != null) return _dataDir;
            var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(root)) root = Path.GetTempPath();
            _dataDir = Path.Combine(root, AppName);
            try { Directory.CreateDirectory(_dataDir); } catch { /* ignore */ }
            return _dataDir;
        }
    }

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string ClipboardFile => Path.Combine(DataDirectory, "clipboard.json");

    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, AppName + ".exe");

    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "1.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }
}
