using System.Diagnostics;
using System.Text.Json;
using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Components;
using SoundFlow.Enums;
using SoundFlow.Providers;
using SoundFlow.Structs;

namespace AuthoDeck;

/// <summary>
/// Before the mix starts, prepares up to three versions of every transition, plays them in the headphones and lets a person choose.
/// Each choice is written to a file, so that the ranking can learn from it later.
/// </summary>
public static class Preflight
{
    private const int Versions = 3;
    public const double Enough = 8;      // seconds of listening that make a choice count
    private const double MaxExtraCost = 12; // versions much worse than the best one are not worth hearing

    /// <param name="sides">The tracks in playing order.</param>
    /// <param name="render">Turns a plan for two tracks into sound.</param>
    /// <param name="headphones">The output for previews, or null for the default one.</param>
    /// <param name="silent">Ask without playing anything.</param>
    /// <param name="energy">The moment of the party, see PartyEnergy.</param>
    /// <param name="choicesFile">Where the choices are kept.</param>
    public static SetBuilder.Set Run(SetBuilder.Set set, Func<Plan, Side, Side, (MixScore Score, float[] Stereo)> render, int? headphones, bool silent, string choicesFile, string energy = "off")
    {
        using var booth = silent ? null : new Booth(headphones);
        List<Side> sides = [set.Sides[0]];
        List<Plan> plans = [];
        var auto = false;
        Console.WriteLine($"\nPreflight: {set.Plans.Count} transition{(set.Plans.Count == 1 ? "" : "s")}. Previews play in {(silent ? "no output (silent)" : booth!.Name)}.");
        Console.WriteLine("Keys: 1-3 hear a version, S stop, Enter take the last one you heard, A let the program choose the rest.");

        for (var i = 0; i < set.Plans.Count; i++)
        {
            Side one = set.Sides[i], two = set.Sides[i + 1];
            var options = Offer(sides, plans, set.Sides, energy);
            if (options.Count == 0) throw new InvalidOperationException($"After these choices there is no way from {one.Track} to {two.Track}. Run the preflight again and pick another version.");
            var chosen = 0;
            if (!auto)
            {
                Console.WriteLine($"\n{i + 1} of {set.Plans.Count}: {one.Track}  ->  {two.Track}");
                for (var n = 0; n < options.Count; n++)
                    Console.WriteLine($"  {n + 1}  {options[n].Plan.Trick,-20} {(n == 0 ? "best guess  " : $"cost +{options[n].Cost - options[0].Cost:0.0}".PadRight(12))} {(TechniqueLibrary.Trusted(options[n].Plan.Trick) ? "" : "NEW: ")}{options[n].Plan.Reason}");
                var sounds = options.AsParallel().AsOrdered().Select(o => Excerpt(render(o.Plan, one, two))).ToList();
                (chosen, auto, var heard) = Ask(booth, sounds);
                Console.WriteLine($"  Taken: {options[chosen].Plan.Trick}");
                if (!auto)
                {
                    Remember(choicesFile, one, two, options, chosen, heard);
                    if (heard[chosen] >= Enough) TechniqueLibrary.Trust(options[chosen].Plan.Trick);
                }
            }
            sides.Add(two);
            plans.Add(options[chosen].Plan);
        }
        return new SetBuilder.Set(sides, plans, 0);
    }

    /// <summary>Up to three different versions of the next transition, best first. Empty when there is none.</summary>
    /// <param name="sides">The tracks up to now.</param>
    /// <param name="plans">The transitions up to now.</param>
    /// <param name="all">All tracks of the set in order.</param>
    public static List<(Plan Plan, double Cost)> Offer(List<Side> sides, List<Plan> plans, List<Side> all, string energy)
    {
        var next = all[sides.Count];
        var options = SetBuilder.Options(sides, plans, next, PartyEnergy.At(energy, plans.Count, all.Count - 1), untested: true);
        // A version only counts when the rest of the set can still be played after it.
        return options.Count == 0 ? options : Different([.. options.Where(o => CanFinish([.. sides, next], [.. plans, o.Plan], all)).DefaultIfEmpty(options[0])]);
    }

    /// <summary>Techniques that were listened to and picked in earlier preflights may be used without asking from now on.</summary>
    public static void Recall(string choicesFile)
    {
        if (!File.Exists(choicesFile)) return;
        foreach (var line in File.ReadLines(choicesFile).Where(l => l.Length > 0))
        {
            try
            {
                using var choice = JsonDocument.Parse(line);
                var version = choice.RootElement.GetProperty("versions")[choice.RootElement.GetProperty("chosen").GetInt32()];
                if (version.TryGetProperty("heardSeconds", out var heard) && heard.GetDouble() >= Enough) TechniqueLibrary.Trust(version.GetProperty("trick").GetString()!);
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
            {
                Console.WriteLine($"A line of {choicesFile} could not be read and was skipped.");
            }
        }
    }

    /// <summary>
    /// The best few, best first. The last one makes room for a technique that nobody has judged yet. If there is none,
    /// a creators' move or a jump takes that place, so that there is a real choice.
    /// </summary>
    private static List<(Plan Plan, double Cost)> Different(List<(Plan Plan, double Cost)> options)
    {
        var worth = options.Where((o, n) => n == 0 || o.Cost <= options[0].Cost + MaxExtraCost).ToList();
        // The best guess is always something that has proved itself.
        var first = Math.Max(0, worth.FindIndex(o => TechniqueLibrary.Trusted(o.Plan.Trick)));
        var best = worth[first..].Take(1).Concat(worth.Where((_, n) => n != first)).Take(Versions).ToList();
        if (best.Count < Versions || best.Any(o => !TechniqueLibrary.Trusted(o.Plan.Trick))) return best;
        var other = worth.FindIndex(o => !TechniqueLibrary.Trusted(o.Plan.Trick));
        if (other < 0 && best.All(o => TechniqueLibrary.Get(o.Plan.Trick).Sources.Length == 0)) other = worth.FindIndex(o => TechniqueLibrary.Get(o.Plan.Trick).Sources.Length > 0);
        if (other < 0 && best.All(o => o.Plan.Overlap > 0)) other = worth.FindIndex(o => o.Plan.Overlap == 0);
        if (other >= 0) best[^1] = worth[other];
        return best;
    }

    private static bool CanFinish(List<Side> sides, List<Plan> plans, List<Side> all)
    {
        while (sides.Count < all.Count)
        {
            var next = all[sides.Count];
            if (SetBuilder.Options(sides, plans, next) is not [var (plan, _), ..]) return false;
            sides.Add(next);
            plans.Add(plan);
        }
        return true;
    }

    /// <summary>From 16 beats before the new track until 16 beats after the old one is gone.</summary>
    public static float[] Excerpt((MixScore Score, float[] Stereo) mix)
    {
        int At(double beat) => 2 * (int)(mix.Score.SecondsAt(beat) * DeckMixer.SampleRate);
        // A wordplay loop starts earlier than other transitions.
        var start = mix.Score.Trick == "wordplay-loop" ? Math.Min(mix.Score.Enter - 16, mix.Score.Moves[0].Beat - 8) : mix.Score.Enter - 16;
        int from = At(start), to = Math.Min(mix.Stereo.Length, At(mix.Score.Gone + 16));
        var part = mix.Stereo[from..to];
        var fade = DeckMixer.SampleRate / 4;
        for (var i = 0; i < fade; i++)
            for (var c = 0; c < 2; c++)
            {
                part[2 * i + c] *= (float)i / fade;
                part[part.Length - 1 - 2 * i - c] *= (float)i / fade;
            }
        return part;
    }

    private static (int Chosen, bool Auto, double[] Heard) Ask(Booth? booth, List<float[]> sounds)
    {
        var current = 0;
        var heard = new double[sounds.Count]; // seconds, at most one full play each time
        var clock = new Stopwatch();
        Play(0);
        while (true)
        {
            switch (ReadKey())
            {
                case var key when key >= '1' && key < '1' + sounds.Count: Play(key - '1'); break;
                case 's' or ' ': Stop(); break;
                case '\r' or '\n': Stop(); return (current, false, heard);
                case 'a': Stop(); return (0, true, heard);
                case '\0': return (0, true, heard); // the input has ended
            }
        }

        void Play(int n)
        {
            Stop();
            current = n;
            Console.WriteLine($"  Version {n + 1}, {sounds[n].Length / 2.0 / DeckMixer.SampleRate:0} seconds");
            if (booth is null) return;
            booth.Play(sounds[n]);
            clock.Restart();
        }

        void Stop()
        {
            booth?.Stop();
            heard[current] += Math.Min(clock.Elapsed.TotalSeconds, sounds[current].Length / 2.0 / DeckMixer.SampleRate);
            clock.Reset();
        }

        static char ReadKey()
        {
            if (!Console.IsInputRedirected) return char.ToLowerInvariant(Console.ReadKey(intercept: true).KeyChar);
            return Console.Read() is var c and >= 0 ? char.ToLowerInvariant((char)c) : '\0';
        }
    }

    /// <summary>Writes down which version a person took and how many seconds of each one they heard.</summary>
    public static void Remember(string file, Side one, Side two, List<(Plan Plan, double Cost)> options, int chosen, double[] heard)
    {
        var line = JsonSerializer.Serialize(new
        {
            time = DateTimeOffset.Now,
            from = Describe(one),
            to = Describe(two),
            chosen,
            versions = options.Select((o, n) => new { o.Plan.Trick, o.Plan.Overlap, o.Plan.Exit, o.Plan.Entry, o.Plan.Ratio, o.Plan.CutMids, o.Plan.VoiceClash, o.Cost, heardSeconds = Math.Round(heard[n], 1) })
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        File.AppendAllText(file, line + Environment.NewLine);

        static object Describe(Side s) => new { s.Track.Id, name = s.Track.ToString(), s.Track.Genre, Key = s.Key?.Name ?? s.Track.Key, s.Grid.Bpm };
    }

    /// <summary>The headphone output. One preview plays at a time.</summary>
    public sealed class Booth : IDisposable
    {
        private readonly MiniAudioEngine _engine = new();
        private readonly AudioPlaybackDevice _output;
        private readonly AudioFormat _format = new() { Format = SampleFormat.F32, Channels = 2, SampleRate = DeckMixer.SampleRate, Layout = ChannelLayout.Stereo };
        private SoundPlayer? _player;
        private RawDataProvider? _source;

        public string Name { get; }

        public Booth(int? index)
        {
            _engine.UpdateAudioDevicesInfo();
            var devices = _engine.PlaybackDevices;
            if (devices.Length == 0) throw new InvalidOperationException("No audio output was found.");
            if (index is { } n && (n < 0 || n >= devices.Length)) throw new ArgumentException($"There is no output {n}. Use --devices to see the list.");
            DeviceInfo? device = index is { } i ? devices[i] : null;
            Name = device?.Name ?? devices.Where(d => d.IsDefault).Select(d => d.Name).FirstOrDefault() ?? "the default output";
            _output = _engine.InitializePlaybackDevice(device, _format);
            _output.Start();
        }

        public void Play(float[] stereo)
        {
            Stop();
            _source = new RawDataProvider(stereo, DeckMixer.SampleRate);
            _player = new SoundPlayer(_engine, _format, _source);
            _output.MasterMixer.AddComponent(_player);
            _player.Play();
        }

        public void Stop()
        {
            if (_player is null) return;
            _player.Stop();
            _output.MasterMixer.RemoveComponent(_player);
            _player.Dispose();
            _source!.Dispose();
            (_player, _source) = (null, null);
        }

        public void Dispose()
        {
            Stop();
            _output.Stop();
            _output.Dispose();
            _engine.Dispose();
        }
    }
}
