using System.Diagnostics;
using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Components;
using SoundFlow.Enums;
using SoundFlow.Providers;
using SoundFlow.Structs;

namespace AuthoDeck;

/// <summary>Plays a finished mix and knows where it is.</summary>
public interface ITransport : IDisposable
{
    double Seconds { get; }
    bool Playing { get; }
    /// <summary>1 is the normal level and 0 is silent.</summary>
    double Volume { get; set; }
    void Play();
    void Pause();
    void Seek(double seconds);
}

/// <summary>The speakers. Position comes from the audio player itself, so the deck cannot drift away from the sound.</summary>
public sealed class AudioTransport : ITransport
{
    private readonly MiniAudioEngine _engine = new();
    private readonly AudioPlaybackDevice _output;
    private readonly RawDataProvider _source;
    private readonly SoundPlayer _player;
    private readonly double _length;
    private readonly object _gate = new();
    private volatile bool _ended;

    public AudioTransport(float[] stereo, int? deviceIndex)
    {
        _engine.UpdateAudioDevicesInfo();
        var devices = _engine.PlaybackDevices;
        if (devices.Length == 0) throw new InvalidOperationException("No audio output was found.");
        if (deviceIndex is { } n && (n < 0 || n >= devices.Length))
            throw new ArgumentException($"There is no output {n}. Use --devices to see the list.");
        var format = new AudioFormat { Format = SampleFormat.F32, Channels = 2, SampleRate = DeckMixer.SampleRate, Layout = ChannelLayout.Stereo };
        DeviceInfo? device = deviceIndex is { } i ? devices[i] : null;
        _output = _engine.InitializePlaybackDevice(device, format);
        _source = new RawDataProvider(stereo, DeckMixer.SampleRate);
        _player = new SoundPlayer(_engine, format, _source);
        _length = stereo.Length / 2.0 / DeckMixer.SampleRate;
        _player.PlaybackEnded += (_, _) => _ended = true;
        _output.MasterMixer.AddComponent(_player);
        _output.Start();
    }

    public double Seconds => _ended ? _length : _player.Time;
    public double Volume { get => _player.Volume; set => _player.Volume = (float)Math.Clamp(value, 0, 1); }
    public bool Playing => !_ended && _player.State == PlaybackState.Playing;

    public void Play()
    {
        lock (_gate)
        {
            if (_ended) { _player.Seek(TimeSpan.Zero); _ended = false; }
            _player.Play();
        }
    }

    public void Pause() { lock (_gate) if (!_ended) _player.Pause(); }

    public void Seek(double seconds)
    {
        lock (_gate)
        {
            _player.Seek(TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Math.Max(0, _length - 0.1))));
            _ended = false;
        }
    }

    public void Dispose()
    {
        _output.Stop();
        _output.MasterMixer.RemoveComponent(_player);
        _player.Dispose();
        _source.Dispose();
        _output.Dispose();
        _engine.Dispose();
    }
}

/// <summary>A clock without sound, for checking the deck where nothing should be played aloud.</summary>
public sealed class SilentTransport(double length) : ITransport
{
    private readonly Stopwatch _watch = new();
    private double _from;
    public double Seconds => Math.Min(length, _from + _watch.Elapsed.TotalSeconds);
    public double Volume { get; set; } = 1;
    public bool Playing => _watch.IsRunning && Seconds < length;
    public void Play() { if (Seconds >= length) Seek(0); _watch.Start(); }
    public void Pause() { _from = Seconds; _watch.Reset(); }
    public void Seek(double seconds) { _from = Math.Clamp(seconds, 0, length); if (Playing || _watch.IsRunning) _watch.Restart(); }
    public void Dispose() { }
}
