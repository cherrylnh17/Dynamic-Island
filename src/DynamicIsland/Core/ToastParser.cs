using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace DynamicIsland.Core;

/// <summary>Turns Windows toast XML payloads and app ids into readable text.</summary>
public static class ToastParser
{
    public static bool TryParse(string xml, out string title, out string body)
    {
        title = body = "";
        if (string.IsNullOrWhiteSpace(xml)) return false;
        try
        {
            var doc = XDocument.Parse(xml.Trim('\0', '\uFEFF', ' ', '\r', '\n'));
            var root = doc.Root;
            if (root == null || !root.Name.LocalName.Equals("toast", StringComparison.OrdinalIgnoreCase)) return false;
            var binding = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "binding");
            var texts = (binding ?? root).Descendants()
                .Where(e => e.Name.LocalName == "text")
                .Where(e => e.Attribute("placement")?.Value != "attribution")
                .Select(e => e.Value.Trim())
                .Where(t => t.Length > 0)
                .ToList();
            if (texts.Count == 0) return false;
            title = texts[0];
            body = string.Join(" • ", texts.Skip(1));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string DecodePayload(byte[] data)
    {
        if (data.Length == 0) return "";
        // UTF-16 LE with/without BOM
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        if (data.Length >= 2 && data[1] == 0 && data[0] == (byte)'<') return Encoding.Unicode.GetString(data);
        return Encoding.UTF8.GetString(data);
    }

    /// <summary>"Microsoft.WindowsStore_8wekyb3d8bbwe!App" → "WindowsStore"; "C:\...\Zoom.exe" → "Zoom".</summary>
    public static string PrettyAppName(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return L.T("Aplikasi");
        var s = appId.Trim();

        string? known = KnownName(s);
        if (known != null) return known;

        if (s.Contains('\\') || s.Contains('/'))
        {
            try { s = Path.GetFileNameWithoutExtension(s); } catch { /* ignore */ }
        }
        else
        {
            int bang = s.IndexOf('!');
            if (bang > 0) s = s.Substring(0, bang);
            int us = s.IndexOf('_');
            if (us > 0) s = s.Substring(0, us);
            int dot = s.LastIndexOf('.');
            if (dot >= 0 && dot < s.Length - 1) s = s.Substring(dot + 1);
        }
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        known = KnownName(s);
        if (known != null) return known;
        return s.Length == 0 ? L.T("Aplikasi") : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    private static string? KnownName(string s)
    {
        var l = s.ToLowerInvariant();
        if (l.Contains("msedge")) return "Edge";
        if (l.Contains("chrome")) return "Chrome";
        if (l.Contains("firefox")) return "Firefox";
        if (l.Contains("spotify")) return "Spotify";
        if (l.Contains("whatsapp")) return "WhatsApp";
        if (l.Contains("telegram")) return "Telegram";
        if (l.Contains("outlook")) return "Outlook";
        if (l.Contains("teams")) return "Teams";
        if (l.Contains("zoom")) return "Zoom";
        if (l.Contains("discord")) return "Discord";
        if (l.Contains("zunemusic")) return "Media Player";
        if (l.Contains("zunevideo")) return "Film & TV";
        if (l.Contains("vlc")) return "VLC";
        if (l == "microsoft.windows.explorer" || l.EndsWith("explorer")) return "Windows";
        if (l.Contains("windows.defender") || l.Contains("securitycenter")) return L.T("Keamanan Windows");
        return null;
    }
}
