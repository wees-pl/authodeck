using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Components;
using SoundFlow.Enums;
using SoundFlow.Providers;
using SoundFlow.Structs;

namespace AuthoDeck;

/// <summary>
/// Plays a mix while the 3D DDJ-FLX4 performs its moves in the browser. The sound comes from this program.
/// The page only gets the moves and the position, over an address that works on this computer alone.
/// </summary>
public static class DeckShow
{
    public static void Run(float[] stereo, MixScore score, int? deviceIndex = null, byte[]? lamps = null, bool silent = false, bool openBrowser = true)
    {
        var page = Path.Combine(AppContext.BaseDirectory, "deck", "index.html");
        if (!File.Exists(page)) throw new InvalidOperationException($"The 3D deck page is missing: {page}");

        using ITransport transport = silent
            ? new SilentTransport(stereo.Length / 2.0 / DeckMixer.SampleRate)
            : new AudioTransport(stereo, deviceIndex);
        using var stop = new CancellationTokenSource();
        var (listener, port) = Listen();
        using var server = new Server(listener, port, File.ReadAllBytes(page), score, lamps, transport, stop.Token);

        ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += onCancel;
        var url = $"http://localhost:{port}/";
        Console.WriteLine($"\nThe deck is at {url}\nPress Play there to start the sound. Ctrl+C here ends it.");
        if (openBrowser)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or PlatformNotSupportedException or FileNotFoundException)
            {
                Console.WriteLine("The browser did not open by itself. Open the address above.");
            }
        }
        try { server.Run().GetAwaiter().GetResult(); }
        finally { Console.CancelKeyPress -= onCancel; }
    }

    private static (HttpListener, int) Listen()
    {
        for (var port = 5177; ; port++)
        {
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://localhost:{port}/");
            try { listener.Start(); return (listener, port); }
            catch (HttpListenerException) when (port < 5187) { listener.Close(); }
        }
    }

    private sealed class Server(HttpListener listener, int port, byte[] page, MixScore score, byte[]? lamps, ITransport transport, CancellationToken stop) : IDisposable
    {
        private readonly string _id = Guid.NewGuid().ToString("N");
        private readonly byte[] _score = Encoding.UTF8.GetBytes(score.ToJson());

        public async Task Run()
        {
            using var onStop = stop.Register(listener.Stop);
            while (!stop.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync(); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }
                _ = Task.Run(() => Answer(context), CancellationToken.None);
            }
        }

        private async Task Answer(HttpListenerContext context)
        {
            var (request, response) = (context.Request, context.Response);
            try
            {
                response.Headers["Cache-Control"] = "no-store";
                response.Headers["X-Content-Type-Options"] = "nosniff";
                response.Headers["X-Frame-Options"] = "DENY";
                // Other websites open in the browser must not be able to read or steer the player.
                if (request.Headers["Host"] != $"localhost:{port}") { response.StatusCode = 403; return; }
                switch (request.HttpMethod, request.Url!.AbsolutePath)
                {
                    case ("GET", "/"): await Send(response, "text/html; charset=utf-8", page); break;
                    case ("GET", "/score"): await Send(response, "application/json", _score); break;
                    case ("GET", "/lamps") when lamps != null: await Send(response, "application/octet-stream", lamps); break;
                    case ("GET", "/events"): await Events(response); break;
                    case ("POST", _) when request.Headers["Origin"] != $"http://localhost:{port}": response.StatusCode = 403; break;
                    case ("POST", "/play"): transport.Play(); response.StatusCode = 204; break;
                    case ("POST", "/pause"): transport.Pause(); response.StatusCode = 204; break;
                    case ("POST", "/seek") when double.TryParse(request.QueryString["beat"], NumberStyles.Float, CultureInfo.InvariantCulture, out var beat) && double.IsFinite(beat):
                        transport.Seek(score.SecondsAt(Math.Clamp(beat, 0, score.Beats)));
                        response.StatusCode = 204;
                        break;
                    default: response.StatusCode = 404; break;
                }
            }
            catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or OperationCanceledException) { } // the page was closed
            finally
            {
                try { response.Close(); } catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { }
            }
        }

        private static async Task Send(HttpListenerResponse response, string type, byte[] body)
        {
            response.ContentType = type;
            response.ContentLength64 = body.Length;
            await response.OutputStream.WriteAsync(body);
        }

        private async Task Events(HttpListenerResponse response)
        {
            response.ContentType = "text/event-stream";
            response.SendChunked = true;
            while (!stop.IsCancellationRequested)
            {
                var beat = Math.Clamp(score.BeatAt(transport.Seconds), 0, score.Beats);
                var line = string.Create(CultureInfo.InvariantCulture, $"data: {{\"id\":\"{_id}\",\"beat\":{beat:0.####},\"playing\":{(transport.Playing ? "true" : "false")}}}\n\n");
                await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(line), stop);
                await response.OutputStream.FlushAsync(stop);
                await Task.Delay(transport.Playing ? 50 : 200, stop);
            }
        }

        public void Dispose() => listener.Close();
    }

    private interface ITransport : IDisposable
    {
        double Seconds { get; }
        bool Playing { get; }
        void Play();
        void Pause();
        void Seek(double seconds);
    }

    /// <summary>The speakers. Position comes from the audio player itself, so the deck cannot drift away from the sound.</summary>
    private sealed class AudioTransport : ITransport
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
    private sealed class SilentTransport(double length) : ITransport
    {
        private readonly Stopwatch _watch = new();
        private double _from;
        public double Seconds => Math.Min(length, _from + _watch.Elapsed.TotalSeconds);
        public bool Playing => _watch.IsRunning && Seconds < length;
        public void Play() { if (Seconds >= length) Seek(0); _watch.Start(); }
        public void Pause() { _from = Seconds; _watch.Reset(); }
        public void Seek(double seconds) { _from = Math.Clamp(seconds, 0, length); if (Playing || _watch.IsRunning) _watch.Restart(); }
        public void Dispose() { }
    }
}
