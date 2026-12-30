using System.Text.Json;
using AuthoDeck;

// Checks the planning code on made-up tracks. No network, no models, no sound.
//   dotnet run --project tests/AuthoDeck.Checks              run the checks
//   dotnet run --project tests/AuthoDeck.Checks -- --site    also write docs/scores, which the web page plays

var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var root = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(root, "AuthoDeck.slnx"))) root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("Run this from the repository.");
var docs = Path.Combine(root, "docs");
var failed = 0;

var tracks = JsonSerializer.Deserialize<List<PageTrack>>(File.ReadAllText(Path.Combine(docs, "tracks.json")), web)!.ToDictionary(t => t.Id, FromPage);

// The fifteen transitions on the web page, each on a pair of the page's own tracks. The program has more, in techniques/*.json.
(string Trick, string From, string To)[] pairs =
[
    ("long-bass-swap", "tide", "tram"), ("bass-swap", "tram", "tide"), ("quick-swap", "tide", "tram"),
    ("echo-out", "shop", "tram"), ("loop-build", "tide", "shop"), ("clean-cut", "tram", "shop"),
    ("vocal-loop-drop", "tram", "tide"), ("drop-swap", "tide", "tram"), ("reverb-wash", "tide", "tram"),
    ("voice-over-beat", "tram", "tide"), ("new-voice-first", "tide", "tram"),
    ("bass-break-ride", "tram", "tide"), ("scratch-in", "tide", "shop"), ("cue-drums", "tide", "tram"), ("fader-chops", "tide", "tram")
];
Dictionary<string, MixScore> scores = [];
foreach (var (trick, from, to) in pairs)
{
    var plan = Planner.Best(tracks[from], tracks[to], trick);
    Check(plan is not null, $"{trick}: a plan was found");
    if (plan is null) continue;
    var score = scores[trick] = Planner.Score(plan, tracks[from], tracks[to]);
    if (trick == "bass-swap") scores["plain-crossfade"] = Planner.Score(plan, tracks[from], tracks[to], plain: true);
    Check(score.Moves.All(OnTheControls), $"{trick}: moves stay on the controls");
    Check(score.ValueAt("ch2.fader", score.Beats) == 1 && score.ValueAt("ch1.fader", score.Beats) == 0, $"{trick}: ends on the new track");
    Check(score.ValueAt("crossfader", score.Beats) == 0.5, $"{trick}: ends with the crossfader in the middle");
    Check(Math.Abs(score.BpmAt(score.Beats) - tracks[to].Grid.Bpm) < 0.01, $"{trick}: ends at the tempo of the new track");
    Check(Enumerable.Range(0, (int)score.Beats).All(b => Math.Abs(score.BeatAt(score.SecondsAt(b)) - b) < 1e-6), $"{trick}: beats and seconds agree");
}

// Every technique in the library, on the first pair where it can be played.
foreach (var technique in TechniqueLibrary.All)
{
    Check(!TechniqueLibrary.Problems(technique).Any(), $"{technique.Id}: the library entry is sound");
    if (technique.Tune) continue; // it needs a real voice to find the word
    var played = false;
    foreach (var (from, to) in new[] { ("tram", "tide"), ("tide", "tram"), ("tide", "shop"), ("shop", "tram") })
    {
        if (Planner.Best(tracks[from], tracks[to], technique.Id) is not { } plan) continue;
        var score = Planner.Score(plan, tracks[from], tracks[to]);
        played = score.Moves.All(OnTheControls)
            && score.ValueAt("ch2.fader", score.Beats) == 1 && score.ValueAt("ch1.fader", score.Beats) == 0
            && Math.Abs(score.BpmAt(score.Beats) - tracks[to].Grid.Bpm) < 0.01;
        break;
    }
    Check(played, $"{technique.Id}: can be played, and ends on the new track at its tempo");
}

// Which one wins when everything but tempo, key and voices is equal. The page has the same rules in fit.js.
// Without the last four: they depend on drops, choruses and first sounds, which these flat songs do not have.
List<object> fits = [];
string[] keys = ["A minor", "E minor", "B minor", "G flat minor", "C major"];
foreach (var bpm in new[] { 87.0, 93, 100, 120, 124, 126, 130, 134, 140, 174 })
    foreach (var key in keys)
        foreach (var (sing1, sing2) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            Side one = Flat(124, "A minor", sing1), two = Flat(bpm, key, sing2);
            var best = pairs.SkipLast(4).Select(p => Planner.Best(one, two, p.Trick)).OfType<Plan>().MinBy(p => p.Cost)!;
            fits.Add(new { a = 124, b = bpm, keyA = "A minor", keyB = key, voiceA = sing1, voiceB = sing2, trick = best.Trick, cost = Math.Round(best.Cost, 6) });
        }
Check(Keys.Distance("A minor", "C major") == 0 && Keys.Distance("A minor", "E minor") == 1 && Keys.Distance("A minor", "B minor") == 2, "keys are counted round the circle of fifths");
Check(Planner.TempoFit(Flat(87, null, false).Grid, Flat(174, null, false).Grid) == (2, 0), "87 and 174 BPM are matched at double tempo");
Check(Planner.Best(Flat(130, null, false), Flat(93, null, false))!.Overlap == 0, "130 and 93 BPM never overlap");

// Names come from strangers and are printed in the terminal.
var odd = JsonSerializer.Deserialize<AudiusTrack>("""{"id":"x","title":"Caf\u00e9\u001b[2J\u009b1m\u202e \ud83c\udf19","user":{"name":"A\r\nB\u0007"},"genre":"Te\u001bchno","duration":1}""", web)!;
Check(odd.ToString() == "AB - Caf\u00e9[2J1m \ud83c\udf19" && odd.Genre == "Techno" && odd.Key is null, "control codes are removed from names");

if (args.Contains("--site"))
{
    var folder = Directory.CreateDirectory(Path.Combine(docs, "scores")).FullName;
    // The deck on the page shows a voice or its music being switched off on the pads, as the program does.
    foreach (var (name, score) in scores) File.WriteAllText(Path.Combine(folder, name + ".json"), JsonSerializer.Serialize(StemPlay.ForDeck(score), web));
    File.WriteAllText(Path.Combine(root, "tests", "fit.json"), JsonSerializer.Serialize(fits, web));
    Console.WriteLine($"{scores.Count} scores written to {folder}");
}
Console.WriteLine(failed == 0 ? "All checks passed." : $"{failed} checks failed.");
return failed == 0 ? 0 : 1;

// A scratch turns the jog wheel as far as it likes. Everything else stays between its two ends.
static bool OnTheControls(Move m) => m.Length > 0 && (m.IsStroke || m.From is >= 0 and <= 1 && m.To is >= 0 and <= 1);

void Check(bool ok, string what)
{
    if (!ok) failed++;
    Console.WriteLine($"{(ok ? "ok    " : "FAILED")} {what}");
}

static Side Make(string id, string name, string genre, double bpm, string? key, int beats, Func<int, (double Bass, double Level, double Voice)> at)
{
    var all = Enumerable.Range(0, beats).Select(at).ToArray();
    BeatGrid grid = new()
    {
        Bpm = bpm, FirstBeat = 0, FirstPhrase = 0, Steady = true, Method = "made up", PhraseConfidence = 2,
        BassDb = [.. all.Select(x => x.Bass)], LevelDb = [.. all.Select(x => x.Level)], Vocals = [.. all.Select(x => x.Voice)], ClickMs = new double[beats / 16]
    };
    return new Side(new AudiusTrack(id, name, new AudiusUser("AuthoDeck"), (int)(beats * 60 / bpm), bpm, key, genre, null), new TrackAudio { SampleRate = 48000, Left = [], Right = [] }, grid);
}

static Side Flat(double bpm, string? key, bool sings) => Make("flat", "Flat", "None", bpm, key, 640, _ => (-20, -12, sings ? 1 : 0));

// One letter for every 16 beats: b = build-up without bass, g = groove, v = groove with a voice.
static Side FromPage(PageTrack t) => Make(t.Id, t.Name, t.Genre, t.Bpm, t.Key, t.Parts.Length * 16, beat => t.Parts[beat / 16] switch
{
    'b' => (-45, -22 + beat % 32 / 16.0, 0), 'v' => (-20, -11, 1), _ => (-20, -12, 0)
});

internal sealed record PageTrack(string Id, string Name, string Genre, double Bpm, string Key, string Parts);
