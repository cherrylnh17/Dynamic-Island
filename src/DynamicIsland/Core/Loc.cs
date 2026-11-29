using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace DynamicIsland.Core;

/// <summary>A language the app can show.</summary>
public sealed record LanguageInfo(string Code, string Name, string Culture);

/// <summary>
/// Translations. The source language is Indonesian: every UI string in the code is written in
/// Indonesian and is itself the lookup key ("gettext" style). A language file maps those keys to
/// translated text. Missing keys fall back to English, then to the Indonesian source.
///
/// Built-in files: Languages/en.json and Languages/id.json (embedded). Extra or overriding files can be
/// dropped as &lt;code&gt;.json into a "languages" folder next to the exe or in %APPDATA%\DynamicIsland.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    public const string SourceLanguage = "id";
    public const string Auto = "auto";

    private readonly Dictionary<string, LanguageFile> _files = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _current = new();
    private Dictionary<string, string> _english = new();

    private Loc()
    {
        LoadAll();
        Apply(ResolveCode(Auto));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised on the calling thread after the language changed.</summary>
    public event Action? LanguageChanged;

    /// <summary>Active language code, e.g. "id" or "en".</summary>
    public string Code { get; private set; } = SourceLanguage;

    /// <summary>Culture used for numbers and dates in the active language.</summary>
    public CultureInfo Culture { get; private set; } = CultureInfo.InvariantCulture;

    /// <summary>Increments on every change. XAML bindings listen to this.</summary>
    public int Version { get; private set; }

    public IReadOnlyList<LanguageInfo> Available =>
        _files.Values.Select(f => f.Info).OrderBy(i => i.Code == SourceLanguage ? 0 : i.Code == "en" ? 1 : 2).ThenBy(i => i.Name).ToList();

    /// <summary>Sets the language ("auto" follows Windows).</summary>
    public void SetLanguage(string? code)
    {
        var resolved = ResolveCode(code);
        if (string.Equals(resolved, Code, StringComparison.OrdinalIgnoreCase) && Version > 0) return;
        Apply(resolved);
        Version++;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Version)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Code)));
        LanguageChanged?.Invoke();
    }

    /// <summary>"auto" -> Windows display language if we have it, else English (Indonesian for id-*).</summary>
    public string ResolveCode(string? code)
    {
        if (!string.IsNullOrWhiteSpace(code) && !string.Equals(code, Auto, StringComparison.OrdinalIgnoreCase)
            && _files.ContainsKey(code)) return code.ToLowerInvariant();

        var ui = CultureInfo.CurrentUICulture;
        if (_files.ContainsKey(ui.Name)) return ui.Name.ToLowerInvariant();
        if (_files.ContainsKey(ui.TwoLetterISOLanguageName)) return ui.TwoLetterISOLanguageName.ToLowerInvariant();
        return "en";
    }

    public string Translate(string key)
    {
        if (string.IsNullOrEmpty(key)) return key;
        if (_current.TryGetValue(key, out var s) && !string.IsNullOrEmpty(s)) return s;
        if (!string.Equals(Code, SourceLanguage, StringComparison.OrdinalIgnoreCase)
            && _english.TryGetValue(key, out s) && !string.IsNullOrEmpty(s)) return s;
        return key;
    }

    public string Format(string key, params object?[] args)
    {
        var fmt = Translate(key);
        try { return string.Format(Culture, fmt, args); }
        catch (FormatException)
        {
            // A broken translation must never crash the UI: fall back to the source text.
            try { return string.Format(Culture, key, args); }
            catch (FormatException) { return key; }
        }
    }

    /// <summary>
    /// Text that depends on a count. A translation may give singular and plural forms separated by "|",
    /// e.g. "{0} minute|{0} minutes" (the first form is used when count is 1). Indonesian has no plural,
    /// so its source text has a single form. Args default to the count itself.
    /// </summary>
    public string Plural(string key, double count, params object?[] args)
    {
        var text = Translate(key);
        if (text.Contains('|') && !key.Contains('|'))
        {
            var forms = text.Split('|');
            text = forms[PluralIndex(count, forms.Length)];
        }
        if (args.Length == 0) args = new object?[] { count };
        try { return string.Format(Culture, text, args); }
        catch (FormatException)
        {
            try { return string.Format(Culture, key, args); }
            catch (FormatException) { return key; }
        }
    }

    /// <summary>Form index for a count: 0 = singular (exactly 1), 1 = plural. Extra forms are not used.</summary>
    public static int PluralIndex(double count, int forms)
        => forms <= 1 ? 0 : Math.Abs(count) == 1 ? 0 : 1;

    // ------------------------------------------------------------------ loading

    private void Apply(string code)
    {
        Code = code;
        _files.TryGetValue(code, out var file);
        _current = file?.Strings ?? new Dictionary<string, string>();
        _english = _files.TryGetValue("en", out var en) ? en.Strings : new Dictionary<string, string>();
        try { Culture = CultureInfo.GetCultureInfo(file?.Info.Culture ?? "en-US"); }
        catch (CultureNotFoundException) { Culture = CultureInfo.InvariantCulture; }
    }

    private void LoadAll()
    {
        var asm = Assembly.GetExecutingAssembly();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("DynamicIsland.Languages.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)))
        {
            try
            {
                using var s = asm.GetManifestResourceStream(name);
                if (s == null) continue;
                Add(Parse(s, Path.GetFileNameWithoutExtension(name.Substring("DynamicIsland.Languages.".Length))));
            }
            catch (Exception ex) { Log.Warn($"Bahasa bawaan {name} rusak", ex); }
        }

        foreach (var dir in new[] { Path.Combine(AppContext.BaseDirectory, "languages"), Path.Combine(AppPaths.DataDirectory, "languages") })
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var path in Directory.GetFiles(dir, "*.json"))
                {
                    try
                    {
                        using var s = File.OpenRead(path);
                        Add(Parse(s, Path.GetFileNameWithoutExtension(path)));
                        Log.Info($"Bahasa dimuat: {path}");
                    }
                    catch (Exception ex) { Log.Warn($"File bahasa {path} tidak bisa dibaca", ex); }
                }
            }
            catch (Exception ex) { Log.Warn("Folder bahasa tidak bisa dibaca", ex); }
        }

        if (!_files.ContainsKey(SourceLanguage))
            _files[SourceLanguage] = new LanguageFile(new LanguageInfo(SourceLanguage, "Bahasa Indonesia", "id-ID"), new());
    }

    /// <summary>An external file with the same code extends/overrides the built-in strings.</summary>
    private void Add(LanguageFile f)
    {
        if (_files.TryGetValue(f.Info.Code, out var existing))
        {
            foreach (var kv in f.Strings) existing.Strings[kv.Key] = kv.Value;
            return;
        }
        _files[f.Info.Code] = f;
    }

    internal static LanguageFile Parse(Stream stream, string fallbackCode)
    {
        using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        string code = fallbackCode, name = fallbackCode, culture = fallbackCode;
        if (root.TryGetProperty("language", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            if (meta.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String) code = c.GetString()!;
            if (meta.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) name = n.GetString()!;
            if (meta.TryGetProperty("culture", out var cu) && cu.ValueKind == JsonValueKind.String) culture = cu.GetString()!;
        }
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("strings", out var st) && st.ValueKind == JsonValueKind.Object)
            foreach (var p in st.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String) strings[p.Name] = p.Value.GetString()!;
        return new LanguageFile(new LanguageInfo(code.ToLowerInvariant(), name, culture), strings);
    }

    internal sealed record LanguageFile(LanguageInfo Info, Dictionary<string, string> Strings);
}

/// <summary>Short helpers: L.T("Baterai lemah"), L.F("Versi {0} tersedia", v), L.P("{0} menit", n).</summary>
public static class L
{
    public static string T(string key) => Loc.Instance.Translate(key);

    public static string F(string key, params object?[] args) => Loc.Instance.Format(key, args);

    /// <summary>Count-dependent text: L.P("{0} menit", 5). Other args: L.P("Sesi {0} • {1} menit", minutes, cycle, minutes).</summary>
    public static string P(string key, double count, params object?[] args) => Loc.Instance.Plural(key, count, args);

    public static CultureInfo Culture => Loc.Instance.Culture;
}
