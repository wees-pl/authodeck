using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace AuthoDeck;

public sealed record AudiusUser([property: JsonPropertyName("name")] string Name);

public sealed record AudiusAccess([property: JsonPropertyName("stream")] bool Stream);

public sealed record AudiusTrack(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("user")] AudiusUser User,
    [property: JsonPropertyName("duration")] int Duration,
    [property: JsonPropertyName("bpm")] double? Bpm,
    [property: JsonPropertyName("musical_key")] string? Key,
    [property: JsonPropertyName("genre")] string? Genre,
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

    public Task<byte[]> Stream(AudiusTrack track) =>
        _http.GetByteArrayAsync($"tracks/{track.Id}/stream?{App}{(countPlays ? "" : "&skip_play_count=true")}");

    public void Dispose() => _http.Dispose();
}
