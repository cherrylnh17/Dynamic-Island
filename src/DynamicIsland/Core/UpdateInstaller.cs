using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace DynamicIsland.Core;

public sealed class UpdateException : Exception
{
    public UpdateException(string message) : base(message) { }
}

/// <summary>
/// File side of the updater, free of UI code so it can be tested anywhere:
/// download + SHA-256 check, swapping the running exe, and cleaning up afterwards.
/// </summary>
public static class UpdateInstaller
{
    /// <summary>Downloads the release exe into <paramref name="workDir"/> and verifies it. Returns the file path.</summary>
    public static async Task<string> DownloadAndVerifyAsync(HttpClient http, ReleaseInfo release, string workDir,
        IProgress<double>? progress, CancellationToken ct)
    {
        var exe = release.Executable ?? throw new UpdateException(L.T("Rilis ini tidak berisi DynamicIsland.exe."));
        var sum = release.Checksum ?? throw new UpdateException(L.T("File checksum rilis tidak valid."));

        Directory.CreateDirectory(workDir);
        foreach (var old in Directory.GetFiles(workDir))
        {
            try { File.Delete(old); } catch { /* in use: ignore */ }
        }

        // 1) expected hash
        string shaText = await http.GetStringAsync(sum.Url, ct).ConfigureAwait(false);
        var expected = UpdateLogic.ParseSha256(shaText) ?? throw new UpdateException(L.T("File checksum rilis tidak valid."));

        // 2) the exe
        var target = Path.Combine(workDir, $"DynamicIsland-{release.Version}.exe");
        var part = target + ".part";
        try
        {
            using (var resp = await http.GetAsync(exe.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? exe.Size;
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                var buffer = new byte[81920];
                long done = 0;
                int read;
                var lastReport = Stopwatch.StartNew();
                while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    if (total > 0 && lastReport.ElapsedMilliseconds > 150)
                    {
                        progress?.Report(Math.Clamp(done / (double)total, 0, 1));
                        lastReport.Restart();
                    }
                }
                progress?.Report(1);
                if (exe.Size > 0 && done != exe.Size)
                    throw new UpdateException(L.T("Unduhan tidak lengkap. Coba lagi."));
            }

            // 3) verify
            string actual;
            await using (var fs = File.OpenRead(part))
            {
                var head = new byte[2];
                if (await fs.ReadAsync(head, ct).ConfigureAwait(false) != 2 || head[0] != (byte)'M' || head[1] != (byte)'Z')
                    throw new UpdateException(L.T("File yang diunduh bukan aplikasi Windows yang valid."));
                fs.Position = 0;
                actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
            }
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
                throw new UpdateException(L.T("Checksum tidak cocok. File pembaruan ditolak demi keamanan."));

            File.Move(part, target, overwrite: true);
            Log.Info($"Pembaruan {release.Tag} terunduh dan terverifikasi (sha256 {actual})");
            return target;
        }
        catch
        {
            try { File.Delete(part); } catch { /* ignore */ }
            throw;
        }
    }

    /// <summary>
    /// Puts <paramref name="newFile"/> in place of <paramref name="exePath"/>. The current exe (which may be
    /// running: Windows allows renaming it) becomes "*.old". Returns the .old path. Restores on failure.
    /// </summary>
    public static string Swap(string exePath, string newFile)
    {
        if (!File.Exists(newFile)) throw new FileNotFoundException(newFile);
        var oldPath = exePath + ".old";
        if (File.Exists(oldPath))
        {
            try { File.Delete(oldPath); }
            catch { oldPath = $"{exePath}.{DateTime.Now:yyyyMMddHHmmss}.old"; }
        }

        File.Move(exePath, oldPath);
        try
        {
            File.Copy(newFile, exePath, overwrite: false);
        }
        catch
        {
            Rollback(exePath, oldPath);
            throw;
        }
        try { File.Delete(newFile); } catch { /* ignore */ }
        return oldPath;
    }

    /// <summary>Restores the previous exe after a failed swap or a failed start of the new version.</summary>
    public static void Rollback(string exePath, string oldPath)
    {
        try
        {
            if (File.Exists(exePath)) File.Delete(exePath);
            File.Move(oldPath, exePath);
        }
        catch (Exception ex)
        {
            Log.Error("Gagal mengembalikan exe lama", ex);
        }
    }

    /// <summary>Deletes "DynamicIsland.exe*.old" next to the exe. Returns how many could not be deleted yet.</summary>
    public static int CleanupOld(string exePath)
    {
        var dir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrEmpty(dir)) return 0;
        int left = 0;
        string[] files;
        try { files = Directory.GetFiles(dir, Path.GetFileName(exePath) + "*.old"); }
        catch { return 0; }
        foreach (var f in files)
        {
            try
            {
                File.Delete(f);
                Log.Info($"Exe lama dihapus: {f}");
            }
            catch { left++; }
        }
        return left;
    }

    /// <summary>True when files can be created in <paramref name="dir"/> (not the case in Program Files).</summary>
    public static bool CanWrite(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, $".di-write-test-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }
}
