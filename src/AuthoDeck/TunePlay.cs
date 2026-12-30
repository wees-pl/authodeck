using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AuthoDeck;

/// <param name="Beat">Counted from the takeover.</param>
/// <param name="Semitones">How far the word moves, up or down.</param>
public sealed record TuneNote(double Beat, double Length, double Semitones);

/// <summary>A sung word of the old track, and the notes that make it sing the tune of the new one.</summary>
/// <param name="Word">The beat of the old track where the word starts.</param>
/// <param name="Sure">How clearly the tune could be heard, from 0 to 1.</param>
public sealed record WordTune(double Word, double Sure, List<TuneNote> Notes)
{
    /// <summary>The cost of a tune that hardly moves or was hard to hear.</summary>
    public double Dull => 0.6 * Math.Max(0, 6 - Turns) + 5 * Math.Max(0, 0.8 - Sure);

    /// <summary>How often the tune goes to another note while it plays once.</summary>
    private int Turns => Notes.Take(Notes.Count / 2).Zip(Notes.Skip(1)).Count(x => Math.Abs(x.First.Semitones - x.Second.Semitones) > 0.5);
}

/// <summary>
/// Pitch play: finds a word that holds one note in the old track and reads the tune of the new one. A DJ does this with the
/// pads in KEYBOARD mode. The tune plays once before the new track starts, and once more together with it.
/// </summary>
public static class TunePlay
{
    private const int Beats = 8;             // length of the tune
    private const double Pure = 0.8;         // how alike two waves of a held note are, up to 1
    private const double Hop = 0.01, Shortest = 0.2, Longest = 0.6; // seconds
    private const double Leap = 0.15;        // what a semitone beyond a fourth costs, in how much stronger the note has to be
    public const double Clear = 0.6;          // how sure the tune has to be in a set that nobody checks
    private const double MostUp = 11;        // semitones. A voice that moves further sounds like a toy.

    /// <summary>The word and its notes, or null when the old track has no held note or the new one no clear tune.</summary>
    public static WordTune? Find(Plan plan, Side one, Side two)
    {
        if (FindWord(one) is not var (word, pitch, length)) return null;
        var tune = Tune(two, plan.Takeover, plan.Ratio);
        var sure = tune.Select(t => t.Sure).DefaultIfEmpty().Average();
        var clear = tune.Where(t => t.Sure >= 0.5).ToList();
        if (tune.Count == 0 || clear.Count < Beats) return null;

        // Songs are not always tuned to exactly 440 Hz, so the notes keep the tuning of the new one.
        double x = clear.Sum(t => Math.Cos(2 * Math.PI * t.Pitch)), y = clear.Sum(t => Math.Sin(2 * Math.PI * t.Pitch)), tuning = Math.Atan2(y, x) / 2 / Math.PI;
        // Every note goes into the octave that keeps the tune together, and as close to the word as possible.
        var classes = clear.Select(t => (Math.Round(t.Pitch - tuning) % 12 + 12) % 12).ToList();
        var floor = classes.Distinct().MinBy(c => classes.Max(p => (p - c + 12) % 12));
        var highest = classes.Max(p => (p - floor + 12) % 12);
        var octave = Enumerable.Range(0, 11).Select(o => 12.0 * o).MinBy(o => Math.Abs(floor + highest / 2 + tuning + o - pitch));
        double Shift(double p) => floor + ((Math.Round(p - tuning) - floor) % 12 + 12) % 12 + tuning + octave - pitch;
        if (Math.Max(Shift(floor + tuning + highest), -Shift(floor + tuning)) > MostUp) return null;

        // A new note where the tune moves, and at least on every beat.
        List<TuneNote> notes = [];
        var last = Shift(clear[0].Pitch);
        for (var n = 0; n < tune.Count; n++)
        {
            var now = tune[n].Sure >= 0.5 ? Shift(tune[n].Pitch) : last;
            if (n % 2 == 0 || Math.Abs(now - last) > 0.5) notes.Add(new(n / 2.0, 0.5, now));
            else notes[^1] = notes[^1] with { Length = notes[^1].Length + 0.5 };
            last = now;
        }
        if (notes.Select(n => Math.Round(n.Semitones)).Distinct().Count() < 3) return null; // hardly a tune
        var most = length * one.Grid.Bpm / 60;
        notes = [.. notes.Select(n => n with { Length = Math.Min(n.Length * 0.94, most) })];
        return new((word - one.Grid.FirstBeat) * one.Grid.Bpm / 60, sure, [.. notes.Select(n => n with { Beat = n.Beat - Beats }), .. notes]);
    }

    /// <summary>The pads for these notes. Each pad has its own pitch, from low to high, as in KEYBOARD mode.</summary>
    /// <param name="shift">What turns a beat of the old track into a beat of the mix.</param>
    public static IEnumerable<Move> Moves(WordTune tune, double shift, double swap)
    {
        yield return new("deck1.shift", swap + tune.Notes[0].Beat - 4, 1, 0, 1, "Hold SHIFT...");
        yield return new("deck1.mode_hotcue", swap + tune.Notes[0].Beat - 3.5, 0.5, 0, 1, "...and press HOT CUE. In KEYBOARD mode every pad plays the saved word at another pitch.");
        var pitches = tune.Notes.Select(n => n.Semitones).Distinct().Order().ToList();
        for (var i = 0; i < tune.Notes.Count; i++)
        {
            var n = tune.Notes[i];
            var say = i == 0 ? "Play the tune of the next song with one word of this one." : n.Beat == 0 ? "The next song starts, and the word goes on with its tune." : "";
            yield return new($"deck1.pad{pitches.IndexOf(n.Semitones) % 8 + 1}", swap + n.Beat, n.Length, 0, 1, say, Cue: tune.Word + shift, Semitones: n.Semitones);
        }
    }

    /// <summary>
    /// The place where a voice holds one note most clearly, anywhere in the song, because a pad can save any place.
    /// Start and length in seconds, the pitch as a MIDI number.
    /// </summary>
    private static (double Start, double Pitch, double Length)? FindWord(Side side) => Words.GetValue(side.Audio, _ => new Word(Known(side))).Place;

    private sealed record Word((double Start, double Pitch, double Length)? Place);
    private static readonly ConditionalWeakTable<TrackAudio, Word> Words = [];
    private static readonly object Turn = new();

    // Only the three numbers are kept between runs, never any sound.
    private static readonly string Notes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "AuthoDeck", "words-1");

    private static (double Start, double Pitch, double Length)? Known(Side side)
    {
        var file = Path.Combine(Notes, $"{string.Concat(side.Track.Id.Where(char.IsLetterOrDigit))}-{side.Audio.Length}.json");
        try { if (File.Exists(file) && JsonSerializer.Deserialize<double[]>(File.ReadAllText(file)) is { } x) return x is [var s, var p, var l] ? (s, p, l) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { } // look again
        var word = LookForWord(side);
        try
        {
            Directory.CreateDirectory(Notes);
            var draft = $"{file}.{Guid.NewGuid():N}";
            File.WriteAllText(draft, JsonSerializer.Serialize(word is var (start, pitch, length) ? new[] { start, pitch, length } : []));
            File.Move(draft, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it only costs time on the next run
        return word;
    }

    private static (double Start, double Pitch, double Length)? LookForWord(Side side)
    {
        const int rate = 11025, window = 330, shortest = rate / 700, longest = rate / 130;
        var g = side.Grid;
        float[] mono;
        lock (Turn) // the voice model needs a lot of memory
        {
            mono = Dsp.Resample(VoiceBoost.Voice(Dsp.Resample(side.Audio.Left, side.Audio.SampleRate, 44100), Dsp.Resample(side.Audio.Right, side.Audio.SampleRate, 44100)), 44100, rate);
        }
        const int hop = (int)(Hop * rate);
        var frames = new (double Pitch, double Pure, double Loud)[Math.Max(0, (mono.Length - window - longest) / hop)];
        Parallel.For(0, frames.Length, f =>
        {
            var at = f * hop;
            double loud = 0;
            for (var i = 0; i < window; i++) loud += mono[at + i] * mono[at + i];
            loud = Math.Sqrt(loud / window);
            var beat = (int)(((double)at / rate - g.FirstBeat) * g.Bpm / 60);
            if (beat < 0 || beat >= g.Beats || g.Vocals[beat] < 0.6) { frames[f] = (0, 0, loud); return; }
            // A pure note looks the same again after one wave. Drums and chords do not.
            var same = new double[longest + 2];
            for (var lag = shortest - 1; lag < same.Length; lag++)
            {
                double dot = 0, a = 1e-9, b = 1e-9;
                for (var i = 0; i < window; i++)
                {
                    double x = mono[at + i], y = mono[at + i + lag];
                    (dot, a, b) = (dot + x * y, a + x * x, b + y * y);
                }
                same[lag] = dot / Math.Sqrt(a * b);
            }
            var top = same[shortest..(longest + 1)].Max();
            // The first wave that is nearly as good as the best one. Later ones are two or three waves together.
            var found = shortest;
            while (found < longest && !(same[found] > 0.93 * top && same[found] >= same[found - 1] && same[found] >= same[found + 1])) found++;
            double p = same[found - 1], q = same[found], r = same[found + 1], bend = p - 2 * q + r;
            var wave = found + (Math.Abs(bend) < 1e-9 ? 0 : Math.Clamp((p - r) / 2 / bend, -0.5, 0.5));
            frames[f] = (69 + 12 * Math.Log2(rate / wave / 440), q, loud);
        });
        var usual = frames.Where(f => f.Pitch > 0).Select(f => f.Loud).DefaultIfEmpty().Average();
        (double Start, double Pitch, double Length, double Score)? best = null;
        for (var i = 0; i < frames.Length; i++)
        {
            if (frames[i].Pure < Pure) continue;
            var end = i;
            while (end + 1 < frames.Length && frames[end + 1].Pure >= Pure && Math.Abs(frames[end + 1].Pitch - frames[i].Pitch) < 0.6) end++;
            var length = (end - i + 1) * Hop;
            if (length < Shortest) continue;
            var part = frames[i..(end + 1)];
            var before = frames[Math.Max(0, i - 12)..Math.Max(1, i - 6)].Average(f => f.Loud);
            var loud = part.Average(f => f.Loud);
            // A word that starts out of silence makes the clearest note, and a very quiet one would only bring up noise.
            var score = Math.Min(length, Longest) * part.Average(f => f.Pure) * Math.Min(1, loud / usual) * (before < loud / 3 ? 1.5 : 1);
            if (best is null || score > best.Value.Score) best = (i * Hop - 0.05, part.Select(f => f.Pitch).Order().ElementAt(part.Length / 2), Math.Min(length, Longest) + 0.05, score);
            i = end;
        }
        return best is { } b ? (b.Start, b.Pitch, b.Length) : null;
    }

    private sealed class Tunes { public readonly ConcurrentDictionary<(int, double), List<(double Pitch, double Sure)>> Known = []; }
    private static readonly ConditionalWeakTable<TrackAudio, Tunes> Heard = [];

    /// <summary>
    /// The leading note of every half beat of the mix, as a MIDI number, and how steadily it was heard, from 0 to 1.
    /// Drums are short, so of every overtone only what lasts longer than a drum hit counts.
    /// </summary>
    public static List<(double Pitch, double Sure)> Tune(Side side, int takeover, double ratio) =>
        Heard.GetOrCreateValue(side.Audio).Known.GetOrAdd((takeover, ratio), _ => ReadTune(side, takeover, ratio));

    private static List<(double Pitch, double Sure)> ReadTune(Side side, int takeover, double ratio)
    {
        const int size = 4096, count = Beats * 2, around = 8; // a drum hit is shorter than 8 frames on both sides
        const double low = 55, high = 83;                     // 196 to 988 Hz, but only a peak well inside counts
        var (audio, rate) = (side.Audio, side.Audio.SampleRate);
        double begin = side.Grid.TimeOf(takeover), end = side.Grid.TimeOf(takeover + Beats * ratio);
        var spectra = new float[(int)((end - begin) / Hop) + 2 * around][];
        Parallel.For(0, spectra.Length, f =>
        {
            float[] re = new float[size], im = new float[size];
            var at = (int)((begin + (f - around) * Hop) * rate) - size / 2;
            for (var i = 0; i < size; i++)
                if (at + i >= 0 && at + i < audio.Length) re[i] = (audio.Left[at + i] + audio.Right[at + i]) * (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size));
            Dsp.Fft(re, im);
            spectra[f] = new float[size / 4];
            for (var k = 0; k < size / 4; k++) spectra[f][k] = MathF.Sqrt(re[k] * re[k] + im[k] * im[k]);
        });
        var steps = (int)((high - low) * 5) + 1;
        var frames = new double[Math.Max(0, spectra.Length - 2 * around)][]; // how strong each pitch is in each frame
        Parallel.For(0, frames.Length, f =>
        {
            var lasting = new double[size / 4];
            var near = new float[2 * around + 1];
            for (var k = 0; k < lasting.Length; k++)
            {
                for (var i = 0; i < near.Length; i++) near[i] = spectra[Math.Min(f + i, spectra.Length - 1)][k];
                Array.Sort(near);
                lasting[k] = near[around];
            }
            double Loud(double hz)
            {
                var bin = hz * size / rate;
                var k = (int)bin;
                return k + 1 >= lasting.Length ? 0 : Math.Sqrt(lasting[k] + (lasting[k + 1] - lasting[k]) * (bin - k)); // the root keeps one loud overtone from winning alone
            }
            frames[f] = [.. Enumerable.Range(0, steps).Select(s =>
            {
                double hz = 440 * Math.Pow(2, (low + s / 5.0 - 69) / 12), strength = 0;
                for (var h = 1; h <= 6; h++) strength += Loud(hz * h) * Math.Pow(0.8, h - 1);
                return strength;
            })];
            var usual = frames[f].Average() + 1e-9;
            for (var s = 0; s < steps; s++) frames[f][s] = Math.Pow(frames[f][s] / usual, 4); // what stands out counts
        });
        if (frames.Length < count) return [];

        // The way through the half beats that is strong everywhere and does not leap without a reason.
        var parts = Enumerable.Range(0, count).Select(n => frames[(n * frames.Length / count)..((n + 1) * frames.Length / count)]).ToList();
        var strong = parts.Select(p => Enumerable.Range(0, steps).Select(s => p.Average(f => f[s])).ToArray()).ToList();
        // A slope that only leads to a note outside is no note of its own.
        foreach (var x in strong)
        {
            var peak = new bool[steps];
            for (var s = 2; s < steps - 2; s++) if (x[s] >= x[s - 1] && x[s] >= x[s + 1]) (peak[s - 1], peak[s], peak[s + 1]) = (true, true, true);
            for (var s = 0; s < steps; s++) if (!peak[s]) x[s] *= 0.01;
        }
        foreach (var x in strong) { var top = x.Max() + 1e-9; for (var s = 0; s < steps; s++) x[s] = Math.Log(x[s] / top + 1e-6); }
        var sum = strong[0];
        var from = new int[count, steps];
        for (var n = 1; n < count; n++)
        {
            var next = new double[steps];
            for (var s = 0; s < steps; s++)
            {
                var best = 0;
                double Way(int q) => sum[q] - Leap * Math.Max(0, Math.Abs(q - s) / 5.0 - 5);
                for (var q = 1; q < steps; q++) if (Way(q) > Way(best)) best = q;
                (next[s], from[n, s]) = (Way(best) + strong[n][s], best);
            }
            sum = next;
        }
        var path = new int[count];
        path[^1] = Array.IndexOf(sum, sum.Max());
        for (var n = count - 1; n > 0; n--) path[n - 1] = from[n, path[n]];
        return [.. path.Select((s, n) => (low + s / 5.0, parts[n].Count(f => Math.Abs(Array.IndexOf(f, f.Max()) - s) <= 2) / (double)parts[n].Length))];
    }
}
