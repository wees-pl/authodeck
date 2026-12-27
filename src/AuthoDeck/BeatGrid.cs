namespace AuthoDeck;

/// <summary>
/// Finds a steady tempo, the time of each beat, the likely start of each 32-beat phrase and where someone sings.
/// A trained model finds the beats in any genre. If its beats don't fit one tempo, the kick drum is tried instead.
/// </summary>
public sealed class BeatGrid
{
    public const int Phrase = 32;
    private const int Rate = 500; // envelope frames per second

    public required double Bpm { get; init; }
    public required double FirstBeat { get; init; }     // seconds
    public required int FirstPhrase { get; init; }      // beat number, 0-31
    public required bool Steady { get; init; }          // one constant tempo, four beats to a bar
    public required string Method { get; init; }
    public required double PhraseConfidence { get; init; } // 1 = no better than chance
    public required double[] BassDb { get; init; }      // loudness of the bass in each beat
    public required double[] LevelDb { get; init; }     // loudness of everything in each beat
    public required double[] Vocals { get; init; }      // 0 = no voice, 1 = clear voice, in each beat
    public required double[] ClickMs { get; init; }     // how late the drums are in each 16 beats, NaN without clear drums
    public int Beats => BassDb.Length;

    public double TimeOf(double beat) => FirstBeat + beat * 60 / Bpm;

    public static BeatGrid Analyse(TrackAudio audio, Models.Reading reading)
    {
        var (bass, rest) = Envelopes(audio);
        var (phase, period, steady) = FromModel(reading.Beat);
        var method = "beat model";
        if (steady) (phase, period) = AlignToClicks(rest, phase, period);
        else if (FromKicks(bass) is { Steady: true } kicks)
        {
            (phase, period, steady, method) = (kicks.Phase, kicks.Period, true, "kick drum");
            phase += AttackShift(rest, phase, period, 30);
        }
        phase = ((phase % period) + period) % period;

        var beats = Math.Max(0, (int)((bass.Length - phase) / period) - 1);
        var bassDb = PerBeat(bass, phase, period, beats);
        var restDb = PerBeat(rest, phase, period, beats);
        var (bar, four) = FirstOfBar(reading.Downbeat, phase / Rate, period / Rate, beats);
        var (phrase, confidence) = FindPhrase(bassDb, restDb, bar);

        return new BeatGrid
        {
            Bpm = 60 * Rate / period, FirstBeat = phase / Rate, FirstPhrase = phrase,
            Steady = steady && four, Method = method, PhraseConfidence = confidence, BassDb = bassDb,
            LevelDb = [.. bassDb.Zip(restDb, (x, y) => 10 * Math.Log10(Math.Pow(10, x / 10) + Math.Pow(10, y / 10)))],
            ClickMs = [.. Clicks(rest, phase, period, 0).Select(c => c * 1000 / Rate)],
            Vocals = VocalsPerBeat(reading, phase / Rate, period / Rate, beats)
        };
    }

    /// <summary>A quick look at whether the track keeps one tempo.</summary>
    public static bool LooksSteady(TrackAudio audio, float[] beat) =>
        FromModel(beat).Steady || FromKicks(Envelopes(audio).Bass).Steady;

    /// <summary>
    /// Fits one constant tempo to the beats of the model. Each beat becomes a point on a circle whose
    /// turn is one beat long, so missed beats do no harm and only a truly steady tempo makes the points pile up.
    /// </summary>
    private static (double Phase, double Period, bool Steady) FromModel(float[] beat)
    {
        List<double> times = [];
        for (var i = 3; i < beat.Length - 3; i++)
        {
            if (beat[i] <= 0 || beat[i] < beat.AsSpan(i - 3, 7).ToArray().Max()) continue;
            double a = beat[i - 1], b = beat[i], c = beat[i + 1], curve = a - 2 * b + c;
            times.Add((i + (curve < 0 ? Math.Clamp((a - c) / (2 * curve), -0.5, 0.5) : 0)) / Models.BeatRate);
        }
        if (times.Count < 64) return (0, Rate / 2.0, false);

        var usual = times.Skip(1).Zip(times, (y, x) => y - x).Order().ElementAt(times.Count / 2);
        // Drum and bass is often heard at both full and half tempo in one track. The full tempo then holds all the beats.
        var result = Fit(60 / usual);
        return !result.Steady && 60 / usual < 100 && Fit(120 / usual) is { Steady: true } full ? full : result;

        (double Phase, double Period, bool Steady) Fit(double about)
        {
            var bpm = Best(about * 0.92, about * 1.08, 0.02);
            bpm = Best(bpm - 0.03, bpm + 0.03, 0.001);
            var period = 60 / bpm;
            var phase = Turn(bpm).Angle / (2 * Math.PI) * period;

            // A straight line through the beats that fit removes the last small tempo error.
            var fit = times.Select(t => (Number: Math.Round((t - phase) / period), Time: t))
                .Where(p => Math.Abs(p.Time - phase - p.Number * period) < 0.05).ToList();
            if (fit.Count < 64) return (0, Rate / 2.0, false);
            double mx = fit.Average(p => p.Number), my = fit.Average(p => p.Time);
            period = fit.Sum(p => (p.Number - mx) * (p.Time - my)) / fit.Sum(p => (p.Number - mx) * (p.Number - mx));
            phase = my - mx * period;

            var inside = (double)fit.Count / times.Count;
            var covered = fit.Select(p => p.Number).Distinct().Count() / (fit[^1].Number - fit[0].Number + 1);
            return (phase * Rate, period * Rate, inside > 0.9 && covered > 0.6);
        }

        double Best(double from, double to, double step) =>
            Enumerable.Range(0, (int)((to - from) / step) + 1).Select(i => from + i * step).MaxBy(b => Turn(b).Length);

        (double Length, double Angle) Turn(double tempo)
        {
            double re = 0, im = 0;
            foreach (var t in times)
            {
                var (s, c) = Math.SinCos(2 * Math.PI * tempo / 60 * t);
                re += c;
                im += s;
            }
            return (Math.Sqrt(re * re + im * im) / times.Count, Math.Atan2(im, re));
        }
    }

    private static (double Phase, double Period, bool Steady) FromKicks(double[] bass)
    {
        var onsets = Onsets(bass);
        var period = 60 * Rate / FindTempo(onsets);
        var phase = FindPhase(onsets, period, 0, onsets.Length, 0, period);

        // Compare each section of the track with the grid, then correct a small tempo error.
        const int parts = 12;
        List<(double Beat, double Error, double Weight)> points = [];
        for (var i = 0; i < parts; i++)
        {
            int from = onsets.Length * i / parts, to = onsets.Length * (i + 1) / parts;
            var local = FindPhase(onsets, period, from, to, phase - period / 4, phase + period / 4, out var strength);
            points.Add((((from + to) / 2.0 - phase) / period, local - phase, strength));
        }
        var strong = points.Where(p => p.Weight > 0.4 * points.Max(q => q.Weight)).ToList();
        var (offset, slope) = FitLine(strong);
        var driftMs = strong.Max(p => Math.Abs(p.Error - offset - slope * p.Beat)) * 1000 / Rate;
        return (phase + offset, period + slope, strong.Count >= 6 && driftMs <= 12);
    }

    /// <summary>Which of four beats is the first of the bar (-1 when unclear), and whether bars have four beats at all.</summary>
    private static (int Bar, bool Four) FirstOfBar(float[] down, double phase, double period, int beats)
    {
        double[] Shares(int length)
        {
            double[] sum = new double[length], count = new double[length];
            for (var b = 0; b < beats; b++)
            {
                var i = (int)Math.Round((phase + b * period) * Models.BeatRate);
                if (i < 1 || i + 1 >= down.Length) continue;
                sum[b % length] += 1 / (1 + Math.Exp(-Math.Max(down[i], Math.Max(down[i - 1], down[i + 1]))));
                count[b % length]++;
            }
            return [.. sum.Zip(count, (s, c) => s / Math.Max(1, c))];
        }
        double[] four = Shares(4), three = Shares(3);
        var ranked = four.OrderDescending().ToArray();
        return (ranked[0] > 1.25 * ranked[1] ? Array.IndexOf(four, ranked[0]) : -1, three.Max() < 1.2 * four.Max());
    }

    private static double[] VocalsPerBeat(Models.Reading reading, double phase, double period, int beats)
    {
        var usual = reading.Mix.Average() + 1e-9;
        return [.. Enumerable.Range(0, beats).Select(b =>
        {
            // Each value describes 93 ms of sound, counted from its start.
            int from = Math.Clamp((int)((phase + b * period - 0.046) * Models.VocalRate), 0, reading.Vocal.Length - 1);
            int to = Math.Clamp((int)((phase + (b + 1) * period - 0.046) * Models.VocalRate), from + 1, reading.Vocal.Length);
            var db = 10 * Math.Log10(reading.Vocal.AsSpan(from, to - from).ToArray().Average() / usual + 1e-9);
            return Math.Clamp((db + 18) / 10, 0, 1);
        })];
    }

    private static (double[] Bass, double[] Upper) Envelopes(TrackAudio audio)
    {
        var split = new BassSplit(audio.SampleRate, 150);
        var hop = (double)audio.SampleRate / Rate;
        var frames = (int)(audio.Length / hop);
        double[] bass = new double[frames], rest = new double[frames];
        var n = 0;
        for (var f = 0; f < frames; f++)
        {
            var end = (int)((f + 1) * hop);
            var count = end - n;
            for (; n < end; n++)
            {
                var (b, r) = split.Next((audio.Left[n] + audio.Right[n]) * 0.5);
                bass[f] += b * b;
                rest[f] += r * r;
            }
            bass[f] /= count;
            rest[f] /= count;
        }
        return (bass, rest);
    }

    /// <summary>Marks the moments when the bass gets louder, which is where kicks start.</summary>
    private static double[] Onsets(double[] power)
    {
        const int span = 5; // 10 ms
        var level = power.Select(p => Math.Sqrt(p)).ToArray();
        var result = new double[level.Length];
        for (var i = span; i < level.Length; i++) result[i] = Math.Max(0, level[i] - level[i - span]);
        return result;
    }

    private static double FindTempo(double[] onsets)
    {
        var mean = onsets.Average();
        var x = onsets.Select(o => o - mean).ToArray();
        double Strength(double bpm) =>
            Magnitude(x, bpm / 60) + Magnitude(x, bpm / 30) + 0.5 * Magnitude(x, bpm / 15);

        var best = Best(100, 170, 0.1);
        best = Best(best - 0.12, best + 0.12, 0.01);
        return best;

        double Best(double from, double to, double step) =>
            Enumerable.Range(0, (int)Math.Round((to - from) / step) + 1).AsParallel()
                .Select(i => from + i * step).Select(b => (Bpm: b, Score: Strength(b)))
                .MaxBy(r => r.Score).Bpm;
    }

    private static double Magnitude(double[] x, double hz)
    {
        var (sin, cos) = Math.SinCos(2 * Math.PI * hz / Rate);
        double re = 0, im = 0, c = 1, s = 0;
        foreach (var v in x)
        {
            re += v * c;
            im += v * s;
            (c, s) = (c * cos - s * sin, s * cos + c * sin);
        }
        return Math.Sqrt(re * re + im * im);
    }

    private static double FindPhase(double[] onsets, double period, int from, int to, double low, double high) =>
        FindPhase(onsets, period, from, to, low, high, out _);

    private static double FindPhase(double[] onsets, double period, int from, int to, double low, double high, out double strength)
    {
        double best = low;
        strength = -1;
        for (var phase = low; phase < high; phase += 0.25)
        {
            double sum = 0;
            var count = 0;
            for (var t = phase + Math.Ceiling((from - phase) / period) * period; t < to - 3; t += period)
            {
                if (t < 2) continue;
                var i = (int)t;
                var f = t - i;
                sum += onsets[i] * (1 - f) + onsets[i + 1] * f + 0.5 * (onsets[i - 1] + onsets[i + 2]);
                count++;
            }
            if (count > 0 && sum / count > strength) (best, strength) = (phase, sum / count);
        }
        return best;
    }

    /// <summary>
    /// The model is right about which moments are beats, but its steps are 20 ms wide. This finds the exact click of the
    /// drums in every 16 beats and draws a straight line through the clicks that agree with each other.
    /// </summary>
    private static (double Phase, double Period) AlignToClicks(double[] upper, double phase, double period)
    {
        const int group = 16;
        var clicks = Clicks(upper, phase, period, 1).Select((shift, i) => (Beat: 1 + (i + 0.5) * group, Shift: shift))
            .Where(c => !double.IsNaN(c.Shift)).ToList();
        if (clicks.Count < 4) return (phase, period);

        // Try the line through every pair of clicks and keep the one that most others lie on.
        var (offset, slope, support) = (0.0, 0.0, 0);
        foreach (var a in clicks)
            foreach (var b in clicks)
            {
                if (b.Beat - a.Beat < 64) continue;
                var s = (b.Shift - a.Shift) / (b.Beat - a.Beat);
                if (Math.Abs(s) > period * 0.0005) continue;
                var o = a.Shift - s * a.Beat;
                var count = clicks.Count(c => Math.Abs(c.Shift - o - s * c.Beat) <= 1.5);
                if (count > support) (offset, slope, support) = (o, s, count);
            }
        if (support < Math.Max(4, clicks.Count * 0.4)) return (phase, period);
        var near = clicks.Where(c => Math.Abs(c.Shift - offset - slope * c.Beat) <= 1.5).Select(c => (c.Beat, c.Shift, 1.0)).ToList();
        (offset, slope) = FitLine(near);
        return (phase + offset, period + slope);
    }

    /// <summary>The distance, in frames, from the grid to the clearest click in every 16 beats. NaN where no click stands out.</summary>
    private static List<double> Clicks(double[] upper, double phase, double period, int first)
    {
        const int group = 16, reach = 20; // 40 ms each way
        List<double> result = [];
        for (; phase + (first + group) * period + reach + 2 < upper.Length; first += group)
        {
            var rise = new double[2 * reach + 1];
            for (var b = first; b < first + group; b++)
            {
                var centre = (int)Math.Round(phase + b * period);
                for (var k = 0; k < rise.Length; k++)
                    if (centre + k - reach - 3 >= 0)
                        rise[k] += Math.Max(0, Math.Sqrt(upper[centre + k - reach]) - Math.Sqrt(upper[centre + k - reach - 3]));
            }
            var best = Array.IndexOf(rise, rise.Max());
            result.Add(rise[best] > 3 * rise.Average() ? best - 1.5 - reach : double.NaN);
        }
        return result;
    }

    /// <summary>
    /// The deep part of a kick can swell 20 ms after its click, and it is the click that people hear as "on the beat".
    /// This overlays every beat of the track and returns the distance to that click, in frames.
    /// </summary>
    private static double AttackShift(double[] upper, double phase, double period, int early)
    {
        const int before = 30, after = 16; // 60 ms and 32 ms
        var shape = new double[before + after];
        for (var t = phase + period; t + after < upper.Length; t += period)
            for (var k = 0; k < shape.Length; k++)
                if ((int)Math.Round(t) + k - before is var i and >= 0) shape[k] += Math.Sqrt(upper[i]);
        int best = -1;
        double rise = 0;
        for (var k = Math.Max(3, before - early); k < shape.Length; k++)
            if (shape[k] - shape[k - 3] > rise) (best, rise) = (k, shape[k] - shape[k - 3]);
        return best >= 0 && rise > 0.15 * shape.Average() ? best - 1 - before : 0;
    }

    private static (double Offset, double Slope) FitLine(List<(double Beat, double Error, double Weight)> points)
    {
        if (points.Count < 3) return (0, 0);
        double w = points.Sum(p => p.Weight), mx = points.Sum(p => p.Weight * p.Beat) / w, my = points.Sum(p => p.Weight * p.Error) / w;
        var slope = points.Sum(p => p.Weight * (p.Beat - mx) * (p.Error - my)) / points.Sum(p => p.Weight * (p.Beat - mx) * (p.Beat - mx));
        return (my - slope * mx, slope);
    }

    private static double[] PerBeat(double[] power, double phase, double period, int beats) =>
        Enumerable.Range(0, Math.Max(0, beats)).Select(b =>
        {
            int from = (int)(phase + b * period), to = (int)(phase + (b + 1) * period);
            return 10 * Math.Log10(power.AsSpan(from, to - from).ToArray().Average() + 1e-9);
        }).ToArray();

    /// <summary>Dance tracks change every 32 beats, so the best start is the one where most changes land.</summary>
    private static (int Start, double Confidence) FindPhrase(double[] bass, double[] rest, int bar)
    {
        const int span = 8;
        var score = new double[Phrase];
        for (var b = span; b + span < bass.Length; b++)
            score[b % Phrase] += Math.Min(12, Change(bass, b)) + Math.Min(12, Change(rest, b));
        // A phrase can only start on the first beat of a bar.
        if (bar >= 0)
            for (var i = 0; i < Phrase; i++)
                if (i % 4 != bar) score[i] = 0;
        var start = Array.IndexOf(score, score.Max());
        return (start, score.Max() / Math.Max(1e-9, score.Where(x => x > 0).DefaultIfEmpty(1).Average()));

        static double Change(double[] x, int b) =>
            Math.Abs(x.AsSpan(b, span).ToArray().Average() - x.AsSpan(b - span, span).ToArray().Average());
    }
}
