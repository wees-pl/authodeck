using System.Text.Json;
using AuthoDeck;

namespace AuthoDeck.App;

/// <summary>The transitions that a person liked. When the same two songs meet again, in the same order, they can be used again.</summary>
public sealed partial class Studio
{
    private static string LikesFile => Path.Combine(Folder, "liked.json");

    /// <param name="Plan">The transition with its exact place in both songs.</param>
    private sealed record Like(string Out, string In, string[] Names, string[] Genres, DateTimeOffset At, JsonElement Plan);

    private List<(Like Like, Plan Plan)> _likes = []; // the newest first

    /// <summary>Likes a transition of the set, or takes that back.</summary>
    public bool SetLike(int place, bool on)
    {
        lock (_gate)
        {
            if (_mix is not { Set: var set } || place < 0 || place >= set.Plans.Count) return false;
            var (one, two, plan) = (set.Sides[place], set.Sides[place + 1], set.Plans[place]);
            var before = _likes;
            _likes = [.. _likes.Where(l => !Same(l, one, two, plan))];
            if (on) _likes.Insert(0, (new(one.Track.Id, two.Track.Id, [one.Track.ToString(), two.Track.ToString()], [one.Track.Genre ?? "", two.Track.Genre ?? ""], DateTimeOffset.Now, JsonSerializer.SerializeToElement(plan, Whole)), plan));
            if (!WriteFile(LikesFile, _likes.Select(l => l.Like).ToList())) (_likes, _problem) = (before, $"This could not be saved in {LikesFile}.");
        }
        Changed?.Invoke();
        return true;
    }

    private bool Liked(Side one, Side two, Plan plan) => _likes.Any(l => Same(l, one, two, plan));

    private static bool Same((Like Like, Plan Plan) l, Side one, Side two, Plan plan) => l.Like.Out == one.Track.Id && l.Like.In == two.Track.Id && l.Plan.Trick == plan.Trick;

    /// <summary>For the engine: the liked transitions between two songs, or null when they are not wanted.</summary>
    /// <param name="except">Two songs whose likes do not count this time.</param>
    private Func<Side, Side, IReadOnlyList<Plan>>? Likes(string? except = null)
    {
        lock (_gate)
        {
            if (!_wishes.Liked || _likes.Count == 0) return null;
            var known = _likes.ToLookup(l => $"{l.Like.Out}>{l.Like.In}", l => l.Plan);
            return (one, two) => Joint(one, two) is var joint && joint != except ? [.. known[joint]] : [];
        }
    }

    /// <summary>One or a few liked pairs from the wanted genres, so that they get a chance to meet again. A genre that nobody can choose in the window does not count.</summary>
    private List<string> LikedSongs(Wishes wishes)
    {
        lock (_gate)
            return !wishes.Liked ? [] : [.. _likes.Select(l => l.Like).Where(l => l.Genres.All(g => wishes.Genres.Contains(g) || !Genres.Contains(g))).DistinctBy(l => (l.Out, l.In))
                .OrderBy(_ => Random.Shared.Next()).Take((wishes.Songs + 2) / 4).SelectMany(l => new[] { l.Out, l.In })];
    }

    private static List<(Like, Plan)> ReadLikes()
    {
        List<(Like, Plan)> likes = [];
        foreach (var like in ReadFile<List<Like>>(LikesFile) ?? [])
            try
            {
                if (like is not { Out: not null, In: not null, Genres: not null } || like.Plan.Deserialize<Plan>(Whole) is not { } plan) continue;
                TechniqueLibrary.Get(plan.Trick);
                likes.Add((like, plan));
            }
            catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Log(e); } // a technique that is gone
        return likes;
    }
}
