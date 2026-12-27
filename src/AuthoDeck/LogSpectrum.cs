namespace AuthoDeck;

/// <summary>The picture of a sound that the section model was trained on: 81 pitch bands, 100 times a second.</summary>
public static class LogSpectrum
{
    public const int Bands = 81, FramesPerSecond = 100;
    private const int Rate = 44100, Size = 2048, Hop = Rate / FramesPerSecond, Bins = Size / 2;

    private static readonly (int Start, float[] Weights)[] Filters = MakeFilters();
    private static readonly float[] Window = [.. Enumerable.Range(0, Size).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1))))];

    public static int Frames(int samples) => (samples + Hop - 1) / Hop;

    /// <summary>Writes one row of 81 numbers for each frame.</summary>
    public static void Read(float[] wave, Memory<float> into) => Parallel.For(0, Frames(wave.Length), f =>
    {
        float[] re = new float[Size], im = new float[Size];
        var at = f * Hop - Size / 2; // the frame is centred on its time
        for (var i = Math.Max(0, -at); i < Size && at + i < wave.Length; i++) re[i] = wave[at + i] * Window[i];
        Dsp.Fft(re, im);
        var row = into.Span.Slice(f * Bands, Bands);
        for (var b = 0; b < Bands; b++)
        {
            var (start, weights) = Filters[b];
            float sum = 0;
            for (var i = 0; i < weights.Length; i++) sum += weights[i] * MathF.Sqrt(re[start + i] * re[start + i] + im[start + i] * im[start + i]);
            row[b] = MathF.Log10(sum + 1);
        }
    });

    /// <summary>Triangles, 12 to an octave from 30 Hz to 17 kHz, each with a total weight of 1.</summary>
    private static (int, float[])[] MakeFilters()
    {
        const double low = 30, high = 17000, tuning = 440;
        List<int> centres = [];
        for (var n = (int)Math.Floor(Math.Log2(low / tuning) * 12); n < Math.Ceiling(Math.Log2(high / tuning) * 12); n++)
        {
            var hz = tuning * Math.Pow(2, n / 12.0);
            if (hz < low || hz > high) continue;
            var bin = Math.Clamp((int)Math.Round(hz * Size / Rate), 0, Bins - 1);
            if (centres.Count == 0 || centres[^1] != bin) centres.Add(bin); // low notes can share a bin
        }
        var filters = new (int, float[])[centres.Count - 2];
        for (var i = 0; i < filters.Length; i++)
        {
            int start = centres[i], centre = centres[i + 1], stop = centres[i + 2];
            if (stop - start < 2) (centre, stop) = (start, start + 1);
            var weights = new float[stop - start];
            for (var k = 0; k < weights.Length; k++)
                weights[k] = start + k < centre ? (float)k / (centre - start) : 1 - (float)(start + k - centre) / (stop - centre);
            var total = weights.Sum();
            filters[i] = (start, [.. weights.Select(w => w / total)]);
        }
        return filters.Length == Bands ? filters : throw new InvalidOperationException($"Expected {Bands} bands, got {filters.Length}.");
    }
}
