using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuthoDeck;

/// <summary>One timed move on a real control. Control names and 0-1 values match the 3D DDJ-FLX4. Buttons are held from Beat to Beat + Length.</summary>
/// <param name="Beats">For LOOP IN the length of the loop, for PLAY the time the record takes to stop, both in beats of the track. For the jog wheel how far a hand moves the record, negative is back. A jog move without it is a spinback.</param>
/// <param name="Ends">For LOOP IN with a loop that was saved earlier: the beat where the track would be just after the loop. Without it, the loop starts where the track is.</param>
/// <param name="Cue">For a pad: the saved place it jumps to, as the beat where the track would be there. For the first move of a scratch: the place where the hand holds the record.</param>
/// <param name="Semitones">For a pad in KEYBOARD mode: how much higher or lower the saved sound plays. It has the voice only, and stops when the pad is let go.</param>
/// <param name="Voice">For a scratch: the hand moves a word, so the voice is loud and its music far back.</param>
public sealed record Move(string Control, double Beat, double Length, double From, double To, string Say,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Beats = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Ends = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Cue = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Semitones = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Voice = false)
{
    [JsonIgnore] public bool IsStroke => Control.EndsWith(".jog") && Beats is not null;
    [JsonIgnore] public bool IsCue => Control.Contains(".pad") && Cue is not null;

    /// <summary>The first beat of the sound that a LOOP IN repeats.</summary>
    public double LoopStart(double length) => Ends is { } end ? end - length : Beat;
}

/// <summary>A tempo at a beat of the mix. Between two points the tempo changes evenly. Two points on one beat are a jump.</summary>
public sealed record TempoPoint(double Beat, double Bpm);

/// <summary>
/// The track plays from FromBeat to ToBeat of the mix. BeatsPerBeat is 1, or 2 or 0.5 when one track runs at double the tempo of the other.
/// </summary>
public sealed record DeckTrack(int Deck, string AudiusId, string Name, double Bpm, double StartSeconds, double FromBeat, double ToBeat, double BeatsPerBeat = 1)
{
    /// <summary>The place in the track, in seconds, at a beat of the mix.</summary>
    public double SourceSeconds(double beat) => StartSeconds + (beat - FromBeat) * BeatsPerBeat * 60 / Bpm;

    public double Speed(double mixBpm) => mixBpm * BeatsPerBeat / Bpm;
}

/// <summary>From this beat on, the lamp of a button is on or off. For buttons whose lamp says more than "pressed right now".</summary>
/// <param name="Flash">It flashes instead of staying lit.</param>
public sealed record Lamp(string Control, double Beat, bool On, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Flash = false);

/// <summary>The new track enters at Enter, takes over at Swap, and the old track is gone at Gone. From and To are places in the list of tracks.</summary>
public sealed record Transition(string Trick, double Enter, double Swap, double Gone, int From, int To, string Reason);

/// <summary>Everything that happens in a mix of two or more tracks. All times are in beats of the mix.</summary>
public sealed record MixScore(
    double Bpm, double Beats, List<DeckTrack> Tracks, List<Transition> Transitions,
    List<TempoPoint> Tempo, Dictionary<string, double> Start, List<Move> Moves)
{
    // The first transition, for readers of the score that only know pairs.
    public string Trick => Transitions.Count > 1 ? "set" : Transitions[0].Trick;
    public double Enter => Transitions[0].Enter;
    public double Swap => Transitions[0].Swap;
    public double Gone => Transitions[0].Gone;
    public string Reason => Transitions[0].Reason;
    public DeckTrack Deck1 => Tracks[0];
    public DeckTrack Deck2 => Tracks[1];

    /// <summary>Only for the 3D deck. Buttons without an entry keep the usual lamp.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Lamp>? Lamps { get; init; }

    private readonly ILookup<string, Move> _byControl = Moves.OrderBy(m => m.Beat).ToLookup(m => m.Control);

    /// <summary>The tempo sliders are used in their +/-10% range.</summary>
    public static double Slider(double speed) => Math.Clamp(0.5 + (speed - 1) / 0.2, 0, 1);

    public double ValueAt(string control, double beat)
    {
        var value = Start.GetValueOrDefault(control);
        foreach (var m in _byControl[control])
        {
            if (beat < m.Beat) break;
            value = beat >= m.Beat + m.Length ? m.To : m.From + (m.To - m.From) * (beat - m.Beat) / m.Length;
        }
        return value;
    }

    /// <summary>How often a button has been pressed up to a beat.</summary>
    public int Presses(string button, double beat) => _byControl[button].Count(m => beat >= m.Beat);

    /// <summary>
    /// The beat of the mix whose sound a deck plays. This differs from the real beat only inside a loop:
    /// LOOP 4 BEAT starts or ends one, LOOP IN starts one of any length, LOOP OUT ends it, and LOOP HALF makes it shorter.
    /// </summary>
    public double LoopedBeat(DeckTrack track, double beat)
    {
        double start = 0, length = 0, back = 0;
        foreach (var m in _loops[track.Deck])
        {
            if (m.Beat > beat || m.Beat >= track.ToBeat) break;
            if (m.Beat < track.FromBeat) continue;
            if (m.Control.EndsWith("loop_half")) length /= 2;
            else if (m.Control.EndsWith("loop_in")) 
            {
                // LOOP IN inside a running loop starts the new one from what is playing right now.
                back = length > 0 ? length * Math.Floor((m.Beat - start) / length) + back : 0;
                length = m.Beats!.Value / track.BeatsPerBeat;
                start = m.LoopStart(length);
            }
            else if (m.Control.EndsWith("loop_out")) (start, length, back) = (0, 0, 0);
            else (start, length, back) = length > 0 ? (0, 0, 0) : (m.Beat, 4 / track.BeatsPerBeat, 0);
        }
        return length > 0 ? beat - length * Math.Floor((beat - start) / length) - back : beat;
    }

    /// <summary>
    /// The scratches and jumps to saved places of a track. Those of a new track can come before it starts, while its deck stands still.
    /// </summary>
    public List<Move> Hands(DeckTrack track)
    {
        var free = Tracks.Where(t => t.Deck == track.Deck && t.FromBeat < track.FromBeat).Select(t => t.ToBeat).DefaultIfEmpty(0).Max();
        return [.. Moves.Where(m => (m.IsStroke || m.IsCue) && m.Control[4] - '0' == track.Deck && m.Beat >= free && m.Beat < track.ToBeat).OrderBy(m => m.Beat)];
    }

    /// <summary>The beat where people first hear something of a track.</summary>
    public double FirstSound(DeckTrack track) => Math.Min(track.FromBeat, Hands(track) is [var first, ..] ? first.Beat : track.FromBeat);

    /// <summary>
    /// Where a hand stops the record: a spin of the jog wheel, or a press of PLAY, which slows the record down like vinyl.
    /// </summary>
    public (double From, double To, bool Spin)? Stop(DeckTrack track)
    {
        var m = Moves.Where(m => (m.Control == $"deck{track.Deck}.jog" && m.Beats is null || m.Control == $"deck{track.Deck}.play") && m.Beat >= track.FromBeat && m.Beat < track.ToBeat).MinBy(m => m.Beat);
        if (m is null) return null;
        var spin = m.Control.EndsWith("jog");
        return (m.Beat, m.Beat + (spin ? m.Length : m.Beats!.Value / track.BeatsPerBeat), spin);
    }

    private readonly ILookup<int, Move> _loops = Moves.Where(m => m.Control.Contains(".loop_")).OrderBy(m => m.Beat).ToLookup(m => m.Control[4] - '0');

    public double BpmAt(double beat)
    {
        var bpm = Bpm;
        for (var i = 0; i < Tempo.Count; i++)
        {
            var p = Tempo[i];
            if (beat < p.Beat)
                return i == 0 ? p.Bpm : bpm + (p.Bpm - bpm) * (beat - Tempo[i - 1].Beat) / (p.Beat - Tempo[i - 1].Beat);
            bpm = p.Bpm;
        }
        return bpm;
    }

    public double SecondsAt(double beat)
    {
        double seconds = 0;
        foreach (var (from, to, start, end) in Stretches())
        {
            if (beat <= from) break;
            var part = Math.Min(beat, to) - from;
            seconds += Duration(part, start, (end - start) / (to - from));
        }
        return seconds;
    }

    public double BeatAt(double seconds)
    {
        if (seconds <= 0) return 0;
        foreach (var (from, to, start, end) in Stretches())
        {
            var slope = (end - start) / (to - from);
            var length = Duration(to - from, start, slope);
            if (seconds <= length)
                return from + (Math.Abs(slope) < 1e-9 ? seconds * start / 60 : start * (Math.Exp(slope * seconds / 60) - 1) / slope);
            seconds -= length;
        }
        return Beats + seconds * BpmAt(Beats) / 60;
    }

    private static double Duration(double beats, double bpm, double slope) =>
        Math.Abs(slope) < 1e-9 ? beats * 60 / bpm : 60 / slope * Math.Log((bpm + slope * beats) / bpm);

    private IEnumerable<(double From, double To, double StartBpm, double EndBpm)> Stretches()
    {
        var at = new TempoPoint(0, Tempo.Count > 0 ? Tempo[0].Bpm : Bpm);
        foreach (var p in Tempo)
        {
            if (p.Beat > at.Beat) yield return (at.Beat, p.Beat, at.Bpm, p.Bpm);
            at = p;
        }
        if (Beats > at.Beat) yield return (at.Beat, Beats, at.Bpm, at.Bpm);
    }

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
}
