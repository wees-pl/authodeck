using System.Collections.Concurrent;
using System.Diagnostics;

namespace AuthoDeck;

/// <summary>
/// Counts what the program used since it started: which models ran on this computer, for how long, and what came from Audius.
/// None of it is a paid service. If one is ever added, its tokens belong here too.
/// </summary>
public static class Usage
{
    /// <param name="Id">The name that Time gets.</param>
    /// <param name="Purpose">What the model is good for, in the words of the app.</param>
    public sealed record Model(string Id, string Name, string Purpose, string Licence);

    public sealed record Entry(Model Model, int Runs, double Seconds);

    public static readonly Model[] Models =
    [
        new("beats", "Beat This!", "Finds the beats and the bars", "MIT"),
        new("voice-places", "Spleeter, 2 parts", "Finds where somebody sings, and lifts the voice in wordplay loops", "MIT"),
        new("key", "drone-v2", "Finds the key", "MIT"),
        new("parts", "Spleeter, 4 parts", "Splits a song for the search for its sections", "MIT"),
        new("sections", "All-In-One", "Finds intros, build-ups, drops and choruses", "MIT"),
        new("voice-alone", "Mel-Band RoFormer", "Takes the voice out of a song, to play it alone", "MIT")
    ];

    private static readonly ConcurrentDictionary<string, (int Runs, double Seconds)> Runs = new();
    private static int _songs;
    private static long _bytes;

    /// <summary>Songs that came from Audius, and their size in bytes.</summary>
    public static (int Songs, long Bytes) Streamed => (Volatile.Read(ref _songs), Interlocked.Read(ref _bytes));

    /// <summary>Counts one run of a model until the result is disposed.</summary>
    public static IDisposable Time(string id) => new Run(id);

    public static void AddSong(long bytes)
    {
        Interlocked.Increment(ref _songs);
        Interlocked.Add(ref _bytes, bytes);
    }

    /// <summary>The models that ran, in the order of Models.</summary>
    public static List<Entry> Used() => [.. Models.Where(m => Runs.ContainsKey(m.Id)).Select(m => new Entry(m, Runs[m.Id].Runs, Runs[m.Id].Seconds))];

    private sealed class Run(string id) : IDisposable
    {
        private readonly long _start = Stopwatch.GetTimestamp();
        public void Dispose()
        {
            var seconds = Stopwatch.GetElapsedTime(_start).TotalSeconds;
            Runs.AddOrUpdate(id, (1, seconds), (_, old) => (old.Runs + 1, old.Seconds + seconds));
        }
    }
}
