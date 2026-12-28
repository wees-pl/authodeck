using System.Globalization;
using AuthoDeck;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

string? Option(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
bool Has(string name) => args.Contains(name);

if (Has("--help"))
{
    Console.WriteLine("""
        AuthoDeck transition test
          (no options)          pick two matching techno tracks and play the transition
          --genre NAME          genre of the first track, such as Pop, House, Latin or "Hip-Hop/Rap" (default: Techno)
          --to NAME             genre of the second track (default: the same)
          --bpm MIN-MAX         tempo range of the first track (default: 126-132 for techno, otherwise any)
          --to-bpm MIN-MAX      tempo range of the second track
          --shuffle             pick a different pair each time
          --out ID --in ID      use two specific Audius tracks
          --set [NUMBER]        play a whole set (default: 5 tracks)
          --genres A,B,C        genres for the set (default: Hip-Hop/Rap,Pop,Techno)
          --ids A,B,C           build the set from these Audius tracks
          --tricks A,B          with --ids: keep that order and use these transitions
          --trick NAME          force one technique of the library
          --techniques          list the techniques of the library
          --keep-order          play the --ids in the given order and choose only the transitions
          --energy NAME         the moment of the party: party (default, a whole night), warm-up, build, peak, close or off.
                                It decides the order of the songs and the kind of transitions
          --no-sections         do not look for drops, choruses and other parts (faster for new tracks)
          --preflight           hear up to 3 versions of each transition in headphones first, and choose
          --cue NUMBER          the output for those previews (default: the usual one)
          --wordplay NUMBER     play one of 5 pairs that share a phrase: the new track sings what the old one was about to sing
          --loop                with --wordplay: first repeat the words in a loop that gets shorter, with a louder voice
          --no-wordplay         a set without songs that share a phrase (they are only offered when --genres is not used)
          --plain               play a simple crossfade at the same place, to compare
          --deck                show the moves on the 3D deck in the browser while the mix plays
          --sections A,B        list the intro, verses, build-ups, drops, breaks and outro of these Audius tracks
          --devices             list the speakers and headphones
          --device NUMBER       play through one of them
          --score FILE          save the moves (no audio) as JSON
          --no-play             check everything without playing it
        """);
    return 0;
}
if (Has("--devices")) { Player.ListDevices(); return 0; }

try
{
    PartyEnergy.At(Energy(), 0, 1); // stops here when the name is wrong
    Preflight.Recall(Option("--choices") ?? "choices.jsonl");
    if (Has("--techniques"))
    {
        foreach (var t in TechniqueLibrary.All)
            Console.WriteLine($"  {t.Id,-22} {(t.Jump ? "jump" : $"{t.Overlap} beats"),-10} {(TechniqueLibrary.Trusted(t.Id) ? "in use" : "new"),-8} {t.Style,-6} {t.Name}{(t.Sources.Length > 0 ? $" (from {string.Join(", ", t.Sources)})" : "")}");
        return 0;
    }
    using var models = new Models();
    using var audius = new AudiusClient(countPlays: !Has("--no-play") && !Has("--silent"));
    var maker = new SetMaker(audius, models, Console.WriteLine);
    if (Option("--sections") is { } wantedIds)
    {
        using var finder = new SectionFinder();
        foreach (var id in wantedIds.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            await ShowSections(audius, models, finder, id);
        return 0;
    }
    MixScore score;
    List<DeckMixer.Source> sources;
    string again;
    if (Has("--set"))
    {
        var count = Math.Clamp(int.TryParse(Option("--set"), out var wanted) ? wanted : 5, 2, 12);
        var pool = await FindPool(maker, count);
        if (pool.Count < 2 || await Arrange(maker, pool, Math.Min(count, pool.Count)) is not { } set)
        {
            Console.WriteLine("These tracks do not make a set. Try --shuffle or other genres.");
            return 1;
        }
        if (Has("--preflight")) set = Choose(set);
        score = SetBuilder.Score(set);
        sources = SetMaker.Sources(set);
        again = $"--set {set.Sides.Count} --ids {string.Join(",", set.Sides.Select(s => s.Track.Id))} --tricks {string.Join(",", set.Plans.Select(p => p.Trick))}";
    }
    else if (Has("--wordplay"))
    {
        if (!int.TryParse(Option("--wordplay"), out var number) || number < 1 || number > Wordplay.Pairs.Length)
            throw new ArgumentException($"--wordplay needs a number from 1 to {Wordplay.Pairs.Length}.");
        var pair = Wordplay.Pairs[number - 1];
        var sides = await Task.WhenAll(new[] { pair.Out, pair.In }.Select(async id => await maker.Load(await audius.GetTrack(id), force: true)));
        var (one, two) = (sides[0]!, sides[1]!);
        var loop = Has("--loop");
        var cut = Wordplay.Find(pair, one, two);
        var plan = loop ? Wordplay.FindLoop(pair, one, two) : cut.Plan;
        score = Planner.Score(plan, one, two);
        if (!loop) score = Wordplay.Place(score, cut.Out, cut.In);
        sources = SetMaker.PairSources(plan, one, two);
        again = $"--wordplay {number}{(loop ? " --loop" : "")}";
    }
    else
    {
        if (await FindPair(audius, maker) is not var (one, two, plan))
        {
            Console.WriteLine("No pair with a steady beat was found. Try --shuffle, or another genre or tempo range.");
            return 1;
        }
        if (!Has("--no-sections") && !Has("--wordplay")) // a wordplay cut has its exact place already
        {
            var known = await Parts(maker, [one, two]);
            (one, two) = (known[0], known[1]);
            plan = Planner.Best(one, two, Option("--trick")) ?? plan;
        }
        if (Has("--preflight")) plan = Choose(new SetBuilder.Set([one, two], [plan], plan.Cost)).Plans[0];
        score = Planner.Score(plan, one, two, Has("--plain"));
        sources = SetMaker.PairSources(plan, one, two);
        again = $"--out {one.Track.Id} --in {two.Track.Id} --trick {plan.Trick}";
    }

    score = TrimKnob.Show(score, sources);
    var mix = DeckMixer.Render(score, sources);
    Report(score, mix);
    if (Option("--score") is { } path)
    {
        File.WriteAllText(path, score.ToJson());
        Console.WriteLine($"Moves saved to {path}");
    }
    Console.WriteLine($"\nPlay the same mix again with: {again}{(Has("--no-sections") ? " --no-sections" : "")}");
    if (Has("--no-play")) return 0;

    int? device = Option("--device") is { } n ? int.Parse(n) : null;
    if (Has("--deck"))
    {
        DeckShow.Run(mix.Stereo, score, device, mix.Lamps, silent: Has("--silent"), openBrowser: !Has("--no-browser"));
        return 0;
    }
    Console.WriteLine($"Playing {score.SecondsAt(score.Beats):0} seconds. The first change is at {score.SecondsAt(score.Enter):0} seconds. Ctrl+C stops.");
    Player.Play(mix.Stereo, score, device);
    return 0;
}
catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidDataException or InvalidOperationException or ArgumentException or FormatException)
{
    Console.Error.WriteLine($"Stopped: {e.Message}");
    return 1;
}

static async Task ShowSections(AudiusClient audius, Models models, SectionFinder finder, string id)
{
    var track = await audius.GetTrack(id);
    var audio = TrackAudio.Decode(await audius.Stream(track));
    var grid = BeatGrid.Analyse(audio, models.Read(track.Id, audio)!);
    Console.WriteLine($"\n{track}  ({track.Genre}, {grid.Bpm:0.0} BPM{(grid.Steady ? "" : ", tempo not steady, so the times are rough")})");
    foreach (var s in finder.Find(track.Id, audio, grid, track.Genre))
        Console.WriteLine($"  {TimeSpan.FromSeconds(grid.TimeOf(s.From)):m\\:ss\\.f}  {s.Kind,-8} {s.To - s.From,4} beats from beat {s.From,-5} confidence {s.Confidence:0.00}{(s.From > 0 && s.Edge < SectionFinder.Clear ? "  (soft start)" : "")}");
}

string Energy() => Option("--energy") ?? "party";

async Task<SetBuilder.Set?> Arrange(SetMaker maker, List<Side> pool, int count)
{
    if (Option("--tricks") is { } tricks) return SetBuilder.Repeat(await Parts(maker, pool), tricks.Split(',', StringSplitOptions.TrimEntries));
    if (Has("--keep-order")) return SetBuilder.Follow(await Parts(maker, pool), Energy());
    Console.WriteLine($"Looking for the best order of {count} out of {pool.Count} tracks.");
    if (SetBuilder.Arrange(pool, count, Energy()) is not { } set) return null;
    if (Energy() != "off")
        Console.WriteLine($"Energy of the songs in this order (0 = calm, 100 = wild): {string.Join(", ", set.Sides.Select(s => $"{100 * SongEnergy.Read(s).Total:0}"))}");
    // Only the chosen tracks are worth the slower look at their parts. The order stays, the transitions are planned again.
    return Has("--no-sections") ? set : SetBuilder.Follow(await Parts(maker, set.Sides), Energy()) ?? set;
}

Task<List<Side>> Parts(SetMaker maker, IReadOnlyList<Side> sides) => Has("--no-sections") ? Task.FromResult(sides.ToList()) : maker.WithSections(sides);

SetBuilder.Set Choose(SetBuilder.Set set) => Preflight.Run(set, (plan, one, two) =>
    {
        var pair = Planner.Score(plan, one, two);
        return (pair, DeckMixer.Render(pair, SetMaker.PairSources(plan, one, two)).Stereo);
    }, Option("--cue") is { } n ? int.Parse(n) : null, silent: Has("--silent") || Has("--no-play"), Option("--choices") ?? "choices.jsonl", set.Plans.Count > 1 || Has("--energy") ? Energy() : "off");

static void Report(MixScore score, DeckMixer.Result mix)
{
    static string Clock(double seconds) => TimeSpan.FromSeconds(seconds).ToString("m\\:ss");
    Console.WriteLine($"\n{score.Tracks.Count} tracks, {Clock(score.SecondsAt(score.Beats))} long, peak level {mix.Peak:0.00}");
    for (var i = 0; i < score.Tracks.Count; i++)
    {
        var track = score.Tracks[i];
        if (i > 0)
        {
            var (t, check) = (score.Transitions[i - 1], mix.Checks[i - 1]);
            string Db(int deck) => string.Join(" / ", Enumerable.Range(0, 4).Select(p => double.IsNaN(check.BassDb[deck, p]) ? "-" : check.BassDb[deck, p].ToString("0")));
            Console.WriteLine($"   | {t.Trick} at {Clock(score.SecondsAt(t.Enter))}. {t.Reason}");
            Console.WriteLine($"   | Checks: {(check.HitOffsetMs is { } ms ? $"drum hits {ms:+0.0;-0.0;0.0} ms apart{(Math.Abs(ms) > 15 ? " (may sound loose)" : "")}, " : "")}key lock {(check.KeyLocked ? "on" : "off")}, bass before / entering / after the swap / finished: old {Db(0)} dB, new {Db(1)} dB");
        }
        Console.WriteLine($"{Clock(score.SecondsAt(track.FromBeat)),5}  Deck {track.Deck}: {track.Name}  ({track.Bpm:0.0} BPM, from {Clock(track.StartSeconds)} in the track)");
    }
}

Task<List<Side>> FindPool(SetMaker maker, int count)
{
    static string[] Split(string list) => list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    if (Option("--ids") is { } ids) return maker.LoadAll(Split(ids));
    // The usual mix of genres also gets two well-known songs that share a phrase.
    return maker.FindPool(Option("--genres") is { } genres ? Split(genres) : SetMaker.UsualGenres, count, Has("--shuffle"), wordplay: Option("--genres") is null && !Has("--no-wordplay"));
}

async Task<(Side, Side, Plan)?> FindPair(AudiusClient audius, SetMaker maker)
{
    var trick = Option("--trick");
    if (Option("--out") is { } outId && Option("--in") is { } inId)
    {
        var sides = await Task.WhenAll(new[] { outId, inId }.Select(async id => await maker.Load(await audius.GetTrack(id), force: true)));
        var plan = Planner.Best(sides[0]!, sides[1]!, trick)
            ?? throw new InvalidDataException(trick is null ? "These tracks are too short for a transition." : $"A {trick} does not work for these two tracks. Try without --trick.");
        return (sides[0]!, sides[1]!, plan);
    }

    var genre = Option("--genre") ?? "Techno";
    var target = Option("--to") ?? genre;
    var usual = genre == "Techno" && target == "Techno" ? "126-132" : "60-200";
    var from = await Search(genre, Option("--bpm") ?? usual);
    var to = target == genre && Option("--to-bpm") is null ? from : await Search(target, Option("--to-bpm") ?? usual);
    Console.WriteLine($"Audius offers {from.Count} suitable {genre} tracks{(ReferenceEquals(from, to) ? "" : $" and {to.Count} {target} tracks")} on the first page.");

    // The listed tempo and key put the most promising pairs first. Popular tracks come earlier in both lists.
    var promising = from.SelectMany((a, i) => to.Select((b, j) => (A: a, B: b, Rank: SetMaker.Rank(a, b) + 0.05 * (i + j))))
        .Where(p => p.A.Id != p.B.Id && p.A.User.Name != p.B.User.Name).OrderBy(p => p.Rank);
    Dictionary<string, Side?> loaded = [];
    (Side One, Side Two, Plan Plan)? best = null;
    var tries = 0;
    foreach (var (a, b, _) in promising)
    {
        if (Failed(a) || Failed(b)) continue;
        if (++tries > 6) break;
        await Task.WhenAll(new[] { a, b }.Where(t => !loaded.ContainsKey(t.Id)).ToList().Select(async t =>
        {
            var side = await maker.Load(t, force: false);
            lock (loaded) loaded[t.Id] = side;
        }));
        if (loaded[a.Id] is not { } one || loaded[b.Id] is not { } two || Planner.Best(one, two, trick) is not { } plan) continue;
        if (best is null || plan.Cost < best.Value.Plan.Cost) best = (one, two, plan);
        if (best.Value.Plan.Cost < 5) break;
    }
    return best;

    bool Failed(AudiusTrack t) => loaded.TryGetValue(t.Id, out var side) && side is null;

    async Task<List<AudiusTrack>> Search(string name, string bpm)
    {
        var range = bpm.Split('-');
        var tracks = await audius.Search(name, double.Parse(range[0]), double.Parse(range[^1]));
        return Has("--shuffle") ? [.. tracks.OrderBy(_ => Random.Shared.Next())] : tracks;
    }
}
