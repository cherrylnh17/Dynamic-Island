using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DynamicIsland.Core;

/// <summary>Semantic version: 1.2.3 or 1.2.3-beta.1 (a leading "v" is ignored).</summary>
public sealed class AppVersion : IComparable<AppVersion>
{
    private AppVersion(int major, int minor, int patch, string pre)
    {
        Major = major; Minor = minor; Patch = patch; PreRelease = pre;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    /// <summary>Empty for a normal release.</summary>
    public string PreRelease { get; }

    public bool IsPreRelease => PreRelease.Length > 0;

    private static readonly Regex Pattern = new(@"^\s*[vV]?(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:\.\d+)?(?:-([0-9A-Za-z.\-]+))?(?:\+[0-9A-Za-z.\-]+)?\s*$", RegexOptions.CultureInvariant);

    public static bool TryParse(string? text, out AppVersion version)
    {
        version = new AppVersion(0, 0, 0, "");
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = Pattern.Match(text);
        if (!m.Success) return false;
        static int N(Group g) => g.Success ? int.Parse(g.Value, CultureInfo.InvariantCulture) : 0;
        version = new AppVersion(N(m.Groups[1]), N(m.Groups[2]), N(m.Groups[3]), m.Groups[4].Success ? m.Groups[4].Value : "");
        return true;
    }

    public static AppVersion Parse(string text)
        => TryParse(text, out var v) ? v : throw new FormatException($"Bukan versi yang valid: {text}");

    public int CompareTo(AppVersion? other)
    {
        if (other == null) return 1;
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        // 1.0.0-beta < 1.0.0
        if (!IsPreRelease && other.IsPreRelease) return 1;
        if (IsPreRelease && !other.IsPreRelease) return -1;
        return ComparePre(PreRelease, other.PreRelease);
    }

    /// <summary>SemVer pre-release ordering: dot-separated, numeric parts compare as numbers.</summary>
    private static int ComparePre(string a, string b)
    {
        var pa = a.Split('.');
        var pb = b.Split('.');
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            if (i >= pa.Length) return -1;
            if (i >= pb.Length) return 1;
            bool na = int.TryParse(pa[i], NumberStyles.None, CultureInfo.InvariantCulture, out var ia);
            bool nb = int.TryParse(pb[i], NumberStyles.None, CultureInfo.InvariantCulture, out var ib);
            int c = na && nb ? ia.CompareTo(ib) : na ? -1 : nb ? 1 : string.CompareOrdinal(pa[i], pb[i]);
            if (c != 0) return c;
        }
        return 0;
    }

    public override string ToString() => IsPreRelease ? $"{Major}.{Minor}.{Patch}-{PreRelease}" : $"{Major}.{Minor}.{Patch}";
}

public sealed record ReleaseAsset(string Name, string Url, long Size);

/// <summary>A GitHub release, reduced to what the updater needs.</summary>
public sealed record ReleaseInfo(
    string Tag,
    AppVersion Version,
    string Title,
    string Notes,
    string PageUrl,
    bool IsPreRelease,
    DateTime? PublishedUtc,
    IReadOnlyList<ReleaseAsset> Assets)
{
    /// <summary>The single-file app ("DynamicIsland.exe").</summary>
    public ReleaseAsset? Executable => Assets.FirstOrDefault(a => string.Equals(a.Name, UpdateLogic.ExecutableAssetName, StringComparison.OrdinalIgnoreCase));

    /// <summary>"DynamicIsland.exe.sha256" (sha256sum format).</summary>
    public ReleaseAsset? Checksum => Assets.FirstOrDefault(a => string.Equals(a.Name, UpdateLogic.ChecksumAssetName, StringComparison.OrdinalIgnoreCase));
}

public static class UpdateLogic
{
    /// <summary>Release file names. The release workflow must keep using these names.</summary>
    public const string ExecutableAssetName = "DynamicIsland.exe";
    public const string ChecksumAssetName = "DynamicIsland.exe.sha256";

    /// <summary>Parses the JSON of GET /repos/{owner}/{repo}/releases (array) or /releases/latest (object).</summary>
    public static List<ReleaseInfo> ParseReleases(string json)
    {
        var list = new List<ReleaseInfo>();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in root.EnumerateArray())
                if (TryParseRelease(e, out var r)) list.Add(r);
        }
        else if (root.ValueKind == JsonValueKind.Object && TryParseRelease(root, out var single))
        {
            list.Add(single);
        }
        return list;
    }

    private static bool TryParseRelease(JsonElement e, out ReleaseInfo release)
    {
        release = null!;
        if (e.ValueKind != JsonValueKind.Object) return false;
        if (Bool(e, "draft")) return false;
        var tag = Str(e, "tag_name");
        if (!AppVersion.TryParse(tag, out var version)) return false;
        var assets = new List<ReleaseAsset>();
        if (e.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in arr.EnumerateArray())
            {
                var name = Str(a, "name");
                var url = Str(a, "browser_download_url");
                long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                if (name.Length > 0 && url.Length > 0) assets.Add(new ReleaseAsset(name, url, size));
            }
        }
        DateTime? published = DateTime.TryParse(Str(e, "published_at"), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var p) ? p : null;
        var title = Str(e, "name");
        release = new ReleaseInfo(tag, version, title.Length > 0 ? title : tag, Str(e, "body"), Str(e, "html_url"),
            Bool(e, "prerelease") || version.IsPreRelease, published, assets);
        return true;
    }

    /// <summary>The newest installable release that is newer than <paramref name="current"/>, or null.</summary>
    public static ReleaseInfo? FindUpdate(IEnumerable<ReleaseInfo> releases, AppVersion current, bool includePrereleases)
        => releases
            .Where(r => includePrereleases || !r.IsPreRelease)
            .Where(r => r.Executable != null && r.Checksum != null)
            .Where(r => r.Version.CompareTo(current) > 0)
            .OrderByDescending(r => r.Version)
            .FirstOrDefault();

    /// <summary>Reads the first SHA-256 (64 hex chars) from a sha256sum-style file.</summary>
    public static string? ParseSha256(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Regex.Match(text, @"\b[0-9a-fA-F]{64}\b");
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    /// <summary>Release notes shortened for the island/settings (Markdown kept as plain text).</summary>
    public static string ShortNotes(string? notes, int max = 600)
    {
        if (string.IsNullOrWhiteSpace(notes)) return "";
        var s = notes.Replace("\r\n", "\n").Trim();
        s = Regex.Replace(s, @"^#+\s*", "", RegexOptions.Multiline);
        s = Regex.Replace(s, @"\n{3,}", "\n\n");
        return s.Length > max ? s.Substring(0, max).TrimEnd() + "…" : s;
    }

    private static string Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool Bool(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
