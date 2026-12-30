using Microsoft.ML.OnnxRuntime;

namespace AuthoDeck;

/// <summary>Makes the words of a short passage easier to hear: the voice gets louder and more even, and the music steps back.</summary>
public static class VoiceBoost
{
    private const int Rate = 44100;
    private const double Around = 6;      // seconds on each side that the voice model needs to hear
    private const double Fade = 0.01;     // seconds
    private const double MusicGain = 0.35; // -9 dB
    private const double MostGain = 4;    // +12 dB, or the leftovers of other instruments come up too

    /// <summary>A copy of the track with a clearer voice between two places, in seconds. Nothing else changes.</summary>
    /// <param name="strength">1 is the full effect and 0 is none.</param>
    public static TrackAudio Apply(TrackAudio audio, double from, double to, double strength = 1)
    {
        var rate = audio.SampleRate;
        int first = Math.Max(0, (int)((from - Around) * rate)), last = Math.Min(audio.Length, (int)((to + Around) * rate));
        var voice = Dsp.Resample(Voice(Dsp.Resample(audio.Left[first..last], rate, Rate), Dsp.Resample(audio.Right[first..last], rate, Rate)), Rate, rate);

        int start = Math.Max(first, (int)((from - Fade) * rate)), end = Math.Min(Math.Min(last, first + voice.Length), (int)((to + 2 * Fade) * rate));
        var level = Level(voice, rate);
        double mix = 0;
        for (var i = start; i < end; i++) mix += (audio.Left[i] * audio.Left[i] + audio.Right[i] * audio.Right[i]) / 2;
        mix = Math.Sqrt(mix / (end - start));
        // The loud parts of the voice become as loud as the whole song was, and the quiet parts follow half of the way.
        var loud = level[(start - first)..(end - first)].Order().ElementAt((end - start) * 9 / 10);

        var quieter = 1 - (1 - MusicGain) * strength;
        float[] left = [.. audio.Left], right = [.. audio.Right];
        for (var i = start; i < end; i++)
        {
            var own = level[i - first];
            var gain = Math.Clamp(mix / Math.Max(loud, 1e-6) * Math.Sqrt(loud / Math.Max(own, 1e-6)), 1, MostGain);
            gain = 1 + (gain - 1) * strength;
            var open = Math.Clamp(Math.Min(i - start, end - 1 - i) / (Fade * rate), 0, 1);
            var music = 1 - open * (1 - quieter);
            var extra = open * (gain - quieter) * voice[i - first];
            left[i] = (float)(left[i] * music + extra);
            right[i] = (float)(right[i] * music + extra);
        }
        return new TrackAudio { SampleRate = rate, Left = left, Right = right };
    }

    /// <summary>The voice of a stretch at 44.1 kHz, in mono. Quick, but with traces of the music.</summary>
    internal static float[] Voice(float[] left, float[] right)
    {
        InferenceSession Open(string name)
        {
            using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount - 1, 1, 8) };
            return new InferenceSession(Path.Combine(AppContext.BaseDirectory, "models", name), options);
        }
        using var used = Usage.Time("voice-places");
        using InferenceSession vocals = Open("vocals.onnx"), backing = Open("backing.onnx");
        return Stems.Split(left, right, [vocals, backing], 1024)[0];
    }

    /// <summary>The loudness around each sample, over 40 ms.</summary>
    private static double[] Level(float[] x, int rate)
    {
        var reach = rate / 50;
        var level = new double[x.Length];
        double sum = 0;
        for (var i = -reach; i < x.Length; i++)
        {
            if (i + reach < x.Length) sum += x[i + reach] * x[i + reach];
            if (i - reach - 1 >= 0) sum -= x[i - reach - 1] * x[i - reach - 1];
            if (i >= 0) level[i] = Math.Sqrt(Math.Max(0, sum) / (2 * reach + 1));
        }
        return level;
    }
}
