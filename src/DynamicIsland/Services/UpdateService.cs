using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;
using ActivityKind = DynamicIsland.Core.ActivityKind;

namespace DynamicIsland.Services;

public enum UpdateStatus
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Installing,
    Failed,
}

/// <summary>
/// Checks GitHub Releases for a newer DynamicIsland.exe, downloads it, verifies its SHA-256
/// (DynamicIsland.exe.sha256 published by the release workflow) and swaps the running exe.
/// The running exe cannot be overwritten but can be renamed: it becomes DynamicIsland.exe.old,
/// the new file takes its place, the new version starts and the old one exits.
/// </summary>
public sealed class UpdateService : ObservableObject
{
    private static readonly TimeSpan AutoCheckEvery = TimeSpan.FromHours(20);
    private static readonly HttpClient Http = CreateHttp();

    private readonly IslandContext _ctx;
    private Timer? _timer;
    private int _busy;

    public UpdateService(IslandContext ctx) => _ctx = ctx;

    /// <summary>Set by App: closes everything cleanly so the new version can start.</summary>
    public Action? RequestExit { get; set; }

    public string CurrentVersion => AppPaths.Version;

    public string Repository => AppPaths.UpdateRepository;

    public string ReleasesPage => $"https://github.com/{Repository}/releases";

    private UpdateStatus _status = UpdateStatus.Idle;
    public UpdateStatus Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(HasUpdate));
                StatusChanged?.Invoke();
            }
        }
    }

    /// <summary>Raised on the UI thread whenever <see cref="Status"/> changes (tray menu uses it).</summary>
    public event Action? StatusChanged;

    public bool IsBusy => Status is UpdateStatus.Checking or UpdateStatus.Downloading or UpdateStatus.Installing;

    public bool HasUpdate => Available != null && Status is UpdateStatus.Available or UpdateStatus.Failed;

    private string _statusText = "";
    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }

    private ReleaseInfo? _available;
    public ReleaseInfo? Available
    {
        get => _available;
        private set
        {
            if (SetProperty(ref _available, value))
            {
                OnPropertyChanged(nameof(AvailableVersion));
                OnPropertyChanged(nameof(AvailableNotes));
                OnPropertyChanged(nameof(HasUpdate));
            }
        }
    }

    public string AvailableVersion => Available?.Version.ToString() ?? "";

    public string AvailableNotes => UpdateLogic.ShortNotes(Available?.Notes);

    private double _progress;
    public double Progress { get => _progress; private set => SetProperty(ref _progress, value); }

    private AppSettings Settings => _ctx.Settings.Current;

    // ------------------------------------------------------------------ lifecycle

    /// <summary>Starts the background schedule (first check a little after startup, then every few hours).</summary>
    public void Start()
    {
        _timer ??= new Timer(_ => Ui.Post(AutoCheck), null, TimeSpan.FromSeconds(90), TimeSpan.FromHours(3));
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void AutoCheck()
    {
        var st = Settings;
        if (!st.CheckForUpdates || IsBusy) return;
        if (st.LastUpdateCheckUtc is { } last && DateTime.UtcNow - last < AutoCheckEvery) return;
        _ = CheckAsync(manual: false);
    }

    // ------------------------------------------------------------------ check

    /// <summary>Checks GitHub. Must be called on the UI thread.</summary>
    public async Task CheckAsync(bool manual, bool? includePrereleases = null)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
        try
        {
            Status = UpdateStatus.Checking;
            StatusText = L.T("Memeriksa pembaruan…");
            var current = AppVersion.TryParse(CurrentVersion, out var cv) ? cv : AppVersion.Parse("0.0.0");
            bool pre = (includePrereleases ?? Settings.IncludePrereleases) || current.IsPreRelease;

            string json = await Task.Run(async () =>
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
                using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases?per_page=15");
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
                using var resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
                if ((int)resp.StatusCode == 403 || (int)resp.StatusCode == 429)
                    throw new UpdateException(L.T("GitHub membatasi pengecekan sementara. Coba lagi nanti."));
                if ((int)resp.StatusCode == 404)
                    throw new UpdateException(L.F("Repositori {0} tidak ditemukan atau bersifat privat.", Repository));
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            });

            Settings.LastUpdateCheckUtc = DateTime.UtcNow;
            _ctx.Settings.SaveSoon();

            var update = UpdateLogic.FindUpdate(UpdateLogic.ParseReleases(json), current, pre);
            if (update == null)
            {
                Available = null;
                Status = UpdateStatus.UpToDate;
                StatusText = L.F("Sudah versi terbaru ({0}).", CurrentVersion);
                if (manual) Flash(Glyphs.Check, L.T("Sudah versi terbaru"), L.F("Versi {0}", CurrentVersion), Palette.Green);
                Log.Info("Cek pembaruan: sudah terbaru");
                return;
            }

            Available = update;
            Status = UpdateStatus.Available;
            StatusText = L.F("Versi {0} tersedia (kamu memakai {1}).", update.Version, CurrentVersion);
            Log.Info($"Pembaruan tersedia: {update.Tag}");

            bool skipped = string.Equals(Settings.SkippedVersion, update.Tag, StringComparison.OrdinalIgnoreCase);
            if (manual || !skipped) AnnounceAvailable(update);
        }
        catch (Exception ex)
        {
            Status = UpdateStatus.Failed;
            StatusText = Describe(ex);
            Log.Warn("Cek pembaruan gagal", ex);
            if (manual) Flash(Glyphs.Warning, L.T("Gagal memeriksa pembaruan"), StatusText, Palette.Orange);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private void AnnounceAvailable(ReleaseInfo r)
    {
        _ctx.Activities.Show("update.available", ActivityLevel.Transient, a =>
        {
            a.Source = "update";
            a.Kind = ActivityKind.Generic;
            a.Glyph = Glyphs.Download;
            a.Title = L.F("Versi {0} tersedia", r.Version);
            a.Subtitle = L.T("Klik untuk melihat dan memperbarui");
            a.Accent = Palette.Accent;
            a.Clicked = () => _ctx.OpenSettings?.Invoke("about");
        }, TimeSpan.FromSeconds(Math.Max(8, Settings.TransientSeconds)));
    }

    public void SkipAvailable()
    {
        if (Available == null) return;
        Settings.SkippedVersion = Available.Tag;
        _ctx.Settings.SaveSoon();
        _ctx.Activities.Remove("update.available");
        StatusText = L.F("Versi {0} dilewati. Pembaruan berikutnya tetap akan diberitahukan.", Available.Version);
    }

    public void OpenReleasePage()
        => Shell.Open(Available?.PageUrl is { Length: > 0 } url ? url : ReleasesPage);

    // ------------------------------------------------------------------ download & install

    /// <summary>Downloads, verifies and installs <see cref="Available"/>, then restarts. UI thread.</summary>
    public async Task InstallAsync()
    {
        var release = Available;
        if (release?.Executable == null || release.Checksum == null) return;
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
        try
        {
            Status = UpdateStatus.Downloading;
            Progress = 0;
            StatusText = L.F("Mengunduh versi {0}…", release.Version);
            ShowProgress(release, 0);

            var exePath = AppPaths.ExecutablePath;
            var exeDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
            if (!string.Equals(Path.GetFileName(exePath), UpdateLogic.ExecutableAssetName, StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(exePath).EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                throw new UpdateException(L.T("Pembaruan otomatis hanya untuk versi exe. Unduh manual dari GitHub."));
            if (!UpdateInstaller.CanWrite(exeDir))
                throw new UpdateException(L.T("Folder aplikasi tidak bisa ditulisi (misalnya di Program Files). Pindahkan aplikasi ke folder biasa atau unduh manual dari GitHub."));

            var progress = new Progress<double>(p =>
            {
                Progress = p;
                ShowProgress(release, p);
            });
            string downloaded = await Task.Run(async () =>
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(20));
                return await UpdateInstaller.DownloadAndVerifyAsync(Http, release, AppPaths.UpdateDirectory, progress, cts.Token).ConfigureAwait(false);
            });

            Status = UpdateStatus.Installing;
            StatusText = L.T("Memasang pembaruan…");
            _ctx.Activities.Remove("update.download");

            SwapAndRestart(exePath, downloaded);
        }
        catch (Exception ex)
        {
            Status = UpdateStatus.Failed;
            StatusText = Describe(ex);
            Log.Error("Pembaruan gagal", ex);
            _ctx.Activities.Remove("update.download");
            Flash(Glyphs.Warning, L.T("Pembaruan gagal"), StatusText, Palette.Orange, 8);
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private void ShowProgress(ReleaseInfo r, double p)
    {
        _ctx.Activities.Show("update.download", ActivityLevel.Ongoing, a =>
        {
            a.Source = "update";
            a.Kind = ActivityKind.Level;
            a.Glyph = Glyphs.Download;
            a.Title = L.F("Mengunduh versi {0}", r.Version);
            a.Value = p;
            a.RightText = Fmt.Percent(p);
            a.Accent = Palette.Accent;
            a.Dismissable = false;
        });
    }

    private void SwapAndRestart(string exePath, string downloaded)
    {
        var oldPath = UpdateInstaller.Swap(exePath, downloaded);
        Log.Info($"Exe diganti, memulai versi baru: {exePath}");
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
        };
        psi.ArgumentList.Add("--updated-from");
        psi.ArgumentList.Add(CurrentVersion);
        psi.ArgumentList.Add("--wait-pid");
        psi.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            using var started = Process.Start(psi) ?? throw new UpdateException(L.T("Versi baru tidak bisa dijalankan."));
        }
        catch
        {
            UpdateInstaller.Rollback(exePath, oldPath);
            throw;
        }
        RequestExit?.Invoke();
    }

    // ------------------------------------------------------------------ after an update

    /// <summary>Called at startup: removes the previous exe and announces the new version.</summary>
    public void OnStartup(string? updatedFrom)
    {
        _ = Task.Run(async () =>
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (UpdateInstaller.CleanupOld(AppPaths.ExecutablePath) == 0) break;
                await Task.Delay(TimeSpan.FromSeconds(3 * (attempt + 1))).ConfigureAwait(false);
            }
        });

        if (string.IsNullOrWhiteSpace(updatedFrom)) return;
        Log.Info($"Diperbarui dari {updatedFrom} ke {CurrentVersion}");
        Settings.SkippedVersion = "";
        _ctx.Settings.SaveSoon();
        var page = $"https://github.com/{Repository}/releases/tag/v{CurrentVersion}";
        _ctx.Activities.Show("update.done", ActivityLevel.Transient, a =>
        {
            a.Source = "update";
            a.Glyph = Glyphs.Check;
            a.Title = L.F("Diperbarui ke versi {0}", CurrentVersion);
            a.Subtitle = L.T("Klik untuk melihat perubahan");
            a.Accent = Palette.Green;
            a.Clicked = () => Shell.Open(page);
        }, TimeSpan.FromSeconds(8));
    }

    // ------------------------------------------------------------------ helpers

    private void Flash(string glyph, string title, string? subtitle, string accent, double seconds = 5)
        => _ctx.Activities.Show("update.info", ActivityLevel.Transient, a =>
        {
            a.Source = "update";
            a.Glyph = glyph;
            a.Title = title;
            a.Subtitle = subtitle;
            a.Accent = accent;
        }, TimeSpan.FromSeconds(seconds));

    private static string Describe(Exception ex) => ex switch
    {
        UpdateException u => u.Message,
        HttpRequestException => L.T("Tidak bisa terhubung ke GitHub. Periksa koneksi internet."),
        TaskCanceledException or OperationCanceledException => L.T("Waktu habis saat menghubungi GitHub."),
        UnauthorizedAccessException or IOException => L.T("File aplikasi sedang dipakai atau tidak bisa diganti.") + " " + ex.Message,
        _ => ex.Message,
    };

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        {
            Timeout = Timeout.InfiniteTimeSpan, // per-call CancellationTokens decide
        };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DynamicIsland", AppVersion.TryParse(AppPaths.Version, out var v) ? v.ToString() : "1.0"));
        return http;
    }
}
