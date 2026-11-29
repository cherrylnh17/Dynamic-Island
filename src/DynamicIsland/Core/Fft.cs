using System;

namespace DynamicIsland.Core;

/// <summary>In-place radix-2 FFT plus helpers to turn audio into visualizer bands.</summary>
public static class Fft
{
    public static void Transform(float[] re, float[] im)
    {
        int n = re.Length;
        if (n != im.Length || (n & (n - 1)) != 0) throw new ArgumentException("Panjang harus pangkat 2");

        // Bit reversal
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            float wRe = (float)Math.Cos(ang), wIm = (float)Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                float curRe = 1, curIm = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = i + k + len / 2;
                    float tRe = re[b] * curRe - im[b] * curIm;
                    float tIm = re[b] * curIm + im[b] * curRe;
                    re[b] = re[a] - tRe; im[b] = im[a] - tIm;
                    re[a] += tRe; im[a] += tIm;
                    float nRe = curRe * wRe - curIm * wIm;
                    curIm = curRe * wIm + curIm * wRe;
                    curRe = nRe;
                }
            }
        }
    }

    /// <summary>
    /// Converts mono samples into <paramref name="bands"/> log-spaced levels in 0..1.
    /// </summary>
    public static void ToBands(float[] samples, int sampleRate, float[] bands, float[] reBuf, float[] imBuf)
    {
        int n = reBuf.Length;
        for (int i = 0; i < n; i++)
        {
            float w = 0.5f * (1 - (float)Math.Cos(2 * Math.PI * i / (n - 1))); // Hann
            reBuf[i] = (i < samples.Length ? samples[i] : 0f) * w;
            imBuf[i] = 0;
        }
        Transform(reBuf, imBuf);

        double fMin = 50, fMax = Math.Min(14000, sampleRate / 2.0);
        int count = bands.Length;
        for (int b = 0; b < count; b++)
        {
            double f0 = fMin * Math.Pow(fMax / fMin, (double)b / count);
            double f1 = fMin * Math.Pow(fMax / fMin, (double)(b + 1) / count);
            int i0 = Math.Max(1, (int)(f0 * n / sampleRate));
            int i1 = Math.Max(i0 + 1, (int)(f1 * n / sampleRate));
            i1 = Math.Min(i1, n / 2);
            double sum = 0;
            for (int i = i0; i < i1; i++) sum += Math.Sqrt(reBuf[i] * reBuf[i] + imBuf[i] * imBuf[i]);
            double mag = sum / Math.Max(1, i1 - i0) / (n / 4.0);
            // dB scale: -60 dB .. 0 dB -> 0..1
            double db = 20 * Math.Log10(mag + 1e-9);
            bands[b] = (float)Math.Clamp((db + 60) / 60, 0, 1);
        }
    }
}
