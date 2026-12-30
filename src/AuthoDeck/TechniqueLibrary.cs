using System.Text.Json;

namespace AuthoDeck;

/// <summary>
/// Something the two tracks should offer at a place, in beats from the takeover. What is not met costs points, up to about Weight.
///   voice   Min: somebody should sing here. Max: nobody should.
///   word    a singer should not be cut off at this beat
///   bass    the bassline should be there
///   energy  the music should not be quiet here
///   drop    the music should jump up here. From is the beat, usually 0
///   lift    the same as a bonus: a jump makes the technique cheaper
///   genre   one of the genres in Is
///   section one of the parts in Is: intro, verse, buildup, chorus, drop, break, outro. Costs nothing when the sections are not known.
///   key     the keys should be at most Max steps apart on the circle of fifths. An unknown key counts as 2.
///   tempo   the tempos should differ by at least Min, for example 0.02 for 2%
/// </summary>
public sealed record Need(string What, string Track, int From = 0, int To = 0, double? Min = null, double? Max = null, double Weight = 1, string[]? Is = null);

/// <summary>
/// A way to change tracks, as data. Beat 0 is where the new track takes over. Deck and channel 1 are always the old track.
/// </summary>
/// <param name="Sources">Entries of the creator database that show it. Empty for a common move or an idea of our own.</param>
/// <param name="Trusted">The program may use it alone. Others wait in the preflight until a person has picked them once.</param>
/// <param name="Style">What it does to the energy of a party: blend, build or cut.</param>
/// <param name="Base">The cost before anything is known about the tracks.</param>
/// <param name="Before">Beats that both tracks play before the takeover.</param>
/// <param name="After">Beats that the old track stays after it. When both are 0, the tempo jumps.</param>
/// <param name="OldStops">Where the old deck stops, if that is earlier than After.</param>
/// <param name="VoiceMoves">Extra moves for two voices at once. The planner decides if they are worth it.</param>
/// <param name="Ride">Both tempos move to that of the new track while the two play. Otherwise the new track rides back alone, after the old one is gone.</param>
/// <param name="Limit">For moves that suit only a few pairs: the program offers it only when the whole cost stays below this.</param>
/// <param name="Lands">Beats after the takeover where the big moment of the new track comes, such as a drop that waits behind a part without bass.</param>
/// <param name="Tune">One sung word of the old track plays the tune of the new one, see <see cref="TunePlay"/>. Only for pairs that offer both.</param>
/// <param name="Start">Controls that do not start in their usual position.</param>
public sealed record Technique(
    string Id, string Name, string[] Sources, bool Trusted, string Style, double Base, int Before, int After,
    List<Need> Needs, List<Move> Moves, string? Says = null, double? OldStops = null,
    List<Move>? VoiceMoves = null, Dictionary<string, double>? Start = null, bool Ride = false, double? Limit = null, int Lands = 0, bool Tune = false)
{
    public int Overlap => Before + After;
    public bool Jump => Overlap == 0;

    /// <summary>Beats of the overlap in which only a loop of the old track plays.</summary>
    public double Looped { get; } = Moves?.Where(m => m.Control is "deck1.loop_in" or "deck1.loop_4beat").Select(m => Math.Min(Before + After, Math.Max(0, After - m.Beat))).DefaultIfEmpty(0).Max() ?? 0;

    /// <summary>The beat of the new track that sounds at a beat. This differs only while a loop of the new track plays.</summary>
    /// <param name="step">Beats of the new track for each beat of the mix.</param>
    public double HeardBeat(double beat, double step)
    {
        if (Moves.FirstOrDefault(m => m.Control == "deck2.loop_in") is not { } loop || beat < loop.Beat || beat >= Moves.First(m => m.Control == "deck2.loop_out").Beat) return beat;
        var length = loop.Beats!.Value / step;
        return beat - length * Math.Floor((beat - loop.LoopStart(length)) / length);
    }

    /// <summary>Where the moves leave a control at a beat.</summary>
    public double ValueAt(string control, double beat, double start)
    {
        foreach (var m in Moves.Where(m => m.Control == control).OrderBy(m => m.Beat))
        {
            if (beat < m.Beat) break;
            start = beat >= m.Beat + m.Length ? m.To : m.From + (m.To - m.From) * (beat - m.Beat) / m.Length;
        }
        return start;
    }
}

/// <summary>All techniques, read from techniques/*.json next to the program. Each one is checked before it is used.</summary>
public static class TechniqueLibrary
{
    private static readonly string[] Knobs = ["fader", "eq_low", "eq_mid", "eq_hi", "cfx"], Whats = ["voice", "word", "bass", "energy", "drop", "lift", "genre", "section", "key", "tempo"], Parts = ["intro", "verse", "buildup", "chorus", "drop", "break", "outro"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly HashSet<string> Picked = [];

    private static readonly Lazy<Dictionary<string, Technique>> ById = new(() => Read(Path.Combine(AppContext.BaseDirectory, "techniques")).ToDictionary(t => t.Id));

    public static IReadOnlyCollection<Technique> All => ById.Value.Values;

    public static Technique Get(string id) => ById.Value.TryGetValue(id, out var t) ? t
        : id == "wordplay-loop" ? Wordplay.Loop.Value
        : throw new ArgumentException($"There is no transition called {id}. The library has: {string.Join(", ", ById.Value.Keys)}.");

    /// <summary>May the program use it without asking?</summary>
    public static bool Trusted(string id) => Get(id).Trusted || Picked.Contains(id);

    public static void Trust(string id) => Picked.Add(id);

    private static List<Technique> Read(string folder)
    {
        if (!Directory.Exists(folder)) throw new InvalidOperationException($"The technique library is missing: {folder}");
        List<Technique> all = [];
        foreach (var file in Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal))
        {
            try { all.AddRange(JsonSerializer.Deserialize<List<Technique>>(File.ReadAllText(file), Json)!); }
            catch (JsonException e) { throw new InvalidOperationException($"{Path.GetFileName(file)} cannot be read: {e.Message}"); }
        }
        var wrong = all.SelectMany(t => Problems(t).Select(p => $"{t.Id}: {p}"))
            .Concat(all.GroupBy(t => t.Id).Where(g => g.Count() > 1).Select(g => $"{g.Key}: this name is used twice")).ToList();
        if (wrong.Count > 0) throw new InvalidOperationException($"The technique library has mistakes:\n  {string.Join("\n  ", wrong)}");
        return all;
    }

    /// <summary>What would sound wrong or cannot be played.</summary>
    public static IEnumerable<string> Problems(Technique t)
    {
        if (t.Moves is null || t.Needs is null || t.Sources is null) { yield return "sources, needs and moves are required"; yield break; }
        if (t.Style is not ("blend" or "build" or "cut")) yield return "style must be blend, build or cut";
        if (t.Before < 0 || t.After < 0 || t.Overlap > 128) yield return "before and after must be between 0 and 128 beats together";
        var all = t.Moves.Concat(t.VoiceMoves ?? []).ToList();
        foreach (var m in all)
        {
            var (part, name) = m.Control.Split('.') is [var p, var n] ? (p, n) : ("", "");
            var known = part is "ch1" or "ch2" && Knobs.Contains(name) || m.Control is "fx.on" or "fx.select" or "fx.depth"
                || part == "deck1" && name is "loop_in" or "loop_out" or "loop_4beat" or "loop_half" or "jog" or "play"
                || m.Control == "crossfader" || m.IsStroke || m.IsCue
                || m.Control is "deck2.loop_in" or "deck2.loop_out" || StemPlay.IsStem(m.Control);
            if (!known) yield return $"{m.Control} cannot be played here";
            if (!m.IsStroke && m.From is < 0 or > 1 || m.To is < 0 or > 1 || m.Length <= 0) yield return $"{m.Control} at beat {m.Beat} needs values from 0 to 1 and a length";
            if (m.Beat < -t.Before - Planner.Lead) yield return $"{m.Control} at beat {m.Beat} is too early";
            if (m.Control is "deck1.loop_in" or "deck2.loop_in" or "deck1.play" && m.Beats is not > 0) yield return $"{m.Control} at beat {m.Beat} needs a number of beats";
        }
        // The levels of voice and music belong to places in the track, which a loop, a spin or a brake would visit twice.
        foreach (var deck in new[] { "deck1", "deck2" })
            if (t.Moves.Any(m => m.Control.StartsWith(deck) && StemPlay.IsStem(m.Control)) && t.Moves.Any(m => m.Control.StartsWith(deck) && !StemPlay.IsStem(m.Control)))
                yield return $"{deck} cannot use a loop, a spin or a brake together with voice or music";
        // A loop of the new track has to lead into the takeover, so it is saved before the start and left in time.
        var loops = t.Moves.Where(m => m.Control is "deck2.loop_in" or "deck2.loop_out").OrderBy(m => m.Beat).ToList();
        if (loops.Count > 0 && !(loops is [{ Control: "deck2.loop_in", Ends: { } ends } first, { Control: "deck2.loop_out" } last] && first.Beat >= -t.Before && last.Beat <= 0 && ends == last.Beat))
            yield return "a loop of the new track needs one loop_in with ends, and one loop_out at that beat, not after the takeover";
        // A new track has to be let go exactly where it takes over, or it would never be in step.
        var hands = t.Moves.Where(m => m.Control.StartsWith("deck2") && (m.IsStroke || m.IsCue)).OrderBy(m => m.Beat).ToList();
        if (hands.Count > 0)
        {
            if (hands[^1].Beat + hands[^1].Length > -t.Before + 1e-6) yield return "scratches and pads of the new track end before it starts";
            if (hands[0].Cue is null) yield return "the first scratch or pad of the new track needs a cue";
            double at = 0;
            foreach (var m in hands) at = (m.Cue ?? at) + (m.IsStroke ? m.Beats!.Value : 0);
            if (hands[^1].IsStroke && Math.Abs(at + t.Before) > 1e-6) yield return $"the scratch leaves the new track at beat {at}, not where it starts";
        }
        foreach (var deck in new[] { "deck1", "deck2" })
            if (t.Moves.Any(m => m.Control.StartsWith(deck) && (m.IsStroke || m.IsCue)) && t.Moves.Any(m => m.Control.StartsWith(deck) && !m.IsStroke && !m.IsCue))
                yield return $"{deck} cannot scratch or jump together with a loop, a spin, a brake, voice or music";
        foreach (var n in t.Needs)
        {
            if (!Whats.Contains(n.What) || n.Track is not ("old" or "new")) yield return $"unknown need: {n.What} of the {n.Track} track";
            if (n.What == "voice" && (n.Min is null == n.Max is null || n.Min <= 0 || n.To <= n.From)) yield return "a voice need has either min or max, and a range";
            if (n.What == "bass" && n.To <= n.From) yield return "a bass need has a range";
            if (n.What == "section" && (n.To <= n.From || n.Is is not { Length: > 0 } || n.Is.Except(Parts).Any())) yield return $"a section need has a range and lists some of: {string.Join(", ", Parts)}";
            if (n.What == "key" && n.Max is not >= 0) yield return "a key need has max";
            if (n.What == "tempo" && n.Min is not > 0) yield return "a tempo need has min";
            if (n.What == "genre" && n.Is is not { Length: > 0 }) yield return "a genre need lists genres";
        }

        if (t.Lands is < 0 or > 64) yield return "lands must be between 0 and 64 beats";
        if (t.Ride && t.Jump) yield return "a tempo ride needs an overlap";

        // The next transition starts from neutral controls.
        const double end = 1000;
        foreach (var knob in Knobs.Skip(1))
            if (Math.Abs(t.ValueAt($"ch2.{knob}", end, t.Start?.GetValueOrDefault($"ch2.{knob}", 0.5) ?? 0.5) - 0.5) > 0.01) yield return $"ch2.{knob} is not back in the middle at the end";
        if (t.ValueAt("crossfader", end, 0.5) != 0.5) yield return "the crossfader is not back in the middle at the end";
        if (t.ValueAt("ch1.fader", end, 1) > 0) yield return "the old fader never closes";
        if (t.ValueAt("ch2.fader", end, 0) < 1) yield return "the new fader never opens fully";
        foreach (var button in new[] { "fx.on", "fx.select" })
            if (t.Moves.Count(m => m.Control == button) % 2 != 0) yield return $"{button} is pressed, but not pressed again to go back";

        foreach (var knob in StemPlay.Knobs)
            if (t.ValueAt($"deck2.{knob}", end, 1) != 1) yield return $"deck2.{knob} is not back at 1 at the end";

        // Two basslines at once are the most common beginner's mistake.
        for (var beat = -t.Before; beat < t.After; beat++) // a word that plays a tune has no bass
        {
            double Bass(string ch, double fader) => t.ValueAt($"{ch}.fader", beat + 0.5, fader) * t.ValueAt($"{ch}.eq_low", beat + 0.5, 0.5) * t.ValueAt($"deck{ch[2]}.music", beat + 0.5, 1) * DeckMixer.Crossfader(ch, t.ValueAt("crossfader", beat + 0.5, 0.5));
            if (t.Tune || Math.Min(Bass("ch1", 1), Bass("ch2", 0)) < 0.3 || t.ValueAt("ch1.cfx", beat + 0.5, 0.5) > 0.6) continue;
            yield return $"two basslines play at beat {beat}";
            break;
        }
    }
}
