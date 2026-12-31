namespace AuthoDeck;

/// <summary>
/// Changes the tempo of a track without changing its pitch (WSOLA). Short pieces are laid over each other,
/// each moved by a few milliseconds so that the waves join up. On every beat the piece is put
/// back to within 3 ms of where it belongs, so drum hits stay on the grid.
/// </summary>
public static class KeyLock
{
    private const int Hop = 720, Size = 2 * Hop, Reach = 576, OnBeat = 144, Coarse = 4; // 15 ms steps, 12 ms and 3 ms search at 48 kHz

    /// <param name="audio">The track.</param>
    /// <param name="frames">Length of the result at the mixer's sample rate.</param>
    /// <param name="source">The place in the track, in seconds, for each moment of the result.</param>
    /// <param name="grid">The beats of the track.</param>
    /// <param name="pitch">Plays everything higher or lower by this factor, still at the same tempo.</param>
    public static (float[] Left, float[] Right) Render(TrackAudio audio, int frames, Func<double, double> source, BeatGrid grid, double pitch = 1) =>
        Render(audio, frames, source, seconds => (seconds - grid.FirstBeat) * grid.Bpm / 60, pitch);

    /// <param name="beats">Goes past a whole number at every place, in seconds, that has to be back within 3 ms.</param>
    /// <param name="stay">Go on with the same piece for as long as it is within reach. For a source that keeps its hits at their own speed.</param>
    public static (float[] Left, float[] Right) Render(TrackAudio audio, int frames, Func<double, double> source, Func<double, double> beats, double pitch = 1, bool stay = false)
    {
        const int rate = DeckMixer.SampleRate;
        double step = (double)audio.SampleRate / rate * pitch;
        float[] left = new float[frames + Size], right = new float[frames + Size];
        var fade = Enumerable.Range(0, Size).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / Size))).ToArray();
        float[] wanted = new float[Hop / Coarse], around = new float[(Hop + 2 * Reach) / Coarse];
        double previous = double.NaN, lastNominal = double.NaN;

        for (var at = -Hop; at < frames; at += Hop)
        {
            var seconds = source((double)at / rate);
            var nominal = seconds * audio.SampleRate;
            var shift = 0.0;
            if (!double.IsNaN(previous))
            {
                // Does a beat fall where this piece is the loudest one? Then it may hardly move.
                double a = beats(lastNominal / audio.SampleRate + 1.5 * Hop / rate);
                double b = beats(seconds + 1.5 * Hop / rate);
                shift = BestShift(previous + Hop * step, nominal, Math.Floor(b) != Math.Floor(a) ? OnBeat : Reach);
            }
            var start = nominal + shift * step;
            for (var i = 0; i < Size; i++)
            {
                var o = at + i;
                if (o < 0) continue;
                var p = start + i * step;
                left[o] += TrackAudio.At(audio.Left, p) * fade[i];
                right[o] += TrackAudio.At(audio.Right, p) * fade[i];
            }
            (previous, lastNominal) = (start, nominal);
        }
        return (left, right);

        // Finds where the track looks most like the natural continuation of the piece before.
        double BestShift(double continuation, double nominal, int reach)
        {
            for (var i = 0; i < wanted.Length; i++) wanted[i] = Mono(continuation + i * Coarse * step);
            for (var i = 0; i < wanted.Length + 2 * reach / Coarse; i++) around[i] = Mono(nominal + (i * Coarse - reach) * step);
            double best = double.MinValue;
            var shift = 0;
            for (var s = 0; s <= 2 * reach / Coarse; s++)
            {
                double dot = 0, energy = 1e-6;
                for (var i = 0; i < wanted.Length; i++)
                {
                    dot += wanted[i] * around[s + i];
                    energy += around[s + i] * around[s + i];
                }
                var score = dot / Math.Sqrt(energy);
                if (score > best) (best, shift) = (score, s * Coarse - reach);
            }
            // The exact continuation is perfect whenever it is within reach.
            var exact = (continuation - nominal) / step;
            if (stay && Math.Abs(exact) <= reach) return exact;
            return Math.Abs(exact) <= reach && Math.Abs(exact - shift) <= Coarse ? exact : shift;
        }

        float Mono(double p) => TrackAudio.At(audio.Left, p) + TrackAudio.At(audio.Right, p);
    }
}
