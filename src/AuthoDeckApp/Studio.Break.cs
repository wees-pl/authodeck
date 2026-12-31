using System.Text.Json;
using AuthoDeck;

namespace AuthoDeck.App;

/// <summary>
/// Background mode, for the time when the DJ takes a break. The set stops and calm music mixes itself, chapter after chapter,
/// until somebody ends the mode. Then the set goes on from the place where it stopped.
/// </summary>
public sealed partial class Studio
{
    private static readonly string[] CalmGenres = ["Lo-Fi", "Downtempo", "Deep House", "Jazz"];
    private static string CalmFile => Path.Combine(Folder, "calm-set.json");
    private const int ChapterSongs = 5;
    private const double Lighter = 0.6;      // the music before a set is quieter than the background of a break
    private const double FadeSeconds = 2.5, OverlapSeconds = 4; // the last song of a chapter fades out by itself, and the next chapter comes in under it

    /// <summary>A few minutes of background music, ready to play.</summary>
    private sealed record Chapter(string Id, MixScore Score, float[] Stereo, byte[] Lamps);

    /// <param name="ReturnTo">Where the set waits, in seconds of its mix.</param>
    /// <param name="Resume">Did the set play when the break began?</param>
    /// <param name="Calm">It began by itself, because no set plays.</param>
    private sealed record Break(Chapter Now, Fader Transport, double ReturnTo, bool Resume, bool Calm)
    {
        public double Level => Calm ? Lighter : 1;
    }

    private readonly AudiusClient _breakAudius = new(countPlays: false); // most of this music is loaded ahead and may never play
    private readonly CancellationTokenSource _quit = new();
    private Break? _break;
    private Chapter? _next;
    private (Chapter Chapter, double Seconds)? _kept; // music that was stopped, to go on from there next time
    private bool _breakWanted, _calmWanted, _preparing; // the warmup music starts by itself, the break by its button
    private bool _calmTried;                            // the songs of the last time were already used
    private bool _played;                               // the set on the table was started, so the warmup is over
    private int _failures;                              // how often in a row the music could not be loaded
    private string? _breakNote;
    private Task _breakWork = Task.CompletedTask;
    private Fader? _tail; // the end of the chapter before
    private int _fade; // a new fade ends the older one

    private object DescribeBreak() => new
    {
        on = _break is not null,
        calm = _break?.Calm ?? (_breakWanted ? _calmWanted : !_played),
        wanted = _breakWanted && _break is null,
        ready = _next is not null,
        note = _breakNote,
        waitsAt = _break is { } b && _mix is not null ? b.ReturnTo : (double?)null,
        waitsAtBeat = _break is { } x && _mix is not null ? _mix.Score.BeatAt(x.ReturnTo) : (double?)null
    };

    /// <summary>Starts the background music, or as soon as it is ready. Until then the set keeps playing.</summary>
    public void StartBreak()
    {
        lock (_gate)
        {
            if (_break is not null || _closed) return;
            CloseLesson(); // a break is for everything
            (_breakWanted, _calmWanted) = (true, false);
            if (_kept is not null || _next is not null) Enter();
        }
        PrepareBreak();
        Changed?.Invoke();
    }

    /// <summary>Warmup music from the start of the app and while a set is being made. It goes on until a person plays a set.</summary>
    public void StartCalm()
    {
        lock (_gate)
        {
            if (!_wishes.Calm || _breakWanted || _break is not null || _closed || _transport?.Playing == true || _learning is not null) return;
            (_breakWanted, _calmWanted) = (true, true);
            if (_kept is not null || _next is not null) Enter();
        }
        PrepareBreak();
        Changed?.Invoke();
    }

    /// <summary>Ends the warmup music, but not a break that a person started.</summary>
    /// <param name="quick">The set begins at the same moment.</param>
    private void EndCalm(bool quick = false)
    {
        bool calm;
        lock (_gate) calm = _calmWanted;
        if (calm) EndBreak(quick);
    }

    /// <summary>Turns the warmup music on or off, also for the next time the app opens.</summary>
    public void SetCalm(bool on)
    {
        lock (_gate)
        {
            _wishes = _wishes with { Calm = on };
            WriteFile(WishesFile, _wishes);
        }
        if (!on) EndCalm();
        else if (!_played) StartCalm();
        Changed?.Invoke();
    }

    public void EndBreak() => EndBreak(false);

    private void EndBreak(bool quick)
    {
        lock (_gate)
        {
            (_breakWanted, _calmWanted) = (false, false);
            if (_break is not { } ended) { Changed?.Invoke(); return; }
            _break = null;
            if (ended.Transport.Seconds < Length(ended.Now.Stereo) - 3 * OverlapSeconds) _kept = (ended.Now, ended.Transport.Seconds);
            // Behind the warmup music nothing waits: the set is on the deck already, and a person may have moved it.
            if (_transport is not null && !ended.Calm)
            {
                _transport.Pause();
                _transport.Seek(ended.ReturnTo);
                _transport.Volume = ended.Resume ? 0 : 1;
                if (ended.Resume) _transport.Play();
            }
            _ = Fade(ended.Transport, ended.Resume ? _transport : null, ended.Transport.Dispose, quick ? 0.8 : FadeSeconds);
        }
        Changed?.Invoke();
    }

    /// <summary>Loads and mixes the next chapter ahead, without disturbing anything else.</summary>
    private void PrepareBreak()
    {
        lock (_gate)
        {
            if (_closed || _preparing || _next is not null) return;
            _preparing = true;
            _breakWork = Task.Run(async () =>
            {
                string? problem = null;
                var later = TimeSpan.Zero;
                try
                {
                    var chapter = await LastChapter() ?? await NewChapter();
                    lock (_gate)
                    {
                        if (_closed) return;
                        _failures = 0;
                        _next = chapter;
                        if (_breakWanted && _break is null) Enter();
                    }
                }
                catch (OperationCanceledException) when (_quit.IsCancellationRequested) { }
                catch (Exception e)
                {
                    Log(e);
                    if (e is HttpRequestException) later = TimeSpan.FromSeconds(Math.Min(300, 30 << Math.Min(_failures++, 4)));
                    problem = e is HttpRequestException or TaskCanceledException ? Trouble(e) : "The background music could not be mixed. Press Background to try other songs.";
                }
                finally
                {
                    lock (_gate)
                    {
                        (_preparing, _breakNote) = (false, null);
                        // Nobody waits for music that is only prepared ahead, so its failure is not worth a message.
                        // The warmup tries again by itself, because nobody has to do anything for it.
                        if (later > TimeSpan.Zero && _calmWanted && _break is null) (_breakNote, _) = ("Audius does not answer right now. The warmup tries again by itself.", TryLater(later));
                        else if (problem is not null && _breakWanted && _break is null) (_problem, _breakWanted, _calmWanted) = (_calmWanted ? _problem : problem, false, false);
                    }
                    Changed?.Invoke();
                }
            });
        }
    }

    private async Task TryLater(TimeSpan wait)
    {
        try { await Task.Delay(wait, _quit.Token); }
        catch (OperationCanceledException) { return; }
        lock (_gate) if (!_calmWanted || _break is not null) return;
        PrepareBreak();
    }

    /// <summary>Long blends, and an echo where the tempos are too far apart. No loops, scratches or drops, and nothing that needs a voice alone.</summary>
    private static bool Calm(string trick) => trick == "echo-out" || TechniqueLibrary.Get(trick).Style == "blend";

    /// <summary>Finds calm songs and mixes them. When some songs cause trouble, other ones get a chance.</summary>
    private async Task<Chapter> NewChapter()
    {
        for (var attempt = 1; ; attempt++)
            try { return await MixChapter(); }
            catch (Exception e) when (attempt < 3 && e is not (HttpRequestException or OperationCanceledException)) { Log(e); }
    }

    private async Task<Chapter> MixChapter()
    {
        var maker = new SetMaker(_breakAudius, _models.Value, line => { lock (_gate) _breakNote = line.Trim(); Changed?.Invoke(); GiveWay(); }) { Stop = _quit.Token };
        var pool = await maker.FindPool(CalmGenres, ChapterSongs, shuffle: true, wordplay: false);
        if (pool.Count < 2 || SetBuilder.Arrange(pool, Math.Min(ChapterSongs, pool.Count), "warm-up", Calm) is not { } set)
            throw new InvalidOperationException("Not enough calm songs were found for the background.");
        GiveWay();
        WriteFile(CalmFile, new SavedSet([.. set.Sides.Select(s => s.Track.Id)], [.. set.Sides.Select(s => s.Track.ToString())], "warm-up", [], Plans: JsonSerializer.SerializeToElement(set.Plans, Whole)));
        return MixChapter(set);
    }

    /// <summary>The newest songs of the last time. They are known already, so the music starts much sooner.</summary>
    private async Task<Chapter?> LastChapter()
    {
        if (_calmTried) return null;
        _calmTried = true;
        if (ReadFile<SavedSet>(CalmFile) is not { } last || !Complete(last) || PlansOf(last) is not { } plans) return null;
        try
        {
            var sides = await new SetMaker(_breakAudius, _models.Value) { Stop = _quit.Token }.LoadAll(last.Ids);
            return sides.Count == last.Ids.Length ? MixChapter(new SetBuilder.Set(sides, plans, 0)) : null;
        }
        catch (HttpRequestException) { _calmTried = false; throw; } // new songs would not come either, so the known ones get another chance
        catch (Exception e) when (!_quit.IsCancellationRequested) { Log(e); return null; } // then new songs are found
    }

    private Chapter MixChapter(SetBuilder.Set set)
    {
        _quit.Token.ThrowIfCancellationRequested();
        var sources = SetMaker.Sources(set);
        var score = TrimKnob.Show(SetBuilder.Score(set), sources);
        var sound = DeckMixer.Render(score, sources);
        return new(Guid.NewGuid().ToString("N"), score, sound.Stereo, sound.Lamps);
    }

    /// <summary>Music that is only prepared ahead lets the job that a person started go first.</summary>
    private void GiveWay()
    {
        while (!_quit.IsCancellationRequested)
        {
            lock (_gate) if (_job is null || _breakWanted && _break is null) return;
            Thread.Sleep(200);
        }
    }

    /// <summary>The set fades out and the prepared chapter fades in.</summary>
    private void Enter()
    {
        EndSharedSample();
        // The page of the deck reads the moves again only for a new id.
        var (chapter, from) = _kept is var (kept, seconds) ? (kept with { Id = Guid.NewGuid().ToString("N") }, seconds) : (_next!, 0);
        if (_kept is null) _next = null;
        _kept = null;
        var set = _calmWanted ? null : _transport; // the warmup music only begins where no set plays
        var waits = set?.Seconds ?? 0;
        var transport = Player(chapter.Stereo, calm: true);
        transport.Volume = 0;
        transport.Seek(from);
        transport.Play();
        _break = new(chapter, transport, waits, set?.Playing ?? false, _calmWanted);
        _ = Fade(set, transport, () => { if (_break is not null && set is not null && ReferenceEquals(set, _transport)) { set.Pause(); set.Seek(waits); } });
        _ = Watch(transport);
    }

    /// <summary>Keeps the music going: at the end of a chapter comes the next one, or the same one again when there is none yet.</summary>
    private async Task Watch(Fader first)
    {
        var prepared = false;
        var mine = first;
        while (true)
        {
            await Task.Delay(200);
            lock (_gate)
            {
                if (_closed || _break is not { } now || !ReferenceEquals(now.Transport, mine)) return; // another music has its own watch
                if (now.Transport.Seconds >= Length(now.Now.Stereo) - OverlapSeconds)
                {
                    var next = _next ?? now.Now with { Id = Guid.NewGuid().ToString("N") };
                    _next = null;
                    mine = Player(next.Stereo, calm: true);
                    mine.Volume = 0;
                    mine.Play();
                    var tail = _tail = now.Transport;
                    _break = now with { Now = next, Transport = mine };
                    _ = Fade(null, mine, () => { tail.Dispose(); if (ReferenceEquals(tail, _tail)) _tail = null; }, OverlapSeconds);
                    prepared = false;
                    Changed?.Invoke();
                }
                if (prepared || _preparing) continue;
                prepared = true; // one try for each chapter, also when it fails
            }
            PrepareBreak();
        }
    }

    /// <summary>Moves the background music to other speakers.</summary>
    private void MoveBreak()
    {
        var (seconds, playing) = (_break!.Transport.Seconds, _break.Transport.Playing);
        _break.Transport.Dispose();
        var transport = Player(_break.Now.Stereo, calm: true);
        transport.Seek(seconds);
        if (playing) transport.Play();
        transport.Volume = _break.Level;
        _break = _break with { Transport = transport };
        _ = Watch(transport);
    }

    /// <summary>Fades one player out and another one in. After that, or when a newer fade begins, it runs the last step.</summary>
    private async Task Fade(ITransport? from, ITransport? to, Action last, double seconds = FadeSeconds)
    {
        const int steps = 50;
        int turn;
        double begin, end; // the music before a set never gets as loud as a set
        lock (_gate) (turn, begin, end) = (++_fade, from?.Volume ?? 0, to is not null && ReferenceEquals(to, _break?.Transport) ? _break!.Level : 1);
        for (var i = 1; i <= steps; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds / steps));
            lock (_gate)
            {
                if (_closed || turn != _fade) break;
                // One of them may have been replaced by a new mix in the meantime.
                if (from is not null && (ReferenceEquals(from, _transport) || _break is null)) from.Volume = begin * (1 - (double)i / steps);
                if (to is not null && (ReferenceEquals(to, _transport) || ReferenceEquals(to, _break?.Transport))) to.Volume = end * i / steps;
            }
        }
        lock (_gate)
        {
            if (_closed) return;
            if (to is not null && turn == _fade && (ReferenceEquals(to, _transport) || ReferenceEquals(to, _break?.Transport))) to.Volume = end;
            last();
            if (from is not null && turn == _fade && ReferenceEquals(from, _transport)) from.Volume = 1;
        }
    }
}
