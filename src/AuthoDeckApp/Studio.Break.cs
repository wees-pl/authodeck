using AuthoDeck;

namespace AuthoDeck.App;

/// <summary>
/// Background mode, for the time when the DJ takes a break. The set stops and calm music mixes itself, chapter after chapter,
/// until somebody ends the mode. Then the set goes on from the place where it stopped.
/// </summary>
public sealed partial class Studio
{
    private static readonly string[] CalmGenres = ["Lo-Fi", "Downtempo", "Deep House", "Jazz"], VoiceMoves = ["voice-over-beat", "new-voice-first"];
    private const int ChapterSongs = 5;
    private const float Quieter = 0.7f;      // 3 dB below a set, so that people can talk
    private const double FadeSeconds = 2.5;

    /// <summary>A few minutes of background music, ready to play.</summary>
    private sealed record Chapter(string Id, MixScore Score, float[] Stereo, byte[] Lamps);

    /// <param name="ReturnTo">Where the set waits, in seconds of its mix.</param>
    /// <param name="Resume">Did the set play when the break began?</param>
    private sealed record Break(Chapter Now, ITransport Transport, double ReturnTo, bool Resume);

    private readonly AudiusClient _breakAudius = new(countPlays: false); // most of this music is loaded ahead and may never play
    private readonly CancellationTokenSource _quit = new();
    private Break? _break;
    private Chapter? _next;
    private bool _breakWanted, _preparing;
    private string? _breakNote;
    private Task _breakWork = Task.CompletedTask;
    private int _fade; // a new fade ends the older one

    private object DescribeBreak() => new
    {
        on = _break is not null,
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
            _breakWanted = true;
            if (_next is not null) Enter();
        }
        PrepareBreak();
        Changed?.Invoke();
    }

    public void EndBreak()
    {
        lock (_gate)
        {
            _breakWanted = false;
            if (_break is not { } ended) { Changed?.Invoke(); return; }
            _break = null;
            if (_transport is not null)
            {
                _transport.Pause();
                _transport.Seek(ended.ReturnTo);
                _transport.Volume = ended.Resume ? 0 : 1;
                if (ended.Resume) _transport.Play();
            }
            _ = Fade(ended.Transport, ended.Resume ? _transport : null, ended.Transport.Dispose);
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
                try
                {
                    var chapter = await NewChapter();
                    lock (_gate)
                    {
                        if (_closed) return;
                        _next = chapter;
                        if (_breakWanted && _break is null) Enter();
                    }
                }
                catch (OperationCanceledException) when (_quit.IsCancellationRequested) { }
                catch (Exception e)
                {
                    Log(e);
                    problem = e is HttpRequestException or TaskCanceledException ? "The background music could not be loaded. Check the internet connection and try again." : "The background music could not be mixed. Press Background to try other songs.";
                }
                finally
                {
                    lock (_gate)
                    {
                        (_preparing, _breakNote) = (false, null);
                        // Nobody waits for music that is only prepared ahead, so its failure is not worth a message.
                        if (problem is not null && _breakWanted && _break is null) (_problem, _breakWanted) = (problem, false);
                    }
                    Changed?.Invoke();
                }
            });
        }
    }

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
        if (pool.Count < 2 || SetBuilder.Arrange(pool, Math.Min(ChapterSongs, pool.Count), "warm-up") is not { } set)
            throw new InvalidOperationException("Not enough calm songs were found for the background.");
        // A voice alone needs minutes of work and a large model, which is too much for music in the background.
        if (set.Plans.Any(p => VoiceMoves.Contains(p.Trick)))
        {
            var found = set;
            SetBuilder.Set? Without(string trick) => SetBuilder.Repeat(found.Sides, [.. found.Plans.Select(p => VoiceMoves.Contains(p.Trick) ? trick : p.Trick)]);
            set = Without("long-bass-swap") ?? Without("echo-out") ?? throw new InvalidOperationException("The calm songs did not fit together. Try again.");
        }
        GiveWay();
        _quit.Token.ThrowIfCancellationRequested();
        var sources = SetMaker.Sources(set);
        var score = TrimKnob.Show(SetBuilder.Score(set), sources);
        var sound = DeckMixer.Render(score, sources);
        for (var i = 0; i < sound.Stereo.Length; i++) sound.Stereo[i] *= Quieter;
        return new(Guid.NewGuid().ToString("N"), score, sound.Stereo, sound.Lamps);
    }

    /// <summary>Music that is only prepared ahead lets the job that a person started go first.</summary>
    private void GiveWay()
    {
        while (!_quit.IsCancellationRequested)
        {
            lock (_gate) if (_job is null || _breakWanted) return;
            Thread.Sleep(200);
        }
    }

    /// <summary>The set fades out and the prepared chapter fades in.</summary>
    private void Enter()
    {
        var set = _transport;
        var waits = set?.Seconds ?? 0;
        var transport = Player(_next!.Stereo);
        transport.Volume = 0;
        transport.Play();
        _break = new(_next, transport, waits, set?.Playing ?? false);
        _next = null;
        _ = Fade(set, transport, () => { if (_break is not null && set is not null && ReferenceEquals(set, _transport)) { set.Pause(); set.Seek(waits); } });
        _ = Watch();
    }

    /// <summary>Keeps the music going: at the end of a chapter comes the next one, or the same one again when there is none yet.</summary>
    private async Task Watch()
    {
        var prepared = false;
        while (true)
        {
            await Task.Delay(200);
            lock (_gate)
            {
                if (_closed || _break is not { } now) return;
                if (now.Transport.Seconds >= Length(now.Now.Stereo) - 0.3)
                {
                    var next = _next ?? now.Now with { Id = Guid.NewGuid().ToString("N") };
                    _next = null;
                    var transport = Player(next.Stereo);
                    transport.Play();
                    now.Transport.Dispose();
                    _break = now with { Now = next, Transport = transport };
                    prepared = false;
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
        var transport = Player(_break.Now.Stereo);
        transport.Seek(seconds);
        if (playing) transport.Play();
        _break = _break with { Transport = transport };
    }

    /// <summary>Fades one player out and another one in. After that, or when a newer fade begins, it runs the last step.</summary>
    private async Task Fade(ITransport? from, ITransport? to, Action last)
    {
        const int steps = 50;
        int turn;
        lock (_gate) turn = ++_fade;
        for (var i = 1; i <= steps; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(FadeSeconds / steps));
            lock (_gate)
            {
                if (_closed || turn != _fade) break;
                // One of them may have been replaced by a new mix in the meantime.
                if (from is not null && (ReferenceEquals(from, _transport) || _break is null)) from.Volume = 1 - (double)i / steps;
                if (to is not null && (ReferenceEquals(to, _transport) || ReferenceEquals(to, _break?.Transport))) to.Volume = (double)i / steps;
            }
        }
        lock (_gate)
        {
            if (_closed) return;
            if (to is not null && turn == _fade && (ReferenceEquals(to, _transport) || ReferenceEquals(to, _break?.Transport))) to.Volume = 1;
            last();
            if (from is not null && turn == _fade && ReferenceEquals(from, _transport)) from.Volume = 1;
        }
    }
}
