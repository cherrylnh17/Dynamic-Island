using System;
using System.Globalization;

namespace DynamicIsland.Core;

/// <summary>Formatting helpers (Indonesian style: decimal comma).</summary>
public static class Fmt
{
    private static readonly CultureInfo Id = CreateCulture();

    private static readonly string[] Days = { "Min", "Sen", "Sel", "Rab", "Kam", "Jum", "Sab" };
    private static readonly string[] LongDays = { "Minggu", "Senin", "Selasa", "Rabu", "Kamis", "Jumat", "Sabtu" };
    private static readonly string[] Months = { "Jan", "Feb", "Mar", "Apr", "Mei", "Jun", "Jul", "Agu", "Sep", "Okt", "Nov", "Des" };

    private static CultureInfo CreateCulture()
    {
        try { return CultureInfo.GetCultureInfo("id-ID"); }
        catch { return CultureInfo.InvariantCulture; }
    }

    public static string Number(double value, int decimals = 1)
        => value.ToString("N" + decimals, Id);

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

    /// <summary>Human duration: "2j 05m", "12m", "45d".</summary>
    public static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}h {t.Hours}j";
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}j {t.Minutes:00}m";
        if (t.TotalMinutes >= 1) return $"{(int)t.TotalMinutes}m";
        return $"{Math.Max(0, (int)t.TotalSeconds)}d";
    }

    public static string Time(DateTime local, bool use24h)
        => use24h ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
                  : local.ToString("h:mm tt", CultureInfo.InvariantCulture);

    public static string ShortDate(DateTime local)
        => $"{Days[(int)local.DayOfWeek]}, {local.Day} {Months[local.Month - 1]}";

    public static string DayName(DateTime local) => LongDays[(int)local.DayOfWeek];

    public static string FriendlyWhen(DateTime local, DateTime now, bool use24h)
    {
        var time = Time(local, use24h);
        if (local.Date == now.Date) return "Hari ini " + time;
        if (local.Date == now.Date.AddDays(1)) return "Besok " + time;
        if ((local.Date - now.Date).TotalDays < 7) return DayName(local) + " " + time;
        return $"{local.Day} {Months[local.Month - 1]} {time}";
    }

    public static string Ago(DateTime local, DateTime now)
    {
        var d = now - local;
        if (d.TotalSeconds < 60) return "baru saja";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} mnt lalu";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} jam lalu";
        return $"{(int)d.TotalDays} hari lalu";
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
