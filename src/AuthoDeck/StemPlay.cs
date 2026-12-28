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

    /// <summary>Is the music of one of the two tracks off during this transition? Then there are no drums to compare.</summary>
    public static bool VoiceAlone(MixScore score, Transition t) => score.Moves.Any(m => IsStem(m.Control) && m.Control.EndsWith("music") && m.To == 0 && m.Beat >= t.Enter - 8 && m.Beat < t.Gone);

    /// <summary>
    /// The score for the 3D deck. The DDJ-FLX4 has no buttons of its own for voices, but its pads can switch the parts of a song.
    /// As in Serato DJ Lite, they do that in the SAMPLER pad mode: pad 1 is the voice, 2 the melody, 3 the bass and 4 the drums, so the
    /// whole music takes pads 2, 3 and 4 together. A pad is lit while its part plays. Afterwards the pads go back to HOT CUE.
    /// </summary>
    public static MixScore ForDeck(MixScore score)
    {
        if (!score.Moves.Any(m => IsStem(m.Control))) return score;
        List<Move> moves = [.. score.Moves.Where(m => !IsStem(m.Control))];
        List<Lamp> lamps = [];
        foreach (var deck in score.Tracks.GroupBy(t => t.Deck))
        {
            var name = $"deck{deck.Key}";
            double loaded = 0, back = double.NaN; // when the deck got its track, and when its pads go back to HOT CUE
            Mode(0, false);
            Parts(0);
            foreach (var track in deck.OrderBy(t => t.FromBeat))
            {
                var stems = score.Moves.Where(m => IsStem(m.Control) && m.Control.StartsWith(name) && m.Beat >= loaded && m.Beat < track.ToBeat).OrderBy(m => m.Beat).ToList();
                if (stems.Count > 0)
                {
                    var ready = Math.Max(loaded, stems[0].Beat - PadsReady);
                    // Two such moves in a row: the pads stay as they are.
                    if (!(back >= ready)) { Back(); Press("mode_sampler", ready, $"Set the pads of deck {deck.Key} to SAMPLER. Now they switch the parts of the song."); Mode(ready, true); }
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
                    if (!whole) Parts(track.ToBeat);
                    back = (whole ? stems[^1].Beat : track.ToBeat) + PadsReady;
                }
                loaded = track.ToBeat;
            }
            Back();

            void Back()
            {
                if (double.IsNaN(back) || back >= score.Beats) return;
                Press("mode_hotcue", back, $"Set the pads of deck {deck.Key} back to HOT CUE.");
                Mode(back, false);
            }
            void Press(string button, double beat, string say) => moves.Add(new($"{name}.{button}", beat, 0.5, 0, 1, say));
            void Parts(double beat) => lamps.AddRange(Enumerable.Range(1, 4).Select(pad => new Lamp($"{name}.pad{pad}", beat, true)));
            void Mode(double beat, bool parts)
            {
                lamps.Add(new($"{name}.mode_hotcue", beat, !parts));
                lamps.Add(new($"{name}.mode_sampler", beat, parts));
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
