using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuthoDeck;

/// <summary>
/// Text that strangers wrote. Control codes and marks that turn the reading direction are removed, because they could change what a terminal shows.
/// </summary>
public sealed class PlainText : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.GetString() is { } text ? string.Concat(text.Where(c => !char.IsControl(c) && c is not (>= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069'))) : null;

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}

public sealed record AudiusUser([property: JsonPropertyName("name"), JsonConverter(typeof(PlainText))] string Name);

public sealed record AudiusAccess([property: JsonPropertyName("stream")] bool Stream);

/// <summary>Where the sound of a song lies: one signed address, and other servers that have the same file.</summary>
public sealed record AudiusCopies([property: JsonPropertyName("url")] string? Url, [property: JsonPropertyName("mirrors")] string[]? Mirrors);

/// <summary>Audius gave no good answer. The message is written for a person.</summary>
/// <param name="offline">Nothing could be reached at all, so it is probably the connection of this computer.</param>
public sealed class AudiusException(string message, bool offline, Exception? inner, HttpStatusCode? status = null) : HttpRequestException(message, inner, status)
{
    public bool Offline => offline;
}

public sealed record AudiusTrack(
    [property: JsonPropertyName("id"), JsonConverter(typeof(PlainText))] string Id,
    [property: JsonPropertyName("title"), JsonConverter(typeof(PlainText))] string Title,
    [property: JsonPropertyName("user")] AudiusUser User,
    [property: JsonPropertyName("duration")] int Duration,
    [property: JsonPropertyName("bpm")] double? Bpm,
    [property: JsonPropertyName("musical_key"), JsonConverter(typeof(PlainText))] string? Key,
    [property: JsonPropertyName("genre"), JsonConverter(typeof(PlainText))] string? Genre,
    [property: JsonPropertyName("access")] AudiusAccess? Access,
    [property: JsonPropertyName("stream")] AudiusCopies? Copies = null)
{
    public override string ToString() => $"{User.Name} - {Title}";
}

/// <summary>
/// Reads tracks from the public Audius API. Audio stays in memory and is never written to disk. Audius is sometimes very slow,
/// so every request gets more than one chance, and songs that arrived are kept in memory for a while.
/// </summary>
/// <param name="address">Another address of the API, for tests.</param>
public sealed class AudiusClient(bool countPlays, string address = "https://api.audius.co/v1/") : IDisposable
{
    private sealed record Reply<T>([property: JsonPropertyName("data")] T Data);

    private const string App = "app_name=AuthoDeck";
    private const long KeepBytes = 200_000_000;
    private readonly HttpClient _http = new() { BaseAddress = new Uri(address), Timeout = Timeout.InfiniteTimeSpan }; // every request has its own limit

    private static readonly object Gate = new();
    private static readonly LinkedList<(string Id, byte[] Bytes)> Kept = []; // the newest first, for all clients

    /// <summary>How long one try may take, when a person hears that it is slow, and when a song is also asked for at the servers that store it.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan Slow { get; init; } = TimeSpan.FromSeconds(10);
    public int Tries { get; init; } = 3;

    /// <summary>Gets a line of text for a person who waits.</summary>
    public Action<string>? Say { get; set; }

    public async Task<AudiusTrack> GetTrack(string id, CancellationToken stop = default) =>
        await Ask<AudiusTrack>($"tracks/{Uri.EscapeDataString(id)}?{App}", stop);

    /// <summary>Many songs with one request, in the given order. Songs that are not on Audius any more are left out.</summary>
    public async Task<List<AudiusTrack>> GetTracks(IReadOnlyCollection<string> ids, CancellationToken stop = default)
    {
        if (ids.Count == 0) return [];
        var found = await Ask<List<AudiusTrack>>($"tracks?{string.Concat(ids.Select(id => $"id={Uri.EscapeDataString(id)}&"))}{App}", stop);
        return [.. ids.Select(id => found.Find(t => t.Id == id)).OfType<AudiusTrack>()];
    }

    public async Task<List<AudiusTrack>> Search(string genre, double bpmMin, double bpmMax, CancellationToken stop = default)
    {
        FormattableString url = $"tracks/search?genre={Uri.EscapeDataString(genre)}&bpm_min={bpmMin}&bpm_max={bpmMax}&sort_method=popular&limit=100&{App}";
        return (await Ask<List<AudiusTrack>>(FormattableString.Invariant(url), stop))
            .Where(t => t.Access?.Stream == true && t.Bpm > 0 && t.Duration is > 180 and < 540)
            .ToList();
    }

    /// <summary>Finds songs by their name or artist.</summary>
    public async Task<List<AudiusTrack>> Find(string words) =>
        (await Ask<List<AudiusTrack>>($"tracks/search?query={Uri.EscapeDataString(words)}&limit=30&{App}", default)).Where(t => t.Access?.Stream == true && t.Duration is > 90 and < 900).ToList();

    /// <param name="tries">Fewer tries where another song is just as good.</param>
    public async Task<byte[]> Stream(AudiusTrack track, CancellationToken stop = default, int? tries = null)
    {
        lock (Gate)
            if (Kept.FirstOrDefault(k => k.Id == track.Id) is { Bytes: not null } known)
            {
                Kept.Remove(known);
                Kept.AddFirst(known);
                return known.Bytes;
            }
        var bytes = await Patiently(limit => Fastest(track, limit), $"Audius is slow. Waiting for {track}.", stop, tries ?? Tries);
        Usage.AddSong(bytes.Length);
        lock (Gate)
        {
            if (Kept.All(k => k.Id != track.Id)) Kept.AddFirst((track.Id, bytes));
            while (Kept.Count > 1 && Kept.Sum(k => (long)k.Bytes.Length) > KeepBytes) Kept.RemoveLast();
        }
        return bytes;
    }

    /// <summary>The normal way to a song goes through the API, which also counts the play. When that takes long, the servers that store the file are asked too.</summary>
    private async Task<byte[]> Fastest(AudiusTrack track, CancellationToken limit)
    {
        using var rest = CancellationTokenSource.CreateLinkedTokenSource(limit);
        List<Task<byte[]>> running = [_http.GetByteArrayAsync($"tracks/{track.Id}/stream?{App}{(countPlays ? "" : "&skip_play_count=true")}", rest.Token)];
        var next = Task.Delay(Slow, rest.Token);
        Queue<Uri> copies = new(Copies(track));
        Exception? first = null;
        try
        {
            while (true)
            {
                var done = await Task.WhenAny(running.Cast<Task>().Append(copies.Count > 0 && running.Count > 0 ? next : Task.Delay(Timeout.Infinite, rest.Token)));
                if (done is Task<byte[]> answer)
                {
                    if (answer.IsCompletedSuccessfully) return answer.Result;
                    first ??= answer.Exception?.GetBaseException();
                    running.Remove(answer);
                }
                limit.ThrowIfCancellationRequested();
                if (copies.Count > 0) running.Add(_http.GetByteArrayAsync(copies.Dequeue(), rest.Token));
                else if (running.Count == 0) throw first ?? new HttpRequestException("No answer.");
                next = Task.Delay(Slow, rest.Token);
            }
        }
        finally
        {
            rest.Cancel(); // the slower ones are not needed any more
            foreach (var task in running) _ = task.ContinueWith(t => t.Exception, TaskScheduler.Default);
        }
    }

    private IEnumerable<Uri> Copies(AudiusTrack track)
    {
        if (!Uri.TryCreate(track.Copies?.Url, UriKind.Absolute, out var main) || main.Scheme != _http.BaseAddress!.Scheme) yield break;
        yield return main;
        foreach (var mirror in (track.Copies!.Mirrors ?? []).Take(2))
            if (Uri.TryCreate(mirror, UriKind.Absolute, out var host) && host.Scheme == main.Scheme && Uri.TryCreate(host, main.PathAndQuery, out var copy)) yield return copy;
    }

    private Task<T> Ask<T>(string url, CancellationToken stop) => Patiently(async limit =>
        (JsonSerializer.Deserialize<Reply<T>>(await _http.GetByteArrayAsync(url, limit)) ?? throw new JsonException("Empty answer.")).Data ?? throw new JsonException("No data."), "Audius is slow. Still waiting for an answer.", stop, Tries);

    /// <summary>Asks again after a timeout, a lost connection or an error on the side of Audius.</summary>
    private async Task<T> Patiently<T>(Func<CancellationToken, Task<T>> ask, string waiting, CancellationToken stop, int tries)
    {
        for (var turn = 1; ; turn++)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(Patience);
            using var slow = new Timer(_ => Say?.Invoke(waiting), null, Slow, Timeout.InfiniteTimeSpan);
            try { return await ask(limit.Token); }
            catch (Exception e) when (!stop.IsCancellationRequested && (e is HttpRequestException or OperationCanceledException or IOException or JsonException))
            {
                var web = e as HttpRequestException;
                var offline = web is { StatusCode: null, HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError };
                // An answer such as "not found" stays the same, however often one asks.
                var final = web?.StatusCode is { } status && (int)status < 500 && status is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests);
                if (final || turn >= tries)
                    throw new AudiusException(offline ? "Audius could not be reached. Check the internet connection and try again."
                        : final ? "Audius does not have this song any more." : "Audius does not answer right now. Your internet connection is probably fine. Try again in a few minutes.", offline, e, web?.StatusCode);
                await Task.Delay(TimeSpan.FromSeconds(2 * turn), stop);
            }
        }
    }

    public void Dispose() => _http.Dispose();
}
