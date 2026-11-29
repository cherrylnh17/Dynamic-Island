using System;
using System.Globalization;

namespace DynamicIsland.Core;

/// <summary>Formatting helpers. Numbers and names follow the active language (see <see cref="Loc"/>).</summary>
public static class Fmt
{
    // Comma-separated lists are translation keys, so a language file can rename days and months.
    private static string[] Days => Split(L.T("Min,Sen,Sel,Rab,Kam,Jum,Sab"), 7);
    private static string[] LongDays => Split(L.T("Minggu,Senin,Selasa,Rabu,Kamis,Jumat,Sabtu"), 7);
    private static string[] Months => Split(L.T("Jan,Feb,Mar,Apr,Mei,Jun,Jul,Agu,Sep,Okt,Nov,Des"), 12);

    private static string[] Split(string list, int count)
    {
        var parts = list.Split(',');
        if (parts.Length == count) return parts;
        return count == 7 ? new[] { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" }
                          : new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
    }

    public static string Number(double value, int decimals = 1)
        => value.ToString("N" + decimals, L.Culture);

    public static string Bytes(double bytes)
    {
        if (bytes < 0) bytes = 0;
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int u = 0;
        while (bytes >= 1024 && u < units.Length - 1) { bytes /= 1024; u++; }
        return u == 0 ? $"{bytes:0} {units[u]}" : $"{Number(bytes, bytes >= 100 ? 0 : 1)} {units[u]}";
    }

    public static string Rate(double bytesPerSecond) => Bytes(bytesPerSecond) + "/s";

    public static string Bits(double bitsPerSecond)
    {
        if (bitsPerSecond < 0) bitsPerSecond = 0;
        string[] units = { "bps", "Kbps", "Mbps", "Gbps" };
        int u = 0;
        while (bitsPerSecond >= 1000 && u < units.Length - 1) { bitsPerSecond /= 1000; u++; }
        return u == 0 ? $"{bitsPerSecond:0} {units[u]}" : $"{Number(bitsPerSecond, bitsPerSecond >= 100 ? 0 : 1)} {units[u]}";
    }

    public static string Percent(double value01) => $"{Math.Round(Math.Clamp(value01, 0, 1) * 100):0}%";

    /// <summary>Countdown style: 4:05, 12:03, 1:02:03.</summary>
    public static string Clock(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>Human duration: "2j 05m", "12m", "45d" (Indonesian) / "2h 05m", "12m", "45s" (English).</summary>
    public static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalDays >= 1) return L.F("{0}h {1}j", (int)t.TotalDays, t.Hours);
        if (t.TotalHours >= 1) return L.F("{0}j {1:00}m", (int)t.TotalHours, t.Minutes);
        if (t.TotalMinutes >= 1) return L.F("{0}m", (int)t.TotalMinutes);
        return L.F("{0}d", Math.Max(0, (int)t.TotalSeconds));
    }

    public static string Time(DateTime local, bool use24h)
        => use24h ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
                  : local.ToString("h:mm tt", CultureInfo.InvariantCulture);

    public static string ShortDate(DateTime local)
        => L.F("{0}, {1} {2}", Days[(int)local.DayOfWeek], local.Day, Months[local.Month - 1]);

    public static string DayName(DateTime local) => LongDays[(int)local.DayOfWeek];

    public static string FriendlyWhen(DateTime local, DateTime now, bool use24h)
    {
        var time = Time(local, use24h);
        if (local.Date == now.Date) return L.T("Hari ini ") + time;
        if (local.Date == now.Date.AddDays(1)) return L.T("Besok ") + time;
        if ((local.Date - now.Date).TotalDays < 7) return DayName(local) + " " + time;
        return L.F("{0} {1} {2}", local.Day, Months[local.Month - 1], time);
    }

    public static string Ago(DateTime local, DateTime now)
    {
        var d = now - local;
        if (d.TotalSeconds < 60) return L.T("baru saja");
        if (d.TotalMinutes < 60) return L.F("{0} mnt lalu", (int)d.TotalMinutes);
        if (d.TotalHours < 24) return L.F("{0} jam lalu", (int)d.TotalHours);
        return L.P("{0} hari lalu", (int)d.TotalDays);
    }

    public static string OneLine(string? text, int max = 140)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var s = text.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        s = s.Trim();
        return s.Length > max ? s.Substring(0, max) + "…" : s;
    }
}
