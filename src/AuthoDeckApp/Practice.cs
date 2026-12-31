using AuthoDeck;

namespace AuthoDeck.App;

/// <summary>How one move went.</summary>
/// <param name="Late">Beats after the right moment, negative when it came too early. Null when the time does not count or nothing moved.</param>
/// <param name="Reached">Where the control ended. Null for buttons and jog wheels.</param>
/// <param name="Missed">Nothing happened there.</param>
/// <param name="Score">From 0 to 1.</param>
public sealed record PartResult(string Control, double? Late, double? Reached, double Target, bool Missed, double Score);

public sealed record StepResult(double Score, IReadOnlyList<PartResult> Parts);

/// <summary>
/// Compares what the hands of a person do with the moves of a lesson. It does not care where the moves come from: a real
/// DDJ-FLX4 or the mouse on the 3D deck. All times are beats, so a slower lesson is judged like a fast one.
/// </summary>
public sealed class Practice
{
    private const double Early = 2, Prepared = 4; // beats around a move in which it still counts
    private const double Near = 0.06;             // a knob that is this close is at the right place

    private readonly Lesson _lesson;
    private readonly Dictionary<string, List<(double Beat, double Value)>> _seen = [];
    private readonly ILookup<string, Move> _moves;

    /// <summary>Where the controls are now, as far as they are known.</summary>
    public Dictionary<string, double> Hands { get; } = [];
    public StepResult?[] Results { get; }

    public Practice(Lesson lesson)
    {
        _lesson = lesson;
        _moves = lesson.Score.Moves.OrderBy(m => m.Beat).ToLookup(m => m.Control);
        Results = new StepResult?[lesson.Steps.Count];
    }

    public void Touch(string control, double value, double beat)
    {
        Hands[control] = value;
        if (!_seen.TryGetValue(control, out var seen)) _seen[control] = seen = [];
        seen.Add((beat, value));
    }

    /// <summary>The lesson goes on from another beat. What was done after it does not count any more, and the controls stay where they are.</summary>
    public void Rewind(double beat)
    {
        foreach (var (control, value) in Hands) _seen[control] = [(double.NegativeInfinity, value)];
        for (var i = 0; i < Results.Length; i++)
            if (_lesson.Steps[i].Beat >= beat - 1e-6 || JudgeAt(i) > beat) Results[i] = null;
    }

    /// <summary>The beat after which nothing can change the result of a step.</summary>
    public double JudgeAt(int step) => _lesson.Steps[step].Moves.Max(m => Window(m).To);

    public void Judge(int step)
    {
        List<PartResult> parts = [.. _lesson.Steps[step].Moves.Where(Counts).Select(Judge)];
        Results[step] = new(parts.Count == 0 ? 1 : parts.Average(p => p.Score), parts);
    }

    /// <summary>All results together from 0 to 1, or null while there are none.</summary>
    public double? Total => Results.OfType<StepResult>().Where(r => r.Parts.Count > 0).Select(r => (double?)r.Score).Average();

    /// <summary>A line that only says where a knob is asks for nothing, and neither does a move that the deck makes.</summary>
    private bool Counts(Move m) => !_lesson.Helps.Contains(m.Control) && (!Lesson.IsPosition(m.Control) || Math.Abs(m.To - m.From) > 0.01);

    /// <summary>Nobody hears this move, so its exact time does not matter.</summary>
    private bool Silent(Move m)
    {
        if (m.Control.Contains(".mode_") || m.Control.EndsWith(".shift") || m.Control is "fx.select" or "fx.channel" || m.Control.EndsWith(".trim")) return true;
        if (m.Control == "fx.depth") return _lesson.Score.Start.GetValueOrDefault("fx.on") + _lesson.Score.Presses("fx.on", m.Beat) is 0 or 2;
        if (!m.Control.StartsWith("ch") && !m.Control.EndsWith(".tempo")) return false;
        var deck = m.Control[m.Control.IndexOf('.') - 1] - '0';
        // The channel is closed, or its deck stands still and no hand is on it.
        if (m.Control.EndsWith(".fader") && DeckMixer.Crossfader($"ch{deck}", _lesson.Score.ValueAt("crossfader", m.Beat)) == 0) return true;
        return !m.Control.EndsWith(".fader") && _lesson.Score.ValueAt($"ch{deck}.fader", m.Beat + m.Length) < 0.01 && _lesson.Score.ValueAt($"ch{deck}.fader", m.Beat) < 0.01
            || !_lesson.Score.Tracks.Any(t => t.Deck == deck && _lesson.Score.FirstSound(t) < m.Beat + m.Length && t.ToBeat > m.Beat);
    }

    /// <summary>The time in which a movement belongs to this move, and not to the one before or after it on the same control.</summary>
    private (double From, double To) Window(Move m)
    {
        var reach = Silent(m) ? Prepared : Early;
        double from = m.Beat - reach, end = m.Beat + m.Length, to = end + reach;
        foreach (var other in _moves[m.Control])
        {
            if (ReferenceEquals(other, m) || other == m) continue;
            if (other.Beat < m.Beat) from = Math.Max(from, (Math.Min(other.Beat + other.Length, m.Beat) + m.Beat) / 2);
            else to = Math.Min(to, (end + Math.Max(end, other.Beat)) / 2);
        }
        return (from, Math.Min(to, _lesson.Score.Beats));
    }

    private PartResult Judge(Move m)
    {
        var (from, to) = Window(m);
        var seen = _seen.GetValueOrDefault(m.Control) ?? [];
        var inside = seen.Where(s => s.Beat >= from && s.Beat <= to).ToList();
        if (m.Control.EndsWith(".jog")) return Jog(m, seen, inside, from);
        if (!Lesson.IsPosition(m.Control))
        {
            var presses = inside.Where(s => s.Value > 0.5).ToList();
            if (presses.Count == 0) return new(m.Control, null, null, 1, true, 0);
            var late = presses.MinBy(p => Math.Abs(p.Beat - m.Beat)).Beat - m.Beat;
            return new(m.Control, Silent(m) ? null : late, null, 1, false, Timing(m, late));
        }

        if (seen.Count == 0) return new(m.Control, null, null, m.To, true, 0); // the controller has not told us anything about it yet
        var before = seen.LastOrDefault(s => s.Beat < from, seen[0]).Value;
        var reached = inside.Count > 0 ? inside[^1].Value : before;
        double middle = (m.From + m.To) / 2, way = Math.Sign(m.To - m.From);
        // On a small turn a tenth of the knob is already far away.
        var room = Math.Min(Near, Math.Abs(m.To - m.From) / 3);
        var place = Math.Clamp(1 - (Math.Abs(reached - m.To) - room) / 0.3, 0, 1);
        if (inside.Count == 0)
        {
            // Already there from before is fine when nobody hears it, and otherwise it came too early.
            var there = place > 0.99;
            return new(m.Control, null, reached, m.To, !there, there ? Silent(m) ? 1 : 0.5 : 0);
        }
        double? crossed = way * (before - middle) >= 0 ? null : inside.Where(s => way * (s.Value - middle) >= 0).Select(s => (double?)s.Beat).FirstOrDefault();
        var off = crossed - (m.Beat + m.Length / 2);
        return new(m.Control, Silent(m) ? null : off, reached, m.To, false, off is { } d ? Math.Min(place, Timing(m, d)) : place / 2); // the right knob at the wrong time is still wrong
    }

    private PartResult Jog(Move m, List<(double Beat, double Value)> seen, List<(double Beat, double Value)> inside, double from)
    {
        // Without a number of beats it is a spinback: the hand throws the record back.
        var way = m.IsStroke ? Math.Sign(m.Beats!.Value) : -1;
        if (inside.Count == 0) return new(m.Control, null, null, way, true, 0);
        var before = seen.LastOrDefault(s => s.Beat < from, inside[0]).Value;
        if (m.IsStroke)
        {
            // One push or pull. A hand may be a little early or late, but it has to go the right way.
            double At(double beat) => seen.LastOrDefault(s => s.Beat <= beat, seen[0]).Value;
            var right = Enumerable.Range(-4, 9).Any(lag => way * (At(m.Beat + m.Length + lag * 0.05) - At(m.Beat + lag * 0.05)) > 0.01);
            return new(m.Control, null, null, way, false, right ? 1 : 0);
        }
        var last = before;
        double? began = null;
        foreach (var (beat, value) in inside)
        {
            if (began is null && value < last) began = beat;
            last = value;
        }
        return began is { } b && before - inside.Min(s => s.Value) > 0.2 ? new(m.Control, b - m.Beat, null, way, false, Timing(m, b - m.Beat)) : new(m.Control, null, null, way, false, 0);
    }

    /// <summary>A quarter of a beat is on time. A long, slow move may wander more.</summary>
    private double Timing(Move m, double late)
    {
        if (Silent(m)) return 1;
        var press = !Lesson.IsPosition(m.Control);
        double fine = Math.Max(0.25, press ? 0 : m.Length * 0.25), most = fine + Math.Max(1, press ? 0 : m.Length * 0.5);
        return Math.Clamp((most - Math.Abs(late)) / (most - fine), 0, 1);
    }
}
