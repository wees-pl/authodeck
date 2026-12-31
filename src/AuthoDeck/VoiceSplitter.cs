using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;

namespace AuthoDeck;

/// <summary>A voice without its music. First is the place of its first sample in the track.</summary>
public sealed record VoicePart(int First, float[] Left, float[] Right);

/// <summary>
/// Takes the voice out of a stretch of a song, clean enough to play alone. It uses Mel-Band RoFormer, with the weights of
/// Kimberley Jensen (MIT licence), converted to ONNX by audiojs. It is far slower than Spleeter, so it only gets the seconds that are needed.
/// </summary>
public static class VoiceSplitter
{
    private const string Address = "https://huggingface.co/audiojs/mel-roformer/resolve/c1aba02c00a0bee852d6754fe6ede8164f90a4b3/mel-roformer.fp16.onnx";
    private const string Hash = "adcbbb826f12453fbb86652b503242d565a9c81cdef1bca2fe0e54752eba91ef";
    private const int Rate = 44100, Size = 2048, Hop = 441, Bins = Size / 2 + 1, Frames = 801, Segment = (Frames - 1) * Hop; // 8 seconds
    private const int Edge = Segment / 8;            // each segment fades over its neighbour for 1 second
    private const double Around = 1.5;               // seconds of the song on each side, which the model needs to hear

    private static readonly object Turn = new();
    private static readonly ConditionalWeakTable<TrackAudio, List<VoicePart>> Done = [];

    /// <summary>Gets a line of text when something takes long.</summary>
    public static Action<string>? Say { get; set; } = Console.WriteLine;

    /// <summary>The voice between two places, in seconds. The same stretch of a track is only worked out once, and it stays in memory.</summary>
    /// <param name="spare">Seconds at both ends that a stretch from memory may lack.</param>
    public static VoicePart Split(TrackAudio audio, double from, double to, double spare = 0)
    {
        int first = Math.Max(0, (int)(from * audio.SampleRate)), last = Math.Min(audio.Length, (int)(to * audio.SampleRate));
        lock (Turn) // it uses every core already
        {
            var known = Done.GetOrCreateValue(audio);
            if (known.Find(p => p.First <= first + spare * audio.SampleRate && p.First + p.Left.Length >= last - spare * audio.SampleRate) is { } part) return part;
            var model = ModelFile();
            using var used = Usage.Time("voice-alone");
            Say?.Invoke($"Taking the voice out of {(last - first) / (double)audio.SampleRate:0} seconds of a song. This can take a minute.");
            int start = Math.Max(0, first - (int)(Around * audio.SampleRate)), end = Math.Min(audio.Length, last + (int)(Around * audio.SampleRate));
            var (left, right) = Run(model, Dsp.Resample(audio.Left[start..end], audio.SampleRate, Rate), Dsp.Resample(audio.Right[start..end], audio.SampleRate, Rate));
            (left, right) = (Dsp.Resample(left, Rate, audio.SampleRate), Dsp.Resample(right, Rate, audio.SampleRate));
            int skip = first - start, stop = Math.Min(left.Length, last - start);
            part = new VoicePart(first, left[skip..stop], right[skip..stop]);
            known.Add(part);
            return part;
        }
    }

    private static (float[] Left, float[] Right) Run(string model, float[] left, float[] right)
    {
        using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount - 1, 1, 12) };
        using var session = new InferenceSession(model, options);
        var length = left.Length;
        float[][] sides = [left, right], voice = [new float[length], new float[length]];
        var weight = new float[length];
        // The segments are spread evenly, so that the last one ends exactly with the sound.
        var count = length <= Segment ? 1 : (int)Math.Ceiling((double)(length - Segment) / (Segment - Edge)) + 1;
        for (var n = 0; n < count; n++)
        {
            var at = count == 1 ? 0 : (int)((long)n * (length - Segment) / (count - 1));
            var pieces = Piece(session, sides, at);
            for (var i = 0; i < Segment && at + i < length; i++)
            {
                var open = Math.Min(1f, Math.Min(n == 0 ? 1f : (i + 1f) / Edge, n == count - 1 ? 1f : (float)(Segment - i) / Edge));
                voice[0][at + i] += pieces[0][i] * open;
                voice[1][at + i] += pieces[1][i] * open;
                weight[at + i] += open;
            }
        }
        foreach (var side in voice)
            for (var i = 0; i < length; i++) side[i] /= weight[i];
        return (voice[0], voice[1]);
    }

    private static readonly float[] Window = [.. Enumerable.Range(0, Size).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size)))];

    /// <summary>One segment through the model. The spectrum goes in and out as left real, left imaginary, right real, right imaginary.</summary>
    private static float[][] Piece(InferenceSession session, float[][] sides, int at)
    {
        var x = new float[4 * Bins * Frames];
        Parallel.For(0, Frames, f =>
        {
            for (var side = 0; side < 2; side++)
            {
                float[] re = new float[Size], im = new float[Size];
                for (var i = 0; i < Size; i++) re[i] = Sample(sides[side], at, f * Hop - Size / 2 + i) * Window[i];
                Dsp.Fft(re, im);
                for (var k = 0; k < Bins; k++)
                {
                    x[(2 * side * Bins + k) * Frames + f] = re[k];
                    x[((2 * side + 1) * Bins + k) * Frames + f] = im[k];
                }
            }
        });
        using var input = OrtValue.CreateTensorValueFromMemory(x, [1, 4, Bins, Frames]);
        using var run = new RunOptions();
        using var output = session.Run(run, ["mix_spec"], [input], ["stems_spec"]);
        var y = output[0].GetTensorDataAsSpan<float>().ToArray();

        var parts = new float[2][];
        Parallel.For(0, 2, side =>
        {
            float[] sum = new float[Segment + Size], power = new float[Segment + Size];
            for (var f = 0; f < Frames; f++)
            {
                float[] re = new float[Size], im = new float[Size];
                for (var k = 0; k < Bins; k++)
                {
                    // The inverse transform of a real sound is the forward one of the conjugate.
                    float a = y[(2 * side * Bins + k) * Frames + f], b = y[((2 * side + 1) * Bins + k) * Frames + f];
                    (re[k], im[k]) = (a, -b);
                    if (k is > 0 and < Size / 2) (re[Size - k], im[Size - k]) = (a, b);
                }
                Dsp.Fft(re, im);
                for (var i = 0; i < Size; i++)
                {
                    sum[f * Hop + i] += re[i] / Size * Window[i];
                    power[f * Hop + i] += Window[i] * Window[i];
                }
            }
            parts[side] = new float[Segment];
            for (var i = 0; i < Segment; i++) parts[side][i] = sum[i + Size / 2] / Math.Max(power[i + Size / 2], 1e-6f);
        });
        return parts;

        // The sound is mirrored at the ends of a segment, and silent after the end of a short one.
        static float Sample(float[] side, int at, int i)
        {
            if (i < 0) i = -i;
            if (i >= Segment) i = 2 * Segment - 2 - i;
            return at + i < side.Length ? side[at + i] : 0;
        }
    }

    /// <summary>The model is 464 MB, so it is downloaded once, when it is needed for the first time.</summary>
    private static string ModelFile()
    {
        const string name = "voice-roformer.onnx";
        var beside = Path.Combine(AppContext.BaseDirectory, "models", name);
        if (File.Exists(beside)) return beside;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "AuthoDeck", "models");
        var file = Path.Combine(folder, name);
        if (File.Exists(file)) return file;

        Say?.Invoke("Downloading the voice model, 464 MB. This happens only once.");
        Directory.CreateDirectory(folder);
        var draft = $"{file}.{Environment.ProcessId}";
        try
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) })
            using (var reply = http.Send(new HttpRequestMessage(HttpMethod.Get, Address), HttpCompletionOption.ResponseHeadersRead))
            {
                reply.EnsureSuccessStatusCode();
                using var from = reply.Content.ReadAsStream();
                using var to = File.Create(draft);
                from.CopyTo(to);
            }
            using (var check = File.OpenRead(draft))
                if (!Convert.ToHexString(SHA256.HashData(check)).Equals(Hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The voice model did not arrive whole. Please try again.");
            File.Move(draft, file, overwrite: true);
        }
        finally { File.Delete(draft); }
        return file;
    }
}
