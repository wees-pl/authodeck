namespace AuthoDeck;

/// <summary>
/// Two songs that share a phrase. The old one stops where it would sing the phrase, and the new one sings it instead.
/// </summary>
/// <param name="OldAt">Where the phrase starts in the old track, in seconds. There can be several places.</param>
/// <param name="NewAt">Where it starts in the new track.</param>
/// <param name="InSets">Sets may use the loop version of this pair: most people know both songs, and a person has heard and approved the cut.</param>
/// <param name="Tease">Words of the old track that can be looped before the cut, for the advanced version.</param>
public sealed record WordplayPair(string Out, string In, string Phrase, double[] OldAt, double NewAt, WordplayTease Tease, bool InSets = false);

/// <param name="At">Where the loop starts in the old track, in seconds. It moves by up to half a beat to meet the beat of the new track.</param>
/// <param name="Beats">How long the looping lasts. Together with the place it decides where in the bar the new track enters.</param>
/// <param name="Steps">Each LOOP IN: when, counted from the start of the looping, and how many beats it repeats from there.</param>
/// <param name="Boost">How strongly the voice is brought forward, from 0 to 1. The loop should not be louder than the new track, or the cut feels like a step down.</param>
/// <param name="Later">Other places with the same words, for sets that reach the track too late for the first one.</param>
/// <param name="Lift">Extra trim for the new track, for a loop that is much louder than the part before it.</param>
public sealed record WordplayTease(string Words, double At, double Beats, (double After, double Loop, string Say)[] Steps, double Boost = 1, double Lift = 1, double[]? Later = null);

/// <summary>The exact places of a loop version, between whole beats.</summary>
/// <param name="Loop">Where the loop starts in the old track, in seconds.</param>
/// <param name="In">Where the new track starts, in seconds.</param>
/// <param name="ExitBeat">The beat where the old track would be at the cut if it had not looped.</param>
/// <param name="EntryBeat">The beat where the new track starts.</param>
public sealed record WordplayCut(WordplayTease Tease, double Loop, double In, double ExitBeat, double EntryBeat);

public static class Wordplay
{
    /// <summary>
    /// Found with Whisper on 2026-12-26. Its time for the first words of a track can be a second early,
    /// so those starts were measured from the voice itself. Only the shared phrase is kept, never the lyrics.
    /// </summary>
    public static readonly WordplayPair[] Pairs =
    [
        new("pY2mY", "mlPYwpp", "one more time", [66.44, 81.56], 3.33,
            // hit me baby x3, baby x2, ba-ba-ba-ba. The "hit" is too quiet to loop alone.
            new("hit me baby", 65.68, 10,
            [
                (0, 2, "Loop 2 beats right on \"hit me baby\". It plays three times, with the voice louder."),
                (5, 1, "In the third round, loop only the last word."),
                (8, 0.5, "Halve it, so only the start of the word stutters. Everyone knows what comes next...")
            ]), InSets: true),
        new("7W4Vr", "J5GaY", "losing my mind / lost my mind", [61.6, 80.2], 2.80,
            // The whole phrase x3, its last word x2 more, then only the start of that. This place is earlier, where the words are clearer.
            new("lost my mind", 25.28, 14.5,
            [
                (0, 4, "Loop the phrase itself, 4 beats, with the voice louder. It plays three times, so everyone catches it."),
                (10, 1, "In the third round, loop only the last word."),
                (13, 0.5, "Halve it. The other song is about to answer...")
            ])),
        new("zNZj7", "J5GaY", "all my friends", [171.28], 73.96,
            // The phrase with the word before it x3, "my friends" once more, then only the last word.
            new("all my friends", 170.65, 17,
            [
                (0, 4, "Loop the phrase itself, 4 beats, with the voice louder. It plays three times, so everyone catches it."),
                (10, 2, "In the third round, loop only the last two words."),
                (15, 1, "Only the last word now."),
                (16, 0.5, "Halve it. The other song is about to answer...")
            ], Boost: 0.4)),
        // Found on 2026-12-27 among songs that most people know.
        new("95Va2", "mQP8K0v", "call me", [29.08, 36.58], 54.50,
            // call me maybe x3, call me x4, call-call-call-call.
            new("call me maybe", 29.08, 12,
            [
                (0, 2, "Loop 2 beats right on \"call me maybe\", with the voice louder. It plays three times."),
                (6, 1, "Halve it, so only \"call me\" is left."),
                (10, 0.5, "Halve it again. Blondie is about to pick up the phone...")
            ], Boost: 0.4, Lift: 1.6, Later: [104.08]), InSets: true),
        new("KKYwGpw", "m66PMgA", "around the world", [93.12], 24.40,
            // The whole phrase x3, its last word once more, then only the start of that.
            new("around the world", 92.78, 14,
            [
                (0, 4, "Loop the phrase itself, 4 beats, with the voice louder. It plays three times."),
                (10.5, 1, "In the third round, loop only the last word."),
                (12.5, 0.5, "Halve it. The other song is about to answer...")
            ]), InSets: true)
    ];

    /// <summary>The library entry for the loop version. Only the pairs above can play it, so the planner never tries it on other tracks.</summary>
    public static readonly Lazy<Technique> Loop = new(() => TechniqueLibrary.Get("clean-cut") with { Id = "wordplay-loop", Name = "Wordplay loop", Style = "build", Needs = [] });

    private const double Bonus = -6; // a set takes a cut that people talk about whenever it fits

    private const double Margin = 0.03; // seconds before the first word, so that its start is not lost

    /// <summary>The cut and its exact places, in seconds of each track. It uses the place where the phrase sits at the same point of the bar.</summary>
    public static (Plan Plan, double Out, double In) Find(WordplayPair pair, Side one, Side two)
    {
        var target = Beat(two.Grid, pair.NewAt);
        var (at, shift) = pair.OldAt.Select(t => (At: t, Shift: BarShift(one.Grid, Beat(one.Grid, t), two.Grid, target))).MinBy(x => Math.Abs(x.Shift));
        // Up to half a beat earlier keeps the beat running through the cut. Later would let the old voice start the phrase.
        var cut = at + (shift is < 0 and >= -0.5 ? shift * 60 / one.Grid.Bpm : 0) - Margin;
        int exit = (int)Beat(one.Grid, cut), entry = (int)target;
        if (exit < Planner.Lead) throw new InvalidDataException("The phrase comes too early in the old track.");
        var fit = Math.Abs(shift) <= 0.5 ? "The beat runs on through the cut." : $"The bar jumps by {Math.Abs(shift):0.0} beats at the cut.";
        var plan = new Plan("clean-cut", 0, exit, entry, 1, false, 0, 0, $"Both songs sing \"{pair.Phrase}\". The old one stops right before it, and the new one sings it. {fit}");
        return (plan, cut, pair.NewAt - Margin);
    }

    /// <summary>
    /// The advanced version: words of the old track repeat in a loop that gets shorter, and then the new track sings the shared phrase.
    /// </summary>
    /// <param name="at">Where the loop starts, if not at the first place.</param>
    public static Plan FindLoop(WordplayPair pair, Side one, Side two, double? at = null)
    {
        var tease = pair.Tease;
        var entry = pair.NewAt - Margin;
        double start = Beat(one.Grid, at ?? tease.At), target = Beat(two.Grid, entry);
        // The loop may move a little, so that the beat runs on into the new track. Later than 0.1 beats would lose the start of a word.
        var shift = BarShift(one.Grid, start + tease.Beats, two.Grid, target);
        if (shift is < -0.5 or > 0.1) throw new InvalidDataException($"The bar would jump by {Math.Abs(shift):0.0} beats after the loop.");
        start += shift;
        return new Plan(Loop.Value.Id, 0, (int)(start + tease.Beats), (int)target, 1, false, 0, 0,
            $"Both songs sing \"{pair.Phrase}\". The old one repeats \"{tease.Words}\" in a loop that gets shorter, and the new one takes over from there.")
        {
            Words = new WordplayCut(tease, one.Grid.TimeOf(start), entry, start + tease.Beats, target)
        };
    }

    /// <summary>For sets: the loop version for two tracks, or null when they are not an approved pair or the words come at the wrong time.</summary>
    /// <param name="exitCosts">See Planner.Best.</param>
    public static Plan? ForSet(Side one, Side two, Func<int, double?>? exitCosts)
    {
        if (Pairs.FirstOrDefault(p => p.InSets && p.Out == one.Track.Id && p.In == two.Track.Id) is not { } pair) return null;
        return new[] { pair.Tease.At }.Concat(pair.Tease.Later ?? []).Select(at =>
        {
            var plan = FindLoop(pair, one, two, at);
            var early = plan.Exit < Planner.Lead || plan.Exit >= one.Grid.Beats || plan.Entry + 64 >= two.Grid.Beats;
            return early || (exitCosts is null ? 0 : exitCosts(plan.Exit)) is not { } cost ? null : plan with { Cost = Bonus + cost };
        }).OfType<Plan>().MinBy(p => p.Cost);
    }

    /// <summary>The old track with a louder voice in the part that repeats.</summary>
    public static TrackAudio Boost(TrackAudio audio, WordplayCut cut, double bpm) =>
        VoiceBoost.Apply(audio, cut.Loop, cut.Loop + cut.Tease.Steps.Max(s => s.Loop) * 60 / bpm, cut.Tease.Boost);

    /// <summary>
    /// For sets: the new track with more gain at its start, which slowly goes away. A set gives every track the same average loudness,
    /// so a quiet start would feel like a step down after the loop.
    /// </summary>
    public static TrackAudio Welcome(TrackAudio audio, WordplayCut cut, double bpm, double gain)
    {
        const int hold = 32, release = 64; // beats
        float[] left = [.. audio.Left], right = [.. audio.Right];
        double rate = audio.SampleRate, beat = 60 / bpm * rate, start = cut.In * rate;
        for (var i = 0; i < Math.Min(left.Length, (int)(start + (hold + release) * beat)); i++)
        {
            var g = (float)Math.Pow(gain, 1 - Math.Clamp(((i - start) / beat - hold) / release, 0, 1));
            left[i] *= g;
            right[i] *= g;
        }
        return new TrackAudio { SampleRate = audio.SampleRate, Left = left, Right = right };
    }

    /// <summary>Adds the shrinking loop to a clean cut. The planner calls this for plans from FindLoop.</summary>
    public static MixScore PlaceLoop(MixScore score, WordplayCut cut)
    {
        var tease = cut.Tease;
        // The record reaches the words when the loop starts, not at the cut.
        score = Place(score, cut.Loop + tease.Beats * 60 / score.Deck1.Bpm, cut.In);
        var start = score.Swap - tease.Beats;
        var moves = tease.Steps.Select((s, i) => new Move("deck1.loop_in", start + s.After, i == 0 ? 0.5 : 0.25, 0, 1, s.Say, s.Loop));
        return new MixScore(score.Bpm, score.Beats, score.Tracks, [score.Transitions[0] with { Trick = Loop.Value.Id }],
            score.Tempo, score.Start, [.. score.Moves.Concat(moves).OrderBy(m => m.Beat)]);
    }

    /// <summary>Moves the cut of a pair from the whole beat to the word itself.</summary>
    public static MixScore Place(MixScore score, double cut, double entry)
    {
        var t = score.Transitions[0];
        // A new score, not "with": a copy would keep playing the old moves, because the score sorts its moves only once.
        return new MixScore(score.Bpm, score.Beats,
            [score.Deck1 with { StartSeconds = cut - t.Swap * 60 / score.Deck1.Bpm }, score.Deck2 with { StartSeconds = entry }],
            [t with { Trick = "wordplay" }], score.Tempo, score.Start,
            // The usual quarter beat would fade out the last word before the phrase.
            [.. score.Moves.Select(m => m.Control == "ch1.fader" ? m with { Beat = t.Swap - 0.05, Length = 0.05, Say = "Cut the old track before it sings the phrase. The new track sings it." } : m)]);
    }

    /// <summary>How many beats later in the bar the phrase sits in the new track, from -2 to 2.</summary>
    private static double BarShift(BeatGrid one, double a, BeatGrid two, double b)
    {
        var d = (b - two.FirstPhrase - (a - one.FirstPhrase)) % 4;
        return d > 2 ? d - 4 : d <= -2 ? d + 4 : d;
    }

    private static double Beat(BeatGrid g, double seconds) => (seconds - g.FirstBeat) * g.Bpm / 60;
}
