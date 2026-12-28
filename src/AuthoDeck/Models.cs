using Microsoft.ML.OnnxRuntime;

namespace AuthoDeck;

/// <summary>The trained models. They run on this computer, and no audio leaves it.</summary>
public sealed class Models : IDisposable
{
    private readonly InferenceSession _beats, _vocals, _backing;
    /// <summary>Finds the key of a song. Quick, so songs do not have to take turns.</summary>
    public KeyFinder Key { get; } = new();

    private readonly SemaphoreSlim _turn = new(1); // one track at a time, each using several cores

    public Models()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "models");
        InferenceSession Open(string name)
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) throw new InvalidOperationException($"A model file is missing: {path}");
            using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount - 1, 1, 8) };
            return new InferenceSession(path, options);
        }
        (_beats, _vocals, _backing) = (Open("beats.onnx"), Open("vocals.onnx"), Open("backing.onnx"));
    }

    public sealed record Reading(float[] Beat, float[] Downbeat, float[] Vocal, float[] Mix);

    public const double BeatRate = 50;                 // beat values per second
    public const double VocalRate = 44100.0 / 1024;    // vocal values per second

    // Only the numbers above are kept between runs, never any sound.
    private static readonly string Notes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "AuthoDeck", "analysis-1");

    /// <param name="worthIt">Looks at the beats. When it says no, the slower search for voices is skipped and the result is null.</param>
    public Reading? Read(string trackId, TrackAudio audio, Func<float[], bool>? worthIt = null)
    {
        var file = Path.Combine(Notes, $"{string.Concat(trackId.Where(char.IsLetterOrDigit))}-{audio.Length}.bin");
        if (Load(file) is { } known) return known;
        _turn.Wait();
        try
        {
            var (beat, down) = Beats(audio);
            if (worthIt?.Invoke(beat) == false) return null;
            var (vocal, mix) = Vocals(audio);
            var reading = new Reading(beat, down, vocal, mix);
            Save(file, reading);
            return reading;
        }
        finally { _turn.Release(); }
    }

    private static Reading? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var reader = new BinaryReader(File.OpenRead(file));
            float[] Next()
            {
                var values = new float[reader.ReadInt32()];
                for (var i = 0; i < values.Length; i++) values[i] = reader.ReadSingle();
                return values;
            }
            return new Reading(Next(), Next(), Next(), Next());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OverflowException) { return null; } // read the track again
    }

    private static void Save(string file, Reading reading)
    {
        try
        {
            Directory.CreateDirectory(Notes);
            var draft = $"{file}.{Environment.ProcessId}";
            using (var writer = new BinaryWriter(File.Create(draft)))
                foreach (var values in new[] { reading.Beat, reading.Downbeat, reading.Vocal, reading.Mix })
                {
                    writer.Write(values.Length);
                    foreach (var v in values) writer.Write(v);
                }
            File.Move(draft, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it only costs time on the next run
    }

    /// <summary>Beat This! (Foscarin et al., MIT licence). Values above 0 are likely beats and first beats of a bar.</summary>
    private (float[], float[]) Beats(TrackAudio audio)
    {
        using var used = Usage.Time("beats");
        const int rate = 22050, hop = 441, chunk = 1500, border = 6, length = (chunk - 1) * hop + 1024;
        float[] left = Dsp.Resample(audio.Left, audio.SampleRate, rate), right = Dsp.Resample(audio.Right, audio.SampleRate, rate);
        var frames = left.Length / hop + 1;
        float[] beat = new float[frames], down = new float[frames];
        var wave = new float[length];
        for (var start = -border; start < frames - border; start += chunk - 2 * border)
        {
            for (var i = 0; i < length; i++)
            {
                var p = start * hop - 512 + i;
                wave[i] = p >= 0 && p < left.Length ? (left[p] + right[p]) / 2 : 0;
            }
            using var input = OrtValue.CreateTensorValueFromMemory(wave, [1, length]);
            using var run = new RunOptions();
            using var output = _beats.Run(run, ["wave"], [input], ["beat", "downbeat"]);
            var count = Math.Min(chunk - 2 * border, frames - start - border);
            output[0].GetTensorDataAsSpan<float>().Slice(border, count).CopyTo(beat.AsSpan(start + border));
            output[1].GetTensorDataAsSpan<float>().Slice(border, count).CopyTo(down.AsSpan(start + border));
        }
        return (beat, down);
    }

    /// <summary>
    /// Spleeter by Deezer (MIT licence) estimates how much of the sound is voice.
    /// Returns the energy of the voice and of everything, from 200 Hz to 5 kHz.
    /// </summary>
    private (float[], float[]) Vocals(TrackAudio audio)
    {
        using var used = Usage.Time("voice-places");
        const int size = 4096, hop = 1024, bins = 1024, chunk = 512, low = 19, high = 465;
        float[] left = Dsp.Resample(audio.Left, audio.SampleRate, 44100), right = Dsp.Resample(audio.Right, audio.SampleRate, 44100);
        var frames = Math.Max(1, (left.Length - size) / hop + 1);
        float[] vocal = new float[frames], mix = new float[frames];
        var window = Enumerable.Range(0, size).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size))).ToArray();
        var x = new float[2 * chunk * bins];
        for (var start = 0; start < frames; start += chunk)
        {
            var count = Math.Min(chunk, frames - start);
            Array.Clear(x);
            Parallel.For(0, count, f =>
            {
                float[] re = new float[size], im = new float[size];
                var at = (start + f) * hop;
                for (var i = 0; i < size && at + i < left.Length; i++) (re[i], im[i]) = (left[at + i] * window[i], right[at + i] * window[i]);
                Dsp.Fft(re, im);
                // One complex transform carries both channels. Its symmetric parts separate them again.
                for (var k = 0; k < bins; k++)
                {
                    var m = (size - k) % size;
                    float ar = re[k] + re[m], ai = im[k] - im[m], br = im[k] + im[m], bi = re[m] - re[k];
                    x[f * bins + k] = MathF.Sqrt(ar * ar + ai * ai) / 2;
                    x[(chunk + f) * bins + k] = MathF.Sqrt(br * br + bi * bi) / 2;
                }
            });
            using var input = OrtValue.CreateTensorValueFromMemory(x, [2, 1, chunk, bins]);
            using var run = new RunOptions();
            using var v = _vocals.Run(run, ["x"], [input], ["y"]);
            using var b = _backing.Run(run, ["x"], [input], ["y"]);
            var voice = v[0].GetTensorDataAsSpan<float>();
            var backing = b[0].GetTensorDataAsSpan<float>();
            for (var f = 0; f < count; f++)
                for (var c = 0; c < 2; c++)
                    for (var k = low; k < high; k++)
                    {
                        var i = (c * chunk + f) * bins + k;
                        float vv = voice[i] * voice[i], bb = backing[i] * backing[i], share = vv / (vv + bb + 1e-10f);
                        vocal[start + f] += share * share * x[i] * x[i];
                        mix[start + f] += x[i] * x[i];
                    }
        }
        return (vocal, mix);
    }

    public void Dispose()
    {
        Key.Dispose();
        _beats.Dispose();
        _vocals.Dispose();
        _backing.Dispose();
        _turn.Dispose();
    }
}
