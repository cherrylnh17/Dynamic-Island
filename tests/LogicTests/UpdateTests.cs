using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;

/// <summary>Updater file handling against a local HTTP server (no GitHub needed).</summary>
internal static class UpdateInstallerTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "di-update-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await DownloadTests(check, root);
            SwapTests(check, root);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    private static async Task DownloadTests(Action<bool, string> check, string root)
    {
        var exe = new byte[300_000];
        new Random(7).NextBytes(exe);
        exe[0] = (byte)'M';
        exe[1] = (byte)'Z';
        var notExe = (byte[])exe.Clone();
        notExe[0] = (byte)'P';
        string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

        var files = new Dictionary<string, byte[]>
        {
            ["/good.exe"] = exe,
            ["/good.sha256"] = Encoding.ASCII.GetBytes(Hash(exe) + "  DynamicIsland.exe\n"),
            ["/wrong.sha256"] = Encoding.ASCII.GetBytes(Hash(notExe) + "  DynamicIsland.exe\n"),
            ["/notexe.exe"] = notExe,
            ["/notexe.sha256"] = Encoding.ASCII.GetBytes(Hash(notExe)),
            ["/empty.sha256"] = Encoding.ASCII.GetBytes("not a hash"),
        };
        using var server = new TinyHttpServer(files);
        using var http = new HttpClient();
        var work = Path.Combine(root, "dl");

        ReleaseInfo Release(string exePath, string shaPath, long size) => new(
            "v9.9.9", AppVersion.Parse("9.9.9"), "v9.9.9", "", "", false, null, new[]
            {
                new ReleaseAsset("DynamicIsland.exe", server.Url + exePath, size),
                new ReleaseAsset("DynamicIsland.exe.sha256", server.Url + shaPath, 70),
            });

        double lastProgress = -1;
        var progress = new SyncProgress(p => lastProgress = p);
        var path = await UpdateInstaller.DownloadAndVerifyAsync(http, Release("/good.exe", "/good.sha256", exe.Length), work, progress, CancellationToken.None);
        check(File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(exe), "updater: download ok");
        check(lastProgress == 1, "updater: progress reaches 100%");
        check(!Directory.GetFiles(work, "*.part").Any(), "updater: no .part left");

        await Throws<UpdateException>(check, "updater: checksum mismatch rejected", () =>
            UpdateInstaller.DownloadAndVerifyAsync(http, Release("/good.exe", "/wrong.sha256", exe.Length), work, null, CancellationToken.None));
        check(Directory.GetFiles(work).Length == 0, "updater: rejected file deleted");

        await Throws<UpdateException>(check, "updater: non-exe rejected", () =>
            UpdateInstaller.DownloadAndVerifyAsync(http, Release("/notexe.exe", "/notexe.sha256", notExe.Length), work, null, CancellationToken.None));

        await Throws<UpdateException>(check, "updater: size mismatch rejected", () =>
            UpdateInstaller.DownloadAndVerifyAsync(http, Release("/good.exe", "/good.sha256", exe.Length + 10), work, null, CancellationToken.None));

        await Throws<UpdateException>(check, "updater: invalid checksum file rejected", () =>
            UpdateInstaller.DownloadAndVerifyAsync(http, Release("/good.exe", "/empty.sha256", exe.Length), work, null, CancellationToken.None));

        await Throws<HttpRequestException>(check, "updater: missing file is an error", () =>
            UpdateInstaller.DownloadAndVerifyAsync(http, Release("/missing.exe", "/good.sha256", exe.Length), work, null, CancellationToken.None));
    }

    private static void SwapTests(Action<bool, string> check, string root)
    {
        var dir = Path.Combine(root, "app");
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "DynamicIsland.exe");
        var newFile = Path.Combine(root, "new.exe");
        File.WriteAllText(exe, "v1");
        File.WriteAllText(newFile, "v2");

        var old = UpdateInstaller.Swap(exe, newFile);
        check(File.ReadAllText(exe) == "v2" && File.ReadAllText(old) == "v1" && !File.Exists(newFile), "swap: new exe in place, old kept");

        File.WriteAllText(newFile, "v3");
        var old2 = UpdateInstaller.Swap(exe, newFile);
        check(old2 == exe + ".old" && File.ReadAllText(exe) == "v3" && File.ReadAllText(old2) == "v2", "swap: replaces a previous .old");

        UpdateInstaller.Rollback(exe, old2);
        check(File.ReadAllText(exe) == "v2" && !File.Exists(old2), "swap: rollback restores");

        bool threw = false;
        try { UpdateInstaller.Swap(exe, Path.Combine(root, "nope.exe")); }
        catch (FileNotFoundException) { threw = true; }
        check(threw && File.ReadAllText(exe) == "v2", "swap: missing new file leaves exe untouched");

        File.WriteAllText(exe + ".old", "x");
        File.WriteAllText(exe + ".20260101000000.old", "x");
        File.WriteAllText(Path.Combine(dir, "other.old"), "x");
        check(UpdateInstaller.CleanupOld(exe) == 0 && !File.Exists(exe + ".old") && File.Exists(Path.Combine(dir, "other.old")),
            "swap: cleanup removes only DynamicIsland.exe*.old");
        check(UpdateInstaller.CanWrite(dir), "swap: writable folder detected");
    }

    private static async Task Throws<T>(Action<bool, string> check, string name, Func<Task> body) where T : Exception
    {
        try
        {
            await body();
            check(false, name + " (no exception)");
        }
        catch (T)
        {
            check(true, name);
        }
        catch (Exception ex)
        {
            check(false, $"{name} (got {ex.GetType().Name}: {ex.Message})");
        }
    }

    private sealed class SyncProgress : IProgress<double>
    {
        private readonly Action<double> _a;
        public SyncProgress(Action<double> a) => _a = a;
        public void Report(double value) => _a(value);
    }

    /// <summary>Minimal HTTP/1.1 file server on 127.0.0.1 (one request per connection).</summary>
    private sealed class TinyHttpServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Dictionary<string, byte[]> _files;
        private readonly CancellationTokenSource _cts = new();

        public TinyHttpServer(Dictionary<string, byte[]> files)
        {
            _files = files;
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
            _ = Task.Run(LoopAsync);
        }

        public string Url { get; }

        private async Task LoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
                catch { return; }
                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        var s = client.GetStream();
                        var reader = new StreamReader(s, Encoding.ASCII, false, 1024, leaveOpen: true);
                        var line = await reader.ReadLineAsync() ?? "";
                        while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
                        var path = line.Split(' ').Skip(1).FirstOrDefault() ?? "/";
                        byte[] body;
                        string status;
                        if (_files.TryGetValue(path, out var data)) { status = "200 OK"; body = data; }
                        else { status = "404 Not Found"; body = Encoding.ASCII.GetBytes("not found"); }
                        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: {body.Length}\r\nContent-Type: application/octet-stream\r\nConnection: close\r\n\r\n");
                        await s.WriteAsync(head);
                        await s.WriteAsync(body);
                    }
                });
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
        }
    }
}
