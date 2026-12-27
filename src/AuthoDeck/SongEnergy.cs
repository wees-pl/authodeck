namespace AuthoDeck;

/// <summary>
/// How energetic a song feels, from the sound itself. The mixer gives all songs the same loudness, so loudness does
/// not count here. What counts is how fast it is, how often something hits, how dense the sound is and how bright.
/// </summary>
public static class SongEnergy
{
    public sealed record Parts(double Tempo, double Hits, double Density, double Brightness)
    {
        /// <summary>About 0 for a slow ballad and about 1 for a hard club track.</summary>
        public double Total => 0.3 * Scale(Tempo, 80, 145) + 0.3 * Scale(Hits, 2, 9) + 0.25 * Scale(Density, -17, -7) + 0.15 * Scale(Brightness, -24, -8);

        private static double Scale(double x, double low, double high) => Math.Clamp((x - low) / (high - low), 0, 1);
    }

    /// <summary>Reads the loud half of the song, because a set plays mostly that.</summary>
    public static Parts Read(Side side)
    {
        var typical = side.Grid.LevelDb.Order().ElementAt(side.Grid.Beats / 2);
        return Read(side, [.. Enumerable.Range(0, side.Grid.Beats).Where(b => side.Grid.LevelDb[b] >= typical)]);
    }

    public static Parts Read(Side side, IReadOnlyList<int> beats)
    {
        var (audio, grid) = (side.Audio, side.Grid);
        var block = audio.SampleRate / 100; // 10 ms
        double sum = 0, change = 0, hits = 0, seconds = 0;
        List<double> peaks = [];
        foreach (var beat in beats)
        {
            int from = Math.Max(1, (int)(grid.TimeOf(beat) * audio.SampleRate)), to = Math.Min(audio.Length, (int)(grid.TimeOf(beat + 1) * audio.SampleRate));
            double top = 0, slow = 0;
            var rested = 0;
            for (var at = from; at + block <= to; at += block)
            {
                double fast = 0;
                for (var i = at; i < at + block; i++)
                {
                    double now = (audio.Left[i] + audio.Right[i]) / 2, step = now - (audio.Left[i - 1] + audio.Right[i - 1]) / 2;
                    sum += now * now;
                    fast += step * step; // the difference between neighbours holds mostly the high sounds, where hits are clear
                    top = Math.Max(top, Math.Abs(now));
                }
                change += fast;
                // A hit is a sudden rise of the high sounds. Two hits are at least 50 ms apart.
                if (at > from && fast > 2 * slow && ++rested >= 5) (hits, rested) = (hits + 1, 0);
                else rested++;
                slow = at == from ? fast : 0.7 * slow + 0.3 * fast;
            }
            peaks.Add(top);
            seconds += (to - from) / (double)audio.SampleRate;
        }
        if (peaks.Count == 0 || sum == 0) return new(grid.Bpm, 0, -60, -60);
        var level = Math.Sqrt(sum / Math.Max(1, seconds * audio.SampleRate));
        // The 90th percentile, so that one loud click does not decide.
        var peak = peaks.Order().ElementAt(peaks.Count * 9 / 10);
        return new(grid.Bpm, hits / seconds, 20 * Math.Log10(level / peak), 10 * Math.Log10(change / sum) + 20 * Math.Log10(audio.SampleRate / 44100.0));
    }
}
