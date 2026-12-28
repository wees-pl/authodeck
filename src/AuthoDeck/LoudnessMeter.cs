namespace AuthoDeck;

/// <summary>
/// Measures loudness close to how people hear it (ITU-R BS.1770, the LUFS of streaming services). Deep bass counts less
/// than voices and hi-hats, and pauses do not count, so a quiet break does not make a song look quiet.
/// </summary>
public static class LoudnessMeter
{
    private const double Step = 0.1; // seconds. A block is four steps long.

    /// <summary>The loudness of a stretch in LUFS, or negative infinity when it is silent. From and to are in seconds.</summary>
    public static double Lufs(TrackAudio audio, double from = 0, double to = double.MaxValue)
    {
        int first = (int)(Math.Max(0, from) * audio.SampleRate), last = (int)Math.Min(audio.Length, to * audio.SampleRate);
        return Gated(Steps(audio.SampleRate, last - first, i => audio.Left[first + i], i => audio.Right[first + i]));
    }

    /// <summary>The same as a factor, for comparing two sounds: twice the value is 6 dB louder.</summary>
    public static double Level(TrackAudio audio, double from, double to) => Math.Pow(10, Lufs(audio, from, to) / 20);

    /// <summary>The loudness around every tenth of a second, over the given number of seconds. For checking a finished mix.</summary>
    public static double[] Curve(float[] stereo, int sampleRate, double seconds = 3)
    {
        var steps = Steps(sampleRate, stereo.Length / 2, i => stereo[2 * i], i => stereo[2 * i + 1]);
        var half = Math.Max(1, (int)(seconds / Step / 2));
        return [.. steps.Select((_, i) => ToLufs(steps[Math.Max(0, i - half)..Math.Min(steps.Length, i + half)].Average()))];
    }

    private static double ToLufs(double power) => -0.691 + 10 * Math.Log10(power);

    private static double Gated(double[] steps)
    {
        if (steps.Length == 0) return double.NegativeInfinity;
        var blocks = steps.Length < 4 ? [steps.Average()] : Enumerable.Range(0, steps.Length - 3).Select(i => (steps[i] + steps[i + 1] + steps[i + 2] + steps[i + 3]) / 4).ToArray();
        var heard = blocks.Where(p => ToLufs(p) > -70).ToArray();
        if (heard.Length == 0) return double.NegativeInfinity;
        var gate = heard.Average() / 10; // 10 dB below the average
        return ToLufs(heard.Where(p => p > gate).Average());
    }

    /// <summary>The power of both channels after the two filters of the standard, for each tenth of a second.</summary>
    private static double[] Steps(int rate, int length, Func<int, float> left, Func<int, float> right)
    {
        var size = (int)(rate * Step);
        var power = new double[Math.Max(0, length / size)];
        foreach (var channel in new[] { left, right })
        {
            Filter head = Filter.Shelf(rate), low = Filter.HighPass(rate);
            for (var s = 0; s < power.Length; s++)
            {
                double sum = 0;
                for (var i = s * size; i < (s + 1) * size; i++)
                {
                    var y = low.Next(head.Next(channel(i)));
                    sum += y * y;
                }
                power[s] += sum / size;
            }
        }
        return power;
    }

    /// <summary>The filters of BS.1770, worked out for any sample rate.</summary>
    private sealed class Filter(double b0, double b1, double b2, double a1, double a2)
    {
        private double _z1, _z2;

        /// <summary>The head makes high sounds about 4 dB louder.</summary>
        public static Filter Shelf(double rate)
        {
            const double q = 0.7071752369554196;
            double k = Math.Tan(Math.PI * 1681.974450955533 / rate), high = Math.Pow(10, 3.999843853973347 / 20), band = Math.Pow(high, 0.4996667741545416);
            var a0 = 1 + k / q + k * k;
            return new((high + band * k / q + k * k) / a0, 2 * (k * k - high) / a0, (high - band * k / q + k * k) / a0, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
        }

        /// <summary>Very deep sounds hardly count.</summary>
        public static Filter HighPass(double rate)
        {
            const double q = 0.5003270373238773;
            var k = Math.Tan(Math.PI * 38.13547087602444 / rate);
            var a0 = 1 + k / q + k * k;
            return new(1, -2, 1, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
        }

        public double Next(double x)
        {
            var y = b0 * x + _z1;
            _z1 = b1 * x - a1 * y + _z2;
            _z2 = b2 * x - a2 * y;
            return y;
        }
    }
}
