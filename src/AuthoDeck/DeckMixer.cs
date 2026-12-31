namespace AuthoDeck;

/// <summary>Plays a mix score on two decks. The result stays in memory.</summary>
public static class DeckMixer
{
    public const int SampleRate = 48000;

    /// <summary>Below this speed change the pitch simply follows the tempo. That is hard to hear and keeps the sound untouched.</summary>
    private const double KeyLockFrom = 0.015;

    /// <summary>A track with its loudness correction, which <see cref="TrimKnob"/> turns into moves of the TRIM knob.</summary>
    /// <param name="Welcome">Extra gain at the start of the track, which slowly goes away.</param>
    public sealed record Source(TrackAudio Audio, BeatGrid Grid, double Trim, double Welcome = 1);

    /// <param name="BassDb">Bass level of the old and new track before, entering, after the swap and finished.</param>
    /// <param name="HitOffsetMs">How far apart the drum hits are while both tracks play. Null when they never overlap or one has no clear drums.</param>
    public sealed record Check(double[,] BassDb, double? HitOffsetMs, bool KeyLocked);

    /// <param name="Checks">One for each transition.</param>
    /// <param name="Lamps">The channel level lamps over the whole mix, see <see cref="LevelMeter"/>.</param>
    /// <param name="Gain">What the whole mix was turned down by.</param>
    public sealed record Result(float[] Stereo, double Peak, List<Check> Checks, byte[] Lamps, double Gain);

    public static Result Render(MixScore score, IReadOnlyList<Source> sources)
    {
        score = TrimKnob.Show(score, sources);
        sources = StemPlay.Apply(score, sources);
        var frames = (int)(score.SecondsAt(score.Beats) * SampleRate);
        var mix = new float[frames * 2];
        var tapes = new Tape[score.Tracks.Count];
        var meter = new LevelMeter(frames);
        var adding = new object();
        Parallel.For(0, tapes.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, t =>
        {
            var track = score.Tracks[t];
            var tape = tapes[t] = Play(score, track, sources[t], frames);
            Channel channel = new($"ch{track.Deck}", tape);
            var echo = new Effects(track.Deck);
            // The echo rings on after the track, so each deck is followed for eight more beats.
            var length = Math.Min(frames - tape.First, tape.Left.Length + (int)(8 * 60 / score.BpmAt(track.ToBeat) * SampleRate));
            var part = new float[length * 2];
            var level = new LevelMeter.Reading(tape.First, length);
            for (var i = 0; i < length; i++)
            {
                if (i % 32 == 0)
                {
                    var beat = score.BeatAt((double)(tape.First + i) / SampleRate);
                    channel.Set(score, beat);
                    echo.Set(score, beat);
                }
                var a = channel.Next(i);
                level.Add(i, channel.Power);
                var tail = echo.Next(a.Left, a.Right);
                part[2 * i] = (float)(a.Left + tail.Left);
                part[2 * i + 1] = (float)(a.Right + tail.Right);
                if (i % 480 == 0) tape.BassPower.Add(0);
                tape.BassPower[^1] += a.BassPower / 480;
            }
            lock (adding)
            {
                for (var i = 0; i < part.Length; i++) mix[2 * tape.First + i] += part[i];
                meter.Add(track.Deck, level);
            }
        });

        var peak = 0f;
        foreach (var s in mix) peak = Math.Max(peak, Math.Abs(s));
        var gain = Math.Min(1, 0.89f / Math.Max(peak, 1e-6f)); // keep 1 dB clear of distortion
        for (var i = 0; i < mix.Length; i++) mix[i] *= gain;

        // Short fades stop clicks at the very start and end.
        var fade = SampleRate / 2;
        for (var i = 0; i < fade; i++)
            for (var c = 0; c < 2; c++)
            {
                mix[2 * i + c] *= (float)i / fade;
                mix[mix.Length - 1 - 2 * i - c] *= (float)i / fade;
            }

        List<Check> checks = [];
        foreach (var t in score.Transitions)
        {
            Tape one = tapes[t.From], two = tapes[t.To];
            double[] edges = [t.Enter - 16, t.Enter, t.Swap, t.Gone, Math.Min(t.Gone + 16, score.Beats)];
            var db = new double[2, 4];
            for (var q = 0; q < 4; q++)
            {
                db[0, q] = Bass(one, edges[q], edges[q + 1]);
                db[1, q] = Bass(two, edges[q], edges[q + 1]);
            }
            checks.Add(new Check(db, t.Gone - t.Enter >= 4 && !StemPlay.VoiceAlone(score, t) ? HitOffset(score, t, one, two) : null, one.Locked || two.Locked));
        }
        return new Result(mix, peak * gain, checks, meter.Lamps(), gain);

        double Bass(Tape tape, double from, double to)
        {
            if (to <= from) return double.NaN;
            int a = (int)((score.SecondsAt(from) * SampleRate - tape.First) / 480), b = (int)((score.SecondsAt(to) * SampleRate - tape.First) / 480);
            double sum = 0;
            for (var i = Math.Max(0, a); i < Math.Min(b, tape.BassPower.Count); i++) sum += tape.BassPower[i];
            return 10 * Math.Log10(sum / Math.Max(1, b - a) * gain * gain + 1e-9);
        }
    }

    /// <summary>A track as it leaves the deck: at the tempo of the mix, before the fader and EQ. First is its place in the mix.</summary>
    private sealed record Tape(int First, float[] Left, float[] Right, bool Locked)
    {
        public List<double> BassPower { get; } = []; // after the fader and EQ, every 10 ms
    }

    private static Tape Play(MixScore score, DeckTrack deck, Source track, int frames)
    {
        // The deck starts a few milliseconds early to keep the first hit whole.
        // A scratch or a saved place can be heard even before that.
        var first = Math.Max(0, (int)((score.SecondsAt(score.FirstSound(deck)) - 0.02) * SampleRate));
        var runs = Math.Max(0, (int)((score.SecondsAt(deck.FromBeat) - 0.02) * SampleRate)) - first;
        var length = Math.Min(frames, (int)(score.SecondsAt(deck.ToBeat) * SampleRate)) - first;
        double Place(double seconds) => deck.SourceSeconds(score.LoopedBeat(deck, score.BeatAt(seconds + (double)first / SampleRate)));
        var speeds = new[] { deck.FromBeat, deck.ToBeat }.Concat(score.Tempo.Select(t => t.Beat).Where(b => b > deck.FromBeat && b < deck.ToBeat))
            .Select(b => deck.Speed(score.BpmAt(Math.Min(b, deck.ToBeat - 0.001))));
        var locked = speeds.Any(s => Math.Abs(s - 1) > KeyLockFrom);
        float[] left, right;
        if (locked) (left, right) = KeyLock.Render(track.Audio, length, Place, track.Grid);
        else
        {
            (left, right) = (new float[length], new float[length]);
            // Where a loop jumps back, the old sound fades out for 3 ms under the new one.
            const int join = 144;
            double last = double.NaN, leaving = 0;
            var since = join;
            for (var i = 0; i < length; i++)
            {
                var p = Place((double)i / SampleRate) * track.Audio.SampleRate;
                if (Math.Abs(p - last) > 100) (leaving, since) = (last + 1, 0);
                last = p;
                float l = TrackAudio.At(track.Audio.Left, p), r = TrackAudio.At(track.Audio.Right, p);
                if (since < join)
                {
                    var open = (float)since / join;
                    var old = leaving + since++;
                    l = l * open + TrackAudio.At(track.Audio.Left, old) * (1 - open);
                    r = r * open + TrackAudio.At(track.Audio.Right, old) * (1 - open);
                }
                (left[i], right[i]) = (l, r);
            }
        }
        if (score.Stop(deck) is { } stop) StopRecord(score, deck, track.Audio, stop, first, left, right);
        const int ramp = 480;
        Array.Clear(left, 0, runs);
        Array.Clear(right, 0, runs);
        for (var i = 0; i < Math.Min(ramp, length); i++)
        {
            var open = (float)i / ramp;
            if (deck.FromBeat > 0 && runs + i < length) (left[runs + i], right[runs + i]) = (left[runs + i] * open, right[runs + i] * open);
            if (deck.ToBeat < score.Beats) (left[length - 1 - i], right[length - 1 - i]) = (left[length - 1 - i] * open, right[length - 1 - i] * open);
        }
        HandPlay.Play(score, deck, track, first, length, left, right);
        return new Tape(first, left[..length], right[..length], locked);
    }

    /// <summary>The record slows down and stops, or a hand spins it back. Here the pitch moves with the speed, as it should.</summary>
    private static void StopRecord(MixScore score, DeckTrack deck, TrackAudio audio, (double From, double To, bool Spin) stop, int first, float[] left, float[] right)
    {
        double start = score.SecondsAt(stop.From), length = score.SecondsAt(stop.To) - start;
        var place = deck.SourceSeconds(score.LoopedBeat(deck, stop.From)) * audio.SampleRate;
        var step = deck.Speed(score.BpmAt(stop.From)) * audio.SampleRate / SampleRate;
        const int join = 144; // 3 ms
        for (var i = Math.Max(0, (int)(start * SampleRate) - first); i < left.Length; i++)
        {
            var time = (double)(first + i) / SampleRate - start;
            var x = time / length;
            if (x >= 1) (left[i], right[i]) = (0, 0);
            else
            {
                // A spin turns round within a tenth of its time, runs back at four times the speed and slows down.
                var speed = !stop.Spin ? 1 - x : x < 0.1 ? 1 - 50 * x : -4 * Math.Pow((1 - x) / 0.9, 1.5);
                place += speed * step;
                var open = (float)Math.Clamp(time * SampleRate / join, 0, 1);
                var quiet = (float)Math.Min(1, Math.Abs(speed) * 5); // a record that hardly moves makes no sound
                left[i] = left[i] * (1 - open) + TrackAudio.At(audio.Left, place) * open * quiet;
                right[i] = right[i] * (1 - open) + TrackAudio.At(audio.Right, place) * open * quiet;
            }
        }
    }

    /// <summary>
    /// How far the crossfader opens a channel. It has the sharp curve that scratching needs: both channels are fully open in the
    /// middle and for half of the way to each side, and the other one closes near the end.
    /// </summary>
    public static double Crossfader(string channel, double at) => Math.Clamp((0.95 - (channel == "ch1" ? at : 1 - at)) / 0.2, 0, 1);

    private sealed class Channel(string name, Tape tape)
    {
        private readonly BassSplit _lowL = new(SampleRate), _lowR = new(SampleRate), _highL = new(SampleRate, 4000), _highR = new(SampleRate, 4000);
        private readonly Sweep _filterL = new(), _filterR = new();
        private double _trim, _fader, _bass, _mid, _high, _faderTarget, _bassTarget, _midTarget, _highTarget, _cross = 1, _crossTarget = 1;
        private bool _started;

        /// <summary>The sound of this moment before the fader, for the level lamps.</summary>
        public double Power { get; private set; }

        public void Set(MixScore score, double beat)
        {
            _trim = TrimKnob.Gain(score.ValueAt($"{name}.trim", beat));
            _faderTarget = Math.Pow(score.ValueAt($"{name}.fader", beat), 1.5) * _trim;
            _crossTarget = Crossfader(name, score.ValueAt("crossfader", beat));
            _bassTarget = Gain(score.ValueAt($"{name}.eq_low", beat));
            _midTarget = Gain(score.ValueAt($"{name}.eq_mid", beat));
            _highTarget = Gain(score.ValueAt($"{name}.eq_hi", beat));
            var cfx = Math.Clamp(score.ValueAt($"{name}.cfx", beat) * 2 - 1, -1, 1);
            _filterL.Set(cfx);
            _filterR.Set(cfx);
            if (!_started) _cross = _crossTarget;
            if (!_started) (_fader, _bass, _mid, _high, _started) = (_faderTarget, _bassTarget, _midTarget, _highTarget, true);

            static double Gain(double knob) => knob <= 0.5 ? Math.Pow(knob * 2, 2) : 1 + (knob - 0.5) * 2;
        }

        public (double Left, double Right, double BassPower) Next(int i)
        {
            _fader += (_faderTarget - _fader) * 0.005; // smooths knob steps, about 4 ms
            _bass += (_bassTarget - _bass) * 0.005;
            _mid += (_midTarget - _mid) * 0.005;
            _high += (_highTarget - _high) * 0.005;
            var (bl, l) = Side(_lowL, _highL, _filterL.Next(i < tape.Left.Length ? tape.Left[i] : 0));
            var (br, r) = Side(_lowR, _highR, _filterR.Next(i < tape.Right.Length ? tape.Right[i] : 0));
            _cross += (_crossTarget - _cross) * 0.01; // a cut is quicker, about 2 ms
            var level = _fader * _cross;
            Power = ((bl + l) * (bl + l) + (br + r) * (br + r)) / 2 * _trim * _trim;
            (bl, l, br, r) = (bl * level, l * level, br * level, r * level);
            return (bl + l, br + r, (bl * bl + br * br) / 2);
        }

        private (double Bass, double Upper) Side(BassSplit low, BassSplit high, double x)
        {
            var (bass, upper) = low.Next(x);
            var (mid, top) = high.Next(upper);
            return (bass * _bass, mid * _mid + top * _high);
        }
    }

    /// <summary>
    /// The CFX knob: right of the centre a high pass filter, from 20 Hz up to 3 kHz, left of it a low pass, from 20 kHz down to 80 Hz.
    /// It is a state variable filter, because its frequency can move without clicks. Off at 0.
    /// </summary>
    private sealed class Sweep
    {
        private double _g, _a, _s1, _s2, _wet, _wetTarget;
        private bool _dull;
        private const double K = 1.2;

        public void Set(double knob)
        {
            _wetTarget = Math.Abs(knob) > 0.005 ? 1 : 0;
            if (_wetTarget > 0) _dull = knob < 0; // while the filter fades out, it keeps its side
            _g = Math.Tan(_dull ? Math.PI * 20000 * Math.Pow(0.004, -Math.Min(knob, 0)) / SampleRate : Math.PI * 20 * Math.Pow(150, Math.Max(knob, 0)) / SampleRate);
            _a = 1 / (1 + _g * (_g + K));
        }

        public double Next(double x)
        {
            _wet += (_wetTarget - _wet) * 0.002;
            var v3 = x - _s2;
            var band = _a * (_s1 + _g * v3);
            var low = _s2 + _g * band;
            (_s1, _s2) = (2 * band - _s1, 2 * low - _s2);
            return x + (_dull ? low - x : x - K * band - low - x) * _wet;
        }
    }

    /// <summary>The mixer's Beat FX. The echo is half a beat apart, without bass, and rings on after the fader closes. The other effect is a reverb.</summary>
    private sealed class Effects(int deck)
    {
        private const double Feedback = 0.8;
        private readonly float[] _left = new float[SampleRate * 2], _right = new float[SampleRate * 2];
        private readonly BassSplit _cutL = new(SampleRate, 300), _cutR = new(SampleRate, 300);
        private int _at, _delay = SampleRate / 4;
        private double _send, _sendTarget, _out, _outTarget, _wet, _wetTarget;
        private readonly Room _room = new();

        public void Set(MixScore score, double beat)
        {
            // Each press switches the effect over.
            var presses = score.Presses("fx.on", beat);
            var reverb = score.Presses("fx.select", beat) % 2 == 1; // FX SELECT steps between echo and reverb
            // The channel switch points at 1, 2 or both.
            var on = presses % 2 == 1 && score.ValueAt("fx.channel", beat) is var channel && (deck == 1 ? channel != 0.5 : channel > 0.25);
            _sendTarget = on ? score.ValueAt("fx.depth", beat) : 0;
            _sendTarget = on && !reverb ? _sendTarget : 0;
            _wetTarget = on && reverb ? score.ValueAt("fx.depth", beat) : 0;
            _outTarget = on && !reverb ? 1 : 0;
            if (on && _send < 1e-4) _delay = Math.Clamp((int)(SampleRate * 30 / score.BpmAt(beat)), 1, _left.Length - 1);
        }

        public (double Left, double Right) Next(double left, double right)
        {
            _send += (_sendTarget - _send) * 0.002;
            _out += (_outTarget - _out) * 0.0002; // about 100 ms
            var from = (_at - _delay + _left.Length) % _left.Length;
            double l = _left[from], r = _right[from];
            // The sides change places with each repeat, which makes the echo wide.
            _left[_at] = (float)(_cutL.Next(left).Upper * _send + r * Feedback);
            _right[_at] = (float)(_cutR.Next(right).Upper * _send + l * Feedback);
            _at = (_at + 1) % _left.Length;
            _wet += (_wetTarget - _wet) * 0.0005;
            var (wetL, wetR) = _room.Next(_wet * (left + right) / 2);
            return (l * _out + wetL, r * _out + wetR);
        }
    }

    /// <summary>A large room without bass: comb filters for the tail, all-pass filters to blur it (Schroeder's design).</summary>
    private sealed class Room
    {
        private static readonly int[] Combs = [1687, 1601, 2053, 2251, 1777, 1933], Blurs = [241, 556];
        private readonly BassSplit _cut = new(SampleRate, 300);
        private readonly Line[][] _combs = [.. new[] { 0, 37 }.Select(o => Combs.Select(n => new Line(n + o)).ToArray())];
        private readonly Line[][] _blurs = [.. new[] { 0, 23 }.Select(o => Blurs.Select(n => new Line(n + o)).ToArray())];

        public (double Left, double Right) Next(double x)
        {
            x = _cut.Next(x).Upper;
            return (Side(0, x), Side(1, x));
        }

        private double Side(int side, double x)
        {
            double sum = 0;
            foreach (var c in _combs[side])
            {
                var y = c.Read;
                c.Dull += (y - c.Dull) * 0.7; // walls swallow the highs
                c.Write(x + c.Dull * 0.9);
                sum += y;
            }
            sum *= 0.3;
            foreach (var b in _blurs[side])
            {
                var y = b.Read;
                b.Write(sum + y * 0.5);
                sum = y - sum * 0.5;
            }
            return sum;
        }

        private sealed class Line(int length)
        {
            private readonly double[] _data = new double[length];
            private int _at;
            public double Dull;
            public double Read => _data[_at];
            public void Write(double v)
            {
                _data[_at] = v;
                _at = (_at + 1) % _data.Length;
            }
        }
    }

    /// <summary>
    /// Overlays the beats of the overlap for each deck and compares where the drums click.
    /// Null when one of the tracks has no clear drums there.
    /// </summary>
    private static double? HitOffset(MixScore score, Transition t, Tape one, Tape two)
    {
        const int step = SampleRate / 2000, reach = 80; // half milliseconds, 40 ms each way
        return Click(one) is { } a && Click(two) is { } b ? (b - a) / 2.0 : null;

        int? Click(Tape tape)
        {
            int from = (int)(score.SecondsAt(t.Enter - 1) * SampleRate), to = (int)(score.SecondsAt(t.Gone) * SampleRate);
            double At(int i) => i - tape.First is var n and >= 0 && n < tape.Left.Length ? tape.Left[n] + tape.Right[n] : 0;
            var split = new BassSplit(SampleRate, 150);
            var level = new double[(to - from) / step];
            double smooth = 0;
            for (var i = 0; i < level.Length * step; i++)
            {
                smooth += (Math.Abs(split.Next(At(from + i)).Upper) - smooth) * 0.02;
                if (i % step == 0) level[i / step] = smooth;
            }
            var rise = new double[2 * reach];
            for (var beat = t.Enter; beat < t.Gone; beat++)
            {
                var first = (int)(score.SecondsAt(beat) * SampleRate - from) / step - reach;
                for (var k = 0; k < rise.Length; k++)
                    if (first + k >= 6 && first + k < level.Length) rise[k] += Math.Max(0, level[first + k] - level[first + k - 6]);
            }
            return rise.Max() > 3 * rise.Average() ? Array.IndexOf(rise, rise.Max()) : null;
        }
    }
}
