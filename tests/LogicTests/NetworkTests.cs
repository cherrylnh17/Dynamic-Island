using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;
using DynamicIsland.Services;

/// <summary>Tests the RouterOS API client against a fake router and the site probe against local HTTP(S) servers.</summary>
internal static class NetworkTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        await MikroTikModern(check);
        await MikroTikLegacy(check);
        await MikroTikBadPassword(check);
        await SiteProbeTests(check);
    }

    // ------------------------------------------------------------------ fake RouterOS

    private sealed class FakeRouter : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly bool _legacy;
        private readonly string _password;
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public List<string[]> Received { get; } = new();

        public FakeRouter(bool legacy, string password)
        {
            _legacy = legacy;
            _password = password;
            _listener.Start();
            _ = Task.Run(AcceptLoop);
        }

        private async Task AcceptLoop()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync();
                var s = client.GetStream();
                byte[] challenge = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
                while (true)
                {
                    var words = ReadSentence(s);
                    if (words == null) return;
                    Received.Add(words.ToArray());
                    var cmd = words[0];
                    var attrs = words.Skip(1).Where(w => w.StartsWith("=")).Select(w => w.Substring(1).Split('=', 2)).ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "");
                    switch (cmd)
                    {
                        case "/login":
                            if (_legacy && !attrs.ContainsKey("response"))
                            {
                                Send(s, "!done", "=ret=" + Convert.ToHexString(challenge).ToLowerInvariant());
                            }
                            else if (_legacy)
                            {
                                var data = new byte[] { 0 }.Concat(Encoding.UTF8.GetBytes(_password)).Concat(challenge).ToArray();
                                var expect = "00" + Convert.ToHexString(MD5.HashData(data)).ToLowerInvariant();
                                if (attrs["response"] == expect) Send(s, "!done");
                                else { Send(s, "!trap", "=message=cannot log in"); Send(s, "!done"); }
                            }
                            else if (attrs.GetValueOrDefault("password") == _password)
                            {
                                Send(s, "!done");
                            }
                            else
                            {
                                Send(s, "!trap", "=message=invalid user name or password (6)");
                                Send(s, "!done");
                            }
                            break;
                        case "/system/resource/print":
                            Send(s, "!re", "=uptime=1w2d3h4m5s", "=version=7.16.2 (stable)", "=free-memory=" + (200L << 20), "=total-memory=" + (256L << 20),
                                "=cpu-load=37", "=board-name=hAP ac^2", "=" + new string('x', 300) + "=long-value-to-exercise-2-byte-length");
                            Send(s, "!done");
                            break;
                        case "/system/identity/print":
                            Send(s, "!re", "=name=MikroTik-Kampus");
                            Send(s, "!done");
                            break;
                        case "/interface/print":
                            Send(s, "!re", "=.id=*1", "=name=ether1", "=running=false", "=disabled=false");
                            Send(s, "!done");
                            break;
                        case "/interface/monitor-traffic":
                            Send(s, "!re", "=name=ether1", "=rx-bits-per-second=12300000", "=tx-bits-per-second=4500000");
                            Send(s, "!done");
                            break;
                        default:
                            Send(s, "!trap", "=message=no such command");
                            Send(s, "!done");
                            break;
                    }
                }
            }
            catch
            {
                // client went away
            }
        }

        private static List<string>? ReadSentence(Stream s)
        {
            var words = new List<string>();
            while (true)
            {
                int first = s.ReadByte();
                if (first < 0) return null;
                int len = RouterOsProtocol.DecodeLength(new Func<int>(() =>
                {
                    if (first >= 0) { int f = first; first = -1; return f; }
                    int b = s.ReadByte();
                    if (b < 0) throw new EndOfStreamException();
                    return b;
                }));
                if (len == 0) return words;
                var buf = new byte[len];
                int off = 0;
                while (off < len) { int n = s.Read(buf, off, len - off); if (n <= 0) return null; off += n; }
                words.Add(Encoding.UTF8.GetString(buf));
            }
        }

        private static void Send(Stream s, params string[] words)
        {
            var b = RouterOsProtocol.EncodeSentence(words);
            s.Write(b, 0, b.Length);
        }

        public void Dispose() => _listener.Stop();
    }

    private static async Task MikroTikModern(Action<bool, string> check)
    {
        using var router = new FakeRouter(legacy: false, password: "rahasia");
        using var c = new MikroTikClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await c.ConnectAsync("127.0.0.1", router.Port, false, true, cts.Token);
        await c.LoginAsync("monitor", "rahasia", cts.Token);
        check(router.Received[0].SequenceEqual(new[] { "/login", "=name=monitor", "=password=rahasia" }), "mikrotik: modern login words");
        var res = await c.CommandAsync(new[] { "/system/resource/print" }, cts.Token);
        check(res.Count == 2 && res[0]["cpu-load"] == "37" && res[0]["board-name"] == "hAP ac^2", "mikrotik: resource print parsed");
        check(res[0].Keys.Any(k => k.Length == 300), "mikrotik: long word (2-byte length) parsed");
        var ident = await c.CommandAsync(new[] { "/system/identity/print" }, cts.Token);
        check(ident[0]["name"] == "MikroTik-Kampus", "mikrotik: identity");
        var iface = await c.CommandAsync(new[] { "/interface/print", "?name=ether1", "=.proplist=name,running,disabled" }, cts.Token);
        check(iface[0]["running"] == "false" && iface[0][".id"] == "*1", "mikrotik: interface print with .id");
        var tr = await c.CommandAsync(new[] { "/interface/monitor-traffic", "=interface=ether1", "=once=" }, cts.Token);
        check(tr[0]["rx-bits-per-second"] == "12300000", "mikrotik: traffic");
        try
        {
            await c.CommandAsync(new[] { "/foo/bar" }, cts.Token);
            check(false, "mikrotik: trap should throw");
        }
        catch (MikroTikException ex)
        {
            check(ex.Message == "no such command", "mikrotik: trap message");
        }
        // connection still usable after a trap
        var again = await c.CommandAsync(new[] { "/system/identity/print" }, cts.Token);
        check(again[0]["name"] == "MikroTik-Kampus", "mikrotik: usable after trap");
        check(RouterOsProtocol.ParseUptime(res[0]["uptime"]) == new TimeSpan(9, 3, 4, 5), "mikrotik: uptime");
    }

    private static async Task MikroTikLegacy(Action<bool, string> check)
    {
        using var router = new FakeRouter(legacy: true, password: "lama123");
        using var c = new MikroTikClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await c.ConnectAsync("127.0.0.1", router.Port, false, true, cts.Token);
        await c.LoginAsync("admin", "lama123", cts.Token);
        check(router.Received.Count == 2 && router.Received[1][2].StartsWith("=response=00"), "mikrotik: legacy challenge login");
        var ident = await c.CommandAsync(new[] { "/system/identity/print" }, cts.Token);
        check(ident[0]["name"] == "MikroTik-Kampus", "mikrotik: legacy session works");
    }

    private static async Task MikroTikBadPassword(Action<bool, string> check)
    {
        using var router = new FakeRouter(legacy: false, password: "benar");
        using var c = new MikroTikClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await c.ConnectAsync("127.0.0.1", router.Port, false, true, cts.Token);
        try
        {
            await c.LoginAsync("admin", "salah", cts.Token);
            check(false, "mikrotik: bad password must throw");
        }
        catch (MikroTikException ex)
        {
            check(ex.Message.Contains("invalid user name or password"), "mikrotik: bad password message");
        }
        // Connection refused
        using var c2 = new MikroTikClient();
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        try
        {
            await c2.ConnectAsync("127.0.0.1", port, false, true, cts.Token);
            check(false, "mikrotik: refused should throw");
        }
        catch (SocketException se)
        {
            check(se.SocketErrorCode == SocketError.ConnectionRefused, "mikrotik: connection refused detected");
        }
    }

    // ------------------------------------------------------------------ local HTTP(S) servers for SiteProbe

    private static X509Certificate2 SelfSigned(DateTimeOffset notAfter)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        req.CertificateExtensions.Add(san.Build());
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), notAfter);
        return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx, "p"), "p");
    }

    private static int Serve(string response, X509Certificate2? cert, int connections)
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < connections; i++)
            {
                try
                {
                    using var c = await l.AcceptTcpClientAsync();
                    Stream s = c.GetStream();
                    if (cert != null)
                    {
                        var tls = new SslStream(s);
                        await tls.AuthenticateAsServerAsync(cert);
                        s = tls;
                    }
                    var buf = new byte[4096];
                    int read = await s.ReadAsync(buf);
                    if (read == 0) continue;
                    var bytes = Encoding.ASCII.GetBytes(response);
                    await s.WriteAsync(bytes);
                    await s.FlushAsync();
                }
                catch { /* ignore */ }
            }
            l.Stop();
        });
        return port;
    }

    private static async Task SiteProbeTests(Action<bool, string> check)
    {
        var notAfter = DateTimeOffset.UtcNow.AddDays(10).AddHours(1);
        using var cert = SelfSigned(notAfter);
        int httpsPort = Serve("HTTP/1.1 303 See Other\r\nLocation: /login/index.php\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", cert, 1);
        var r = await SiteProbe.CheckAsync(new WebsiteTarget { Name = "LMS", Url = $"https://localhost:{httpsPort}/", CheckSsl = true }, CancellationToken.None);
        check(r.Up && !r.Warn && r.Detail.StartsWith("HTTP 303"), "probe: redirect counts as up (" + r.Detail + ")");
        check(r.CertNotAfterUtc.HasValue && Math.Abs((r.CertNotAfterUtc.Value - notAfter.UtcDateTime).TotalMinutes) < 2, "probe: certificate expiry captured");
        check(r.CertInvalid, "probe: self-signed flagged invalid");
        check(r.CheckedSsl, "probe: ssl checked");

        int httpPort = Serve("HTTP/1.1 503 Service Unavailable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", null, 1);
        var r2 = await SiteProbe.CheckAsync(new WebsiteTarget { Url = $"http://127.0.0.1:{httpPort}/" }, CancellationToken.None);
        check(!r2.Up && r2.Detail.StartsWith("HTTP 503") && !r2.CheckedSsl, "probe: 503 is down, http has no ssl");

        int notFound = Serve("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", null, 1);
        var r3 = await SiteProbe.CheckAsync(new WebsiteTarget { Url = $"http://127.0.0.1:{notFound}/x" }, CancellationToken.None);
        check(r3.Up && r3.Warn, "probe: 404 is warning");

        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int closed = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        var r4 = await SiteProbe.CheckAsync(new WebsiteTarget { Url = $"http://127.0.0.1:{closed}/" }, CancellationToken.None);
        check(!r4.Up && r4.Detail == "Koneksi gagal", "probe: refused is down (" + r4.Detail + ")");

        check(SiteProbe.Normalize("lms.example.sch.id") == "https://lms.example.sch.id", "probe: normalize adds https");
        check(SiteProbe.HostOf("https://lms.example.sch.id/login") == "lms.example.sch.id", "probe: host");
    }
}
