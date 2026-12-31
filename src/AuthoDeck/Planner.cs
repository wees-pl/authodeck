namespace AuthoDeck;

/// <param name="Sections">The parts of the song, or null when nobody has looked for them.</param>
/// <param name="Key">The key found in the sound, or null when nobody has looked. Then the key listed by Audius counts.</param>
public sealed record Side(AudiusTrack Track, TrackAudio Audio, BeatGrid Grid, IReadOnlyList<Section>? Sections = null, SongKey? Key = null)
{
    public Section? SectionAt(int beat) => Sections?.FirstOrDefault(s => beat >= s.From && beat < s.To);

    /// <summary>The section that clearly starts at this beat, or null.</summary>
    public Section? StartAt(int beat) => SectionAt(beat) is { } s && s.From == beat && beat > 0 && s.Edge >= SectionFinder.Clear ? s : null;

    /// <summary>The beat where a drop or chorus begins. A new part inside a drop does not count.</summary>
    public bool DropAt(int beat) => StartAt(beat) is { Kind: SectionKind.Drop or SectionKind.Chorus } s && SectionAt(beat - 1)?.Kind != s.Kind;
}

/// <summary>A way to get from one track to the other. Lower cost is better. Exit and Entry are beats of each track.</summary>
public sealed record Plan(string Trick, int Overlap, int Exit, int Entry, double Ratio, bool CutMids, double Cost, double VoiceClash, string Reason)
{
    /// <summary>Beats of the overlap before the new track takes over.</summary>
    public int Before => TechniqueLibrary.Get(Trick).Before;

    /// <summary>The exact places of a wordplay loop. Null for every other plan.</summary>
    public WordplayCut? Words { get; init; }

    /// <summary>The word and the notes for a technique that plays a tune. Null for every other plan.</summary>
    public WordTune? Notes { get; init; }

    /// <summary>Exit and Entry, or the exact places between two beats for a wordplay loop.</summary>
    public double ExitBeat => Words?.ExitBeat ?? Exit;
    public double EntryBeat => Words?.EntryBeat ?? Entry;

    /// <summary>The beat of the new track where it takes over.</summary>
    public int Takeover => Entry + (int)(Before * Ratio);

    /// <summary>The beat of the new track where its big moment comes, usually the takeover itself.</summary>
    public int Landing => Takeover + (int)(TechniqueLibrary.Get(Trick).Lands * Ratio);
}

/// <summary>
/// Tries every technique of the library at every sensible place, and gives each one a cost for what listeners notice:
/// two voices at once, clashing keys, stretched sound, a missing bassline or a broken phrase, and what the technique itself needs.
/// </summary>
public static class Planner
{
    public const int Lead = 32;             // beats of track 1 alone
    public const double MaxStretch = 0.08;  // beyond this, key lock starts to be heard
    /// <summary>How track 2 can follow the tempo of track 1: beat for beat, or at half or double tempo.</summary>
    public static (double Ratio, double Stretch) TempoFit(BeatGrid one, BeatGrid two) =>
        new[] { 1.0, 2.0, 0.5 }.Select(r => (Ratio: r, Stretch: one.Bpm * r / two.Bpm - 1)).MinBy(x => Math.Abs(x.Stretch) + (x.Ratio == 1 ? 0 : 0.01));

    /// <param name="only">Allow just this transition.</param>
    /// <param name="exitCosts">For sets: the cost of leaving track 1 at a beat, or null where it is not possible.</param>
    /// <param name="anyPair">With <paramref name="only"/>: also when this pair does not suit the transition.</param>
    public static Plan? Best(Side one, Side two, string? only = null, Func<int, double?>? exitCosts = null, bool anyPair = true)
    {
        var (g1, g2) = (one.Grid, two.Grid);
        var (ratio, stretch) = TempoFit(g1, g2);
        var keySteps = Keys.Distance(one, two);
        // A short loop has hardly any harmony, so clashing keys matter less while one plays.
        double typical1 = Typical(g1.BassDb), typical2 = Typical(g2.BassDb), level2 = Typical(g2.LevelDb);
        Plan? best = null;
        Dictionary<int, Plan> places = []; // for a technique with a tune: the best plan for each place of the new track

        foreach (var technique in only is null ? TechniqueLibrary.All.Where(t => TechniqueLibrary.Trusted(t.Id) && !t.Tune) : [TechniqueLibrary.Get(only)])
        {
            int before = technique.Before, overlap = technique.Overlap;
            var jump = technique.Jump; // the tracks never play together
            if (!jump && Math.Abs(stretch) > MaxStretch) continue;
            var step = jump ? 1 : ratio; // beats of track 2 for each beat of the mix
            var faders = Enumerable.Range(-before, overlap).Select(b => Math.Min(technique.ValueAt("ch1.fader", b, 1) * Cross("ch1", b), technique.ValueAt("ch2.fader", b, 0) * Cross("ch2", b))).ToArray();
            double Cross(string channel, double b) => DeckMixer.Crossfader(channel, technique.ValueAt("crossfader", b, 0.5));
            var heard = Enumerable.Range(0, overlap).Select(b => technique.HeardBeat(b - before, step) + before).ToArray();
            var basis = technique.Base + Unmet(technique, "old", one, 0, 1, 0, genre: true) + Unmet(technique, "new", two, 0, 1, 0, genre: true)
                + technique.Needs.Where(n => n.What == "key").Sum(n => n.Weight * Math.Clamp(keySteps - n.Max!.Value, 0, 3))
                + technique.Needs.Where(n => n.What == "tempo" && Math.Abs(stretch) < n.Min).Sum(n => n.Weight);
            // Some techniques begin their loop long before the change, so a short song may not have enough beats before it.
            var needed = -technique.Needs.Where(n => n.Track == "old").Select(n => n.From).DefaultIfEmpty(0).Min();
            var entries = Places(two, step, before + technique.Lands, exiting: false);
            foreach (var exit in Places(one, 1, before, exiting: true))
            {
                if (exit < Lead || exit + before < needed || exit + overlap >= g1.Beats) continue;
                var place = (double)exit / g1.Beats;
                if (place > 0.95 || exitCosts is null && place < 0.25) continue;
                if ((exitCosts is null ? Math.Max(0, 0.55 - place) * 8 : exitCosts(exit)) is not { } placeCost) continue;
                var exitCost = placeCost + OffPhrase(exit, one, before) + LeavingCost(technique, one, exit + before) + Unmet(technique, "old", one, exit + before, 1, typical1);
                foreach (var entry in entries)
                {
                    if (entry >= g2.Beats * 0.6) break;
                    var after = entry + (int)(before * step);
                    var lands = after + (int)(technique.Lands * step); // where its big moment comes, usually the takeover itself
                    if (entry + (overlap + technique.Lands + 64) * step >= g2.Beats) break;
                    var cost = basis + exitCost + OffPhrase(entry, two, lands - entry) - (two.StartAt(lands) is null ? 0 : Clean) + 5.0 * entry / g2.Beats
                        + 6 * Missing(g2.BassDb, lands, lands + (int)(32 * step), typical2)
                        + Unmet(technique, "new", two, after, step, level2, typical2);
                    double clash = 0, loose = 0;
                    if (!jump)
                    {
                        for (var b = 0; b < overlap; b++)
                        {
                            // Drums that miss each other by more than about 12 ms sound like a stumble.
                            if (Math.Abs(Click(g1, exit + b) - Click(g2, entry + heard[b] * step)) > 12) loose++;
                            clash += g1.Vocals[exit + b] * At(g2.Vocals, entry + heard[b] * step) * Math.Min(1, 1.5 * faders[b]);
                        }
                        cost += 6 * loose / overlap + Math.Abs(stretch) * 40 + 0.06 * (overlap - 0.75 * technique.Looped) * Math.Clamp(keySteps - 1, 0, 3) + (ratio == 1 ? 0 : 0.5);
                    }
                    foreach (var mids in technique.VoiceMoves is null ? new[] { false } : [false, true])
                    {
                        // Cutting the mids makes a second voice much quieter, but it also thins out the music.
                        var total = cost + clash * (mids ? 0.3 : 0.8) + (mids ? 1 : 0);
                        if (only is null && total > technique.Limit) continue;
                        if (technique.Tune && (!places.TryGetValue(entry, out var known) || total < known.Cost))
                            places[entry] = new Plan(technique.Id, overlap, exit, entry, step, mids, total, clash, "");
                        if (best is null || total < best.Cost)
                            best = new Plan(technique.Id, overlap, exit, entry, step, mids, total, clash, "");
                    }
                }
            }
        }
        if (best is not null && TechniqueLibrary.Get(best.Trick).Tune)
        {
            // Looking for the word takes a while, so only where the rest fits. The places of the new track with a clear, lively tune win.
            if (!anyPair && best.Cost > TechniqueLibrary.Get(best.Trick).Limit) return null;
            best = places.Values.OrderBy(p => p.Cost).Take(12).Select(p => TunePlay.Find(p, one, two) is { } notes ? p with { Notes = notes, Cost = p.Cost + notes.Dull } : null)
                .OfType<Plan>().Where(p => anyPair || p.Notes!.Sure >= TunePlay.Clear).MinBy(p => p.Cost);
        }
        return best is null ? null : best with { Reason = Explain(best, one, two, stretch, ratio, keySteps, only is not null) };
    }

    /// <summary>The cost of what a technique needs from one track and does not get.</summary>
    /// <param name="zero">The beat of the track where the new one takes over.</param>
    /// <param name="step">Beats of the track for each beat of the mix.</param>
    /// <param name="typical">The usual bass of the old track, or the usual loudness of the new one.</param>
    /// <param name="usualBass">The usual bass of the new track.</param>
    /// <param name="genre">Look only at the genre, which is the same everywhere in the track.</param>
    private static double Unmet(Technique technique, string track, Side side, int zero, double step, double typical, double? usualBass = null, bool genre = false)
    {
        var g = side.Grid;
        double cost = 0;
        foreach (var n in technique.Needs)
        {
            if (n.Track != track || n.What == "genre" != genre) continue;
            int from = zero + (int)(n.From * step), to = zero + (int)(n.To * step);
            cost += n.What switch
            {
                "genre" => n.Is!.Contains(side.Track.Genre) ? 0 : n.Weight,
                "voice" when n.Min is { } min => n.Weight * Math.Max(0, min - Mean(g.Vocals, from, to)) / min,
                "voice" => n.Weight * Math.Max(0, Mean(g.Vocals, from, to) - n.Max!.Value),
                "word" => n.Weight * Math.Min(g.Vocals[from - 1], g.Vocals[from]),
                "bass" => n.Weight * Missing(g.BassDb, from, to, usualBass ?? typical),
                "sound" => n.Weight * Math.Clamp((Typical(g.LevelDb) - 5 - Quietest(from, to)) / 6, 0, 1),
                "energy" => Math.Clamp((typical - 3 - Landing(from)) * n.Weight, 0, 5),
                // A real drop is at least 4 dB louder than the three bars before it, and not quiet itself.
                "section" => side.Sections is null ? 0 : n.Weight * (1 - Share(n.Is!, from, to)),
                "drop" when side.DropAt(from) => 0,
                "drop" when Elsewhere(from) => n.Weight,
                "lift" when side.DropAt(from) => -n.Weight,
                "lift" when Elsewhere(from) => 0,
                "drop" => Math.Clamp((4 - Rise(from, 12)) * n.Weight / 5, 0, n.Weight) + Math.Clamp((track == "old" ? Typical(g.LevelDb) : typical) - 3 - Landing(from), 0, 5),
                "lift" => from >= 8 ? -Math.Clamp((Rise(from, 8) - 2) * n.Weight / 5, 0, n.Weight) : 0,
                _ => 0
            };
        }
        return cost;

        // The sections say clearly that this is a quiet part. When they are not sure, the loudness decides.
        bool Elsewhere(int at) => side.SectionAt(at)?.Kind is SectionKind.Intro or SectionKind.Break or SectionKind.BuildUp or SectionKind.Outro;
        // How much of a stretch belongs to the wanted parts. An unknown part counts half.
        double Share(string[] kinds, int from, int to) => Enumerable.Range(from, Math.Max(1, to - from))
            .Average(b => side.SectionAt(b)?.Kind is { } k and not SectionKind.Unknown ? kinds.Contains(k.ToString().ToLowerInvariant()) ? 1 : 0 : 0.5);
        // A brake or a spin needs something to bend. In a gap of the song it would only bend its noise.
        double Quietest(int from, int to) => Enumerable.Range(from, Math.Max(1, to - from)).Min(b => At(g.LevelDb, b));
        double Landing(int at) => Mean(g.LevelDb, at, at + 16);
        double Rise(int at, int beats) => at == 0 ? 0 : Landing(at) - Mean(g.LevelDb, Math.Max(0, at - beats), at);
    }

    private static double Typical(double[] db) => db.Order().ElementAt(db.Length * 3 / 4);

    /// <summary>A place is on a phrase by the count of 32 beats, or because the song itself clearly starts a new part at the takeover.</summary>
    private static double OffPhrase(int beat, Side side, int before) =>
        (beat - side.Grid.FirstPhrase) % BeatGrid.Phrase == 0 || side.StartAt(beat + before) is not null ? 0 : 1;

    /// <summary>The beats worth trying: every 16 beats, and wherever the takeover meets a clear start of a new part.</summary>
    private static int[] Places(Side side, double step, int before, bool exiting)
    {
        var g = side.Grid;
        int lead = (int)(before * step), first = g.FirstPhrase % 16;
        var places = Enumerable.Range(0, Math.Max(0, (g.Beats - first + 15) / 16)).Select(i => first + 16 * i);
        var starts = (side.Sections ?? []).Where(s => s.Edge >= SectionFinder.Clear && s.From > 0 && (s.From - g.FirstPhrase) % 4 == 0).Select(s => s.From).ToList();
        places = places.Concat(starts.Select(s => s - lead));
        if (exiting) places = places.Concat(starts); // the blend can also begin there
        return [.. places.Where(p => p >= 0).Distinct().Order()];
    }

    private const double Clean = 0.75; // what a change exactly between two parts of a song is worth

    /// <summary>It is good to leave when a part has just ended, and bad to leave a build-up before its drop.</summary>
    private static double LeavingCost(Technique technique, Side side, int beat)
    {
        if (side.Sections is null) return 0;
        var promised = side.SectionAt(beat - 1)?.Kind == SectionKind.BuildUp && !technique.Needs.Any(n => n.What == "section" && n.Track == "old" && n.Is!.Contains("buildup"));
        return (promised ? 2 : 0) - (side.StartAt(beat) is null ? 0 : Clean);
    }

    private static double At(double[] x, double i) => x[Math.Clamp((int)i, 0, x.Length - 1)];
    private static double Click(BeatGrid g, double beat) => (int)(beat / 16) is var i && i < g.ClickMs.Length ? g.ClickMs[i] : double.NaN;
    private static double Mean(double[] x, int from, int to) => x.AsSpan(from, Math.Min(to, x.Length) - from).ToArray().Average();
    private static double Missing(double[] bass, int from, int to, double typical) =>
        bass.AsSpan(from, Math.Min(to, bass.Length) - from).ToArray().Average(x => x > typical - 7 ? 0.0 : 1.0);

    private static string Explain(Plan p, Side one, Side two, double stretch, double ratio, double keySteps, bool forced)
    {
        List<string> say = [];
        var technique = TechniqueLibrary.Get(p.Trick);
        double a = one.Grid.Bpm, b = two.Grid.Bpm;
        if (technique.Jump)
        {
            say.Add(Math.Abs(stretch) > MaxStretch ? $"The tempos are too far apart to match ({a:0} and {b:0} BPM)."
                : forced ? "The tracks do not overlap here." : "The tempos could be matched, but no overlap of these two tracks sounds clean.");
            if (technique.Says is { } jump) say.Add(jump);
        }
        else
        {
            var match = ratio == 1 ? $"The tempos are close ({a:0.0} and {b:0.0} BPM)" : $"One tempo is about double the other ({a:0.0} and {b:0.0} BPM)";
            say.Add($"{match}, so {(Math.Abs(stretch) < 0.0005 ? "" : $"the new track starts {Math.Abs(stretch) * 100:0.0}% {(stretch >= 0 ? "faster" : "slower")} and ")}the beats line up.");
            double v1 = one.Grid.Vocals.AsSpan(p.Exit, p.Overlap).ToArray().Sum(), v2 = Enumerable.Range(0, p.Overlap).Sum(i => At(two.Grid.Vocals, p.Entry + (technique.HeardBeat(i - technique.Before, p.Ratio) + technique.Before) * p.Ratio));
            if (p.VoiceClash >= 2)
                say.Add($"Both tracks have a voice for about {p.VoiceClash:0} beats of the overlap{(p.CutMids ? ", so the mids of one track are always cut" : "")}.");
            else if (v1 >= 2 && v2 >= 2)
                say.Add("The place was chosen so that the two voices take turns.");
            else if (v1 >= 2 || v2 >= 2)
                say.Add("The place was chosen so that only one track has a voice during the overlap.");
            else say.Add("Nobody sings here, so the tracks can overlap.");
            if (technique.Says is { } says) say.Add(says);
            say.Add(keySteps < 1.5 ? "The keys fit." : keySteps < 2.5 ? "The keys are close enough for this overlap." : p.Overlap <= 16 ? "The keys do not fit, so the overlap is short." : "The keys do not fit, which may sound tense.");
        }
        if (two.StartAt(p.Landing) is { Kind: not SectionKind.Unknown } start)
            say.Add($"{(technique.Lands > 0 ? "Its bass comes back" : "The new track takes over")} exactly where its {(start.Kind == SectionKind.BuildUp ? "build-up" : start.Kind.ToString().ToLowerInvariant())} starts.");
        return string.Join(" ", say);
    }

    private const double SlowSong = 110; // BPM

    /// <summary>
    /// A hand rocks a record about three times a second, whatever the tempo is. In a slow song the whole scratch is therefore played
    /// twice as fast, and two times.
    /// </summary>
    private static IEnumerable<Move> Twice(IReadOnlyList<Move> moves)
    {
        var begin = moves.Where(m => m.IsStroke).Min(m => m.Beat) - 0.02;
        bool Hand(Move m) => m.IsStroke || m.Control == "crossfader" && m.Beat >= begin;
        var last = moves.Where(Hand).MaxBy(m => m.Beat); // opens the crossfader for the new track
        Move Faster(Move m) => m with { Beat = m.Beat / 2, Length = m.Length / 2, Beats = m.Beats / 2 };
        return moves.Where(m => !Hand(m))
            .Concat(moves.Where(m => Hand(m) && m != last).Select(Faster).Select(m => m with { Beat = m.Beat - 4, Cue = m.Cue / 2 }))
            .Concat(moves.Where(Hand).Select(Faster).Select(m => m with { Cue = null }));
    }

    /// <summary>Turns a plan into timed moves on the controls.</summary>
    public static MixScore Score(Plan plan, Side one, Side two, bool plain = false)
    {
        var (g1, g2) = (one.Grid, two.Grid);
        Dictionary<string, double> start = new()
        {
            ["ch1.fader"] = 1, ["ch2.fader"] = 0, ["ch1.eq_low"] = 0.5, ["ch2.eq_low"] = 0.5, ["ch1.eq_mid"] = 0.5, ["ch2.eq_mid"] = 0.5,
            ["ch1.eq_hi"] = 0.5, ["ch2.eq_hi"] = 0.5, ["crossfader"] = 0.5, ["deck1.tempo"] = 0.5, ["deck2.tempo"] = 0.5,
            ["ch1.cfx"] = 0.5, ["ch2.cfx"] = 0.5, ["fx.channel"] = 0, ["fx.depth"] = 0.7, ["fx.on"] = 0
        };
        var technique = TechniqueLibrary.Get(plan.Trick);
        double enter = Lead, swap = enter + technique.Before, gone = swap + technique.After, end;
        List<Move> moves = [];
        List<TempoPoint> tempo = [new(0, g1.Bpm)];
        if (plain && !technique.Jump)
            moves.AddRange([
                new("ch2.fader", enter, plan.Overlap, 0, 1, "Fade the new track in..."),
                new("ch1.fader", enter, plan.Overlap, 1, 0, "...while the old one fades out.")
            ]);
        else
        {
            foreach (var (control, value) in technique.Start ?? []) start[control] = value;
            if (plan.Notes is { } notes) moves.AddRange(TunePlay.Moves(notes, enter - plan.Exit, swap));
            // The jog wheel turns once in 1.8 seconds of music, like a record.
            double turned = 0;
            // The hand moves the record at the speed of its own song, also when the old track is faster or slower.
            var pace = technique.Jump ? Math.Clamp(g2.Bpm / g1.Bpm, 0.5, 2) : 1;
            var turn = 60 / g2.Bpm / 1.8;
            var scratch = technique.Moves.Any(m => m.IsStroke);
            var piece = scratch ? ScratchPiece.Find(two, plan.Takeover) : null;
            var place = piece is null ? 0 : (piece.Start - g2.TimeOf(plan.Takeover)) * g2.Bpm / 60 / plan.Ratio; // where the record is held
            moves.AddRange((scratch && g1.Bpm < SlowSong ? Twice(technique.Moves) : technique.Moves).OrderBy(m => m.Beat).Select(m => m.IsStroke ? m with { Beats = m.Beats * pace, Cue = m.Cue * pace + place, Voice = piece!.Voice, From = turned, To = turned += m.Beats!.Value * pace * turn } : m).ToList()
                .Concat(plan.CutMids ? technique.VoiceMoves! : [])
                .Select(m => m with { Beat = swap + m.Beat, Ends = swap + m.Ends, Cue = swap + m.Cue, Say = m.Say.Replace("{bpm}", g2.Bpm.ToString("0.0")).Replace("{piece}", piece is { Voice: true } ? "word" : "hit") }));
            if (scratch) moves.Add(new("deck2.pad1", swap, 0.5, 0, 1, $"Press HOT CUE pad 1 on the beat. The new track jumps to its saved place and runs, at its own {g2.Bpm:0.0} BPM."));
        }
        if (technique.Jump)
        {
            end = enter + 48;
            tempo.AddRange([new(enter, g1.Bpm), new(enter, g2.Bpm)]);
        }
        else
        {
            var own = g2.Bpm / plan.Ratio; // the tempo of the mix at which track 2 runs at its own speed
            var speed = g1.Bpm / own;
            var ride = technique.Ride && !plain ? 0 : Math.Abs(g1.Bpm / own - 1) < 0.002 ? 0 : Math.Abs(g1.Bpm / own - 1) > 0.03 ? 32 : 16;
            end = gone + ride + 16;
            if (ride > 0)
            {
                start["deck2.tempo"] = MixScore.Slider(speed);
                tempo.AddRange([new(gone, g1.Bpm), new(gone + ride, own)]);
                moves.Add(new("deck2.tempo", gone, ride, start["deck2.tempo"], 0.5, $"Slowly bring the new track back to its own {g2.Bpm:0.0} BPM."));
            }
            else if (technique.Ride && !plain)
            {
                start["deck2.tempo"] = MixScore.Slider(speed);
                tempo.AddRange([new(enter, g1.Bpm), new(gone, own)]);
                moves.Add(new("deck1.tempo", enter, gone - enter, 0.5, MixScore.Slider(1 / speed), $"Ride both tempos slowly {(own > g1.Bpm ? "up" : "down")} to {own:0.0} BPM..."));
                moves.Add(new("deck2.tempo", enter, gone - enter, start["deck2.tempo"], 0.5, "...with the new track in step."));
            }
        }
        DeckTrack deck1 = new(1, one.Track.Id, one.Track.ToString(), g1.Bpm, g1.TimeOf(plan.Exit - Lead), 0, swap + (technique.OldStops ?? technique.After));
        DeckTrack deck2 = new(2, two.Track.Id, two.Track.ToString(), g2.Bpm, g2.TimeOf(plan.Entry), enter, end, plan.Ratio);
        Transition transition = new(plain ? "plain-crossfade" : plan.Trick, enter, swap, gone, 0, 1, plain ? "Comparison without any EQ moves." : plan.Reason);
        var score = new MixScore(g1.Bpm, end, [deck1, deck2], [transition], tempo, start, [.. moves.OrderBy(m => m.Beat)]);
        return plan.Words is { } words ? Wordplay.PlaceLoop(score, words) : score;
    }
}

public static class Keys
{
    private static readonly string[] Major = ["B major", "G flat major", "D flat major", "A flat major", "E flat major", "B flat major", "F major", "C major", "G major", "D major", "A major", "E major"];
    private static readonly string[] Minor = ["A flat minor", "E flat minor", "B flat minor", "F minor", "C minor", "G minor", "D minor", "A minor", "E minor", "B minor", "G flat minor", "D flat minor"];

    /// <summary>Steps round the circle of fifths. 0 is the same key or its relative, and 1 still sounds right together. Unknown keys count as 2.</summary>
    public static int Distance(string? a, string? b)
    {
        if (a is null || b is null) return 2;
        var (na, ma) = Place(a);
        var (nb, mb) = Place(b);
        if (na < 0 || nb < 0) return a == b ? 0 : 2;
        return Math.Min((na - nb + 12) % 12, (nb - na + 12) % 12) + (ma == mb || na == nb ? 0 : 1);
    }

    /// <summary>The steps between two songs. Keys found in the sound count with their chances, so this can lie between whole steps.</summary>
    public static double Distance(Side a, Side b) => a.Key is { } x && b.Key is { } y ? SongKey.Distance(x, y) : Distance(a.Key?.Name ?? a.Track.Key, b.Key?.Name ?? b.Track.Key);

    /// <summary>The number of a key on the Camelot wheel, 1 to 12, or 0 when the name is unknown.</summary>
    public static int Number(string key) => Place(key).Number + 1;

    private static (int Number, bool Major) Place(string key) =>
        Array.IndexOf(Major, key) is var i and >= 0 ? (i, true) : (Array.IndexOf(Minor, key), false);
}
