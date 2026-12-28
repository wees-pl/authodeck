using System.Net.Http.Json;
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

public sealed record AudiusTrack(
    [property: JsonPropertyName("id"), JsonConverter(typeof(PlainText))] string Id,
    [property: JsonPropertyName("title"), JsonConverter(typeof(PlainText))] string Title,
    [property: JsonPropertyName("user")] AudiusUser User,
    [property: JsonPropertyName("duration")] int Duration,
    [property: JsonPropertyName("bpm")] double? Bpm,
    [property: JsonPropertyName("musical_key"), JsonConverter(typeof(PlainText))] string? Key,
    [property: JsonPropertyName("genre"), JsonConverter(typeof(PlainText))] string? Genre,
    [property: JsonPropertyName("access")] AudiusAccess? Access)
{
    public override string ToString() => $"{User.Name} - {Title}";
}

/// <summary>Reads tracks from the public Audius API. Audio stays in memory and is never written to disk.</summary>
public sealed class AudiusClient(bool countPlays) : IDisposable
{
    private sealed record Reply<T>([property: JsonPropertyName("data")] T Data);

    private const string App = "app_name=AuthoDeck";
    private readonly HttpClient _http = new()
    {
        BaseAddress = new Uri("https://api.audius.co/v1/"),
        Timeout = TimeSpan.FromSeconds(90)
    };

    public async Task<AudiusTrack> GetTrack(string id) =>
        (await _http.GetFromJsonAsync<Reply<AudiusTrack>>($"tracks/{Uri.EscapeDataString(id)}?{App}"))!.Data;

    public async Task<List<AudiusTrack>> Search(string genre, double bpmMin, double bpmMax)
    {
        FormattableString url = $"tracks/search?genre={Uri.EscapeDataString(genre)}&bpm_min={bpmMin}&bpm_max={bpmMax}&sort_method=popular&limit=100&{App}";
        var reply = await _http.GetFromJsonAsync<Reply<List<AudiusTrack>>>(FormattableString.Invariant(url));
        return reply!.Data
            .Where(t => t.Access?.Stream == true && t.Bpm > 0 && t.Duration is > 180 and < 540)
            .ToList();
    }

    /// <summary>Finds songs by their name or artist.</summary>
    public async Task<List<AudiusTrack>> Find(string words)
    {
        var reply = await _http.GetFromJsonAsync<Reply<List<AudiusTrack>>>($"tracks/search?query={Uri.EscapeDataString(words)}&limit=30&{App}");
        return reply!.Data.Where(t => t.Access?.Stream == true && t.Duration is > 90 and < 900).ToList();
    }

    public async Task<byte[]> Stream(AudiusTrack track)
    {
        var bytes = await _http.GetByteArrayAsync($"tracks/{track.Id}/stream?{App}{(countPlays ? "" : "&skip_play_count=true")}");
        Usage.AddSong(bytes.Length);
        return bytes;
    }

    public void Dispose() => _http.Dispose();
}
