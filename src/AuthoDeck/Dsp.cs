namespace AuthoDeck;

/// <summary>Signal tools that the analysis needs: sample rate conversion and the Fourier transform.</summary>
public static class Dsp
{
    /// <summary>Converts the sample rate and removes everything the new rate cannot hold (windowed sinc).</summary>
    public static float[] Resample(float[] x, int from, int to)
    {
        if (from == to) return x;
        const int zeros = 16, steps = 512;
        var ratio = (double)from / to;
        var scale = Math.Max(1, ratio) / 0.94;
        var reach = (int)Math.Ceiling(zeros * scale);
        // One finely sampled kernel, read between its points.
        var kernel = new float[zeros * steps + 2];
        for (var i = 0; i < kernel.Length; i++)
        {
            var t = (double)i / steps;
            var window = t >= zeros ? 0 : 0.5 + 0.5 * Math.Cos(Math.PI * t / zeros);
            kernel[i] = (float)((t == 0 ? 1 : Math.Sin(Math.PI * t) / (Math.PI * t)) * window / scale);
        }
        var y = new float[(int)(x.Length / ratio)];
        Parallel.For(0, y.Length / 65536 + 1, block =>
        {
            for (var n = block * 65536; n < Math.Min(y.Length, (block + 1) * 65536); n++)
            {
                var centre = n * ratio;
                int first = Math.Max(0, (int)Math.Ceiling(centre - reach)), last = Math.Min(x.Length - 1, (int)(centre + reach));
                float sum = 0;
                for (var i = first; i <= last; i++)
                {
                    var p = (float)(Math.Abs(i - centre) / scale * steps);
                    var k = (int)p;
                    if (k + 1 < kernel.Length) sum += x[i] * (kernel[k] + (p - k) * (kernel[k + 1] - kernel[k]));
                }
                y[n] = sum;
            }
        });
        return y;
    }

    /// <summary>In-place Fourier transform. The length must be a power of two.</summary>
    public static void Fft(float[] re, float[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) ((re[i], re[j]), (im[i], im[j])) = ((re[j], re[i]), (im[j], im[i]));
        }
        for (var size = 2; size <= n; size <<= 1)
        {
            var half = size / 2;
            for (var k = 0; k < half; k++)
            {
                var (s, c) = Math.SinCos(-2 * Math.PI * k / size);
                float wr = (float)c, wi = (float)s;
                for (var a = k; a < n; a += size)
                {
                    var b = a + half;
                    float tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr;
                    (re[b], im[b]) = (re[a] - tr, im[a] - ti);
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }
}
