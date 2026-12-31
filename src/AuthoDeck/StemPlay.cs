namespace AuthoDeck;

/// <summary>
/// Plays the voice and the music of a deck at different levels, with the controls deck1.voice, deck1.music, deck2.voice and
/// deck2.music. 1 is the normal level and 0 is silent. A newly loaded track always starts with both at 1, so nothing has to be put back.
/// </summary>
public static class StemPlay
{
    public static readonly string[] Knobs = ["voice", "music"];
    private const double Step = 0.002;  // seconds between two looks at the controls
    private const double UnderMusic = 0.8; // a voice alone is 2 dB below the other music
    private const double MostLift = 4;     // +12 dB
    private const double PadsReady = 4;    // beats between the change of the pad mode and the pads
    private const double Smooth = 0.004; // seconds that a sudden change takes

    /// <summary>The same sources, with the voice or the music already turned down where the score says so.</summary>
    public static IReadOnlyList<DeckMixer.Source> Apply(MixScore score, IReadOnlyList<DeckMixer.Source> sources)
    {
        if (!score.Moves.Any(m => IsStem(m.Control))) return sources;
        return [.. sources.Select((s, i) => s with { Audio = Turn(score, i, sources) })];
    }

    public static bool IsStem(string control) => control.Split('.') is ["deck1" or "deck2", var name] && Knobs.Contains(name);

    /// <summary>Is the music of one of the two tracks off during this transition? Or does only a word of it play as notes? Then there are no drums to compare.</summary>
    public static bool VoiceAlone(MixScore score, Transition t) => score.Moves.Any(m => IsStem(m.Control) && m.Control.EndsWith("music") && m.To == 0 && m.Beat >= t.Enter - 8 && m.Beat < t.Gone)
        || score.Moves.Any(m => m.Semitones is not null && m.Beat >= t.Enter && m.Beat < t.Gone);

    /// <summary>
    /// The score for the 3D deck. The DDJ-FLX4 has no buttons of its own for voices, but its pads can switch the parts of a song.
    /// As in Serato DJ Lite, they do that in the SAMPLER pad mode: pad 1 is the voice, 2 the melody, 3 the bass and 4 the drums, so the
    /// whole music takes pads 2, 3 and 4 together. Afterwards the pads go back to HOT CUE.
    /// The same goes for other moves that the score says in one word, but that take other buttons on a real one, by Pioneer's manual:
    /// LOOP IN alone only marks a place, so a loop of a certain length is a pad in BEAT LOOP mode, and a loop that was saved earlier is
    /// a pad in HOT CUE mode. LOOP OUT moves the end of a running loop, so 4 BEAT/EXIT leaves it. In KEYBOARD mode pads 5 to 8 are
    /// 0 to +3 semitones, and pads 1 to 4 are +4 to +7. This changes only what the deck shows, never the sound.
    /// The lamps are those of a real one. The mode button that was pressed last stays lit. In HOT CUE a pad is lit while it holds a
    /// saved place of the song on its deck, in KEYBOARD all pads are lit, in SAMPLER a pad is lit while its part plays, and in BEAT LOOP the pad with the length of the running
    /// loop. IN and OUT are lit, and flash while a loop runs. The last two come from the FLX4 driver of Mixxx. SHIFT has no lamp.
    /// </summary>
    public static MixScore ForDeck(MixScore score)
    {
        List<Move> moves = [.. score.Moves.Where(m => !IsStem(m.Control) && !m.Control.EndsWith(".loop_in") && !m.Control.EndsWith(".loop_out") && m.Semitones is null)];
        List<Lamp> lamps = [];
        foreach (var deck in score.Tracks.GroupBy(t => t.Deck))
        {
            var name = $"deck{deck.Key}";
            double loaded = 0, back = double.NaN; // when the deck got its track, and when its pads go back to HOT CUE
            HashSet<int> saved = [], next;
            Mode(0, "hotcue");
            Flash(0, false); // IN and OUT are lit all the time
            foreach (var track in deck.OrderBy(t => t.FromBeat))
            {
                var mine = score.Moves.Where(m => m.Control.StartsWith(name) && m.Beat >= loaded && m.Beat < track.ToBeat).OrderBy(m => m.Beat).ToList();
                next = [.. mine.Where(m => m.Control.Contains(".pad") && m.Semitones is null).Select(m => m.Control[^1] - '0')];
                var notes = mine.Where(m => m.Semitones is not null).ToList();
                if (notes.Count > 0) next.Add(1); // the word
                var kept = mine.FirstOrDefault(m => m.Control.EndsWith("loop_in") && m.Ends is not null);
                var keptPad = Enumerable.Range(1, 8).First(pad => !next.Contains(pad));
                if (kept is not null) next.Add(keptPad);
                var firstCue = mine.FirstOrDefault(m => m.IsCue && m.Semitones is null || m == kept);
                if (back <= loaded) Back();
                // A new song brings its own saved places. Pads that still show something else follow when their mode ends.
                saved = next;
                if (double.IsNaN(back)) Saved(loaded);
                if (firstCue is not null) Back(firstCue.Beat - PadsReady);
                var stems = mine.Where(m => IsStem(m.Control)).ToList();
                if (stems.Count > 0)
                {
                    var ready = Math.Max(loaded, stems[0].Beat - PadsReady);
                    // Two such moves in a row: the pads stay as they are.
                    if (!(back >= ready)) { Back(); Press("mode_sampler", ready, $"Set the pads of deck {deck.Key} to SAMPLER. Now they switch the parts of the song."); Mode(ready, "sampler"); Pads(ready, [1, 2, 3, 4]); }
                    foreach (var m in stems)
                    {
                        int[] pads = m.Control.EndsWith("voice") ? [1] : [2, 3, 4];
                        // The words belong to the first pad, so that they are shown once.
                        foreach (var pad in pads)
                        {
                            Press($"pad{pad}", m.Beat, pad == pads[0] ? m.Say : "");
                            lamps.Add(new($"{name}.pad{pad}", m.Beat, m.To > 0));
                        }
                    }
                    // A new track starts with all of its parts.
                    var whole = Knobs.All(k => stems.LastOrDefault(m => m.Control.EndsWith(k)) is not { To: 0 });
                    if (!whole) Pads(track.ToBeat, [1, 2, 3, 4]);
                    back = (whole ? stems[^1].Beat : track.ToBeat) + PadsReady;
                }
                if (notes.Count > 0)
                {
                    Back(notes[0].Beat - PadsReady);
                    Pads(mine.Last(m => m.Control.EndsWith("mode_hotcue") && m.Beat < notes[0].Beat).Beat, [1, 2, 3, 4, 5, 6, 7, 8]);
                    back = track.ToBeat + PadsReady;
                    Keyboard(notes);
                }
                if (kept is not null) Press($"pad{keptPad}", kept.Beat, kept.Say, kept.Length);
                Loops(mine, track.ToBeat);
                loaded = track.ToBeat;
            }
            Back();

            // The notes on the pads they have on a real one. A tune that does not start at the pitch of the word moves all pads up or down first.
            void Keyboard(List<Move> notes)
            {
                // The tuning of the song puts the same fraction on every note.
                double word = Math.Round(notes[0].Semitones!.Value) - notes[0].Semitones!.Value;
                var steps = notes.Select(m => (int)Math.Round(m.Semitones!.Value + word)).ToList();
                // The pads reach eight semitones. The place that holds the most notes wins, and of those the one nearest to the usual place.
                var lowest = Enumerable.Range(-24, 49).OrderByDescending(low => steps.Count(s => s >= low && s < low + 8)).ThenBy(Math.Abs).First();
                if (lowest != 0)
                {
                    var hold = moves.FindLastIndex(m => m.Control == $"{name}.shift" && m.Beat < notes[0].Beat);
                    if (hold >= 0) moves[hold] = moves[hold] with { Length = notes[0].Beat - 1.5 - moves[hold].Beat };
                    Press(lowest > 0 ? "pad7" : "pad8", notes[0].Beat - 2.5, $"Still with SHIFT: press pad {(lowest > 0 ? 7 : 8)} until the pads play from {lowest:+0;-0} to {lowest + 7:+0;-0;0} semitones.");
                }
                if (steps.Any(s => s < lowest || s > lowest + 7)) notes[0] = notes[0] with { Say = notes[0].Say + " It is wider than eight pads, so on a real deck some notes also need SHIFT with pad 7 or 8." };
                foreach (var (m, step) in notes.Zip(steps))
                {
                    var place = Math.Clamp(step - lowest, 0, 7); // a note beyond the pads shows on the nearest one
                    moves.Add(m with { Control = $"{name}.pad{(place < 4 ? place + 5 : place - 3)}" });
                }
            }

            void Loops(List<Move> mine, double end)
            {
                var all = mine.Where(m => m.Control.Contains(".loop_")).ToList();
                var free = all.Where(m => m.Control.EndsWith("loop_in") && m.Ends is null).ToList();
                if (free.Count > 0)
                {
                    var ready = Math.Max(loaded, free[0].Beat - 2 * PadsReady); // early, because the hands are busy just before a loop
                    if (back < ready) Back(); else back = double.NaN; // the new mode takes over from the last one
                    Press("shift", ready, "Hold SHIFT...", 1);
                    Press("mode_beatjump", ready + 0.5, "...and press BEAT JUMP. In BEAT LOOP mode each pad starts a loop of its own length.");
                    Mode(ready + 0.5, "beatjump");
                    Pads(ready + 0.5, []);
                    back = end + PadsReady;
                }
                double length = 0; // beats of the loop that runs, 0 for none
                foreach (var m in all)
                {
                    var was = length;
                    if (m.Control.EndsWith("loop_half")) length /= 2;
                    else if (m.Control.EndsWith("loop_double")) length *= 2;
                    else if (m.Control.EndsWith("loop_in")) length = m.Beats!.Value;
                    else length = m.Control.EndsWith("loop_out") || length > 0 ? 0 : 4;
                    if (free.Contains(m)) Press($"pad{LoopPad(length) ?? throw new InvalidOperationException($"No pad makes a loop of {length} beats.")}", m.Beat, m.Say, m.Length);
                    if (m.Control.EndsWith("loop_out")) Press("loop_4beat", m.Beat, m.Say, m.Length);
                    if (free.Count > 0 && m.Beat >= free[0].Beat) Pads(m.Beat, LoopPad(length) is { } lit ? [lit] : []);
                    if (was > 0 != length > 0) Flash(m.Beat, length > 0);
                }
                if (length > 0) Flash(end, false);
                if (length > 0 && free.Count > 0) Pads(end, []);
            }
            // The pads of BEAT LOOP mode: 1/4, 1/2, 1, 2, 4, 8, 16 and 32 beats.
            static int? LoopPad(double beats) => Math.Log2(beats) + 3 is var pad and >= 1 and <= 8 && pad == Math.Floor(pad) ? (int)pad : null;
            void Flash(double beat, bool on)
            {
                foreach (var button in new[] { "loop_in", "loop_out" }) lamps.Add(new($"{name}.{button}", beat, true, on));
            }

            void Back(double latest = double.MaxValue)
            {
                if (double.IsNaN(back) || back >= score.Beats) return;
                var beat = Math.Min(back, latest);
                Press("mode_hotcue", beat, $"Set the pads of deck {deck.Key} back to HOT CUE.");
                Mode(beat, "hotcue");
                Saved(beat);
                back = double.NaN;
            }
            void Press(string button, double beat, string say, double length = 0.5) => moves.Add(new($"{name}.{button}", beat, length, 0, 1, say));
            void Saved(double beat) => Pads(beat, saved);
            void Pads(double beat, ICollection<int> lit) => lamps.AddRange(Enumerable.Range(1, 8).Select(pad => new Lamp($"{name}.pad{pad}", beat, lit.Contains(pad))));
            void Mode(double beat, string mode)
            {
                foreach (var button in new[] { "hotcue", "beatjump", "sampler" }) lamps.Add(new($"{name}.mode_{button}", beat, button == mode));
            }
        }
        return new(score.Bpm, score.Beats, score.Tracks, score.Transitions, score.Tempo, score.Start, [.. moves.OrderBy(m => m.Beat)]) { Lamps = [.. lamps.OrderBy(l => l.Beat)] };
    }

    private static TrackAudio Turn(MixScore score, int index, IReadOnlyList<DeckMixer.Source> sources)
    {
        var (track, audio) = (score.Tracks[index], sources[index].Audio);
        // The levels at even steps through the part of the track that plays.
        double begin = track.SourceSeconds(track.FromBeat), end = track.SourceSeconds(track.ToBeat);
        var count = (int)((end - begin) / Step) + 1;
        double[] voice = new double[count], music = new double[count];
        // Moves count from the moment the last track has left this deck.
        var since = score.Tracks.Where(t => t.Deck == track.Deck && t.FromBeat < track.FromBeat).Select(t => t.ToBeat).DefaultIfEmpty(double.MinValue).Max();
        var moves = Knobs.ToDictionary(k => k, k => score.Moves.Where(x => x.Control == $"deck{track.Deck}.{k}" && x.Beat >= since && x.Beat < track.ToBeat).OrderBy(x => x.Beat).ToList());
        double Level(string knob, double beat)
        {
            double value = 1;
            foreach (var x in moves[knob])
            {
                if (beat < x.Beat) break;
                value = beat >= x.Beat + x.Length ? x.To : x.From + (x.To - x.From) * (beat - x.Beat) / x.Length;
            }
            return value;
        }
        for (var n = 0; n < count; n++)
        {
            var beat = track.FromBeat + n * Step * track.Bpm / 60 / track.BeatsPerBeat;
            (voice[n], music[n]) = (Level("voice", beat), Level("music", beat));
        }
        var changed = Enumerable.Range(0, count).Where(n => voice[n] != 1 || music[n] != 1).ToList();
        if (changed.Count == 0) return audio;

        // Only where the two levels differ does the voice have to be separated. A track can have such a stretch at its start and at its end.
        List<(int From, int To)> stretches = [];
        foreach (var n in changed.Where(n => voice[n] != music[n]))
            if (stretches.Count > 0 && (n - stretches[^1].To) * Step < 1) stretches[^1] = (stretches[^1].From, n);
            else stretches.Add((n, n));
        var parts = stretches.Select(x =>
        {
            var part = VoiceSplitter.Split(audio, begin + x.From * Step - 0.05, begin + x.To * Step + 0.05);
            double Beat(int n) => track.FromBeat + n * Step * track.Bpm / 60 / track.BeatsPerBeat;
            return (Part: part, Lift: Lift(score, index, sources, part, Beat(x.From), Beat(x.To)));
        }).ToList();

        float[] left = [.. audio.Left], right = [.. audio.Right];
        var rate = audio.SampleRate;
        double v = voice[changed[0]], m = music[changed[0]];
        if (changed[0] > 0) (v, m) = (1, 1);
        var at = 0;
        var pull = 1 - Math.Exp(-1 / (Smooth * rate));
        for (var i = Math.Max(0, (int)((begin + changed[0] * Step) * rate)); i < left.Length; i++)
        {
            var n = (int)(((double)i / rate - begin) / Step);
            var (toVoice, toMusic) = n < count ? (voice[Math.Max(0, n)], music[Math.Max(0, n)]) : (1, 1);
            v += (toVoice - v) * pull;
            m += (toMusic - m) * pull;
            while (at + 1 < parts.Count && i >= parts[at + 1].Part.First) at++;
            var (part, lift) = at < parts.Count ? parts[at] : (null, 1);
            var own = part is null ? -1 : i - part.First;
            // The voice is only louder while its own music is away.
            var extra = own >= 0 && own < part!.Left.Length ? v - m + Math.Max(0, v - m) * (lift - 1) : 0;
            left[i] = (float)(left[i] * m + (extra == 0 ? 0 : extra * part!.Left[own]));
            right[i] = (float)(right[i] * m + (extra == 0 ? 0 : extra * part!.Right[own]));
        }
        return new TrackAudio { SampleRate = rate, Left = left, Right = right };
    }

    /// <summary>
    /// A voice that sat well in its own song is easily lost in another one. This is how much louder it has to be to stay
    /// just under the music of the other deck.
    /// </summary>
    /// <param name="from">The beat of the mix where the voice is alone for the first time, and to is the last one.</param>
    private static double Lift(MixScore score, int index, IReadOnlyList<DeckMixer.Source> sources, VoicePart voice, double from, double to)
    {
        // The track that plays with it for the longest time.
        var other = Enumerable.Range(0, score.Tracks.Count).Where(i => i != index).MaxBy(i => Math.Min(to, score.Tracks[i].ToBeat) - Math.Max(from, score.Tracks[i].FromBeat));
        var (deck, source) = (score.Tracks[other], sources[other]);
        double first = deck.SourceSeconds(Math.Max(from, deck.FromBeat)), last = deck.SourceSeconds(Math.Min(to, deck.ToBeat));
        if (last - first < 1) return 1;
        var music = LoudnessMeter.Level(source.Audio, first, last) * source.Trim;
        var sung = LoudnessMeter.Level(new TrackAudio { SampleRate = sources[index].Audio.SampleRate, Left = voice.Left, Right = voice.Right }, 0, double.MaxValue) * sources[index].Trim;
        return sung > 0 ? Math.Clamp(music * UnderMusic / sung, 1, MostLift) : 1;
    }
}
