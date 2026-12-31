using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace AuthoDeck;

/// <summary>The piece of a song that a hand scratches. Start and length in seconds.</summary>
/// <param name="Voice">It is a sung or spoken word, so the voice is scratched and the music around it steps back.</param>
public sealed record ScratchPiece(double Start, double Length, bool Voice)
{
    private const int Rate = 44100;
    private const int Beats = 40;          // so far after the start of the new track, because people should hear the word again in the song
    private const double Hop = 0.01;       // seconds
    private const double Shortest = 0.15, Best = 0.4, Longest = 0.7;

    private sealed class Pieces { public readonly ConcurrentDictionary<int, Lazy<ScratchPiece>> Known = []; }
    private static readonly ConditionalWeakTable<TrackAudio, Pieces> Found = [];

    /// <summary>
    /// The clearest word soon after the takeover: loud, out of silence, and about as long as one push. Without a voice it is the
    /// clearest hit, and without that the first sound at the takeover.
    /// </summary>
    public static ScratchPiece Find(Side side, int takeover) =>
        Found.GetOrCreateValue(side.Audio).Known.GetOrAdd(takeover, _ => new(() => Look(side, takeover))).Value;

    private static ScratchPiece Look(Side side, int takeover)
    {
        var (audio, g) = (side.Audio, side.Grid);
        double from = Math.Max(0, g.TimeOf(takeover) - 1), to = Math.Min((double)audio.Length / audio.SampleRate - 3, g.TimeOf(takeover + Beats));
        var start = g.TimeOf(takeover);
        if (to - from < 4) return new(start, Best, false);
        int first = (int)(from * audio.SampleRate), last = (int)(to * audio.SampleRate);
        float[] left = Dsp.Resample(audio.Left[first..last], audio.SampleRate, Rate), right = Dsp.Resample(audio.Right[first..last], audio.SampleRate, Rate);
        // Without the bass, which is taken off in a scratch.
        BassSplit split = new(Rate);
        var song = Levels([.. left.Zip(right, (l, r) => (float)split.Next((l + r) / 2).Upper)]);
        if (Enumerable.Range(takeover, Beats).Any(b => b < g.Beats && g.Vocals[b] > 0.5))
        {
            var voice = Levels(VoiceBoost.Voice(left, right));
            if (Clearest(voice, song) is { } word) return new(from + word.At * Hop, word.Length, true);
        }
        return Clearest(song, song) is { } hit ? new(from + hit.At * Hop, hit.Length, false) : new(start, Best, false);
    }

    private static (int At, double Length)? Clearest(double[] level, double[] song)
    {
        const int quiet = 6, attack = 6;
        double loudest = level.Order().ElementAt(level.Length * 95 / 100), usual = song.Average();
        (int At, double Length, double Score)? best = null;
        for (var i = 80; i + 80 < level.Length; i++) // the hand needs some room around it
        {
            double before = level[(i - quiet)..i].Average(), after = level[i..(i + attack)].Average();
            if (after < 2.5 * before || level[i] < 1.5 * level[i - 1]) continue;
            var top = level[i..(i + 20)].Max();
            if (top < 0.5 * loudest || top < 0.4 * usual) continue;
            var end = i + 3;
            while (end < level.Length - 1 && (end - i) * Hop < Longest && level[end] > 0.25 * top) end++;
            var length = (end - i) * Hop;
            if (length < Shortest) continue;
            var over = level[i..end].Average() / (song[i..end].Average() + 1e-9);
            var score = Math.Min(1, top / loudest) * (1 - before / after) * Math.Min(1, length / Best) * Math.Min(1, 0.5 + over / 2) - 0.1 * i / level.Length;
            if (best is null || score > best.Value.Score) best = (i, length, score);
        }
        return best is { } b ? (b.At, b.Length) : null;
    }

    private static double[] Levels(float[] x)
    {
        const int hop = (int)(Hop * Rate);
        return [.. Enumerable.Range(0, x.Length / hop).Select(n => Math.Sqrt(x.AsSpan(n * hop, hop).ToArray().Average(v => (double)v * v)))];
    }
}
