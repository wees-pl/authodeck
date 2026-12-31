using System.Text.Json;
using System.Text.Json.Nodes;
using AuthoDeck;

namespace AuthoDeck.App;

/// <summary>One thing to do in a transition: a move, or a few that belong together, such as both halves of a bass swap.</summary>
/// <param name="Says">What to do, in the words of the technique.</param>
/// <param name="Why">What it is good for. Said once in a lesson for each kind of move.</param>
public sealed record LessonStep(double Beat, double End, string[] Says, string? Why, IReadOnlyList<Move> Moves);

/// <summary>
/// One transition of a finished mix, cut out to be learned. It has the same moves on the same decks as in the set, and its
/// beats count from the start of the cut.
/// </summary>
/// <param name="From">Where the cut starts in the mix, in beats of the mix. To is its end.</param>
/// <param name="Score">The moves as the 3D deck shows them, see <see cref="StemPlay.ForDeck"/>.</param>
/// <param name="Before">Controls that are not in their usual position when it begins.</param>
public sealed record Lesson(double From, double To, MixScore Score, IReadOnlyList<LessonStep> Steps, IReadOnlyDictionary<string, double> Before)
{
    private const double LeadIn = 8, LeadOut = 8; // beats around the first and the last thing to do
    private const double Together = 1;            // moves that start within one beat are one step
    private const double Far = 32;                // a move this long after the last transition is only the end of the set

    /// <summary>
    /// What the deck does itself, also while a person practises. In a scratch the crossfader cuts many times within a beat, and one
    /// hand is enough to learn at a time: the one on the record.
    /// </summary>
    public IReadOnlySet<string> Helps { get; } = Score.Moves.Any(m => m.Control == "crossfader" && m.Length <= 0.1 && Score.Moves.Any(s => s.IsStroke && Math.Abs(s.Beat - m.Beat) < 1)) ? new HashSet<string> { "crossfader" } : [];

    /// <summary>Does this step have anything for the hands of a person?</summary>
    public bool Asks(LessonStep step) => step.Moves.Any(m => !Helps.Contains(m.Control));

    /// <summary>Is this a position, and not a button or a jog wheel?</summary>
    public static bool IsPosition(string control) => control is "crossfader" or "fx.channel" or "fx.depth" || control.Split('.') is [_, "fader" or "trim" or "eq_low" or "eq_mid" or "eq_hi" or "cfx" or "tempo"];

    public static Lesson Cut(MixScore mix, int place)
    {
        var all = StemPlay.ForDeck(mix);
        var t = mix.Transitions[place];
        var own = all.Moves.Where(m => Nearest(mix, m.Beat) == place).ToList();
        var from = Math.Max(0, 4 * Math.Floor(Math.Min(own.Select(m => m.Beat).DefaultIfEmpty(t.Enter).Min() - LeadIn, t.Enter - 2 * LeadIn) / 4));
        var leaves = Math.Max(t.Gone, t.Swap);
        var to = Math.Min(mix.Beats, Math.Max(leaves, own.Select(m => m.Beat + m.Length).DefaultIfEmpty(0).Max()) + LeadOut);
        // The next transition is another lesson.
        if (all.Moves.Where(m => Nearest(mix, m.Beat) > place).Select(m => m.Beat).DefaultIfEmpty(to).Min() is var next && next < to) to = Math.Max(next, leaves + 4);
        to = Math.Min(to, mix.Beats);

        Dictionary<string, double> start = [];
        foreach (var control in all.Start.Keys.Concat(all.Moves.Select(m => m.Control)).Distinct())
            if (control == "fx.on") start[control] = all.Presses(control, from - 1e-6) % 2;
            else if (IsPosition(control) || control.EndsWith(".jog")) start[control] = At(all, control, from);
        List<Move> moves = [];
        foreach (var m in all.Moves)
        {
            var end = m.Beat + m.Length;
            if (m.Beat >= from && m.Beat < to) moves.Add(Shifted(m));
            // A move that was already going on goes on from where it is.
            else if (m.Beat < from && end > from && IsPosition(m.Control)) moves.Add(Shifted(m) with { Beat = 0, Length = end - from, From = all.ValueAt(m.Control, from), Say = "" });
        }
        List<Lamp> lamps = [];
        foreach (var known in (all.Lamps ?? []).GroupBy(l => l.Control))
        {
            if (known.LastOrDefault(l => l.Beat <= from) is { } now) lamps.Add(now with { Beat = 0 });
            lamps.AddRange(known.Where(l => l.Beat > from && l.Beat < to).Select(l => l with { Beat = l.Beat - from }));
        }
        List<TempoPoint> tempo = [new(0, mix.BpmAt(from)), .. mix.Tempo.Where(p => p.Beat > from && p.Beat < to).Select(p => p with { Beat = p.Beat - from }), new(to - from, mix.BpmAt(to - 1e-6))];
        var heard = Enumerable.Range(0, mix.Tracks.Count).Where(i => mix.Tracks[i].ToBeat > from && mix.Tracks[i].FromBeat < to).ToList();
        var tracks = heard.Select(i => mix.Tracks[i]).Select(x => x with
        {
            FromBeat = Math.Max(0, x.FromBeat - from), ToBeat = Math.Min(to, x.ToBeat) - from,
            StartSeconds = x.FromBeat >= from ? x.StartSeconds : x.SourceSeconds(from)
        }).ToList();
        var score = new MixScore(tempo[0].Bpm, to - from, tracks,
            [t with { Enter = t.Enter - from, Swap = t.Swap - from, Gone = t.Gone - from, From = heard.IndexOf(t.From), To = heard.IndexOf(t.To) }],
            tempo, start, moves) { Lamps = lamps };
        var steps = Group([.. own.Where(m => m.Beat >= from && m.Beat < to).Select(Shifted)], score);
        var effect = steps.Any(s => s.Moves.Any(m => m.Control == "fx.on"));
        var before = start.Where(s => IsPosition(s.Key) && !s.Key.EndsWith(".fader") && (effect || !s.Key.StartsWith("fx.")) && Math.Abs(s.Value - (s.Key.StartsWith("fx.") ? -1 : 0.5)) > 0.01).ToDictionary();
        return new(from, to, score, steps, before);

        Move Shifted(Move m) => m with { Beat = m.Beat - from, Ends = m.Ends - from, Cue = m.Cue - from };
    }

    // A control that nothing has touched yet is in its usual position, which the score does not have to say.
    private static double At(MixScore score, string control, double beat) =>
        score.Start.ContainsKey(control) || score.Moves.Any(m => m.Control == control && m.Beat <= beat) ? score.ValueAt(control, beat)
        : control.EndsWith(".fader") || control.EndsWith(".jog") || control.StartsWith("fx.") ? 0 : 0.5;

    /// <summary>The transition that a move belongs to: the one it is closest to in time, the same rule as on the deck page. -1 for the end of the set.</summary>
    private static int Nearest(MixScore mix, double beat)
    {
        double Off(Transition t) => Math.Max(0, Math.Max(t.Enter - beat, beat - Math.Max(t.Gone, t.Swap)));
        var place = Enumerable.Range(0, mix.Transitions.Count).MinBy(i => Off(mix.Transitions[i]));
        return place == mix.Transitions.Count - 1 && beat > Math.Max(mix.Transitions[^1].Gone, mix.Transitions[^1].Swap) + Far ? -1 : place;
    }

    private static List<LessonStep> Group(List<Move> moves, MixScore score)
    {
        List<List<Move>> groups = [];
        // A move without words, such as the way back in a scratch, belongs to the one before it.
        foreach (var m in moves.OrderBy(m => m.Beat))
            if (groups.Count == 0 || m.Say != "" && m.Beat - groups[^1][0].Beat >= Together) groups.Add([m]);
            else groups[^1].Add(m);
        HashSet<string> told = [];
        return [.. groups.Select(g => new LessonStep(g[0].Beat, g.Max(m => m.Beat + m.Length), [.. g.Select(m => m.Say).Where(s => s != "").Distinct()],
            g.Select(m => Reason(m, score)).OfType<string>().FirstOrDefault(told.Add), g))];
    }

    /// <summary>Why a DJ makes this kind of move.</summary>
    private static string? Reason(Move m, MixScore score)
    {
        var name = m.Control[(m.Control.IndexOf('.') + 1)..];
        var up = m.To > m.From;
        return name switch
        {
            "eq_low" when !up => "Two basslines at once sound muddy, so only one channel has its bass at a time.",
            "eq_low" => "The bass carries the energy. The song that has it is the one people dance to.",
            "eq_mid" when !up => "Voices sit in the mids. Turning them down keeps two singers from talking over each other.",
            "eq_hi" when !up => "Without its highs a song steps back, and there is room for the other one.",
            "cfx" when Math.Abs(m.To - 0.5) < 0.01 => "In the middle the filter is off, so the full sound comes back.",
            "cfx" when m.To > 0.5 => "To the right the filter takes the low sounds away first. The song gets thinner, and people wait for the bass.",
            "cfx" => "To the left the filter takes the high sounds away first. The song sounds as if it moved to another room.",
            "fader" when m.Length <= 1 => m.To == 0 && score.ValueAt("crossfader", m.Beat) == 0.5 ? "A quick fader is a cut. It only works right on the beat." : null,
            "fader" when up => "A slow fader lets the new song come in before anyone notices it.",
            "fader" => "A slow fader hides the end of the old song.",
            "crossfader" when m.Length <= 0.2 => "A short, sharp push switches between the songs without a blend.",
            "tempo" => "Two songs only stay in step while they run at the same tempo. Small, slow changes go unnoticed.",
            "trim" => "TRIM makes both songs equally loud before the fader opens, so the fader can go all the way up.",
            "fx.on" or "on" => "The effect covers the change, so that one song runs into the other.",
            "loop_half" => "A shorter loop repeats faster, and that builds tension.",
            "jog" when m.IsStroke => "Your hand moves the record, so its sound follows the hand.",
            "jog" => "A spinback says clearly that something new comes.",
            "play" => "The song slows down like a record that stops, and leaves a gap for the new one.",
            _ => null
        };
    }

    /// <summary>The part of the mix, at a slower tempo with the same pitch. At full speed it is the mix as it is.</summary>
    /// <param name="scratch">The scratches of this transition, which are played slowly instead of stretched.</param>
    public float[] Sound(MixScore mix, float[] stereo, double speed, SlowScratch.Layer? scratch = null)
    {
        const int rate = DeckMixer.SampleRate;
        int first = (int)(mix.SecondsAt(From) * rate), last = Math.Min(stereo.Length / 2, (int)(mix.SecondsAt(To) * rate));
        float[] sound;
        if (speed >= 1) sound = stereo[(2 * first)..(2 * last)];
        else
        {
            float[] left = new float[last - first], right = new float[last - first];
            for (var i = 0; i < left.Length; i++) (left[i], right[i]) = (stereo[2 * (first + i)], stereo[2 * (first + i) + 1]);
            for (var i = 0; i < (scratch?.InMix.Length ?? 0) / 2; i++)
                if (scratch!.First + i - first is var at && at >= 0 && at < left.Length) (left[at], right[at]) = (left[at] - scratch.InMix[2 * i], right[at] - scratch.InMix[2 * i + 1]);
            var frames = (int)(left.Length / speed);
            var hits = Hits(left, right);
            var slow = KeyLock.Render(new TrackAudio { SampleRate = rate, Left = left, Right = right }, frames, Stretch(hits, speed), seconds => hits.BinarySearch(seconds + 0.0115) is var n && n < 0 ? ~n : n + 1, stay: true);
            sound = new float[2 * frames];
            for (var i = 0; i < frames; i++) (sound[2 * i], sound[2 * i + 1]) = (slow.Left[i], slow.Right[i]);
            for (var i = 0; i < (scratch?.Slow.Length ?? 0); i++)
                if (2 * (int)((scratch!.First - first) / speed) + i is var at && at >= 0 && at < sound.Length) sound[at] += scratch.Slow[i];
            // The two parts can meet at other moments than in the mix, so together they can be louder than it.
            var loudest = sound.Max(Math.Abs);
            if (scratch is not null && loudest > 0.95f) for (var i = 0; i < sound.Length; i++) sound[i] *= 0.95f / loudest;
        }
        var fade = Math.Min(rate / 20, sound.Length / 4);
        for (var i = 0; i < fade; i++)
            for (var c = 0; c < 2; c++)
            {
                sound[2 * i + c] *= (float)i / fade;
                sound[sound.Length - 1 - 2 * i - c] *= (float)i / fade;
            }
        return sound;
    }

    private const double HitStart = 0.032, HitEnd = 0.035; // seconds around the start of a hit that keep their speed. A piece of KeyLock is 30 ms long

    /// <summary>
    /// The place in the sound for each moment of the slow one. Every hit starts exactly when it should, but plays at its own
    /// speed, and only the sound between the hits is stretched. Otherwise a slow drum would be heard twice.
    /// </summary>
    private static Func<double, double> Stretch(List<double> hits, double speed)
    {
        List<(double Out, double In)> points = [(0, 0)];
        foreach (var hit in hits.Where(h => h > HitStart))
        {
            points.Add((hit / speed - HitStart, hit - HitStart));
            points.Add((hit / speed + HitEnd, hit + HitEnd));
        }
        return seconds =>
        {
            int low = 0, high = points.Count;
            while (high - low > 1) if (points[(low + high) / 2].Out <= seconds) low = (low + high) / 2; else high = (low + high) / 2;
            var a = points[low];
            if (high == points.Count) return a.In + (seconds - a.Out) * speed;
            var b = points[high];
            return a.In + (seconds - a.Out) * (b.In - a.In) / (b.Out - a.Out);
        };
    }

    /// <summary>Where the sound suddenly gets louder, in seconds.</summary>
    private static List<double> Hits(float[] left, float[] right)
    {
        const int hop = DeckMixer.SampleRate / 400; // 2.5 ms
        const double apart = 0.11;
        var level = new double[left.Length / hop];
        double before = 0;
        for (var i = 0; i < level.Length; i++)
        {
            double sum = 0;
            for (var k = i * hop; k < (i + 1) * hop; k++)
            {
                double x = left[k] + right[k], edge = x - 0.9 * before; // the edge of a hit is in its high sounds
                before = x;
                sum += edge * edge;
            }
            level[i] = Math.Log10(sum / hop + 1e-6);
        }
        var rise = new double[level.Length];
        for (var i = 4; i < level.Length; i++) rise[i] = Math.Max(0, level[i] - (level[i - 2] + level[i - 3] + level[i - 4]) / 3);
        List<double> hits = [];
        foreach (var i in Enumerable.Range(4, Math.Max(0, level.Length - 4)).Where(i => rise[i] > 0.35).OrderByDescending(i => rise[i]))
        {
            // The rise is largest a moment after the hit has begun.
            var at = (double)(i - 1) * hop / DeckMixer.SampleRate;
            var place = hits.BinarySearch(at);
            if (place < 0) place = ~place;
            if ((place == 0 || at - hits[place - 1] >= apart) && (place == hits.Count || hits[place] - at >= apart)) hits.Insert(place, at);
        }
        return hits;
    }

    /// <summary>The level lamps of this part.</summary>
    public byte[] Lamps(MixScore mix, byte[] lamps)
    {
        int first = 2 * (int)(mix.SecondsAt(From) * LevelMeter.Rate), last = Math.Min(lamps.Length, 2 * (int)(mix.SecondsAt(To) * LevelMeter.Rate));
        return lamps[first..Math.Max(first, last)];
    }

    /// <summary>The moves for the deck page, which shows a lesson a little differently from a mix.</summary>
    public string ToJson()
    {
        var json = JsonNode.Parse(Score.ToJson())!;
        json["lesson"] = JsonSerializer.SerializeToNode(new { steps = Steps.Select(s => s.Beat), helps = Helps }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return json.ToJsonString();
    }
}

/// <summary>A player whose sound was made slower. It still counts in the seconds of the mix, so that nothing else has to know.</summary>
public sealed class SlowTransport(ITransport player, double speed) : ITransport
{
    public double Seconds => player.Seconds * speed;
    public bool Playing => player.Playing;
    public double Volume { get => player.Volume; set => player.Volume = value; }
    public void Play() => player.Play();
    public void Pause() => player.Pause();
    public void Seek(double seconds) => player.Seek(seconds / speed);
    public void Dispose() => player.Dispose();
}
