namespace AuthoDeck;

/// <summary>
/// Matches the loudness of the songs with the TRIM knobs, as a DJ does while the next song is still silent. The measured
/// correction of each song becomes a move on the deck, and the mixer reads the knob, so what you see is what you hear.
/// </summary>
public static class TrimKnob
{
    private const double Most = 9;      // dB with the knob fully to the right, as on the DDJ-FLX4
    private const double Smallest = 0.3; // dB. Nobody hears less, so the knob stays where it is.
    private const double Ahead = 16, Turn = 4; // beats before the song enters, and how long the hand turns
    private const double Hold = 32, Ease = 64; // beats of the song after a loud loop

    /// <summary>The factor for a knob position. The middle changes nothing, and fully to the left is silent.</summary>
    public static double Gain(double knob) => knob <= 0.5 ? 2 * knob : Math.Pow(10, (2 * knob - 1) * Most / 20);

    /// <summary>The knob position for a factor. The knob cannot give more than 9 dB.</summary>
    public static double Knob(double gain) => gain <= 1 ? Math.Max(0, gain / 2) : Math.Min(1, 0.5 + Decibels(gain) / Most / 2);

    /// <summary>Is the loudness matching already among the moves?</summary>
    public static bool Shown(MixScore score) => score.Start.ContainsKey("ch1.trim");

    /// <summary>The score with the TRIM moves that give every song its measured loudness.</summary>
    public static MixScore Show(MixScore score, IReadOnlyList<DeckMixer.Source> sources)
    {
        if (Shown(score)) return score;
        Dictionary<string, double> start = new(score.Start) { ["ch1.trim"] = 0.5, ["ch2.trim"] = 0.5 };
        Dictionary<int, double> now = new() { [1] = 0.5, [2] = 0.5 }, free = new() { [1] = 0, [2] = 0 };
        var others = score.Tracks.Count > 2 ? "the others" : "the old one";
        List<Move> moves = [];
        for (var i = 0; i < score.Tracks.Count; i++)
        {
            var (track, source) = (score.Tracks[i], sources[i]);
            var control = $"ch{track.Deck}.trim";
            double level = Snap(source.Trim), opening = Snap(level * source.Welcome);
            var knob = Knob(opening);
            if (track.FromBeat <= 0)
            {
                (start[control], now[track.Deck]) = (knob, knob);
                if (opening != 1) moves.Add(new(control, 0, Turn, knob, knob, $"TRIM of channel {track.Deck} is at {Says(opening)}, because this song is {Than(opening)} the others."));
            }
            else if (Math.Abs(Decibels(opening / Gain(now[track.Deck]))) >= Smallest)
            {
                // The deck is silent here: the last song has left it and the next one has not entered.
                var from = Math.Max(free[track.Deck], score.FirstSound(track) - Ahead);
                var why = source.Welcome > 1 ? "The loop before this song is loud, so it starts a little louder too."
                    : opening == 1 ? $"This song is already as loud as {others}." : $"This song is {Than(opening)} {others}.";
                moves.Add(new(control, from, Math.Min(Turn, (score.FirstSound(track) - from) / 2), now[track.Deck], knob, $"Match the loudness: TRIM of channel {track.Deck} to {Says(opening)}. {why}"));
                now[track.Deck] = knob;
            }
            if (source.Welcome > 1 && Knob(level) < knob)
            {
                double from = track.FromBeat + Hold / track.BeatsPerBeat, length = Math.Min(Ease / track.BeatsPerBeat, track.ToBeat - from);
                if (length > 0)
                {
                    moves.Add(new(control, from, length, knob, Knob(level), $"Slowly turn TRIM back to {Says(level)}, the usual loudness of this set."));
                    now[track.Deck] = Knob(level);
                }
            }
            free[track.Deck] = track.ToBeat;
        }
        return new(score.Bpm, score.Beats, score.Tracks, score.Transitions, score.Tempo, start, [.. score.Moves.Concat(moves).OrderBy(m => m.Beat)]);
    }

    private static double Decibels(double gain) => 20 * Math.Log10(gain);
    private static double Snap(double gain) => Math.Abs(Decibels(gain)) < Smallest ? 1 : gain;
    private static string Says(double gain) => gain == 1 ? "the middle" : $"{Decibels(Gain(Knob(gain))):+0.0;-0.0} dB";
    private static string Than(double gain) => gain > 1 ? "quieter than" : "louder than";
}
