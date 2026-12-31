namespace AuthoDeck;

/// <summary>
/// Everything between "these genres" or "these songs" and a set that can be mixed: loads and reads the songs, and gives
/// each one its place in the sound. The terminal program and the desktop app both use it.
/// </summary>
/// <param name="say">Gets one line of text for every step, to show to a person.</param>
public sealed class SetMaker(AudiusClient audius, Models models, Action<string>? say = null)
{
    private const double SetSeconds = 300; // a set plays one or two minutes of a track, so the end of a long one is not needed
    public static readonly string[] UsualGenres = ["Hip-Hop/Rap", "Pop", "Techno"];

    public CancellationToken Stop { get; init; }

    private void Say(string line) => say?.Invoke(line);

    /// <summary>Loads songs in the given order and leaves out those without a steady beat.</summary>
    public async Task<List<Side>> LoadAll(IEnumerable<string> ids)
    {
        List<Side> chosen = [];
        foreach (var batch in (await audius.GetTracks([.. ids.Distinct()], Stop)).Chunk(2))
            chosen.AddRange((await Task.WhenAll(batch.Select(LoadForSet))).OfType<Side>());
        return chosen;
    }

    public Task<Side?> LoadForSet(AudiusTrack track) => Load(track, force: false, SetSeconds);

    /// <summary>Tracks for a set. The listed tempo and key decide which ones are worth loading, and the genres take turns.</summary>
    /// <param name="wordplay">Also offer two well-known songs that share a phrase.</param>
    /// <param name="together">Also offer these songs, which a person liked together.</param>
    public async Task<List<Side>> FindPool(IReadOnlyList<string> genres, int count, bool shuffle, bool wordplay, IReadOnlyList<string>? together = null)
    {
        var searches = genres.Select(g => audius.Search(g, 60, 200, Stop)).ToList();
        try { await Task.WhenAll(searches); }
        catch (HttpRequestException) when (searches.Any(s => s.IsCompletedSuccessfully)) { Say("Audius did not answer for every genre, so this set is made without some of them."); }
        var lists = searches.Where(s => s.IsCompletedSuccessfully).Select(s => s.Result)
            .Select(l => (shuffle ? l.OrderBy(_ => Random.Shared.Next()) : l.AsEnumerable()).Take(40).ToList()).ToList();
        Say($"Choosing from {lists.Sum(l => l.Count)} tracks in {lists.Count} genres.");
        List<Side> pool = [];
        HashSet<string> used = [];
        // The builder decides if it uses them.
        if (wordplay)
        {
            var known = Wordplay.Pairs.Where(p => p.InSets).ToArray();
            var pair = known[shuffle ? Random.Shared.Next(known.Length) : 0];
            await Add([pair.Out, pair.In], "The two songs that share a phrase");
        }
        foreach (var pair in (together ?? []).Distinct().Where(id => pool.All(s => s.Track.Id != id)).Chunk(2).ToList())
            await Add(pair, "Two songs that you liked together");
        var lost = 0; // songs one after another that did not come
        for (var round = 0; round < 3 * count && pool.Count < count + 3; round += 2)
        {
            List<AudiusTrack> batch = [];
            for (var i = round; i < round + 2; i++)
            {
                var pick = lists[i % lists.Count].Select((t, place) => (Track: t, Rank: 0.05 * place + pool.Select(p => Rank(p.Track, t)).DefaultIfEmpty(0).Min()))
                    .Where(x => !used.Contains(x.Track.User.Name)).OrderBy(x => x.Rank).Select(x => x.Track).FirstOrDefault();
                if (pick is null) continue;
                batch.Add(pick);
                used.Add(pick.User.Name); // one track for each artist
            }
            var loaded = await Task.WhenAll(batch.Select(TryLoad));
            pool.AddRange(loaded.Select(l => l.Side).OfType<Side>());
            lost = loaded.Any(l => l.Problem is null) ? 0 : lost + loaded.Length;
            // With enough songs a smaller choice is better than a longer wait.
            if (lost >= 4 && pool.Count >= Math.Max(2, count)) break;
            if (lost >= 6 && loaded.Select(l => l.Problem).OfType<AudiusException>().FirstOrDefault() is { } problem) throw problem;
        }
        return pool;

        async Task Add(string[] ids, string what)
        {
            try
            {
                var tracks = await audius.GetTracks(ids, Stop);
                pool.AddRange((await Task.WhenAll(tracks.Select(LoadForSet))).OfType<Side>());
                foreach (var t in tracks) used.Add(t.User.Name);
            }
            catch (AudiusException e) when (!e.Offline) { Say($"{what} did not come from Audius, so the set is made without them."); }
        }

        // Another song is as good as this one, so it gets only one chance.
        async Task<(Side? Side, AudiusException? Problem)> TryLoad(AudiusTrack track)
        {
            try { return (await Load(track, force: false, SetSeconds, tries: 1), null); }
            catch (AudiusException e) when (!e.Offline) { Say($"  {track}: Audius did not send it, so another song takes its place."); return (null, e); }
        }
    }

    /// <summary>How badly two songs fit by their listed tempo and key.</summary>
    public static double Rank(AudiusTrack a, AudiusTrack b)
    {
        var stretch = new[] { 1, 2, 0.5 }.Min(r => Math.Abs(a.Bpm!.Value * r / b.Bpm!.Value - 1));
        return (stretch > Planner.MaxStretch ? 5 : stretch * 20) + Math.Min(4, Keys.Distance(a.Key, b.Key));
    }

    public async Task<Side?> Load(AudiusTrack track, bool force, double maxSeconds = double.MaxValue, int? tries = null)
    {
        Stop.ThrowIfCancellationRequested();
        var bytes = await audius.Stream(track, Stop, tries);
        return await Task.Run(() =>
        {
            Stop.ThrowIfCancellationRequested();
            var audio = TrackAudio.Decode(bytes, maxSeconds);
            var grid = models.Read(track.Id, audio, force ? null : beat => BeatGrid.LooksSteady(audio, beat)) is { } reading ? BeatGrid.Analyse(audio, reading) : null;
            var steady = grid?.Steady == true;
            var key = grid is not null && (steady || force) ? models.Key.Find(track.Id, audio) : null;
            Say($"  {track}: {(grid is null ? "" : $"{grid.Bpm:0.00} BPM (listed {track.Bpm:0.0}), voice in {grid.Vocals.DefaultIfEmpty().Average() * 100:0}% of it")}{(key is null ? "" : $", {key}")}{(steady ? "" : force ? ", no steady beat, which may sound loose" : $"{(grid is null ? "" : ", ")}no steady beat, skipped")}");
            return key is null ? null : new Side(track, audio, grid!, Key: key);
        });
    }

    /// <summary>Finds the drops, choruses and other parts of the songs, one song at a time because it needs a lot of memory.</summary>
    public async Task<List<Side>> WithSections(IReadOnlyList<Side> sides)
    {
        if (sides.All(s => s.Sections is not null)) return [.. sides];
        Say($"Finding the parts of {sides.Count(s => s.Sections is null)} songs. A new song can take a minute, a known one is quick.");
        return await Task.Run(() =>
        {
            using var finder = new SectionFinder();
            return sides.Select(s =>
            {
                Stop.ThrowIfCancellationRequested();
                return s.Sections is null ? s with { Sections = finder.Find(s.Track.Id, s.Audio, s.Grid, s.Track.Genre) } : s;
            }).ToList();
        });
    }

    /// <summary>The sound of every song in a set.</summary>
    public static List<DeckMixer.Source> Sources(SetBuilder.Set set)
    {
        // Every track gets the same loudness while it has the floor to itself.
        var levels = set.Sides.Select((s, i) =>
        {
            var from = i == 0 ? set.Plans[0].Exit - 32 : set.Plans[i - 1].Entry + (int)((set.Plans[i - 1].Overlap + TechniqueLibrary.Get(set.Plans[i - 1].Trick).Lands) * set.Plans[i - 1].Ratio);
            return Loudness(s, from, i < set.Plans.Count ? Math.Max(16, set.Plans[i].Exit - from) : 64);
        }).ToList();
        var target = levels.Order().ElementAt(levels.Count / 2);
        List<DeckMixer.Source> sources = [.. set.Sides.Select((s, i) => new DeckMixer.Source(Spoken(s, set.Plans.ElementAtOrDefault(i)), s.Grid, Trim(target, levels[i])))];
        for (var i = 0; i < set.Plans.Count; i++)
        {
            if (set.Plans[i].Words is not { } words) continue;
            var (one, two) = (set.Sides[i] with { Audio = sources[i].Audio }, set.Sides[i + 1]);
            var length = (int)words.Tease.Steps.Max(s => s.Loop);
            var loop = Loudness(one, (int)Math.Round(words.ExitBeat - words.Tease.Beats), length) * sources[i].Trim;
            // A set gives every track the same average loudness, so a quiet start would feel like a step down after the loop.
            var gain = Math.Clamp(loop / (Loudness(two, set.Plans[i].Entry, 16) * sources[i + 1].Trim), 1, 2);
            sources[i + 1] = sources[i + 1] with { Welcome = gain };
        }
        return sources;
    }

    /// <summary>A wordplay loop brings the voice of the old track forward.</summary>
    private static TrackAudio Spoken(Side side, Plan? plan) => plan?.Words is { } words ? Wordplay.Boost(side.Audio, words, side.Grid.Bpm) : side.Audio;

    /// <summary>The new track is matched to the loudness of the old one, as a DJ does with the trim knob.</summary>
    public static List<DeckMixer.Source> PairSources(Plan plan, Side one, Side two)
    {
        var trim = Trim(Loudness(one, plan.Exit - Planner.Lead, Planner.Lead), Loudness(two, plan.Landing, 32));
        return [new(Spoken(one, plan), one.Grid, 1), new(two.Audio, two.Grid, trim * (plan.Words?.Tease.Lift ?? 1))];
    }

    /// <summary>How loud people hear these beats, as a factor. See <see cref="LoudnessMeter"/>.</summary>
    public static double Loudness(Side s, int beat, int beats) => LoudnessMeter.Level(s.Audio, s.Grid.TimeOf(beat), s.Grid.TimeOf(beat + beats));

    private static double Trim(double wanted, double level) => wanted > 0 && level > 0 ? Math.Clamp(wanted / level, 0.4, 2.5) : 1;
}
