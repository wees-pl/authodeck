using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace AuthoDeck.App;

/// <summary>
/// Serves the window its pages and takes its clicks, over an address that works on this computer alone.
/// The 3D deck is the same page that the terminal program uses, so it asks for /score, /lamps and /events.
/// </summary>
public sealed class AppServer : IDisposable
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly Dictionary<string, string> Types = new() { [".html"] = "text/html; charset=utf-8", [".css"] = "text/css; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".svg"] = "image/svg+xml", [".woff2"] = "font/woff2" };

    private readonly Studio _studio;
    private readonly HttpListener _listener;
    private readonly int _port;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<string, (string Type, byte[] Body)> _files = [];

    public string Url => $"http://localhost:{_port}/";

    public AppServer(Studio studio)
    {
        _studio = studio;
        var ui = Path.Combine(AppContext.BaseDirectory, "ui");
        foreach (var file in Directory.GetFiles(ui))
            if (Types.TryGetValue(Path.GetExtension(file), out var type)) _files["/" + Path.GetFileName(file)] = (type, File.ReadAllBytes(file));
        _files["/"] = _files["/index.html"];
        // The deck page as it is, with the colours and the font of the app.
        var deck = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "deck", "index.html"));
        var end = deck.IndexOf("</head>", StringComparison.Ordinal);
        _files["/deck"] = (Types[".html"], Encoding.UTF8.GetBytes(deck.Insert(end, "<link rel=\"stylesheet\" href=\"/deck.css\">")));
        (_listener, _port) = Listen();
        _ = Task.Run(Run);
    }

    private static (HttpListener, int) Listen()
    {
        for (var port = 5190; ; port++)
        {
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://localhost:{port}/");
            try { listener.Start(); return (listener, port); }
            catch (HttpListenerException) when (port < 5210) { listener.Close(); }
        }
    }

    private async Task Run()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); }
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
            response.Headers["X-Frame-Options"] = "SAMEORIGIN";
            // Websites open in a browser must not be able to read or steer the player.
            if (request.Headers["Host"] != $"localhost:{_port}") { response.StatusCode = 403; return; }
            var path = request.Url!.AbsolutePath;
            if (request.HttpMethod == "POST")
            {
                if (request.Headers["Origin"] != $"http://localhost:{_port}") { response.StatusCode = 403; return; }
                response.StatusCode = await Act(path, request);
            }
            else if (request.HttpMethod != "GET") response.StatusCode = 405;
            else if (_files.TryGetValue(path, out var file)) await Send(response, file.Type, file.Body);
            else switch (path)
            {
                case "/score" when _studio.Moves() is { } moves: await Send(response, "application/json", Encoding.UTF8.GetBytes(moves)); break;
                case "/lamps" when _studio.Lamps() is { } lamps: await Send(response, "application/octet-stream", lamps); break;
                case "/events": await DeckEvents(response); break;
                case "/hands": await HandEvents(response); break;
                case "/app/events": await AppEvents(response); break;
                case "/app/search" when request.QueryString["words"] is { Length: > 1 } words:
                    try { await Send(response, "application/json", JsonSerializer.SerializeToUtf8Bytes(await _studio.Search(words), Web)); }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { response.StatusCode = 502; }
                    break;
                default: response.StatusCode = 404; break;
            }
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or OperationCanceledException) { } // the window was closed
        catch (Exception e) when (e is JsonException or KeyNotFoundException or FormatException or InvalidOperationException) { TryStatus(response, 400); }
        finally
        {
            try { response.Close(); } catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { }
        }
    }

    /// <summary>204 when it is done or has started, 409 when it does not fit what is going on right now.</summary>
    private async Task<int> Act(string path, HttpListenerRequest request)
    {
        switch (path)
        {
            case "/play": _studio.Play(); return 204;
            case "/pause": _studio.Pause(); return 204;
            case "/seek":
                if (!double.TryParse(request.QueryString["beat"], NumberStyles.Float, CultureInfo.InvariantCulture, out var beat) || !double.IsFinite(beat)) return 400;
                _studio.Seek(beat);
                return 204;
        }
        using var body = request.HasEntityBody ? await JsonDocument.ParseAsync(request.InputStream) : JsonDocument.Parse("{}");
        var root = body.RootElement;
        string Text(string name) => root.GetProperty(name).GetString() ?? throw new FormatException();
        string? Maybe(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        string[] List(string name) => [.. root.GetProperty(name).EnumerateArray().Select(e => e.GetString() ?? throw new FormatException())];
        int Number(string name) => root.GetProperty(name).GetInt32();
        double? Level(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        bool Do(Action action) { action(); return true; }

        bool? done = path switch
        {
            "/app/make" => _studio.Make(List("genres"), Number("songs"), Text("energy"), root.GetProperty("wordplay").GetBoolean(), root.GetProperty("liked").GetBoolean()),
            "/app/learn" => _studio.Learn(Number("place")),
            "/app/end-lesson" => Do(_studio.EndLesson),
            "/app/lesson-speed" => _studio.SetLessonSpeed(root.GetProperty("speed").GetDouble()),
            "/app/lesson-stops" => Do(() => _studio.SetStepByStep(root.GetProperty("on").GetBoolean())),
            "/app/lesson-step" => _studio.GoToStep(Number("step")),
            "/app/practise" => _studio.Practise(root.GetProperty("on").GetBoolean()),
            "/app/touch" => Do(() => { foreach (var m in root.GetProperty("moves").EnumerateArray()) _studio.Touch(m.GetProperty("control").GetString() ?? "", m.GetProperty("value").GetDouble()); }),
            "/app/like" => _studio.SetLike(Number("place"), root.GetProperty("on").GetBoolean()),
            "/app/open-last" => _studio.OpenLast(),
            "/app/open-saved" => _studio.OpenSaved(Text("id")),
            "/app/save" => _studio.Save(Text("name")),
            "/app/delete-saved" => _studio.DeleteSaved(Text("id")),
            "/app/break" => Do(_studio.StartBreak),
            "/app/volume" => Do(() => _studio.SetVolume(Level("all"), Level("calm"))),
            "/app/calm" => Do(() => _studio.SetCalm(root.GetProperty("on").GetBoolean())),
            "/app/end-break" => Do(_studio.EndBreak),
            "/app/order" => _studio.Reorder(List("ids")),
            "/app/best-order" => _studio.BestOrder(),
            "/app/add" => _studio.Add(Text("id"), root.TryGetProperty("next", out var next) && next.GetBoolean()),
            "/app/energy" => _studio.SetEnergy(Text("energy")),
            "/app/offer" => _studio.Offer(Number("place")),
            "/app/hear" => Do(() => _studio.Hear(Number("version"))),
            "/app/listen" => Do(() => _studio.StartSample(Text("id"))),
            "/app/listen-from" => Do(() => _studio.SeekSample(root.GetProperty("seconds").GetDouble())),
            "/app/listen-stop" => Do(_studio.StopSample),
            "/app/hush" => Do(_studio.Hush),
            "/app/take" => _studio.Take(Number("version")),
            "/app/release" => _studio.Release(Number("place")),
            "/app/close-versions" => Do(_studio.CloseAudition),
            "/app/cancel" => Do(_studio.Cancel),
            "/app/dismiss" => Do(_studio.Dismiss),
            "/app/find-outputs" => Do(_studio.FindOutputs),
            "/app/outputs" => _studio.SetOutputs(Maybe("speakers"), Maybe("headphones")),
            _ => null
        };
        return done switch { true => 204, false => 409, null => 404 };
    }

    private static void TryStatus(HttpListenerResponse response, int status)
    {
        try { response.StatusCode = status; } catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { } // it was already on its way
    }

    private static async Task Send(HttpListenerResponse response, string type, byte[] body)
    {
        response.ContentType = type;
        response.ContentLength64 = body.Length;
        await response.OutputStream.WriteAsync(body);
    }

    /// <summary>Where the mix is, about 20 times a second. An empty line keeps the page waiting while there is no mix.</summary>
    private async Task DeckEvents(HttpListenerResponse response)
    {
        response.ContentType = "text/event-stream";
        response.SendChunked = true;
        while (!_stop.IsCancellationRequested)
        {
            var now = _studio.Now();
            var (speed, practise) = _studio.Pace();
            var line = now is not { } n ? ": no mix yet\n\n"
                : string.Create(CultureInfo.InvariantCulture, $"data: {{\"id\":\"{n.Id}\",\"beat\":{n.Beat:0.####},\"playing\":{(n.Playing ? "true" : "false")},\"speed\":{speed},\"practise\":{(practise ? "true" : "false")}}}\n\n");
            await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(line), _stop.Token);
            await response.OutputStream.FlushAsync(_stop.Token);
            await Task.Delay(now?.Playing == true ? 50 : 200, _stop.Token);
        }
    }

    /// <summary>What the hands of a person do in Practise, as soon as they do it. The first line has everything that is known.</summary>
    private async Task HandEvents(HttpListenerResponse response)
    {
        response.ContentType = "text/event-stream";
        response.SendChunked = true;
        var moved = Channel.CreateUnbounded<(string Control, double Value)>();
        void Tell(string control, double value) => moved.Writer.TryWrite((control, value));
        _studio.Touched += Tell;
        try
        {
            await Write(_studio.Hands() ?? []);
            while (true)
            {
                using var quiet = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                quiet.CancelAfter(5000);
                Dictionary<string, double> all = [];
                try { await moved.Reader.WaitToReadAsync(quiet.Token); }
                catch (OperationCanceledException) when (!_stop.IsCancellationRequested) { } // the empty line finds out if the page is still there
                while (moved.Reader.TryRead(out var next))
                {
                    if (all.ContainsKey(next.Control) && next.Value is 0 or 1) { await Write(all); all = []; } // a short press must not get lost
                    all[next.Control] = next.Value;
                }
                await Write(all);
            }
        }
        finally { _studio.Touched -= Tell; }

        async Task Write(Dictionary<string, double> hands)
        {
            await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes($"data: {JsonSerializer.Serialize(hands, Web)}\n\n"), _stop.Token);
            await response.OutputStream.FlushAsync(_stop.Token);
        }
    }

    /// <summary>The whole state of the app after every change.</summary>
    private async Task AppEvents(HttpListenerResponse response)
    {
        response.ContentType = "text/event-stream";
        response.SendChunked = true;
        var changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        void Tell() => changes.Writer.TryWrite(true);
        _studio.Changed += Tell;
        try
        {
            Tell();
            while (true)
            {
                var wait = changes.Reader.WaitToReadAsync(_stop.Token).AsTask();
                // The empty line finds out if the window is still there.
                while (await Task.WhenAny(wait, Task.Delay(10_000, _stop.Token)) != wait) await Write(": still here\n\n");
                await wait;
                changes.Reader.TryRead(out _);
                await Write($"data: {JsonSerializer.Serialize(_studio.State(), Web)}\n\n");
            }
        }
        finally { _studio.Changed -= Tell; }

        async Task Write(string text)
        {
            await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text), _stop.Token);
            await response.OutputStream.FlushAsync(_stop.Token);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Close();
    }
}
