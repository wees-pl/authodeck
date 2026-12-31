using System.Text.Json;
using AuthoDeck;
using SoundFlow.Backends.MiniAudio;

namespace AuthoDeck.App;

/// <summary>What a person asked for. It is remembered between runs.</summary>
/// <param name="Speakers">The name of the output for the set, or null for the one the computer uses.</param>
/// <param name="Calm">Play the warmup music while no set plays.</param>
/// <param name="Volume">The slider for everything, from 0 to 1.</param>
/// <param name="CalmVolume">The slider for the warmup music and the background, on top of the one for everything.</param>
/// <param name="Liked">Use the transitions again that a person liked.</param>
/// <param name="Headphones">The name of the output for previews, or null for the one the computer uses.</param>
public sealed record Wishes(string[] Genres, int Songs, string Energy, bool Wordplay, string? Speakers = null, string? Headphones = null, bool Calm = true,
    double Volume = 1, double CalmVolume = 0.84, bool Liked = true);

/// <summary>
/// The set on the table and everything a person can do with it. The engine does the work, this class keeps the state.
/// One job runs at a time, while the mix that is already there keeps playing.
/// </summary>
public sealed partial class Studio : IDisposable
{
    public static readonly string[] Genres =
        ["Hip-Hop/Rap", "Pop", "Techno", "House", "Tech House", "Deep House", "Drum & Bass", "Dubstep", "Trance", "Disco", "R&B/Soul", "Latin", "Dancehall", "Rock"];

    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "AuthoDeck");
    private static readonly string WishesFile = Path.Combine(Folder, "wishes.json"), LastSetFile = Path.Combine(Folder, "last-set.json"), ChoicesFile = Path.Combine(Folder, "choices.jsonl"), ErrorFile = Path.Combine(Folder, "errors.log");
    private static readonly string SetsFolder = Path.Combine(Folder, "sets");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web), Whole = new(JsonSerializerDefaults.Web) { IncludeFields = true };

    private const double SureKey = 0.4; // below this the window marks the key as a guess

    /// <summary>A finished mix. Every new one has its own Id, so that the deck knows when to read the moves again.</summary>
    private sealed record Mix(string Id, SetBuilder.Set Set, MixScore Score, float[] Stereo, byte[] Lamps, double Gain);

    /// <summary>Versions of one transition, ready to be heard.</summary>
    private sealed record Audition(int Place, List<(Plan Plan, double Cost)> Versions, List<float[]> Sounds, double[] Heard);

    /// <summary>The recipe of a set: its songs and transitions, never any sound.</summary>
    /// <param name="Plans">Every transition with its exact place, so that the same mix comes back.</param>
    private sealed record SavedSet(string[] Ids, string[] Names, string Energy, Dictionary<string, string> Picks,
        string? Id = null, string? Name = null, DateTimeOffset? Saved = null, double Seconds = 0, JsonElement? Plans = null);

    private readonly bool _silent;
    private readonly AudiusClient _audius;
    private readonly Lazy<Models> _models = new(() => new Models());
    private readonly object _gate = new();
    private readonly Dictionary<string, double> _energies = [];
    private readonly List<string> _notes = [];

    private Wishes _wishes = new(SetMaker.UsualGenres, 5, "party", true);
    private Dictionary<string, string> _picks = []; // the transitions a person chose, by the two songs they join
    private List<string> _outputs = [];
    private SavedSet? _last;
    private List<SavedSet> _saved = [];
    private string? _savedAs; // the name of the set on the table, while it is the same as the saved one
    private Mix? _mix;
    private Fader? _transport;
    private Audition? _audition;
    private Preflight.Booth? _booth;
    private int? _hearing;            // the version in the headphones
    private DateTime _hearingSince;
    private bool _calmHushed;         // the warmup music waits for the end of the preview
    private string? _job, _problem;
    private CancellationTokenSource? _stop;
    private Task _work = Task.CompletedTask;
    private bool _closed;

    /// <summary>Something that the window shows has changed.</summary>
    public event Action? Changed;

    public Studio(bool silent)
    {
        _silent = silent;
        _audius = new AudiusClient(countPlays: !silent) { Say = line => { if (_job is not null) Note(line); } };
        _breakAudius.Say = line => { lock (_gate) { if (!_preparing) return; _breakNote = line; } Changed?.Invoke(); };
        Directory.CreateDirectory(Folder);
        VoiceSplitter.Say = Note; // the first use of a voice alone downloads a large model
        Preflight.Recall(Path.Combine(AppContext.BaseDirectory, "earlier-choices.jsonl"));
        Preflight.Recall(ChoicesFile);
        if (ReadFile<Wishes>(WishesFile) is { Genres: not null } wishes) _wishes = Checked(wishes);
        _likes = ReadLikes();
        _last = ReadFile<SavedSet>(LastSetFile);
        if (!Complete(_last)) _last = null;
        Directory.CreateDirectory(SetsFolder);
        _saved = [.. Directory.GetFiles(SetsFolder, "*.json").Select(ReadFile<SavedSet>).OfType<SavedSet>().Where(s => Complete(s) && s.Id is not null && s.Name is not null).OrderByDescending(s => s.Saved)];
        FindOutputs();
    }

    // ---- what the window shows

    public object State()
    {
        lock (_gate)
        {
            return new
            {
                genres = Genres,
                moments = PartyEnergy.Modes,
                outputs = _outputs,
                wishes = _wishes,
                job = _job is null ? null : new { name = _job, notes = _notes.TakeLast(5) },
                problem = _problem,
                last = _mix is null ? _last?.Names : null,
                saved = _saved.Select(s => new { id = s.Id, name = s.Name, songs = s.Names, seconds = s.Seconds }),
                savedAs = _savedAs,
                likes = _likes.Count,
                used = Used(),
                pause = DescribeBreak(),
                lesson = DescribeLesson(),
                sample = DescribeSample(),
                set = _mix is null ? null : Describe(_mix),
                audition = _audition is null ? null : new
                {
                    place = _audition.Place,
                    hearing = Hearing(),
                    versions = _audition.Versions.Select((v, n) => new
                    {
                        name = TechniqueLibrary.Get(v.Plan.Trick).Name,
                        reason = v.Plan.Reason,
                        seconds = Length(_audition.Sounds[n]),
                        isNew = !TechniqueLibrary.Trusted(v.Plan.Trick),
                        inUse = _mix?.Set.Plans[_audition.Place] is { } used && used.Trick == v.Plan.Trick && used.Exit == v.Plan.Exit && used.Entry == v.Plan.Entry
                    })
                }
            };
        }
    }

    private object Describe(Mix mix) => new
    {
        id = mix.Id,
        seconds = mix.Score.SecondsAt(mix.Score.Beats),
        songs = mix.Set.Sides.Select((s, i) => new
        {
            id = s.Track.Id,
            title = s.Track.Title,
            artist = s.Track.User.Name,
            genre = s.Track.Genre,
            key = s.Key?.Name ?? s.Track.Key,
            camelot = s.Key?.Camelot,
            keySure = s.Key is null || s.Key.Confidence >= SureKey,
            bpm = s.Grid.Bpm,
            energy = _energies.GetValueOrDefault(s.Track.Id),
            deck = mix.Score.Tracks[i].Deck,
            beat = mix.Score.Tracks[i].FromBeat,
            at = mix.Score.SecondsAt(mix.Score.Tracks[i].FromBeat)
        }),
        transitions = mix.Set.Plans.Select((p, i) => new
        {
            name = TechniqueLibrary.Get(p.Trick).Name,
            reason = p.Reason,
            liked = Liked(mix.Set.Sides[i], mix.Set.Sides[i + 1], p),
            picked = _picks.ContainsKey(Joint(mix.Set.Sides[i], mix.Set.Sides[i + 1])),
            beat = mix.Score.Transitions[i].Enter,
            swap = mix.Score.Transitions[i].Swap,
            at = mix.Score.SecondsAt(mix.Score.Transitions[i].Enter)
        })
    };

    /// <summary>The mix for the 3D deck: its id, where it is and if it plays. Null when there is none.</summary>
    public (string Id, double Beat, bool Playing)? Now()
    {
        lock (_gate)
            return OnDeck() is not var (id, score, _, transport) ? null : (id, Math.Clamp(score.BeatAt(transport.Seconds), 0, score.Beats), transport.Playing);
    }

    public string? Moves() { lock (_gate) return _learning is { } l ? l.Lesson.ToJson() : OnDeck() is var (_, score, _, _) ? StemPlay.ForDeck(score).ToJson() : null; }
    public byte[]? Lamps() { lock (_gate) return OnDeck()?.Lamps; }

    /// <summary>What the deck shows: a lesson while one is open, the background music while that mode is on, otherwise the set. The warmup music only while there is no set.</summary>
    private (string Id, MixScore Score, byte[] Lamps, ITransport Transport)? OnDeck() =>
        _learning is { } l ? (l.Id, l.Lesson.Score, l.Lamps, l.Transport) :
        _break is { } b && !(b.Calm && _mix is not null) ? (b.Now.Id, b.Now.Score, b.Now.Lamps, b.Transport)
        : _mix is not null && _transport is not null ? (_mix.Id, _mix.Score, _mix.Lamps, _transport) : null;

    /// <summary>What was used since the start. No part of the program calls Claude or another paid service.</summary>
    private static object Used() => new
    {
        tokens = 0,
        songs = Usage.Streamed.Songs,
        megabytes = Usage.Streamed.Bytes / 1e6,
        models = Usage.Used().Select(u => new { name = u.Model.Name, purpose = u.Model.Purpose, licence = u.Model.Licence, runs = u.Runs, seconds = u.Seconds })
    };

    // ---- playing

    public void Play()
    {
        bool ended, first = false;
        lock (_gate) ended = EndSharedSample();
        if (Current() is not null) EndCalm(quick: true); // the person has chosen what to hear
        lock (_gate)
        {
            if (_learning is { } l) PlayLesson(l);
            else
            {
                first = !_played && _mix is not null;
                _played |= first;
                OnDeck()?.Transport.Play();
            }
        }
        if (ended || first) Changed?.Invoke(); // the warmup is over, so its button changes
    }

    public void Pause() { lock (_gate) { OnDeck()?.Transport.Pause(); if (_break is null or { Calm: false } || _mix is null) _tail?.Pause(); } }
    public void Seek(double beat) { lock (_gate) if (_learning is { } l) SeekLesson(l, Math.Clamp(beat, 0, l.Lesson.Score.Beats)); else if (OnDeck() is var (_, score, _, transport)) transport.Seek(score.SecondsAt(Math.Clamp(beat, 0, score.Beats))); }

    // ---- jobs

    public bool Make(string[] genres, int songs, string energy, bool wordplay, bool liked) => Start("Making a set", async maker =>
    {
        Wishes wishes;
        lock (_gate)
        {
            wishes = _wishes = Checked(_wishes with { Genres = genres, Songs = songs, Energy = energy, Wordplay = wordplay, Liked = liked });
            WriteFile(WishesFile, _wishes);
        }
        var pool = await maker.FindPool(wishes.Genres, wishes.Songs, shuffle: true, wishes.Wordplay, LikedSongs(wishes));
        Name("Finding the best order");
        maker.Stop.ThrowIfCancellationRequested();
        if (pool.Count < 2 || SetBuilder.Arrange(pool, Math.Min(wishes.Songs, pool.Count), wishes.Energy, liked: Likes()) is not { } set)
            throw new InvalidOperationException("Not enough songs that fit together were found. Try again, or choose more genres.");
        await Finish(maker, set.Sides, wishes.Energy, []);
    }, calm: true);

    public bool OpenLast()
    {
        SavedSet? last;
        lock (_gate) last = _last;
        return last is not null && Open("Opening your last set", last);
    }

    /// <summary>Opens a set that was saved under a name.</summary>
    public bool OpenSaved(string id)
    {
        SavedSet? saved;
        lock (_gate) saved = _saved.Find(s => s.Id == id);
        return saved is not null && Open($"Opening {saved.Name}", saved);
    }

    private bool Open(string job, SavedSet saved) => Start(job, async maker =>
    {
        var sides = await maker.LoadAll(saved.Ids);
        lock (_gate) _wishes = Checked(_wishes with { Energy = saved.Energy });
        if (sides.Count == saved.Ids.Length && PlansOf(saved) is { } plans)
        {
            Name("Listening for drops and choruses");
            sides = await maker.WithSections(sides);
            Publish(maker, new SetBuilder.Set(sides, plans, 0), saved.Energy, saved.Picks, saved.Name);
        }
        else await Finish(maker, sides, saved.Energy, saved.Picks); // a song or a technique is gone, so it is planned again
    }, calm: true);

    /// <summary>The transitions as they were, or null when this version of the program cannot play them any more.</summary>
    private static List<Plan>? PlansOf(SavedSet saved)
    {
        try
        {
            if (saved.Plans?.Deserialize<List<Plan>>(Whole) is not { } plans || plans.Count != saved.Ids.Length - 1) return null;
            foreach (var plan in plans) TechniqueLibrary.Get(plan.Trick);
            return plans;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException) { Log(e); return null; }
    }

    /// <summary>Keeps the set on the table under a name. The same name replaces the older set.</summary>
    public bool Save(string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > 80) return false;
        lock (_gate)
        {
            if (_mix is null) return false;
            var same = _saved.Find(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            var set = Recipe(_mix, _picks) with { Id = same?.Id ?? Guid.NewGuid().ToString("N"), Name = name, Saved = DateTimeOffset.Now };
            if (!WriteFile(SetFile(set.Id!), set)) _problem = $"The set could not be saved in {SetsFolder}.";
            else
            {
                if (same is not null) _saved.Remove(same);
                _saved.Insert(0, set);
                _savedAs = name;
            }
        }
        Changed?.Invoke();
        return true;
    }

    public bool DeleteSaved(string id)
    {
        lock (_gate)
        {
            if (_saved.Find(s => s.Id == id) is not { } set) return false;
            try { File.Delete(SetFile(set.Id!)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log(e); return false; }
            _saved.Remove(set);
            if (_savedAs == set.Name) _savedAs = null;
        }
        Changed?.Invoke();
        return true;
    }

    private static string SetFile(string id) => Path.Combine(SetsFolder, $"{id}.json");

    private SavedSet Recipe(Mix mix, Dictionary<string, string> picks) => new([.. mix.Set.Sides.Select(s => s.Track.Id)], [.. mix.Set.Sides.Select(s => s.Track.ToString())], _wishes.Energy, picks,
        Seconds: mix.Score.SecondsAt(mix.Score.Beats), Plans: JsonSerializer.SerializeToElement(mix.Set.Plans, Whole));

    // The id is used as a file name, so only the ones that this program made are good.
    private static bool Complete(SavedSet? s) => s is { Ids.Length: > 1, Names: not null, Energy: not null, Picks: not null } && s.Ids.All(i => i is not null) && (s.Id is null || Guid.TryParseExact(s.Id, "N", out _));

    /// <summary>Plays the songs of the set in a new order. A song that is not in the list leaves the set.</summary>
    public bool Reorder(string[] ids)
    {
        if (Current() is not { } mix) return false;
        var sides = ids.Distinct().Select(id => mix.Set.Sides.FirstOrDefault(s => s.Track.Id == id)).OfType<Side>().ToList();
        if (sides.Count < 2 || sides.SequenceEqual(mix.Set.Sides)) return false;
        return Start("Planning the new order", maker => Finish(maker, sides, Energy(), Picks()));
    }

    public bool BestOrder()
    {
        if (Current() is not { } mix) return false;
        return Start("Finding the best order", async maker =>
        {
            if (SetBuilder.Arrange(mix.Set.Sides, mix.Set.Sides.Count, Energy(), liked: Likes()) is not { } set) throw new InvalidOperationException("No order works for all of these songs.");
            await Finish(maker, set.Sides, Energy(), Picks());
        });
    }

    /// <summary>Puts one more song into the set. Everything up to the place where the set is now stays exactly as it was.</summary>
    /// <param name="next">True for the first place that is still open, false for the end of the set.</param>
    public bool Add(string id, bool next)
    {
        if (Current() is not { } mix || mix.Set.Sides.Any(s => s.Track.Id == id)) return false;
        return Start("Adding a song", async maker =>
        {
            var side = await maker.LoadForSet(await _audius.GetTrack(id, maker.Stop))
                ?? throw new InvalidOperationException("This song has no steady beat, so it cannot be mixed well. The set stays as it was.");
            Name("Listening for drops and choruses");
            var set = mix.Set with { Sides = await maker.WithSections([.. mix.Set.Sides]) };
            side = (await maker.WithSections([side]))[0];
            Name("Planning the transitions");
            Publish(maker, (next ? WithNext(mix, set, side) : SetBuilder.Finish(set, [side], Energy(), liked: Likes())) ?? throw new InvalidOperationException("This song does not fit there. The set stays as it was."), Energy(), Picks(), null);
        });
    }

    /// <summary>The set with one more song at the first place that nobody has heard yet.</summary>
    private SetBuilder.Set? WithNext(Mix mix, SetBuilder.Set set, Side side)
    {
        double here, openFrom; // a set that plays goes on while the change is made
        lock (_gate)
        {
            var seconds = _break is { Calm: false } b ? b.ReturnTo : _transport?.Seconds ?? 0;
            here = mix.Score.BeatAt(seconds);
            openFrom = mix.Score.BeatAt(seconds + (_break is null && _transport?.Playing == true ? 45 : 5));
        }
        var picks = Picks();
        for (var after = 0; after < set.Plans.Count; after++)
        {
            if (mix.Score.Transitions[after].Enter <= here) continue;
            List<Side> rest = [side, .. set.Sides.Skip(after + 1)], order = [.. set.Sides.Take(after + 1), .. rest];
            if (SetBuilder.Finish(new([.. set.Sides.Take(after + 1)], [.. set.Plans.Take(after)], 0), rest, Energy(), place => picks.GetValueOrDefault(Joint(order[place], order[place + 1])), Likes()) is { } longer
                && SetBuilder.Score(longer).Transitions[after].Enter >= openFrom) return longer;
        }
        return SetBuilder.Finish(set, [side], Energy(), liked: Likes());
    }

    /// <summary>Changes the moment of the party. The songs keep their order and the transitions follow the new moment.</summary>
    public bool SetEnergy(string energy)
    {
        if (!PartyEnergy.Modes.Contains(energy) || Current() is not { } mix) return false;
        return Start("Planning for another moment", async maker =>
        {
            await Finish(maker, mix.Set.Sides, energy, Picks());
            lock (_gate) WriteFile(WishesFile, _wishes);
        });
    }

    /// <summary>Prepares up to three versions of one transition for the headphones.</summary>
    public bool Offer(int place)
    {
        if (Current() is not { } mix || place < 0 || place >= mix.Set.Plans.Count) return false;
        CloseAudition();
        return Start("Preparing versions", maker =>
        {
            var set = mix.Set;
            var versions = Preflight.Offer([.. set.Sides.Take(place + 1)], [.. set.Plans.Take(place)], set.Sides, Energy());
            if (versions.Count == 0) throw new InvalidOperationException("There is no other way between these two songs.");
            var (one, two) = (set.Sides[place], set.Sides[place + 1]);
            var ready = versions.AsParallel().AsOrdered().WithCancellation(maker.Stop).Select(v =>
            {
                var score = Planner.Score(v.Plan, one, two);
                try { return (Version: v, Sound: (float[]?)Preflight.Excerpt((score, DeckMixer.Render(score, SetMaker.PairSources(v.Plan, one, two)).Stereo))); }
                catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
                {
                    // Only a voice alone needs a download. Without it the other versions can still be heard.
                    Log(e);
                    return (Version: v, Sound: null);
                }
            }).Where(r => r.Sound is not null).ToList();
            if (ready.Count == 0) throw new InvalidOperationException("The voice model could not be downloaded. Check the internet connection and try again.");
            versions = [.. ready.Select(r => r.Version)];
            List<float[]> sounds = [.. ready.Select(r => r.Sound!)];
            lock (_gate) _audition = new(place, versions, sounds, new double[versions.Count]);
            return Task.CompletedTask;
        });
    }

    /// <summary>Uses a version that Offer prepared. The transitions after it are planned again.</summary>
    public bool Take(int version)
    {
        Audition? audition;
        Mix? mix;
        lock (_gate)
        {
            StopHearing();
            (audition, mix) = (_audition, _mix);
        }
        if (audition is null || mix is null || version < 0 || version >= audition.Versions.Count) return false;
        return Start("Putting this version into the set", async maker =>
        {
            var (place, set, plan) = (audition.Place, mix.Set, audition.Versions[version].Plan);
            var picks = Picks();
            picks[Joint(set.Sides[place], set.Sides[place + 1])] = plan.Trick;
            var begun = new SetBuilder.Set([.. set.Sides.Take(place + 2)], [.. set.Plans.Take(place), plan], 0);
            await Finish(maker, begun, [.. set.Sides.Skip(place + 2)], Energy(), picks);
            Preflight.Remember(ChoicesFile, set.Sides[place], set.Sides[place + 1], audition.Versions, version, audition.Heard);
            if (audition.Heard[version] >= Preflight.Enough) TechniqueLibrary.Trust(plan.Trick);
        });
    }

    /// <summary>Gives a transition that a person chose back to the program.</summary>
    public bool Release(int place)
    {
        if (Current() is not { } mix || place < 0 || place >= mix.Set.Plans.Count) return false;
        var picks = Picks();
        var joint = Joint(mix.Set.Sides[place], mix.Set.Sides[place + 1]);
        return picks.Remove(joint) && Start("Choosing the transition", maker => Finish(maker, mix.Set.Sides, Energy(), picks, joint));
    }

    /// <summary>Stops the running job. A model that is reading a song finishes that song first, which can take some seconds.</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            if (_stop is null) return;
            _stop.Cancel();
            _job = "Stopping after this step";
        }
        Changed?.Invoke();
    }

    public void Dismiss() { lock (_gate) _problem = null; Changed?.Invoke(); }

    /// <summary>Songs on Audius with these words in the title or artist.</summary>
    public async Task<object> Search(string words) => (await _audius.Find(words)).Select(t => new { id = t.Id, title = t.Title, artist = t.User.Name, genre = t.Genre, bpm = t.Bpm, seconds = t.Duration });

    /// <param name="calm">Play the warmup music meanwhile, unless a set plays.</param>
    private bool Start(string name, Func<SetMaker, Task> job, bool calm = false)
    {
        lock (_gate)
        {
            if (_job is not null || _closed) return false;
            (_job, _problem, _stop) = (name, null, new CancellationTokenSource());
            if (calm && _transport?.Playing != true) _played = false; // another set comes, and until it plays it is warmup time
            _notes.Clear();
            var stop = _stop;
            _work = Task.Run(async () =>
            {
                string? problem = null;
                try { await job(new SetMaker(_audius, _models.Value, Note) { Stop = stop.Token }); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { problem = Trouble(e); Log(e); }
                catch (Exception e) { problem = e.GetBaseException() is InvalidOperationException known ? known.Message : $"Something went wrong, and the set stays as it was. {ErrorFile} has the details."; Log(e); }
                lock (_gate) (_job, _problem, _stop) = (null, problem, null);
                stop.Dispose();
                Changed?.Invoke();
                if (Current() is not null) PrepareBreak(); // so that it can start at any moment
            });
        }
        if (calm) StartCalm();
        Changed?.Invoke();
        return true;
    }

    private void Name(string job)
    {
        lock (_gate)
        {
            _stop?.Token.ThrowIfCancellationRequested();
            _job = job;
        }
        Changed?.Invoke();
    }
    private void Note(string line) { lock (_gate) if (_notes.LastOrDefault() != line.Trim()) _notes.Add(line.Trim()); Changed?.Invoke(); }

    private Task Finish(SetMaker maker, IReadOnlyList<Side> sides, string energy, Dictionary<string, string> picks, string? open = null)
    {
        if (sides.Count < 2) throw new InvalidOperationException("A set needs at least two songs that can be played.");
        return Finish(maker, new([sides[0]], [], 0), [.. sides.Skip(1)], energy, picks, open);
    }

    /// <summary>Plans what is still open, makes the sound and puts the new mix on the deck.</summary>
    /// <param name="open">The two songs where the program decides alone this time, even when a person liked a transition there.</param>
    private async Task Finish(SetMaker maker, SetBuilder.Set begun, List<Side> rest, string energy, Dictionary<string, string> picks, string? open = null)
    {
        Name("Listening for drops and choruses");
        var sides = await maker.WithSections([.. begun.Sides, .. rest]);
        Name("Planning the transitions");
        begun = begun with { Sides = sides[..begun.Sides.Count] };
        rest = sides[begun.Sides.Count..];
        var set = SetBuilder.Finish(begun, rest, energy, place => picks.GetValueOrDefault(Joint(sides[place], sides[place + 1])), Likes(open))
            ?? throw new InvalidOperationException("These songs cannot follow each other in this order. The set stays as it was.");
        Publish(maker, set, energy, picks, null);
    }

    /// <summary>Makes the sound of a set and puts it on the deck.</summary>
    private void Publish(SetMaker maker, SetBuilder.Set set, string energy, Dictionary<string, string> picks, string? savedAs)
    {
        Name("Mixing");
        var sources = SetMaker.Sources(set);
        var score = TrimKnob.Show(SetBuilder.Score(set), sources);
        var sound = DeckMixer.Render(score, sources);
        maker.Stop.ThrowIfCancellationRequested();
        foreach (var side in set.Sides)
            if (!_energies.ContainsKey(side.Track.Id))
            {
                var energyOfSong = 100 * SongEnergy.Read(side).Total;
                lock (_gate) _energies[side.Track.Id] = energyOfSong;
            }
        lock (_gate)
        {
            if (_closed) return;
            EndSharedSample();
            // During the background music the set waits somewhere, and it has to wait at the same place of the new mix.
            var (start, playing) = _mix is not null && _transport is not null ? (SamePlace(_mix.Score, score, _mix.Score.BeatAt(_break is { Calm: false } b ? b.ReturnTo : _transport.Seconds)), _break is null && _transport.Playing) : (0, false);
            StopHearing();
            _audition = null;
            _mix = new Mix(Guid.NewGuid().ToString("N"), set, score, sound.Stereo, sound.Lamps, sound.Gain);
            _picks = picks;
            Open(score.SecondsAt(start), playing);
            if (_break is not null) _break = _break with { ReturnTo = score.SecondsAt(start) };
            _wishes = _wishes with { Energy = energy };
            _savedAs = savedAs;
            _last = Recipe(_mix, picks);
            WriteFile(LastSetFile, _last);
        }
    }

    /// <summary>The beat of the new mix where the song that plays now is at the same place, or 0 when it is not there any more.</summary>
    public static double SamePlace(MixScore old, MixScore next, double beat)
    {
        var playing = old.Tracks.Where(t => beat >= t.FromBeat && beat < t.ToBeat).OrderBy(t => t.FromBeat).ToList();
        foreach (var t in playing)
        {
            if (next.Tracks.FirstOrDefault(n => n.AudiusId == t.AudiusId) is not { } same) continue;
            var there = same.FromBeat + (t.SourceSeconds(beat) - same.StartSeconds) * same.Bpm / 60 / same.BeatsPerBeat;
            if (there < same.FromBeat) return same.FromBeat;
            // The song now leaves before this place, so go on where it hands over to the next one.
            return there < same.ToBeat ? there : Math.Max(same.FromBeat, next.Tracks.SkipWhile(n => n != same).Skip(1).Select(n => n.FromBeat - 16).FirstOrDefault(same.FromBeat));
        }
        return 0;
    }

    // ---- outputs

    public bool SetOutputs(string? speakers, string? headphones)
    {
        lock (_gate)
        {
            StopHearing();
            EndSample();
            _booth?.Dispose();
            _booth = null;
            var moved = speakers != _wishes.Speakers;
            _wishes = _wishes with { Speakers = speakers, Headphones = headphones };
            WriteFile(WishesFile, _wishes);
            if (moved && _transport is not null) Open(_transport.Seconds, _transport.Playing);
            if (moved && _break is not null) MoveBreak();
            if (moved && _learning is { } l)
            {
                var (beat, playing) = (l.Beat, l.Transport.Playing);
                OpenLesson(l, l.Sounds[l.Speed], l.Speed, beat);
                if (playing) l.Transport.Play();
            }
        }
        Changed?.Invoke();
        return true;
    }

    public void FindOutputs()
    {
        List<string> found = [];
        string? usual = null;
        if (!_silent)
            try
            {
                using var engine = new MiniAudioEngine();
                engine.UpdateAudioDevicesInfo();
                found = [.. engine.PlaybackDevices.Select(d => d.Name)];
                usual = engine.PlaybackDevices.Where(d => d.IsDefault).Select(d => d.Name).FirstOrDefault();
            }
            catch (Exception e) { Log(e); } // the window then only offers the usual output
        bool changed;
        lock (_gate) (changed, _outputs, _usualOutput) = (!found.SequenceEqual(_outputs), found, usual);
        if (changed) Changed?.Invoke();
    }

    private int? Output(string? name) => name is not null && _outputs.IndexOf(name) is var i and >= 0 ? i : null;

    private void Open(double seconds, bool playing)
    {
        _transport?.Dispose();
        _transport = Player(_mix!.Stereo);
        _transport.Seek(seconds);
        if (playing) _transport.Play();
    }

    /// <summary>Moves the volume sliders. Null leaves one as it is.</summary>
    public void SetVolume(double? all, double? calm)
    {
        lock (_gate)
        {
            _wishes = Checked(_wishes with { Volume = all ?? _wishes.Volume, CalmVolume = calm ?? _wishes.CalmVolume });
            WriteFile(WishesFile, _wishes);
            foreach (var loud in new[] { _transport, _learning?.Player }.OfType<Fader>()) loud.Slider = _wishes.Volume;
            foreach (var quiet in new[] { _break?.Transport, _tail }.OfType<Fader>()) quiet.Slider = CalmSlider;
            if (_sample?.Player is { } sample && SameOutput()) sample.Slider = _wishes.Volume;
        }
        Changed?.Invoke();
    }

    private double CalmSlider => _wishes.Volume * _wishes.CalmVolume;

    /// <param name="calm">This is the warmup music or the background, which has its own slider.</param>
    private Fader Player(float[] stereo, bool calm = false) => new(Speakers(stereo), calm ? CalmSlider : _wishes.Volume);

    private ITransport Speakers(float[] stereo)
    {
        try { return _silent ? new SilentTransport(Length(stereo)) : new AudioTransport(stereo, Output(_wishes.Speakers)); }
        catch (Exception e)
        {
            Log(e);
            _problem = $"The sound output does not work, so the mix runs without sound. {e.Message}";
            return new SilentTransport(Length(stereo));
        }
    }

    // ---- previews in the headphones

    public void Hear(int version)
    {
        lock (_gate)
        {
            StopHearing();
            EndSample();
            if (_audition is null || version < 0 || version >= _audition.Sounds.Count) return;
            if (!_silent)
                try
                {
                    // Two mixes in one output would only be noise.
                    if (SameOutput()) {
                        OnDeck()?.Transport.Pause();
                        if (_break is { Calm: true, Transport.Playing: true } calm) { calm.Transport.Pause(); _calmHushed = true; }
                    }
                    _booth ??= new Preflight.Booth(Output(_wishes.Headphones));
                    var level = (float)(SameOutput() ? Fader.Gain(_wishes.Volume) : 1); // headphones have their own volume
                    _booth.Play([.. _audition.Sounds[version].Select(x => x * level)]);
                }
                catch (Exception e)
                {
                    Log(e);
                    _problem = $"The headphones do not work. {e.Message}";
                    Changed?.Invoke();
                    return;
                }
            (_hearing, _hearingSince) = (version, DateTime.UtcNow);
        }
        Changed?.Invoke();
    }

    public void Hush() { lock (_gate) StopHearing(); Changed?.Invoke(); }

    public void CloseAudition() { lock (_gate) { StopHearing(); _audition = null; } Changed?.Invoke(); }

    private int? Hearing() => _hearing is { } n && _audition is not null && (DateTime.UtcNow - _hearingSince).TotalSeconds < Length(_audition.Sounds[n]) ? n : null;

    private void StopHearing()
    {
        if (_hearing is { } n && _audition is not null) _audition.Heard[n] += Math.Min((DateTime.UtcNow - _hearingSince).TotalSeconds, Length(_audition.Sounds[n]));
        _hearing = null;
        _booth?.Stop();
        if (_calmHushed && _break is { Calm: true } calm) calm.Transport.Play();
        _calmHushed = false;
    }

    // ---- small things

    private Mix? Current() { lock (_gate) return _mix; }
    private string Energy() { lock (_gate) return _wishes.Energy; }
    private Dictionary<string, string> Picks() { lock (_gate) return new(_picks); }
    private static string Joint(Side one, Side two) => $"{one.Track.Id}>{two.Track.Id}";
    private static double Length(float[] stereo) => stereo.Length / 2.0 / DeckMixer.SampleRate;

    private static Wishes Checked(Wishes w) => w with
    {
        Genres = w.Genres.Where(Genres.Contains).Distinct().ToArray() is { Length: > 0 } known ? known : SetMaker.UsualGenres,
        Songs = Math.Clamp(w.Songs, 2, 12),
        Volume = Math.Clamp(w.Volume, 0, 1),
        CalmVolume = Math.Clamp(w.CalmVolume, 0, 1),
        Energy = PartyEnergy.Modes.Contains(w.Energy) ? w.Energy : "party"
    };

    /// <summary>What a person should know about a download that did not work.</summary>
    private static string Trouble(Exception e) => e is AudiusException known ? known.Message : "A download did not work. Check the internet connection and try again.";

    private static readonly object LogGate = new();

    /// <summary>An app that was opened from the Finder has no terminal, so its errors go to a file too.</summary>
    private static void Log(Exception problem)
    {
        Console.Error.WriteLine(problem);
        try
        {
            lock (LogGate)
            {
                if (File.Exists(ErrorFile) && new FileInfo(ErrorFile).Length > 1_000_000) File.Delete(ErrorFile);
                File.AppendAllText(ErrorFile, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} {problem}\n\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine(e); }
    }

    private static T? ReadFile<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Web) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; } // start fresh
    }

    private static bool WriteFile<T>(string path, T value)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(value, Web)); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log(e); return false; } // only forgotten after a restart
    }

    public void Dispose()
    {
        Task work;
        lock (_gate) { _closed = true; _stop?.Cancel(); _quit.Cancel(); work = Task.WhenAll(_work, _breakWork); StopHearing(); EndSample(); CloseLesson(); _booth?.Dispose(); _transport?.Dispose(); _transport = null; _break?.Transport.Dispose(); _break = null; _tail?.Dispose(); _tail = null; }
        // Let a running model finish its step, but do not keep the closed window waiting for long.
        if (!work.Wait(TimeSpan.FromSeconds(3))) return;
        if (_models.IsValueCreated) _models.Value.Dispose();
        _audius.Dispose();
        _breakAudius.Dispose();
    }
}
