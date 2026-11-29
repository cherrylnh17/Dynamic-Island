using System;
using System.IO;
using System.Linq;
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

    /// <summary>App version, e.g. "1.1.0" or "1.2.0-beta.1" (from the release tag at build time).</summary>
    public static string Version
    {
        get
        {
            var asm = Assembly.GetExecutingAssembly();
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plus = info.IndexOf('+');
                return plus > 0 ? info.Substring(0, plus) : info;
            }
            var v = asm.GetName().Version;
            return v == null ? "1.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    /// <summary>GitHub "owner/repo" checked for updates (set at build time, see DynamicIsland.csproj).</summary>
    public static string UpdateRepository =>
        Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value is { Length: > 0 } repo ? repo : "cherrylnh17/Dynamic-Island";

    /// <summary>%LOCALAPPDATA%\DynamicIsland\update (downloaded updates, not roamed).</summary>
    public static string UpdateDirectory
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(root)) root = Path.GetTempPath();
            return Path.Combine(root, AppName, "update");
        }
    }
}
