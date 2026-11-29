using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

// ============================================================================ MikroTik RouterOS API

/// <summary>Small RouterOS API client (port 8728, or 8729 with TLS). Supports post-6.43 and legacy MD5 login.</summary>
public sealed class MikroTikClient : IDisposable
{
    private TcpClient? _tcp;
    private Stream? _stream;

    public bool Connected => _tcp?.Connected == true && _stream != null;

    public async Task ConnectAsync(string host, int port, bool ssl, bool allowInvalidCert, CancellationToken ct)
    {
        Dispose();
        _tcp = new TcpClient { NoDelay = true, ReceiveTimeout = 10000, SendTimeout = 10000 };
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            await _tcp.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
        }
        Stream s = _tcp.GetStream();
        if (ssl)
        {
            var tls = new SslStream(s, false, (_, _, _, errors) => allowInvalidCert || errors == SslPolicyErrors.None);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, ct).ConfigureAwait(false);
            s = tls;
        }
        _stream = s;
    }

    public async Task LoginAsync(string user, string password, CancellationToken ct)
    {
        var reply = await CommandAsync(new[] { "/login", "=name=" + user, "=password=" + password }, ct).ConfigureAwait(false);
        var done = reply.LastOrDefault();
        if (done != null && done.TryGetValue("ret", out var challengeHex) && !string.IsNullOrEmpty(challengeHex))
        {
            // RouterOS < 6.43: MD5 challenge-response
            var challenge = Convert.FromHexString(challengeHex);
            var data = new byte[1 + Encoding.UTF8.GetByteCount(password) + challenge.Length];
            data[0] = 0;
            Encoding.UTF8.GetBytes(password, 0, password.Length, data, 1);
            Buffer.BlockCopy(challenge, 0, data, data.Length - challenge.Length, challenge.Length);
            var hash = MD5.HashData(data);
            await CommandAsync(new[] { "/login", "=name=" + user, "=response=00" + Convert.ToHexString(hash).ToLowerInvariant() }, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Sends one command and returns the attribute maps of every !re sentence plus the final !done.</summary>
    public async Task<List<Dictionary<string, string>>> CommandAsync(IEnumerable<string> words, CancellationToken ct)
    {
        if (_stream == null) throw new InvalidOperationException(L.T("Belum tersambung"));
        var bytes = RouterOsProtocol.EncodeSentence(words);
        await _stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await _stream.FlushAsync(ct).ConfigureAwait(false);

        var rows = new List<Dictionary<string, string>>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (true)
        {
            var sentence = await ReadSentenceAsync(timeout.Token).ConfigureAwait(false);
            if (sentence.Count == 0) continue;
            var type = sentence[0];
            var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var w in sentence.Skip(1))
                if (RouterOsProtocol.TryParseAttribute(w, out var k, out var v)) attrs[k] = v;
            switch (type)
            {
                case "!re":
                    rows.Add(attrs);
                    break;
                case "!done":
                    rows.Add(attrs);
                    return rows;
                case "!trap":
                    // drain until !done
                    var msg = attrs.TryGetValue("message", out var m) ? m : L.T("Perintah ditolak router");
                    while (true)
                    {
                        var s2 = await ReadSentenceAsync(timeout.Token).ConfigureAwait(false);
                        if (s2.Count > 0 && s2[0] == "!done") break;
                    }
                    throw new MikroTikException(msg);
                case "!fatal":
                    throw new MikroTikException(sentence.Count > 1 ? sentence[1] : L.T("Koneksi ditutup router"));
            }
        }
    }

    private async Task<List<string>> ReadSentenceAsync(CancellationToken ct)
    {
        var words = new List<string>();
        while (true)
        {
            int len = await ReadLengthAsync(ct).ConfigureAwait(false);
            if (len == 0) return words;
            if (len > 1_000_000) throw new InvalidDataException("Kata RouterOS terlalu panjang");
            var buf = new byte[len];
            await ReadExactAsync(buf, ct).ConfigureAwait(false);
            words.Add(Encoding.UTF8.GetString(buf));
        }
    }

    private async Task<int> ReadLengthAsync(CancellationToken ct)
    {
        var one = new byte[1];
        await ReadExactAsync(one, ct).ConfigureAwait(false);
        int first = one[0];
        int extra = (first & 0x80) == 0 ? 0 : (first & 0xC0) == 0x80 ? 1 : (first & 0xE0) == 0xC0 ? 2 : (first & 0xF0) == 0xE0 ? 3 : 4;
        var rest = new byte[extra];
        if (extra > 0) await ReadExactAsync(rest, ct).ConfigureAwait(false);
        int idx = 0;
        bool firstTaken = false;
        return RouterOsProtocol.DecodeLength(() =>
        {
            if (!firstTaken)
            {
                firstTaken = true;
                return first;
            }
            return rest[idx++];
        });
    }

    private async Task ReadExactAsync(byte[] buf, CancellationToken ct)
    {
        int off = 0;
        while (off < buf.Length)
        {
            int n = await _stream!.ReadAsync(buf.AsMemory(off), ct).ConfigureAwait(false);
            if (n <= 0) throw new IOException(L.T("Koneksi router terputus"));
            off += n;
        }
    }

    public void Dispose()
    {
        try { _stream?.Dispose(); } catch { /* ignore */ }
        try { _tcp?.Dispose(); } catch { /* ignore */ }
        _stream = null;
        _tcp = null;
    }
}

public sealed class MikroTikException : Exception
{
    public MikroTikException(string message) : base(message) { }
}
