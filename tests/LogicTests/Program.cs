using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DynamicIsland.Core;

internal static class Program
{
    private static int _failed, _passed;

    private static void Check(bool cond, string name)
    {
        if (cond) { _passed++; }
        else { _failed++; Console.WriteLine("FAIL: " + name); }
    }

    private static int Main()
    {
        // The tests below check Indonesian (source language) texts.
        Loc.Instance.SetLanguage("id");
        LocTests();
        UpdateTests();
        Loc.Instance.SetLanguage("id");
        ActivityTests();
        ReminderTests();
        RouterOsTests();
        FftTests();
        ToastTests();
        SettingsTests();
        FmtTests();
        try
        {
            NetworkTests.RunAsync((ok, name) => Check(ok, name)).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Check(false, "network tests crashed: " + ex);
        }
        Console.WriteLine($"Passed {_passed}, failed {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static void LocTests()
    {
        var loc = Loc.Instance;
        Check(loc.Available.Any(l => l.Code == "en") && loc.Available.Any(l => l.Code == "id"), "loc: id and en are built in");
        loc.SetLanguage("id");
        Check(L.T("Baterai lemah") == "Baterai lemah", "loc: id is the source text");
        Check(L.F("Versi {0} tersedia", "1.2.0") == "Versi 1.2.0 tersedia", "loc: id format");
        Check(L.P("{0} situs down", 1) == "1 situs down" && L.P("{0} situs down", 3) == "3 situs down", "loc: id has one form");
        Check(Fmt.Number(1.5) == "1,5", "loc: id decimal comma");
        Check(Fmt.Duration(TimeSpan.FromMinutes(125)) == "2j 05m", "loc: id duration");
        Check(Fmt.ShortDate(new DateTime(2026, 11, 30)) == "Sen, 30 Nov", "loc: id short date");

        int changed = 0;
        loc.LanguageChanged += () => changed++;
        loc.SetLanguage("en");
        Check(changed == 1 && loc.Code == "en", "loc: switch raises event");
        Check(L.T("Baterai lemah") == "Battery low", "loc: en translation");
        Check(L.F("Versi {0} tersedia", "1.2.0") == "Version 1.2.0 available", "loc: en format");
        Check(L.P("{0} situs down", 1) == "1 site down" && L.P("{0} situs down", 3) == "3 sites down", "loc: en singular/plural");
        Check(L.P("{0} menit", 0) == "0 minutes", "loc: en zero is plural");
        Check(L.P("Sesi {0} • {1} menit", 1, 3, 1) == "Session 3 • 1 minute", "loc: plural with other args");
        Check(L.T("Aplikasi & shortcut|*.exe;*.lnk;*.url;*.bat;*.cmd|Semua file|*.*").StartsWith("Apps & shortcuts|", StringComparison.Ordinal), "loc: '|' in a source key is not a plural");
        Check(Fmt.Number(1.5) == "1.5", "loc: en decimal point");
        Check(Fmt.Duration(TimeSpan.FromMinutes(125)) == "2h 05m", "loc: en duration");
        Check(Fmt.Duration(TimeSpan.FromSeconds(45)) == "45s", "loc: en seconds");
        Check(Fmt.ShortDate(new DateTime(2026, 11, 30)) == "Mon, Nov 30", "loc: en short date");
        Check(L.T("teks yang belum diterjemahkan") == "teks yang belum diterjemahkan", "loc: unknown key falls back to source");
        Check(loc.ResolveCode("xx") == loc.ResolveCode("auto"), "loc: unknown code resolves like auto");
        loc.SetLanguage("en");
        Check(changed == 1, "loc: same language does not raise");

        // A broken translation must not crash: fall back to the source pattern.
        var broken = Loc.Parse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{ \"language\": { \"code\": \"zz\", \"name\": \"Test\", \"culture\": \"en-US\" }, \"strings\": { \"a {0}\": \"b {1}\", }, }")), "x");
        Check(broken.Info.Code == "zz" && broken.Info.Name == "Test" && broken.Strings["a {0}"] == "b {1}", "loc: parse file with trailing commas");
        loc.LanguageChanged -= () => changed++;
    }

    private static void UpdateTests()
    {
        Check(AppVersion.TryParse("v1.2.3", out var v) && v.Major == 1 && v.Minor == 2 && v.Patch == 3 && !v.IsPreRelease, "ver: parse v1.2.3");
        Check(AppVersion.Parse("1.1").ToString() == "1.1.0", "ver: missing patch is 0");
        Check(AppVersion.Parse("1.2.0-beta.2").IsPreRelease, "ver: pre-release");
        Check(AppVersion.Parse("1.0.0+abc").ToString() == "1.0.0", "ver: build metadata ignored");
        Check(!AppVersion.TryParse("latest", out _), "ver: rejects text");
        Check(AppVersion.Parse("1.10.0").CompareTo(AppVersion.Parse("1.9.9")) > 0, "ver: numeric compare");
        Check(AppVersion.Parse("1.1.0").CompareTo(AppVersion.Parse("1.1.0-rc.1")) > 0, "ver: release > pre-release");
        Check(AppVersion.Parse("1.1.0-beta.10").CompareTo(AppVersion.Parse("1.1.0-beta.2")) > 0, "ver: pre-release numeric parts");
        Check(AppVersion.Parse("1.1.0-beta").CompareTo(AppVersion.Parse("1.1.0-alpha")) > 0, "ver: pre-release text");
        Check(AppVersion.Parse("v1.0.0").CompareTo(AppVersion.Parse("1.0.0")) == 0, "ver: equal");

        const string json = @"[
          { ""tag_name"": ""v1.3.0-beta.1"", ""name"": ""Beta"", ""prerelease"": true, ""draft"": false, ""body"": ""beta"",
            ""html_url"": ""https://github.com/o/r/releases/tag/v1.3.0-beta.1"", ""published_at"": ""2026-12-10T08:00:00Z"",
            ""assets"": [ { ""name"": ""DynamicIsland.exe"", ""browser_download_url"": ""https://x/b.exe"", ""size"": 10 },
                          { ""name"": ""DynamicIsland.exe.sha256"", ""browser_download_url"": ""https://x/b.sha"", ""size"": 90 } ] },
          { ""tag_name"": ""v1.2.0"", ""name"": """", ""prerelease"": false, ""draft"": false, ""body"": ""## Baru\r\n- fitur"",
            ""html_url"": ""https://github.com/o/r/releases/tag/v1.2.0"", ""published_at"": ""2026-12-01T08:00:00Z"",
            ""assets"": [ { ""name"": ""dynamicisland.exe"", ""browser_download_url"": ""https://x/a.exe"", ""size"": 70000000 },
                          { ""name"": ""DynamicIsland.exe.sha256"", ""browser_download_url"": ""https://x/a.sha"", ""size"": 90 },
                          { ""name"": ""DynamicIsland-win-x64.zip"", ""browser_download_url"": ""https://x/a.zip"", ""size"": 60000000 } ] },
          { ""tag_name"": ""v1.4.0"", ""draft"": true, ""assets"": [] },
          { ""tag_name"": ""v1.5.0"", ""prerelease"": false, ""draft"": false, ""assets"": [ { ""name"": ""DynamicIsland-win-x64.zip"", ""browser_download_url"": ""https://x/c.zip"", ""size"": 1 } ] },
          { ""tag_name"": ""1.0.0"", ""prerelease"": false, ""draft"": false, ""assets"": [] }
        ]";
        var releases = UpdateLogic.ParseReleases(json);
        Check(releases.Count == 4, "upd: drafts skipped");
        var stable = UpdateLogic.FindUpdate(releases, AppVersion.Parse("1.1.0"), includePrereleases: false);
        Check(stable?.Tag == "v1.2.0", "upd: newest stable with exe+sha (zip-only 1.5.0 ignored)");
        Check(stable?.Title == "v1.2.0", "upd: empty name falls back to tag");
        Check(stable?.Executable?.Url == "https://x/a.exe" && stable.Checksum?.Url == "https://x/a.sha", "upd: assets found (case-insensitive)");
        Check(stable?.PublishedUtc == new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), "upd: published date");
        Check(UpdateLogic.FindUpdate(releases, AppVersion.Parse("1.1.0"), includePrereleases: true)?.Tag == "v1.3.0-beta.1", "upd: beta when opted in");
        Check(UpdateLogic.FindUpdate(releases, AppVersion.Parse("1.2.0"), includePrereleases: false) == null, "upd: up to date");
        Check(UpdateLogic.FindUpdate(releases, AppVersion.Parse("1.3.0"), includePrereleases: true) == null, "upd: newer than beta");
        Check(UpdateLogic.ParseReleases(@"{ ""tag_name"": ""v2.0.0"", ""assets"": [] }").Count == 1, "upd: single release object");
        Check(UpdateLogic.ShortNotes("## Baru\r\n- fitur") == "Baru\n- fitur", "upd: notes cleaned");

        const string hash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";
        Check(UpdateLogic.ParseSha256(hash.ToUpperInvariant() + "  DynamicIsland.exe\n") == hash, "upd: sha256sum format");
        Check(UpdateLogic.ParseSha256("Hash: " + hash) == hash, "upd: sha in text");
        Check(UpdateLogic.ParseSha256("abc") == null, "upd: no sha");
    }

    private static void ActivityTests()
    {
        var now = new DateTime(2026, 11, 29, 8, 0, 0, DateTimeKind.Utc);
        var m = new ActivityManager(() => now);
        int changed = 0, raised = 0;
        m.Changed += () => changed++;
        m.EmergencyRaised += _ => raised++;

        Check(m.SelectCurrent() == null, "idle when empty");

        m.Show("media", ActivityLevel.Ongoing, a => a.Title = "Lagu");
        Check(m.SelectCurrent()?.Id == "media", "ongoing shows");

        now = now.AddSeconds(5);
        m.Show("timer", ActivityLevel.Ongoing, a => a.Title = "Timer");
        Check(m.SelectCurrent()?.Id == "timer", "newest ongoing wins");

        // Updating media must not reorder (creation time decides)
        now = now.AddSeconds(1);
        int before = changed;
        m.Show("media", ActivityLevel.Ongoing, a => a.Title = "Lagu 2");
        Check(m.SelectCurrent()?.Id == "timer", "update keeps order");
        Check(changed == before, "plain update is not structural");

        now = now.AddSeconds(1);
        m.Show("battery", ActivityLevel.Transient, a => a.Title = "Charger dicabut", TimeSpan.FromSeconds(3));
        Check(m.SelectCurrent()?.Id == "battery", "transient beats ongoing");

        now = now.AddSeconds(4);
        m.Tick();
        Check(m.SelectCurrent()?.Id == "timer", "transient expires back to ongoing");
        Check(m.Find("battery") == null, "transient removed");

        m.Show("ping.down", ActivityLevel.Emergency, a => a.Title = "Router down");
        Check(raised == 1, "emergency raised event");
        Check(m.SelectCurrent()?.Id == "ping.down", "emergency wins");

        m.Show("battery", ActivityLevel.Transient, a => a.Title = "x");
        Check(m.SelectCurrent()?.Id == "ping.down", "emergency beats transient");

        m.Dismiss("ping.down");
        Check(m.Find("ping.down")?.Dismissed == true, "emergency dismissed stays as dot");
        Check(m.DismissedEmergencyCount == 1, "dismissed count");
        Check(m.SelectCurrent()?.Id == "battery", "after dismiss, transient shows");

        // update without raise keeps it dismissed
        m.Show("ping.down", ActivityLevel.Emergency, a => a.Title = "Router masih down");
        Check(m.Find("ping.down")!.Dismissed, "update w/o raise keeps dismissed");
        Check(raised == 1, "no re-raise");

        // raise brings it back
        now = now.AddSeconds(1);
        m.Show("ping.down", ActivityLevel.Emergency, a => a.Title = "2 perangkat down", raise: true);
        Check(!m.Find("ping.down")!.Dismissed && m.SelectCurrent()?.Id == "ping.down", "raise un-dismisses");
        Check(raised == 2, "raised again");

        Check(m.SelectCurrent(DisplayFilter.EmergencyOnly)?.Id == "ping.down", "filter emergency only");
        m.Remove("ping.down");
        Check(m.SelectCurrent(DisplayFilter.EmergencyOnly) == null, "emergency only hides others");
        Check(m.SelectCurrent(DisplayFilter.Nothing) == null, "nothing filter");

        // two transients: newest first
        now = now.AddSeconds(1);
        m.Show("volume", ActivityLevel.Transient, a => a.Title = "Volume");
        now = now.AddSeconds(1);
        m.Show("caps", ActivityLevel.Transient, a => a.Title = "Caps");
        Check(m.SelectCurrent()?.Id == "caps", "newest transient wins");
        now = now.AddSeconds(1);
        m.Show("volume", ActivityLevel.Transient, a => a.Title = "Volume 50%");
        Check(m.SelectCurrent()?.Id == "volume", "re-shown transient moves to front");

        var ordered = m.Ordered();
        Check(ordered.First().Level >= ordered.Last().Level, "ordered by level");
        Check(m.WaitingCount(m.SelectCurrent()) >= 1, "waiting count");
    }

    private static void ReminderTests()
    {
        var created = new DateTime(2026, 11, 29, 7, 0, 0);
        var r = new Reminder { Title = "Ngajar", At = new DateTime(2026, 11, 30, 8, 0, 0), Repeat = RepeatMode.None, CreatedAt = created };
        Check(ReminderSchedule.NextOccurrence(r, created) == r.At, "none: next is At");
        Check(ReminderSchedule.NextOccurrence(r, r.At) == null, "none: nothing after");

        r.Repeat = RepeatMode.Daily;
        Check(ReminderSchedule.NextOccurrence(r, new DateTime(2026, 12, 1, 9, 0, 0)) == new DateTime(2026, 12, 2, 8, 0, 0), "daily next day");
        Check(ReminderSchedule.NextOccurrence(r, new DateTime(2026, 12, 1, 7, 0, 0)) == new DateTime(2026, 12, 1, 8, 0, 0), "daily same day");

        r.Repeat = RepeatMode.Weekdays; // 2026-12-04 is a Friday
        Check(ReminderSchedule.NextOccurrence(r, new DateTime(2026, 12, 4, 9, 0, 0)) == new DateTime(2026, 12, 7, 8, 0, 0), "weekdays skip weekend");

        r.Repeat = RepeatMode.Weekly; // At = Monday 2026-11-30
        Check(ReminderSchedule.NextOccurrence(r, new DateTime(2026, 12, 1, 0, 0, 0)) == new DateTime(2026, 12, 7, 8, 0, 0), "weekly next monday");
        Check(new DateTime(2026, 11, 30).DayOfWeek == DayOfWeek.Monday, "calendar sanity");

        // TakeDue
        var r2 = new Reminder { Title = "Rapat", At = new DateTime(2026, 11, 29, 10, 0, 0), Repeat = RepeatMode.None, CreatedAt = created };
        Check(ReminderSchedule.TakeDue(r2, new DateTime(2026, 11, 29, 9, 59, 0), TimeSpan.FromMinutes(15)) == null, "not due yet");
        Check(ReminderSchedule.TakeDue(r2, new DateTime(2026, 11, 29, 10, 0, 5), TimeSpan.FromMinutes(15)) == r2.At, "due fires");
        Check(ReminderSchedule.TakeDue(r2, new DateTime(2026, 11, 29, 10, 0, 10), TimeSpan.FromMinutes(15)) == null, "fires once");

        var r3 = new Reminder { Title = "Harian", At = new DateTime(2026, 11, 1, 6, 0, 0), Repeat = RepeatMode.Daily, CreatedAt = new DateTime(2026, 11, 1) };
        // PC was off for days: skip old ones silently, fire only today's if within grace
        Check(ReminderSchedule.TakeDue(r3, new DateTime(2026, 11, 29, 6, 5, 0), TimeSpan.FromMinutes(15)) == new DateTime(2026, 11, 29, 6, 0, 0), "catch-up fires latest");
        Check(r3.LastFired == new DateTime(2026, 11, 29, 6, 0, 0), "last fired updated");
        Check(ReminderSchedule.TakeDue(r3, new DateTime(2026, 11, 29, 12, 0, 0), TimeSpan.FromMinutes(15)) == null, "no double fire");

        var up = ReminderSchedule.Upcoming(new[] { r3 }, new DateTime(2026, 11, 29, 12, 0, 0), TimeSpan.FromDays(3), 10).ToList();
        Check(up.Count == 3 && up[0].When == new DateTime(2026, 11, 30, 6, 0, 0), "upcoming daily");
    }

    private static void RouterOsTests()
    {
        foreach (var n in new[] { 0, 1, 0x7F, 0x80, 0x3FFF, 0x4000, 0x1FFFFF, 0x200000, 0xFFFFFFF, 0x10000000 })
        {
            var enc = RouterOsProtocol.EncodeLength(n);
            int i = 0;
            int dec = RouterOsProtocol.DecodeLength(() => enc[i++]);
            Check(dec == n && i == enc.Length, $"length roundtrip {n}");
        }
        Check(RouterOsProtocol.EncodeLength(0x80).SequenceEqual(new byte[] { 0x80, 0x80 }), "len 0x80 bytes");
        var s = RouterOsProtocol.EncodeSentence(new[] { "/login", "=name=admin" });
        Check(s[0] == 6 && s[7] == 11 && s[^1] == 0, "sentence encoding");
        Check(RouterOsProtocol.TryParseAttribute("=cpu-load=12", out var k, out var v) && k == "cpu-load" && v == "12", "attr parse");
        Check(RouterOsProtocol.TryParseAttribute("=message=a=b", out k, out v) && k == "message" && v == "a=b", "attr with =");
        Check(RouterOsProtocol.ParseUptime("1w2d3h4m5s") == new TimeSpan(9, 3, 4, 5), "uptime parse");
        Check(RouterOsProtocol.ParseUptime("1d02:03:04") == new TimeSpan(1, 2, 3, 4), "uptime colon parse");
    }

    private static void FftTests()
    {
        int n = 1024, rate = 48000;
        var samples = new float[n];
        for (int i = 0; i < n; i++) samples[i] = (float)Math.Sin(2 * Math.PI * 1000 * i / rate);
        var bands = new float[12];
        Fft.ToBands(samples, rate, bands, new float[n], new float[n]);
        int maxBand = Array.IndexOf(bands, bands.Max());
        // 1 kHz should be in the middle bands of 50..14000 log scale
        double f0 = 50 * Math.Pow(14000 / 50.0, (double)maxBand / 12);
        double f1 = 50 * Math.Pow(14000 / 50.0, (double)(maxBand + 1) / 12);
        Check(f0 <= 1000 && 1000 <= f1 * 1.05, $"fft peak band {maxBand} ({f0:0}-{f1:0} Hz)");
        Check(bands.Max() > 0.6f, "fft peak loud");
        var silent = new float[n];
        Fft.ToBands(silent, rate, bands, new float[n], new float[n]);
        Check(bands.Max() < 0.05f, "silence is quiet");
    }

    private static void ToastTests()
    {
        var xml = "<toast launch=\"x\"><visual><binding template=\"ToastGeneric\"><text>Budi</text><text>Halo, rapat jam 2</text><text placement=\"attribution\">via WA</text></binding></visual></toast>";
        Check(ToastParser.TryParse(xml, out var t, out var b) && t == "Budi" && b == "Halo, rapat jam 2", "toast parse");
        Check(!ToastParser.TryParse("<tile/>", out _, out _), "non-toast ignored");
        Check(!ToastParser.TryParse("garbage", out _, out _), "garbage ignored");
        Check(ToastParser.PrettyAppName("Microsoft.WindowsStore_8wekyb3d8bbwe!App") == "WindowsStore", "pretty packaged");
        Check(ToastParser.PrettyAppName("MSEdge") == "Edge", "pretty edge");
        Check(ToastParser.PrettyAppName("C:\\Program Files\\Zoom\\bin\\Zoom.exe") == "Zoom", "pretty path");
        Check(ToastParser.PrettyAppName("5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App") == "WhatsApp", "pretty whatsapp");
        var utf16 = System.Text.Encoding.Unicode.GetBytes(xml);
        Check(ToastParser.DecodePayload(utf16).StartsWith("<toast"), "utf16 payload decode");
    }

    private static void SettingsTests()
    {
        var path = Path.Combine(Path.GetTempPath(), "di-test-settings.json");
        File.Delete(path);
        var store = new SettingsStore(path);
        store.Load();
        Check(store.IsNew && File.Exists(path), "creates default file");
        Check(store.Current.Launcher.Count > 0 && store.Current.PingTargets.Count == 1, "defaults present");
        store.Current.Routers.Add(new MikroTikRouter { Name = "R1", Port = 0 });
        store.Current.Scale = 9;
        store.Current.Reminders.Add(new Reminder { Title = "A", Repeat = RepeatMode.Weekly });
        store.Save();
        var store2 = new SettingsStore(path);
        store2.Load();
        Check(!store2.IsNew, "loads existing");
        Check(store2.Current.Routers.Count == 1 && store2.Current.Routers[0].Port == 8728, "router port normalized");
        Check(store2.Current.Scale <= 1.6, "scale clamped");
        Check(store2.Current.Reminders[0].Repeat == RepeatMode.Weekly, "enum as string roundtrip");
        Check(File.ReadAllText(path).Contains("\"Weekly\""), "enums stored as text");
        var clone = SettingsStore.Clone(store2.Current);
        clone.Routers[0].Name = "X";
        Check(store2.Current.Routers[0].Name == "R1", "clone is deep");
        File.WriteAllText(path, "{ broken json");
        var store3 = new SettingsStore(path);
        store3.Load();
        Check(store3.IsNew && store3.Current.Launcher.Count > 0, "broken file falls back to defaults");
    }

    private static void FmtTests()
    {
        Check(Fmt.Bytes(1536) == "1,5 KB", "bytes id format: " + Fmt.Bytes(1536));
        Check(Fmt.Clock(TimeSpan.FromSeconds(65)) == "1:05", "clock mm:ss");
        Check(Fmt.Clock(TimeSpan.FromSeconds(3725)) == "1:02:05", "clock h:mm:ss");
        Check(Fmt.Duration(TimeSpan.FromMinutes(125)) == "2j 05m", "duration");
        Check(Fmt.ShortDate(new DateTime(2026, 11, 29)) == "Min, 29 Nov", "short date");
        Check(Fmt.OneLine("a\r\n  b\tc", 10) == "a b c", "one line");
        Check(Fmt.Bits(12_300_000) == "12,3 Mbps", "bits: " + Fmt.Bits(12_300_000));
    }
}
