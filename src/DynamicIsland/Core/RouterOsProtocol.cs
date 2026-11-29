using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DynamicIsland.Core;

/// <summary>MikroTik RouterOS API wire format (length-prefixed words, sentences end with an empty word).</summary>
public static class RouterOsProtocol
{
    public static byte[] EncodeLength(int len)
    {
        if (len < 0) throw new ArgumentOutOfRangeException(nameof(len));
        if (len < 0x80) return new[] { (byte)len };
        if (len < 0x4000) return new[] { (byte)((len >> 8) | 0x80), (byte)len };
        if (len < 0x200000) return new[] { (byte)((len >> 16) | 0xC0), (byte)(len >> 8), (byte)len };
        if (len < 0x10000000) return new[] { (byte)((len >> 24) | 0xE0), (byte)(len >> 16), (byte)(len >> 8), (byte)len };
        return new byte[] { 0xF0, (byte)(len >> 24), (byte)(len >> 16), (byte)(len >> 8), (byte)len };
    }

    /// <summary>Decodes a length prefix. <paramref name="readByte"/> must return 0..255 or throw at end of stream.</summary>
    public static int DecodeLength(Func<int> readByte)
    {
        int b = readByte();
        if ((b & 0x80) == 0) return b;
        if ((b & 0xC0) == 0x80) return ((b & 0x3F) << 8) | readByte();
        if ((b & 0xE0) == 0xC0) return ((b & 0x1F) << 16) | (readByte() << 8) | readByte();
        if ((b & 0xF0) == 0xE0) return ((b & 0x0F) << 24) | (readByte() << 16) | (readByte() << 8) | readByte();
        if ((b & 0xF8) == 0xF0) return (readByte() << 24) | (readByte() << 16) | (readByte() << 8) | readByte();
        throw new InvalidDataException("Panjang kata RouterOS tidak valid");
    }

    public static byte[] EncodeSentence(IEnumerable<string> words)
    {
        using var ms = new MemoryStream();
        foreach (var w in words)
        {
            var bytes = Encoding.UTF8.GetBytes(w);
            var len = EncodeLength(bytes.Length);
            ms.Write(len, 0, len.Length);
            ms.Write(bytes, 0, bytes.Length);
        }
        ms.WriteByte(0);
        return ms.ToArray();
    }

    /// <summary>Parses "=key=value" (or ".tag=x", "=message=...") into key/value.</summary>
    public static bool TryParseAttribute(string word, out string key, out string value)
    {
        key = value = "";
        if (word.Length < 2) return false;
        if (word[0] == '=')
        {
            int i = word.IndexOf('=', 1);
            if (i < 0) { key = word.Substring(1); return true; }
            key = word.Substring(1, i - 1);
            value = word.Substring(i + 1);
            return true;
        }
        if (word[0] == '.')
        {
            int i = word.IndexOf('=');
            if (i < 0) return false;
            key = word.Substring(0, i);
            value = word.Substring(i + 1);
            return true;
        }
        return false;
    }

    /// <summary>Parses RouterOS uptime like "1w2d3h4m5s" into a TimeSpan.</summary>
    public static TimeSpan ParseUptime(string s)
    {
        if (string.IsNullOrEmpty(s)) return TimeSpan.Zero;
        long total = 0, num = 0;
        foreach (var ch in s)
        {
            if (char.IsDigit(ch)) { num = num * 10 + (ch - '0'); continue; }
            total += ch switch
            {
                'w' => num * 7 * 86400,
                'd' => num * 86400,
                'h' => num * 3600,
                'm' => num * 60,
                's' => num,
                _ => 0,
            };
            num = 0;
        }
        // Newer versions may show "1d02:03:04" — handle trailing hh:mm:ss.
        int colon = s.IndexOf(':');
        if (colon > 0)
        {
            var tail = s;
            int dIdx = s.LastIndexOfAny(new[] { 'd', 'w' });
            if (dIdx >= 0) tail = s.Substring(dIdx + 1);
            if (TimeSpan.TryParse(tail, out var ts))
            {
                total = 0;
                var head = dIdx >= 0 ? s.Substring(0, dIdx + 1) : "";
                total += (long)ParseUptime(head).TotalSeconds + (long)ts.TotalSeconds;
            }
        }
        return TimeSpan.FromSeconds(total);
    }
}
