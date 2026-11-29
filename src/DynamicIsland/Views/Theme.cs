using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using DynamicIsland.Core;
using DynamicIsland.Services;
using ThemeMode = DynamicIsland.Core.ThemeMode;

namespace DynamicIsland.Views;

/// <summary>
/// Applies the island theme: background, text/card brushes (picked for contrast with the background),
/// and the accent color. Brushes are swapped in Application.Resources and used via DynamicResource.
/// </summary>
public static class Theme
{
    public static readonly Color DarkBackground = Color.FromRgb(0x00, 0x00, 0x00);
    public static readonly Color LightBackground = Color.FromRgb(0xF4, 0xF4, 0xF6);
    public static readonly Color DefaultAccent = Color.FromRgb(0x0A, 0x84, 0xFF);

    /// <summary>Raised (UI thread) when Windows' dark/light mode or accent color changes.</summary>
    public static event Action? SystemThemeChanged;

    private static bool _hooked;

    /// <summary>True when the current island background is light (dark text is used).</summary>
    public static bool IsLight { get; private set; }

    public static Color Background { get; private set; } = DarkBackground;

    public static Color Accent { get; private set; } = DefaultAccent;

    public static void Apply(AppSettings st)
    {
        Hook();
        var res = Application.Current.Resources;

        bool dark = ResolveDark(st.Theme);
        var bg = ImageHelper.ParseColor(st.BackgroundColor, dark ? DarkBackground : LightBackground);
        if (string.IsNullOrWhiteSpace(st.BackgroundColor)) bg = dark ? DarkBackground : LightBackground;
        Background = bg;
        IsLight = Luminance(bg) > 0.5;

        // Foreground family: white on dark backgrounds, near-black on light ones.
        var fg = IsLight ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Colors.White;
        Set(res, "IslandText", fg, 0xFF);
        Set(res, "IslandSubtext", fg, IsLight ? (byte)0xB0 : (byte)0xA6);
        Set(res, "IslandFaint", fg, IsLight ? (byte)0x7A : (byte)0x66);
        Set(res, "IslandCard", fg, IsLight ? (byte)0x0F : (byte)0x17);
        Set(res, "IslandCardHover", fg, IsLight ? (byte)0x1C : (byte)0x24);
        Set(res, "IslandDivider", fg, IsLight ? (byte)0x1A : (byte)0x1F);
        Set(res, "IslandTrack", fg, IsLight ? (byte)0x1F : (byte)0x26);
        Set(res, "IslandThumb", fg, IsLight ? (byte)0x40 : (byte)0x40);
        Set(res, "IslandDropBg", fg, IsLight ? (byte)0x0A : (byte)0x0D);
        Set(res, "IslandBorder", IsLight ? Colors.Black : Colors.White, IsLight ? (byte)0x1A : (byte)0x00);
        res["IslandTooltipBg"] = Frozen(IsLight ? Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xF2, 0x20, 0x20, 0x22));

        res["StatusGreen"] = Frozen(Readable(Color.FromRgb(0x30, 0xD1, 0x58)));
        res["StatusOrange"] = Frozen(Readable(Color.FromRgb(0xFF, 0x9F, 0x0A)));
        res["StatusBlue"] = Frozen(Readable(Color.FromRgb(0x0A, 0x84, 0xFF)));

        Accent = st.UseWindowsAccent ? (WindowsAccent() ?? DefaultAccent) : ImageHelper.ParseColor(st.AccentColor, DefaultAccent);
        res["AccentBrush"] = Frozen(Readable(Accent));
        Palette.Accent = ToHex(Accent);
    }

    /// <summary>"System" follows the Windows app mode (Settings → Personalization → Colors).</summary>
    public static bool ResolveDark(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => false,
        ThemeMode.System => !WindowsUsesLightTheme(),
        _ => true,
    };

    public static bool WindowsUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch { return false; }
    }

    /// <summary>Windows accent color (DWM, stored as 0xAABBGGRR).</summary>
    public static Color? WindowsAccent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int v)
            {
                uint u = unchecked((uint)v);
                return Color.FromRgb((byte)(u & 0xFF), (byte)((u >> 8) & 0xFF), (byte)((u >> 16) & 0xFF));
            }
        }
        catch { /* not available */ }
        return null;
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>
    /// Makes a status/accent color readable on the current island background: on a light island,
    /// white and pale colors (volume bar, yellow, teal) are darkened; on a dark island, very dark
    /// custom colors are lightened. Aims for a contrast ratio of at least 3:1 (WCAG for graphics).
    /// </summary>
    public static Color Readable(Color c)
    {
        const double target = 3.0;
        var bg = Background;
        if (Contrast(c, bg) >= target) return c;
        var col = c;
        for (int i = 0; i < 12 && Contrast(col, bg) < target; i++)
        {
            col = IsLight
                ? Color.FromArgb(col.A, (byte)(col.R * 0.85), (byte)(col.G * 0.85), (byte)(col.B * 0.85))
                : Color.FromArgb(col.A, (byte)(col.R + (255 - col.R) * 0.2), (byte)(col.G + (255 - col.G) * 0.2), (byte)(col.B + (255 - col.B) * 0.2));
        }
        return col;
    }

    /// <summary>WCAG contrast ratio between two opaque colors (1..21).</summary>
    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Relative luminance (sRGB, 0..1).</summary>
    public static double Luminance(Color c)
    {
        static double Ch(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }

    private static void Set(ResourceDictionary res, string key, Color baseColor, byte alpha)
        => res[key] = Frozen(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                Ui.Post(() => SystemThemeChanged?.Invoke());
        };
    }
}
