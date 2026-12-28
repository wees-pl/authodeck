using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;

namespace AuthoDeck;

/// <summary>What a part of a song does. Drop is also used for a chorus without a voice.</summary>
public enum SectionKind { Unknown, Intro, Verse, BuildUp, Chorus, Drop, Break, Outro }

/// <summary>A part of a song, in whole beats of its BeatGrid. To is the first beat after it. Two in a row can be of the same kind.</summary>
/// <param name="Confidence">0 to 1: how sure the model is of the kind, on average over the section.</param>
/// <param name="Edge">0 to 1: how clearly the music changes at From. Low where one section flows into the next.</param>
public sealed record Section(int From, int To, SectionKind Kind, double Confidence, double Edge);

/// <summary>
/// Finds the intro, verses, build-ups, drops, breaks and outro of a track with All-In-One (Kim and Nam, MIT licence).
/// One version of the model learned from dance tracks in DJ mixes, the other from pop and hip hop songs.
/// </summary>
public sealed class SectionFinder : IDisposable
{
    /// <summary>Below this confidence the kind is reported as Unknown.</summary>
    public const double Sure = 0.5;

    /// <summary>From this Edge on, the start of a section is a clear change that a move can be timed against.</summary>
    public const double Clear = 0.4;

    private static readonly HashSet<string> SongGenres = new(StringComparer.OrdinalIgnoreCase)
        { "Hip-Hop/Rap", "Pop", "R&B/Soul", "Rock", "Alternative", "Metal", "Punk", "Folk", "Country", "Jazz", "Blues", "Classical", "Acoustic", "Funk", "Soundtrack", "World", "Reggae", "Latin", "Devotional", "Kids", "Lo-Fi", "Hyperpop" };

    /// <summary>Which of the two models fits a genre from Audius. Everything electronic counts as dance.</summary>
    public static bool IsDance(string? genre) => genre is not null && !SongGenres.Contains(genre);

    private static readonly SectionKind?[] Dance =
        [null, null, SectionKind.Intro, SectionKind.Outro, SectionKind.Intro, SectionKind.Outro, SectionKind.Break, SectionKind.BuildUp, SectionKind.Break, SectionKind.Break, SectionKind.Drop];
    private static readonly SectionKind?[] Song = // start, end, intro, outro, break, bridge, instrumental, solo, verse, chorus
        [null, null, SectionKind.Intro, SectionKind.Outro, SectionKind.Break, SectionKind.Break, SectionKind.Drop, SectionKind.Drop, SectionKind.Verse, SectionKind.Chorus];

    private const int Bins = 1536; // the voice splitter reads up to 16 kHz
    private const int Shortest = 10300; // frames, the least the section model accepts (103 seconds)
    private static readonly string Notes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "AuthoDeck", "sections-1");

    private readonly InferenceSession[] _stems;
    private readonly InferenceSession _dance, _song;
    private readonly SemaphoreSlim _turn = new(1);

    public SectionFinder()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "models");
        InferenceSession Open(string name)
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) throw new InvalidOperationException($"A model file is missing: {path}");
            using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount - 1, 1, 8), EnableCpuMemArena = false, EnableMemoryPattern = false }; // gives the memory back after each step
            return new InferenceSession(path, options);
        }
        _stems = [.. Stems.Names.Select(n => Open($"stem-{n}.onnx"))];
        (_dance, _song) = (Open("sections-dance.onnx"), Open("sections-song.onnx"));
    }

    /// <summary>The raw answer of one model: for each frame, how likely a new section starts and how likely each kind is.</summary>
    public sealed record Raw(float[] Edge, float[] Kind)
    {
        public int Kinds => Kind.Length / Edge.Length;
    }

    /// <summary>Asks both models and keeps the answer of the surer one. The genre from Audius gives one of them a head start.</summary>
    public List<Section> Find(string trackId, TrackAudio audio, BeatGrid grid, string? genre = null)
    {
        var (dance, song) = Read(trackId, audio);
        List<Section> a = Decode(dance, grid, true), b = Decode(song, grid, false);
        return Trust(a) + (IsDance(genre) ? HeadStart : 0) >= Trust(b) + (genre is null || IsDance(genre) ? 0 : HeadStart) ? a : b;
    }

    private const double HeadStart = 0.15;

    /// <summary>The average confidence over all beats.</summary>
    public static double Trust(List<Section> sections) => sections.Sum(s => s.Confidence * (s.To - s.From)) / Math.Max(1, sections.Sum(s => s.To - s.From));

    /// <summary>Only the numbers of the model are kept between runs, never any sound.</summary>
    public (Raw Dance, Raw Song) Read(string trackId, TrackAudio audio)
    {
        string NoteFor(string model) => Path.Combine(Notes, $"{string.Concat(trackId.Where(char.IsLetterOrDigit))}-{audio.Length}-{model}.bin");
        if (Load(NoteFor("dance")) is { } knownDance && Load(NoteFor("song")) is { } knownSong) return (knownDance, knownSong);
        _turn.Wait();
        try
        {
            float[] left = Dsp.Resample(audio.Left, audio.SampleRate, 44100), right = Dsp.Resample(audio.Right, audio.SampleRate, 44100);
            float[][] parts;
            using (Usage.Time("parts")) parts = Stems.Split(left, right, _stems, Bins);
            using var used = Usage.Time("sections");
            int real = LogSpectrum.Frames(left.Length), frames = Math.Max(real, Shortest), size = frames * LogSpectrum.Bands;
            var x = new float[parts.Length * size];
            for (var p = 0; p < parts.Length; p++) LogSpectrum.Read(parts[p], x.AsMemory(p * size, size));
            using var input = OrtValue.CreateTensorValueFromMemory(x, [parts.Length, frames, LogSpectrum.Bands]);
            Raw Ask(InferenceSession model, int kinds, string name)
            {
                using var run = new RunOptions();
                using var output = model.Run(run, ["x"], [input], ["edge", "label"]);
                var raw = new Raw(output[0].GetTensorDataAsSpan<float>()[..real].ToArray(), output[1].GetTensorDataAsSpan<float>()[..(real * kinds)].ToArray());
                Save(NoteFor(name), raw);
                return raw;
            }
            return (Ask(_dance, Dance.Length, "dance"), Ask(_song, Song.Length, "song"));
        }
        finally { _turn.Release(); }
    }

    /// <summary>
    /// Finds the most likely row of sections in one go. A new section costs something, less where the model hears
    /// an edge, and more when it would not start on the first beat of a bar.
    /// </summary>
    public static List<Section> Decode(Raw raw, BeatGrid grid, bool dance)
    {
        var meaning = dance ? Dance : Song;
        SectionKind[] kinds = [.. meaning.OfType<SectionKind>().Distinct()];
        int beats = grid.Beats, bar = grid.FirstPhrase % 4;
        if (beats == 0) return [];
        double[,] chance = new double[beats, kinds.Length], best = new double[beats, kinds.Length];
        var from = new int[beats, kinds.Length];
        var edge = new double[beats];
        int Frame(double beat) => Math.Clamp((int)Math.Round(grid.TimeOf(beat) * LogSpectrum.FramesPerSecond), 0, raw.Edge.Length - 1);

        for (var b = 0; b < beats; b++)
        {
            int start = Frame(b), end = Math.Max(start + 1, Frame(b + 1));
            for (var i = Frame(b - 0.45); i <= Frame(b + 0.45); i++) edge[b] = Math.Max(edge[b], Math.Min(1, raw.Edge[i] * (dance ? 1 : 2))); // the song model is more careful
            var total = 1e-9;
            for (var f = start; f < end; f++)
                for (var k = 0; k < meaning.Length; k++)
                    if (meaning[k] is { } kind) { chance[b, Array.IndexOf(kinds, kind)] += raw.Kind[f * raw.Kinds + k]; total += raw.Kind[f * raw.Kinds + k]; }
            for (var k = 0; k < kinds.Length; k++) chance[b, k] /= total;
        }

        for (var b = 0; b < beats; b++)
        {
            var before = 0;
            if (b > 0) for (var k = 1; k < kinds.Length; k++) if (best[b - 1, k] > best[b - 1, before]) before = k;
            var change = 4 + 4 * (1 - edge[b]) + ((b - bar + 4) % 4 == 0 ? 0 : 6);
            for (var k = 0; k < kinds.Length; k++)
            {
                var stay = b > 0 ? best[b - 1, k] : 0;
                var move = b > 0 ? best[b - 1, before] - change : 0;
                (best[b, k], from[b, k]) = (stay >= move ? stay : move, stay >= move ? k : before);
                best[b, k] += Math.Log(chance[b, k] + 0.02);
            }
        }

        var path = new int[beats];
        for (var k = 1; k < kinds.Length; k++) if (best[beats - 1, k] > best[beats - 1, path[^1]]) path[^1] = k;
        for (var b = beats - 1; b > 0; b--) path[b - 1] = from[b, path[b]];

        List<Section> sections = [];
        for (int start = 0, b = 1; b <= beats; b++)
        {
            // A clear edge also splits a section in two of the same kind, such as a drop with a new part.
            var clear = b < beats && edge[b] >= Clear && b - start >= 8 && (b - bar + 4) % 4 == 0 && !Enumerable.Range(b, Math.Min(8, beats - b)).Any(i => path[i] != path[start]);
            if (b < beats && path[b] == path[start] && !clear) continue;
            var sure = Enumerable.Range(start, b - start).Average(i => chance[i, path[start]]);
            sections.Add(new(start, b, sure >= Sure ? kinds[path[start]] : SectionKind.Unknown, Math.Round(sure, 2), Math.Round(edge[start], 2)));
            start = b;
        }
        return sections;
    }

    private static Raw? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var bytes = File.ReadAllBytes(file);
            var values = MemoryMarshal.Cast<byte, float>(bytes.AsSpan(4));
            var frames = BitConverter.ToInt32(bytes);
            return new Raw(values[..frames].ToArray(), values[frames..].ToArray());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; } // read the track again
    }

    private static void Save(string file, Raw raw)
    {
        try
        {
            Directory.CreateDirectory(Notes);
            var draft = $"{file}.{Environment.ProcessId}";
            File.WriteAllBytes(draft, [.. BitConverter.GetBytes(raw.Edge.Length), .. MemoryMarshal.AsBytes(raw.Edge.AsSpan()), .. MemoryMarshal.AsBytes(raw.Kind.AsSpan())]);
            File.Move(draft, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it only costs time on the next run
    }

    public void Dispose()
    {
        foreach (var s in _stems) s.Dispose();
        _dance.Dispose();
        _song.Dispose();
        _turn.Dispose();
    }
}
