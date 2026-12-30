namespace AuthoDeck;

/// <summary>Turns a handful of tracks into one continuous mix: which tracks, in which order, with which transitions.</summary>
public static class SetBuilder
{
    private const double ShortestPlay = 35, GoodPlay = 50, LongPlay = 95; // seconds a track has the floor to itself
    private const int Paths = 24; // how many unfinished sets are kept while searching

    private const double KeyStep = 1.5; // cost of each step between the keys of neighbours beyond the first, also when they never play together

    private const double OffCurve = 12; // cost of the calmest song where the wildest belongs

    private const double Loved = -8, LovedElsewhere = -4; // what a transition that a person liked costs, at its own place or at another one

    /// <summary>Plans[i] leads from Sides[i] to Sides[i + 1].</summary>
    public sealed record Set(List<Side> Sides, List<Plan> Plans, double Cost);

    /// <summary>Builds the set one track at a time and keeps the most promising beginnings (a beam search).</summary>
    /// <param name="allowed">Use only these techniques, or null for all.</param>
    /// <param name="liked">The transitions between two songs that a person liked. Such songs like to follow each other again.</param>
    public static Set? Arrange(IReadOnlyList<Side> pool, int count, string energy = "off", Func<string, bool>? allowed = null, Func<Side, Side, IReadOnlyList<Plan>>? liked = null)
    {
        // The energy is measured against the other songs on offer, so that a calm selection has a peak too.
        var feel = pool.AsParallel().AsOrdered().Select(s => SongEnergy.Read(s).Total).ToList();
        var (calm, range) = (feel.Min(), Math.Max(0.1, feel.Max() - feel.Min()));
        var energies = pool.Zip(feel).ToDictionary(x => x.First.Track.Id, x => (x.Second - calm) / range);
        double Off(Side side, int place) => PartyEnergy.Level(energy, place, count) is { } level ? OffCurve * Math.Abs(energies[side.Track.Id] - level) : 0;

        List<Set> sets = [.. pool.Select(s => new Set([s], [], Off(s, 0)))];
        for (var n = 1; n < count; n++)
        {
            sets = [.. sets.AsParallel().AsOrdered().SelectMany(set => pool.Where(next => !set.Sides.Contains(next)).Select(next => Extend(set, next, PartyEnergy.At(energy, set.Plans.Count, count - 1), allowed, liked) is { } longer ? longer with { Cost = longer.Cost + Off(next, n) } : null))
                .OfType<Set>().OrderBy(s => s.Cost - 6 * Visited(s)).Take(Paths * pool.Count)];
            // Different endings survive, so that one lucky track does not fill the whole list.
            sets = [.. sets.GroupBy(s => s.Sides[^1]).SelectMany(g => g.Take(Paths))];
        }
        // A set should visit every genre that was asked for, even when staying in one would be easier.
        var genres = Math.Min(count, pool.Select(s => s.Track.Genre).Distinct().Count());
        return sets.MinBy(s => s.Cost + 6 * (genres - Visited(s)));
    }

    /// <summary>Finds the best transitions for tracks that are already in order.</summary>
    public static Set? Follow(IReadOnlyList<Side> sides, string energy = "off") => Finish(new([sides[0]], [], 0), [.. sides.Skip(1)], energy);

    /// <summary>Adds more tracks, already in order, to the beginning of a set.</summary>
    /// <param name="wanted">The kind of transition a person chose, by its place in the set, or null where the program decides.</param>
    /// <param name="liked">The transitions between two songs that a person liked. They come back where nothing else is wanted.</param>
    public static Set? Finish(Set begun, IReadOnlyList<Side> rest, string energy = "off", Func<int, string?>? wanted = null, Func<Side, Side, IReadOnlyList<Plan>>? liked = null)
    {
        List<Set> sets = [begun];
        var transitions = begun.Plans.Count + rest.Count;
        List<(Plan Plan, double Cost)> Next(Set set, Side next)
        {
            var place = set.Plans.Count;
            var moment = PartyEnergy.At(energy, place, transitions);
            var trick = wanted?.Invoke(place);
            if (Again(set, next, moment, liked, trick) is { } again) return [again];
            if (trick is not null)
            {
                var chosen = Options(set.Sides, set.Plans, next, moment, untested: true, anyPair: true, only: trick).Where(o => o.Plan.Trick == trick).ToList();
                if (chosen.Count > 0) return chosen;
            }
            return Options(set.Sides, set.Plans, next, moment);
        }
        foreach (var next in rest)
            sets = [.. sets.AsParallel().AsOrdered().SelectMany(set => Next(set, next)
                .Select(o => new Set([.. set.Sides, next], [.. set.Plans, o.Plan], set.Cost + o.Cost))).OrderBy(s => s.Cost).Take(Paths)];
        return sets.FirstOrDefault();
    }

    /// <summary>Rebuilds a set from its tracks in order and the kind of each transition.</summary>
    public static Set? Repeat(IReadOnlyList<Side> sides, IReadOnlyList<string> tricks)
    {
        if (tricks.Count != sides.Count - 1) return null;
        var set = new Set([sides[0]], [], 0);
        for (var i = 0; i < tricks.Count; i++)
        {
            var match = Options(set.Sides, set.Plans, sides[i + 1], untested: true, anyPair: true, only: tricks[i]).Where(o => o.Plan.Trick == tricks[i]).ToList();
            if (match.Count == 0) return null;
            set = new Set([.. set.Sides, sides[i + 1]], [.. set.Plans, match[0].Plan], set.Cost + match[0].Cost);
        }
        return set;
    }

    private static int Visited(Set set) => set.Sides.Select(s => s.Track.Genre).Distinct().Count();

    private static Set? Extend(Set set, Side next, Moment? moment, Func<string, bool>? allowed, Func<Side, Side, IReadOnlyList<Plan>>? liked) =>
        (Again(set, next, moment, liked, null) ?? Options(set.Sides, set.Plans, next, moment, allowed: allowed).Select(o => ((Plan Plan, double Cost)?)o).FirstOrDefault()) is var (plan, cost)
            ? new Set([.. set.Sides, next], [.. set.Plans, plan], set.Cost + cost) : null;

    /// <summary>A transition between these two songs that a person liked: exactly the same if there is room for it, otherwise the same kind at another place. Null when there is none.</summary>
    /// <param name="only">Just this kind, or null for all.</param>
    private static (Plan Plan, double Cost)? Again(Set set, Side next, Moment? moment, Func<Side, Side, IReadOnlyList<Plan>>? liked, string? only)
    {
        var known = (liked?.Invoke(set.Sides[^1], next) ?? []).Where(p => only is null || p.Trick == only).ToList();
        if (known.Count == 0) return null;
        var room = ExitCosts(set.Sides, set.Plans);
        foreach (var plan in known)
            if ((room is null ? 0 : room(plan.Exit)) is { } cost) return (plan, Loved + cost);
        foreach (var trick in known.Select(p => p.Trick).Distinct())
            if (Options(set.Sides, set.Plans, next, moment, untested: true, only: trick).Where(o => o.Plan.Trick == trick).Select(o => o.Plan).FirstOrDefault() is { } plan) return (plan, LovedElsewhere);
        return null;
    }

    /// <summary>The cost of leaving the last song at a beat, or null where it is too early. The first song can be left anywhere.</summary>
    private static Func<int, double?>? ExitCosts(IReadOnlyList<Side> sides, IReadOnlyList<Plan> plans)
    {
        if (plans.Count == 0) return null;
        var (current, before) = (sides[^1], plans[^1]);
        var (ready, takeover) = (Ready(before, sides[^2], current), before.Takeover);
        return exit =>
        {
            var seconds = (exit - takeover) * 60 / current.Grid.Bpm;
            if (exit < ready + 24 || seconds < ShortestPlay) return null;
            return Math.Max(0, Math.Max(GoodPlay - seconds, seconds - LongPlay)) / 12;
        };
    }

    /// <summary>
    /// The best plan of each kind for following the last side with the next track, best first.
    /// Every kind gets its chance, because variety can be worth more than the perfect fit.
    /// </summary>
    /// <param name="moment">Where the party is, which decides between a blend, a build-up and a cut.</param>
    /// <param name="untested">Also offer techniques that no person has picked yet.</param>
    /// <param name="only">Look at just this technique, which is quicker.</param>
    /// <param name="allowed">Use only these techniques, and no wordplay.</param>
    /// <param name="anyPair">Also offer moves for a few chosen pairs where this pair does not suit them.</param>
    public static List<(Plan Plan, double Cost)> Options(IReadOnlyList<Side> sides, IReadOnlyList<Plan> plans, Side next, Moment? moment = null, bool untested = false, bool anyPair = false, string? only = null, Func<string, bool>? allowed = null)
    {
        var current = sides[^1];
        var exitCosts = ExitCosts(sides, plans);
        var steps = Keys.Distance(current, next);
        List<(Plan, double Cost)> options = [];
        var candidates = TechniqueLibrary.All.Select(t => t.Id).Where(t => (only is null || t == only) && allowed?.Invoke(t) != false && (untested || TechniqueLibrary.Trusted(t))).Select(t => Planner.Best(current, next, t, exitCosts, anyPair))
            .Append(allowed is null ? Wordplay.ForSet(current, next, exitCosts) : null).OfType<Plan>();
        foreach (var found in candidates)
        {
            var (plan, trick) = (found, found.Trick);
            if (!anyPair && plan.Cost > TechniqueLibrary.Get(trick).Limit) continue;
            var fit = moment?.CostOf(TechniqueLibrary.Get(trick).Style) ?? 0;
            if (fit < 0) plan = plan with { Reason = $"{plan.Reason} It suits this moment of the party ({moment!.Name})." };
            options.Add((plan, plan.Cost + fit
                + (plans.Count > 0 && plans[^1].Trick == trick ? 2.5 : 0)
                + 1.5 * Math.Max(0, plans.Count(p => p.Trick == trick) - 1)
                + KeyStep * Math.Clamp(steps - 1, 0, 3)
                + (current.Track.Genre == next.Track.Genre ? 2 : 0)
                + (sides.Any(s => s.Track.User.Name == next.Track.User.Name) ? 5 : 0)));
        }
        return [.. options.OrderBy(o => o.Cost)];
    }

    /// <summary>The beat of the new track where the old one is gone and the tempo has settled.</summary>
    private static int Ready(Plan plan, Side one, Side two)
    {
        var score = Planner.Score(plan, one, two);
        return plan.Entry + (int)Math.Ceiling((Math.Max(score.Gone, score.Tempo[^1].Beat) - score.Enter) * plan.Ratio);
    }

    /// <summary>
    /// Joins the transitions into one score. Every pair was planned as if the old track were on deck 1, so controls
    /// are swapped for every second one, and between transitions the free deck is prepared for the next track.
    /// </summary>
    public static MixScore Score(Set set)
    {
        List<DeckTrack> tracks = [];
        List<Transition> transitions = [];
        List<TempoPoint> tempo = [new(0, set.Sides[0].Grid.Bpm)];
        List<Move> moves = [];
        Dictionary<string, double> start = [], now = [];

        // Track 1 starts on a phrase, about a minute before it is left.
        var phrases = (int)Math.Round(60 * set.Sides[0].Grid.Bpm / 60 / BeatGrid.Phrase);
        double entry = set.Plans[0].ExitBeat - BeatGrid.Phrase * Math.Clamp(phrases, 1, set.Plans[0].Exit / BeatGrid.Phrase);
        double from = 0, ratio = 1, free = 0; // where the current track starts in the mix, its beats per mix beat, when the other deck is free
        for (var i = 0; i < set.Plans.Count; i++)
        {
            var (one, two, plan) = (set.Sides[i], set.Sides[i + 1], set.Plans[i]);
            var pair = Planner.Score(plan, one, two);
            var swapped = i % 2 == 1;
            var zero = from + (plan.ExitBeat - Planner.Lead - entry) / ratio;
            var effect = pair.Moves.Any(m => m.Control == "fx.on");
            double Mix(double beat) => zero + beat / ratio;

            // Set the free deck up for what the planner expects.
            foreach (var (name, value) in pair.Start)
            {
                var control = name == "fx.channel" ? name : Swap(name, swapped);
                var wanted = name == "fx.channel" && swapped && value == 0 ? 0.5 : name == "crossfader" && swapped ? 1 - value : value;
                if (i == 0) (start[control], now[control]) = (wanted, wanted);
                else if (Math.Abs(now[control] - wanted) > 1e-6 && (effect || name is not ("fx.channel" or "fx.depth")))
                {
                    moves.Add(new(control, free + 2, 2, now[control], wanted, name switch
                    {
                        "fx.channel" => wanted == 1 ? "Point the effect at both channels." : $"Point the effect at channel {(swapped ? 2 : 1)}.",
                        "fx.depth" => "Set the depth of the effect.",
                        "deck2.tempo" => "Set the tempo of the next track to match.",
                        _ => $"Set channel {(swapped ? 1 : 2)} back for the next track."
                    }));
                    now[control] = wanted;
                }
            }
            foreach (var m in pair.Moves)
            {
                var control = Swap(m.Control, swapped);
                // The crossfader has the old track on its other side in every second transition.
                var (off, to) = control == "crossfader" && swapped ? (1 - m.From, 1 - m.To) : (m.From, m.To);
                moves.Add(m with { Control = control, Beat = Mix(m.Beat), Length = m.Length / ratio, From = off, To = to,
                    Ends = m.Ends is { } end ? Mix(end) : null, Cue = m.Cue is { } cue ? Mix(cue) : null });
                if (!control.StartsWith("fx.") || control == "fx.depth") now[control] = to;
            }

            double enter = Mix(pair.Enter), nextRatio = TechniqueLibrary.Get(plan.Trick).Jump ? 1 : ratio * plan.Ratio;
            if (TechniqueLibrary.Get(plan.Trick).Jump) tempo.AddRange([new(enter, one.Grid.Bpm / ratio), new(enter, two.Grid.Bpm)]);
            else tempo.AddRange(pair.Tempo.Skip(1).Select(t => new TempoPoint(Mix(t.Beat), t.Bpm / ratio)));

            var old = pair.Tracks[0];
            tracks.Add(old with { Deck = swapped ? 2 : 1, StartSeconds = one.Grid.TimeOf(entry), FromBeat = from, ToBeat = Mix(old.ToBeat), BeatsPerBeat = ratio });
            var t = pair.Transitions[0];
            transitions.Add(t with { Enter = enter, Swap = Mix(t.Swap), Gone = Mix(t.Gone), From = i, To = i + 1 });
            (from, entry, ratio, free) = (enter, plan.EntryBeat, nextRatio, Mix(t.Gone));
        }

        // The last track plays for about another minute and is faded out at the end of a phrase.
        var last = set.Sides[^1];
        var begin = set.Plans[^1].Takeover;
        var room = Math.Min(last.Grid.Beats - 1 - begin, 75 * last.Grid.Bpm / 60);
        var until = begin + Math.Max(32, Math.Floor(room / 32) * 32);
        var beats = from + (until - entry) / ratio;
        var deck = set.Plans.Count % 2 == 1 ? 2 : 1;
        tracks.Add(new(deck, last.Track.Id, last.Track.ToString(), last.Grid.Bpm, last.Grid.TimeOf(entry), from, beats, ratio));
        moves.Add(new($"ch{deck}.fader", beats - 16 / ratio, 16 / ratio, 1, 0, "The set ends here. Fade the last track out."));
        return new MixScore(tempo[0].Bpm, beats, tracks, transitions, tempo, start, [.. moves.OrderBy(m => m.Beat)]);
    }

    private static string Swap(string control, bool swap) => !swap ? control
        : control.StartsWith("ch1") ? "ch2" + control[3..] : control.StartsWith("ch2") ? "ch1" + control[3..]
        : control.StartsWith("deck1") ? "deck2" + control[5..] : control.StartsWith("deck2") ? "deck1" + control[5..] : control;
}
