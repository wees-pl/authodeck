using Microsoft.ML.OnnxRuntime;

namespace AuthoDeck;

/// <summary>
/// Spleeter by Deezer (MIT licence), the version with four parts. Splits a track into bass, drums, everything else and voice.
/// The parts are mono and stay in memory, because only the section model listens to them.
/// </summary>
public static class Stems
{
    public static readonly string[] Names = ["bass", "drums", "other", "vocals"];
    private const int Size = 4096, Hop = 1024, Chunk = 512;

    /// <param name="left">Left channel at 44.1 kHz.</param>
    /// <param name="right">Right channel at 44.1 kHz.</param>
    /// <param name="models">One model for each name, in the same order.</param>
    /// <param name="bins">How many frequencies the models read: 1024 reaches 11 kHz and 1536 reaches 16 kHz.</param>
    public static float[][] Split(float[] left, float[] right, InferenceSession[] models, int bins)
    {
        const int half = Size / 2;
        var frames = (left.Length + Size - 1) / Hop + 1;
        var window = Enumerable.Range(0, Size).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size))).ToArray();
        var parts = models.Select(_ => new float[left.Length]).ToArray();
        var x = new float[2 * Chunk * bins];
        float[][] res = new float[Chunk][], ims = new float[Chunk][];

        for (var start = 0; start < frames; start += Chunk)
        {
            var count = Math.Min(Chunk, frames - start);
            Array.Clear(x);
            Parallel.For(0, count, f =>
            {
                float[] re = new float[Size], im = new float[Size];
                var at = (start + f) * Hop - (Size - Hop);
                for (var i = Math.Max(0, -at); i < Size && at + i < left.Length; i++) (re[i], im[i]) = (left[at + i] * window[i], right[at + i] * window[i]);
                Dsp.Fft(re, im);
                for (var k = 0; k < bins; k++)
                {
                    var (ar, ai, br, bi) = Channels(re, im, k);
                    x[f * bins + k] = MathF.Sqrt(ar * ar + ai * ai);
                    x[(Chunk + f) * bins + k] = MathF.Sqrt(br * br + bi * bi);
                }
                (res[f], ims[f]) = (re, im);
            });

            using var input = OrtValue.CreateTensorValueFromMemory(x, [2, 1, Chunk, bins]);
            using var run = new RunOptions();
            var energy = new float[models.Length][];
            for (var m = 0; m < models.Length; m++)
            {
                using var y = models[m].Run(run, ["x"], [input], ["y"]);
                var values = y[0].GetTensorDataAsSpan<float>().ToArray();
                for (var i = 0; i < values.Length; i++) values[i] = float.IsFinite(values[i]) ? values[i] * values[i] : 1e6f; // half precision can overflow on loud sound
                energy[m] = values;
            }

            var pieces = new float[count][][];
            Parallel.For(0, count, f =>
            {
                // One mono spectrum for each part. Two parts share a transform, as its real and its imaginary half.
                var spectra = models.Select(_ => (Re: new float[half + 1], Im: new float[half + 1])).ToArray();
                float[,] top = new float[models.Length, 2];
                for (var k = 0; k <= half; k++)
                {
                    var (ar, ai, br, bi) = Channels(res[f], ims[f], k);
                    int l = f * bins + k, r = (Chunk + f) * bins + k;
                    float sumL = 1e-10f, sumR = 1e-10f;
                    if (k < bins) foreach (var e in energy) { sumL += e[l]; sumR += e[r]; }
                    for (var m = 0; m < models.Length; m++)
                    {
                        float shareL, shareR;
                        if (k < bins)
                        {
                            shareL = (energy[m][l] + 1e-10f / models.Length) / sumL;
                            shareR = (energy[m][r] + 1e-10f / models.Length) / sumR;
                            top[m, 0] += shareL / bins;
                            top[m, 1] += shareR / bins;
                        }
                        else (shareL, shareR) = (top[m, 0], top[m, 1]); // above the reach of the model: its average, as in Spleeter
                        spectra[m].Re[k] = (ar * shareL + br * shareR) / 2;
                        spectra[m].Im[k] = (ai * shareL + bi * shareR) / 2;
                    }
                }
                pieces[f] = new float[models.Length][];
                for (var m = 0; m < models.Length; m += 2)
                {
                    float[] re = new float[Size], im = new float[Size];
                    var (a, b) = (spectra[m], m + 1 < models.Length ? spectra[m + 1] : (Re: new float[half + 1], Im: new float[half + 1]));
                    for (var k = 0; k <= half; k++)
                    {
                        // The inverse transform is the forward one of the conjugate.
                        re[k] = a.Re[k] - b.Im[k];
                        im[k] = -(a.Im[k] + b.Re[k]);
                        if (k is 0 or half) continue;
                        re[Size - k] = a.Re[k] + b.Im[k];
                        im[Size - k] = -(-a.Im[k] + b.Re[k]);
                    }
                    Dsp.Fft(re, im);
                    for (var i = 0; i < Size; i++) (re[i], im[i]) = (re[i] * window[i] / Size / 1.5f, -im[i] * window[i] / Size / 1.5f);
                    pieces[f][m] = re;
                    if (m + 1 < models.Length) pieces[f][m + 1] = im;
                }
            });
            Parallel.For(0, models.Length, m =>
            {
                for (var f = 0; f < count; f++)
                {
                    var at = (start + f) * Hop - (Size - Hop);
                    for (var i = Math.Max(0, -at); i < Size && at + i < left.Length; i++) parts[m][at + i] += pieces[f][m][i];
                }
            });
        }
        return parts;
    }

    /// <summary>One complex transform carries both channels. Its symmetric parts separate them again.</summary>
    private static (float Ar, float Ai, float Br, float Bi) Channels(float[] re, float[] im, int k)
    {
        var m = (Size - k) % Size;
        return ((re[k] + re[m]) / 2, (im[k] - im[m]) / 2, (im[k] + im[m]) / 2, (re[m] - re[k]) / 2);
    }
}
