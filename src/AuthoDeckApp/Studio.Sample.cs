using AuthoDeck;

namespace AuthoDeck.App;

/// <summary>Listening to a song from the search in the headphones, before it goes into the set. The speakers keep playing.</summary>
public sealed partial class Studio
{
    private const double SampleSeconds = 300; // a set does not use more of a song either
    private const double SampleFrom = 0.25;   // the start of a song is often only drums, so begin a bit later

    private sealed class Sample(string id)
    {
        public string Id => id;
        public CancellationTokenSource Stop { get; } = new();
        public Fader? Player { get; set; }          // null while the song is loading
        public double Seconds { get; set; }         // the length
        public List<ITransport> Hushed { get; } = []; // what was playing on the same output and waits now
    }

    private Sample? _sample;
    private string? _usualOutput; // the output that the computer uses when nobody chose one

    private object? DescribeSample() => _sample is not { } s ? null : new { id = s.Id, loading = s.Player is null, at = s.Player?.Seconds ?? 0, seconds = s.Seconds, shared = SameOutput() };

    /// <summary>Two songs in one output would only be noise.</summary>
    private bool SameOutput() => Output(_wishes.Headphones) == Output(_wishes.Speakers) || (Known(_wishes.Headphones) ?? _usualOutput) == (Known(_wishes.Speakers) ?? _usualOutput);

    private string? Known(string? name) => Output(name) is null ? null : name;

    /// <summary>Loads a song and plays it in the headphones. Only one song at a time.</summary>
    public void StartSample(string id)
    {
        Sample mine;
        lock (_gate)
        {
            if (_closed) return;
            StopHearing();
            EndSample();
            mine = _sample = new(id);
        }
        Changed?.Invoke();
        _ = Task.Run(() => PlaySample(mine));
    }

    private async Task PlaySample(Sample mine)
    {
        try
        {
            var bytes = await _breakAudius.Stream(await _breakAudius.GetTrack(mine.Id, mine.Stop.Token), mine.Stop.Token); // not counted as a play
            if (mine.Stop.IsCancellationRequested) return;
            var sound = Stereo(TrackAudio.Decode(bytes, SampleSeconds));
            lock (_gate)
            {
                if (_closed || !ReferenceEquals(mine, _sample)) return;
                var shared = SameOutput();
                ITransport headphones = _silent ? new SilentTransport(Length(sound)) : new AudioTransport(sound, Output(_wishes.Headphones));
                mine.Player = new(headphones, shared ? _wishes.Volume : 1); // headphones have their own volume
                mine.Seconds = Length(sound);
                if (shared)
                    foreach (var loud in Playing().Where(t => t.Playing)) { loud.Pause(); mine.Hushed.Add(loud); }
                mine.Player.Seek(mine.Seconds * SampleFrom);
                mine.Player.Play();
            }
            Changed?.Invoke();
            while (true)
            {
                await Task.Delay(200);
                lock (_gate)
                {
                    if (_closed || !ReferenceEquals(mine, _sample)) return;
                    if (mine.Player.Playing && mine.Player.Seconds < mine.Seconds - 0.1) continue;
                    EndSample();
                }
                Changed?.Invoke();
                return;
            }
        }
        catch (OperationCanceledException) when (mine.Stop.IsCancellationRequested) { }
        catch (Exception e)
        {
            Log(e);
            lock (_gate)
            {
                if (_closed || !ReferenceEquals(mine, _sample)) return;
                EndSample();
                _problem = e is HttpRequestException or TaskCanceledException ? Trouble(e)
                    : e is InvalidDataException ? "This song has no sound that can be played." : $"The headphones do not work. {e.Message}";
            }
            Changed?.Invoke();
        }
    }

    public void SeekSample(double seconds)
    {
        lock (_gate) if (_sample is { Player: { } player } s && double.IsFinite(seconds)) player.Seek(Math.Clamp(seconds, 0, Math.Max(0, s.Seconds - 1)));
        Changed?.Invoke();
    }

    public void StopSample() { lock (_gate) EndSample(); Changed?.Invoke(); }

    /// <summary>What was playing before goes on.</summary>
    private void EndSample()
    {
        if (_sample is not { } s) return;
        _sample = null;
        s.Stop.Cancel();
        s.Player?.Dispose();
        foreach (var t in Playing().Where(s.Hushed.Contains)) t.Play();
    }

    /// <summary>Ends it when the speakers need the output that it uses.</summary>
    private bool EndSharedSample()
    {
        if (_sample is null || !SameOutput()) return false;
        EndSample();
        return true;
    }

    /// <summary>Everything that can sound in the speakers.</summary>
    private List<ITransport> Playing() => [.. new ITransport?[] { _transport, _break?.Transport, _tail, _learning?.Transport }.OfType<ITransport>()];

    private static float[] Stereo(TrackAudio song)
    {
        var step = (double)song.SampleRate / DeckMixer.SampleRate;
        var sound = new float[2 * (int)(song.Length / step)];
        for (var i = 0; i < sound.Length / 2; i++)
            (sound[2 * i], sound[2 * i + 1]) = step == 1 ? (song.Left[i], song.Right[i]) : (TrackAudio.At(song.Left, i * step), TrackAudio.At(song.Right, i * step));
        return sound;
    }
}
