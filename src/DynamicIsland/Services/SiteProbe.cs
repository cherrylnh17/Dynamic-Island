using System;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>One HTTP(S) health check: status code, response time and certificate expiry. No UI dependencies.</summary>
public static class SiteProbe
{
    public static string HostOf(string url)
    {
        try { return new Uri(url).Host; }
        catch { return url; }
    }

    public static string Normalize(string url)
    {
        url = (url ?? "").Trim();
        if (url.Length > 0 && !url.Contains("://")) url = "https://" + url;
        return url;
    }

    public sealed record Result(string Key, bool Up, bool Warn, string Detail, DateTime? CertNotAfterUtc, bool CertInvalid, bool CheckedSsl);


    public static async Task<Result> CheckAsync(WebsiteTarget t, CancellationToken ct)
    {
        var url = Normalize(t.Url);
        var key = url.ToLowerInvariant();
        DateTime? notAfter = null;
        bool certInvalid = false;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.Zero,
            UseCookies = false,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, cert, _, errors) =>
                {
                    if (cert != null)
                    {
                        try
                        {
                            notAfter = cert is X509Certificate2 c2
                                ? c2.NotAfter.ToUniversalTime()
                                : DateTime.Parse(cert.GetExpirationDateString(), System.Globalization.CultureInfo.CurrentCulture).ToUniversalTime();
                        }
                        catch { /* ignore */ }
                    }
                    certInvalid = errors != SslPolicyErrors.None;
                    return true; // we still want the HTTP status; certificate problems are reported separately
                },
            },
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) DynamicIsland/1.0");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            var ms = sw.ElapsedMilliseconds;
            bool up = code < 500;
            bool warn = code >= 400 && code < 500;
            return new Result(key, up, warn, $"HTTP {code} • {ms} ms", notAfter, certInvalid, t.CheckSsl && url.StartsWith("https", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            string detail = ex switch
            {
                TaskCanceledException => "Timeout",
                HttpRequestException { InnerException: SocketException se } => se.SocketErrorCode == SocketError.HostNotFound ? L.T("Domain tidak ditemukan") : L.T("Koneksi gagal"),
                HttpRequestException => L.T("Koneksi gagal"),
                _ => ex.GetType().Name,
            };
            return new Result(key, false, false, detail, notAfter, certInvalid, t.CheckSsl && url.StartsWith("https", StringComparison.OrdinalIgnoreCase));
        }
    }
}
