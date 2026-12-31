namespace AuthoDeck;

/// <summary>
/// The scratches of one transition for a slow lesson. A finished mix can be stretched, but a scratch falls apart in that: it is all
/// sliding pitch and short sounds. So it is taken out of the mix and played again by a hand that has more time. The hand
/// keeps its speed and moves further, so a word stays the same word at the same pitch.
/// </summary>
public static class SlowScratch
{
    private const int Rate = DeckMixer.SampleRate;
    private const double Lead = 6, Rest = 4; // beats before the first stroke and after the takeover, for the fades of the mixer
    private const double Rise = 0.022;       // seconds that a push loses while the hand gets up to speed

    /// <param name="First">The first sample in the mix.</param>
    /// <param name="InMix">The scratches exactly as they are in the mix, left and right in turn.</param>
    /// <param name="Slow">The same at the lesson speed. It starts at First divided by the speed.</param>
    public sealed record Layer(int First, float[] InMix, float[] Slow);

    /// <param name="gain">What the mixer turned the whole mix down by.</param>
    /// <returns>Null when nobody scratches in this transition.</returns>
    public static Layer? Render(MixScore score, IReadOnlyList<DeckMixer.Source> sources, int transition, double speed, double gain)
    {
        var t = score.Transitions[transition];
        var track = score.Tracks[t.To];
        var strokes = score.Hands(track).Where(m => m.IsStroke && m.Beat < track.FromBeat).ToList();
        if (strokes.Count == 0) return null;
        // The part starts on a whole sample, so that it can be taken out of the mix exactly.
        var first = (int)(score.SecondsAt(Math.Max(0, Math.Floor(strokes[0].Beat) - Lead)) * Rate);
        var from = score.BeatAt((double)first / Rate);
        var frames = (int)(score.SecondsAt(track.FromBeat) * Rate) - first;
        var pace = Math.Clamp(track.Bpm / score.BpmAt(strokes[0].Beat), 0.5, 2);
        var before = -(TechniqueLibrary.Get(t.Trick).Moves.First(m => m.IsStroke).Cue ?? 0) * pace + Rise * track.Bpm / 60; // from the hand to the sound
        return new(first, Part(1), Part(speed));

        float[] Part(double tempoFactor)
        {
            var more = 1 / tempoFactor;
            var own = score.Moves.Where(m => (m.Control == "crossfader" || m.Control.StartsWith($"ch{track.Deck}.")) && m.Beat + m.Length > from && m.Beat < track.FromBeat);
            var start = score.Start.Keys.Concat(own.Select(m => m.Control)).Distinct().Where(c => !c.StartsWith("fx.")).ToDictionary(c => c, c => score.ValueAt(c, from));
            List<Move> moves = [.. own, .. strokes.Select((m, n) => m with { Beats = m.Beats * more, Cue = n == 0 ? m.Cue - before * (more - 1) : null })];
            var end = track.FromBeat + Rest;
            List<TempoPoint> tempo = [new(0, score.BpmAt(from) * tempoFactor), .. score.Tempo.Where(p => p.Beat > from && p.Beat < end).Select(p => new TempoPoint(p.Beat - from, p.Bpm * tempoFactor))];
            var alone = new MixScore(tempo[0].Bpm, end - from, [track with { FromBeat = track.FromBeat - from, ToBeat = end - from }], [], tempo, start,
                [.. moves.OrderBy(m => m.Beat).Select(m => m with { Beat = m.Beat - from, Ends = m.Ends - from, Cue = m.Cue - from })]);
            var sound = DeckMixer.Render(alone, [sources[t.To]]);
            var part = sound.Stereo[..Math.Min(sound.Stereo.Length, 2 * (int)(frames * more))];
            for (var i = 0; i < part.Length; i++) part[i] *= (float)(gain / sound.Gain);
            return part;
        }
    }
}
