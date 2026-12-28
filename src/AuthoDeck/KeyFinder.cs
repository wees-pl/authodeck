using System.Numerics;
using Microsoft.ML.OnnxRuntime;

namespace AuthoDeck;

/// <summary>
/// The key of a song as chances, because even a good ear is not always sure. Index 0 is C major, 1 C minor, 2 D flat major and so on.
/// </summary>
public sealed class SongKey
{
    private static readonly string[] Tonics = ["C", "D flat", "D", "E flat", "E", "F", "G flat", "G", "A flat", "A", "B flat", "B"];

    /// <summary>Steps between two of the 24 keys, see <see cref="Keys.Distance(string?, string?)"/>.</summary>
    private static readonly int[,] Steps = MakeSteps();

    private readonly float[] _chances;

    public SongKey(float[] chances)
    {
        if (chances.Length != 24) throw new ArgumentException("A key needs 24 chances.");
        _chances = chances;
        Best = Array.IndexOf(chances, chances.Max());
    }

    public IReadOnlyList<float> Chances => _chances;

    private int Best { get; }

    /// <summary>The most likely key, written as on Audius: "A flat minor".</summary>
    public string Name => NameOf(Best);

    /// <summary>The same key on the Camelot wheel that DJs use: "1A".</summary>
    public string Camelot => $"{Keys.Number(Name)}{(Best % 2 == 0 ? "B" : "A")}";

    /// <summary>How likely the best key is right. In a test with 560 songs, 0.5 meant about 70% and 0.9 meant about 91%.</summary>
    public double Confidence => _chances[Best];

    /// <summary>
    /// The steps between two songs that can be expected when all chances are counted. Below 1.5 they usually sound right together,
    /// and from 2.5 on they usually clash. A song with an unclear key never gets close to 0.
    /// </summary>
    public static double Distance(SongKey a, SongKey b) => Distance(a, b, 0);

    /// <param name="shift">Semitones by which the first song is moved up.</param>
    public static double Distance(SongKey a, SongKey b, int shift)
    {
        double sum = 0;
        for (var i = 0; i < 24; i++)
            for (var j = 0; j < 24; j++)
                sum += a._chances[i] * b._chances[j] * Steps[(i + 2 * shift % 24 + 24) % 24, j];
        return sum;
    }

    /// <param name="Semitones">How far to move the first song, 0 when it is fine as it is.</param>
    /// <param name="Unmoved">The expected steps without a shift, see <see cref="Distance(SongKey, SongKey)"/>.</param>
    /// <param name="Moved">The expected steps with it.</param>
    public sealed record Shift(int Semitones, double Unmoved, double Moved);

    /// <summary>The pitch shift that makes the first song fit the second. A bigger shift changes the sound more, so it has to be clearly better.</summary>
    public static Shift ShiftToFit(SongKey moved, SongKey still, int most = 3)
    {
        var best = Enumerable.Range(-most, 2 * most + 1).MinBy(s => Distance(moved, still, s) + 0.3 * Math.Abs(s));
        return new(best, Distance(moved, still), Distance(moved, still, best));
    }

    public override string ToString() => $"{Name} ({Camelot}), {Confidence * 100:0}% sure";

    private static string NameOf(int index) => $"{Tonics[index / 2]} {(index % 2 == 0 ? "major" : "minor")}";

    private static int[,] MakeSteps()
    {
        var steps = new int[24, 24];
        for (var i = 0; i < 24; i++)
            for (var j = 0; j < 24; j++) steps[i, j] = Keys.Distance(NameOf(i), NameOf(j));
        return steps;
    }
}

/// <summary>
/// Finds the key of a song from its sound with drone-v2 (lvndry, MIT licence), a small neural network.
/// It looks at a picture of the sound with 24 pitch bands in every octave.
/// </summary>
public sealed class KeyFinder : IDisposable
{
    private const int Rate = 22050, Hop = 4096, Bands = 192, PerOctave = 24;
    private const double Lowest = 32.70319566257483; // C1 in Hz
    private const double Shortest = 8.0 * Hop / Rate; // seconds, the least the network accepts

    private static readonly string Notes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "AuthoDeck", "keys-1");
    private static readonly Lazy<(float[] Cos, float[] Sin)[]> Filters = new(MakeFilters);

    private readonly InferenceSession _model;

    public KeyFinder()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "models", "key.onnx");
        if (!File.Exists(path)) throw new InvalidOperationException($"A model file is missing: {path}");
        using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount - 1, 1, 4) };
        _model = new InferenceSession(path, options);
    }

    /// <summary>The key of the whole song. Only the 24 chances are kept between runs, never any sound.</summary>
    public SongKey Find(string trackId, TrackAudio audio)
    {
        var file = Path.Combine(Notes, $"{string.Concat(trackId.Where(char.IsLetterOrDigit))}-{audio.Length}.bin");
        if (Load(file) is { } known) return known;
        var key = Find(audio);
        Save(file, key);
        return key;
    }

    /// <summary>The key of a stretch of a song, in seconds. Below about 15 seconds the answer gets unsure.</summary>
    public SongKey Find(TrackAudio audio, double from = 0, double to = double.MaxValue)
    {
        int first = (int)(Math.Max(0, from) * audio.SampleRate), last = (int)Math.Min(audio.Length, to * audio.SampleRate);
        if (last - first < Shortest * audio.SampleRate) throw new ArgumentException($"A key needs at least {Shortest:0.0} seconds of music.");
        using var used = Usage.Time("key");
        var mono = new float[last - first];
        for (var i = 0; i < mono.Length; i++) mono[i] = (audio.Left[first + i] + audio.Right[first + i]) / 2;
        var picture = Picture(Dsp.Resample(mono, audio.SampleRate, Rate), out var frames);
        using var input = OrtValue.CreateTensorValueFromMemory(picture, [1, Bands, frames]);
        using var run = new RunOptions();
        using var output = _model.Run(run, ["features"], [input], ["logits"]);
        var x = output[0].GetTensorDataAsSpan<float>().ToArray();
        var top = x.Max();
        var e = x.Select(v => MathF.Exp(v - top)).ToArray();
        var total = e.Sum();
        return new SongKey([.. e.Select(v => v / total)]);
    }

    /// <summary>A constant-Q transform: every band listens for the same number of waves, so all notes are equally sharp. One row for each band.</summary>
    internal static float[] Picture(float[] wave, out int frames)
    {
        var count = frames = wave.Length / Hop + 1;
        var reach = Filters.Value[0].Cos.Length / 2 + 1;
        var padded = new float[wave.Length + 2 * reach];
        wave.CopyTo(padded, reach);
        var picture = new float[Bands * count];
        Parallel.For(0, Bands, b =>
        {
            var (cos, sin) = Filters.Value[b];
            for (var f = 0; f < count; f++)
            {
                var part = padded.AsSpan(reach + f * Hop - cos.Length / 2, cos.Length);
                float re = Dot(part, cos), im = Dot(part, sin);
                picture[b * count + f] = MathF.Log(1 + MathF.Sqrt(re * re + im * im));
            }
        });
        return picture;
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var sum = Vector<float>.Zero;
        var i = 0;
        for (; i + Vector<float>.Count <= a.Length; i += Vector<float>.Count) sum += new Vector<float>(a[i..]) * new Vector<float>(b[i..]);
        var rest = Vector.Sum(sum);
        for (; i < a.Length; i++) rest += a[i] * b[i];
        return rest;
    }

    private static (float[], float[])[] MakeFilters()
    {
        var width = Math.Pow(2, 2.0 / PerOctave);
        var q = (width + 1) / (width - 1);
        return [.. Enumerable.Range(0, Bands).Select(b =>
        {
            var hz = Lowest * Math.Pow(2, (double)b / PerOctave);
            var length = q * Rate / hz;
            var size = (int)Math.Ceiling(length);
            float[] cos = new float[size], sin = new float[size];
            // A Hann window with a total weight of 1. The square root keeps noise equally loud in all bands.
            var scale = Math.Sqrt(length) / (length / 2);
            for (var i = 0; i < size; i++)
            {
                var window = i < length ? 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / length) : 0;
                var (s, c) = Math.SinCos(2 * Math.PI * hz * (i - size / 2) / Rate);
                (cos[i], sin[i]) = ((float)(c * window * scale), (float)(s * window * scale));
            }
            return (cos, sin);
        })];
    }

    private static SongKey? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var reader = new BinaryReader(File.OpenRead(file));
            var chances = new float[24];
            for (var i = 0; i < 24; i++) chances[i] = reader.ReadSingle();
            return new SongKey(chances);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } // read the song again
    }

    private static void Save(string file, SongKey key)
    {
        try
        {
            Directory.CreateDirectory(Notes);
            var draft = $"{file}.{Guid.NewGuid():N}";
            using (var writer = new BinaryWriter(File.Create(draft)))
                foreach (var c in key.Chances) writer.Write(c);
            File.Move(draft, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it only costs time on the next run
    }

    public void Dispose() => _model.Dispose();
}
