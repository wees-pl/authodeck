namespace AuthoDeck;

/// <summary>
/// What a DJ plays by hand on a deck: scratches with the jog wheel, and pads that jump to saved places or play a word as notes.
/// It is laid over the sound of the deck.
///   A scratch moves the record under the hand. Between two strokes the hand holds it still, and after the last one it plays on from there.
///   A pad jumps to its place and plays on from there. While the deck has not started yet, it only sounds while the pad is held.
///   A pad with semitones plays only the voice, higher or lower, and always stops when it is let go.
/// </summary>
public static class HandPlay
{
    private const int Rate = DeckMixer.SampleRate, Join = 144; // 3 ms
    private const double Release = 0.03; // seconds that a note takes to fade out
    private const double Thump = 110;    // Hz. The words that are used lie above this
    private const double Hand = 1.4;     // short strokes sound quieter than a song that runs, so the DJ turns them up
    private const int Soft = 480;        // 10 ms for the start of a note, which has no drum to hide a click

    /// <param name="first">The place of the first sample in the mix.</param>
    public static void Play(MixScore score, DeckTrack deck, DeckMixer.Source track, int first, int length, float[] left, float[] right)
    {
        var hands = score.Hands(deck);
        if (hands.Count == 0) return;
        int At(double beat) => Math.Clamp((int)(score.SecondsAt(beat) * Rate) - first, 0, length);
        var start = Math.Max(0, (int)((score.SecondsAt(deck.FromBeat) - 0.02) * Rate) - first);
        double behind = 0; // how many beats the deck is away from where it would be without hands
        double held = hands[0].Beat; // the place under the hand
        for (var n = 0; n < hands.Count; n++)
        {
            var m = hands[n];
            var waiting = m.Beat < deck.FromBeat;
            var end = waiting ? deck.FromBeat : deck.ToBeat;
            if (n + 1 < hands.Count) end = Math.Min(end, hands[n + 1].Beat);
            // Before the deck starts, its record rests on the place where it will start.
            var here = waiting ? deck.FromBeat : m.Beat + behind;
            int from = At(m.Beat), to = waiting && end >= deck.FromBeat ? start : At(end);
            // The next move fades in over what is there, and that must not be the song without hands.
            var next = n + 1 < hands.Count && end == hands[n + 1].Beat ? Math.Min(to + Math.Max(Soft, Join), length) : to;
            Array.Clear(left, to, next - to);
            Array.Clear(right, to, next - to);
            if (m.IsStroke)
            {
                if (n == 0 || !hands[n - 1].IsStroke) held = m.Cue ?? here;
                else if (m.Cue is { } moved) held = moved;
                var way = m.Beats!.Value / deck.BeatsPerBeat;
                var lifted = At(m.Beat + m.Length);
                var goesOn = n + 1 == hands.Count && !waiting;
                Stroke(track.Audio, deck.SourceSeconds(held), deck.SourceSeconds(held + way), from, lifted, goesOn ? lifted : to);
                held += way;
                behind = held - (m.Beat + m.Length);
                if (goesOn && Math.Abs(behind) > 1e-6) Run(m.Beat + m.Length, held, lifted, length, 0);
            }
            else if (m.Semitones is { } semitones) Note(m, semitones, from, to, next);
            else
            {
                behind = m.Cue!.Value - m.Beat;
                Run(m.Beat, m.Cue.Value, from, waiting ? Math.Min(to, At(m.Beat + m.Length)) : to, waiting ? to : 0, next);
            }
        }

        // The deck runs from a place at the tempo of the mix. A deck that waits for its start already has its own tempo.
        void Run(double beat, double place, int from, int to, int silentUntil, int tail = 0)
        {
            double begin = score.SecondsAt(beat), source = deck.SourceSeconds(place), speed = deck.Speed(score.BpmAt(deck.FromBeat));
            double Place(double seconds) => beat < deck.FromBeat ? source + seconds * speed : deck.SourceSeconds(place + score.BeatAt(begin + seconds) - beat);
            Lay(Sound(track.Audio, to - from + Join, Place, 1, Math.Abs(speed - 1) > 0.015), from, to, Math.Max(to, silentUntil), Join, tail: tail);
        }

        void Note(Move m, double semitones, int from, int to, int tail)
        {
            var place = deck.SourceSeconds(m.Cue!.Value);
            var held = Math.Min(to, At(m.Beat + m.Length));
            var seconds = (double)(held - from) / Rate + Release;
            var part = VoiceSplitter.Split(track.Audio, place - 0.1, place + seconds + 0.2);
            var voice = new TrackAudio { SampleRate = track.Audio.SampleRate, Left = part.Left, Right = part.Right };
            var offset = (double)part.First / track.Audio.SampleRate;
            var note = Sound(voice, held - from + (int)(Release * Rate), t => place - offset + t, Math.Pow(2, semitones / 12), true);
            // A voice without its music is far too quiet, so it gets nearly the loudness the whole song had there.
            var all = (int)(place * track.Audio.SampleRate);
            var gain = (float)Math.Clamp(1.25 * Loud(track.Audio.Left, all - 2 * track.Audio.SampleRate, all + 2 * track.Audio.SampleRate, track.Audio.SampleRate) / Loud(note.Left, 0, held - from, Rate), 1, 6);
            // What is left of the drums and the bass under a word only makes a thump at the start of each note.
            BassSplit lowL = new(Rate, Thump), lowR = new(Rate, Thump);
            for (var i = 0; i < note.Left.Length; i++) (note.Left[i], note.Right[i]) = ((float)lowL.Next(note.Left[i]).Upper * gain, (float)lowR.Next(note.Right[i]).Upper * gain);
            Lay(note, from, held, to, (int)(Release * Rate), Soft, tail);
        }

        // Without the bass, which would count too much.
        static double Loud(float[] x, int from, int to, int rate)
        {
            var split = new BassSplit(rate);
            double sum = 0;
            (from, to) = (Math.Max(0, from), Math.Min(to, x.Length));
            for (var i = from; i < to; i++) sum += Math.Pow(split.Next(x[i]).Upper, 2);
            return Math.Sqrt(sum / Math.Max(1, to - from)) + 1e-6;
        }

        (float[] Left, float[] Right) Sound(TrackAudio audio, int count, Func<double, double> place, double pitch, bool locked)
        {
            if (count <= 0) return ([], []);
            if (locked) return KeyLock.Render(audio, count, place, track.Grid, pitch);
            var sound = (Left: new float[count], Right: new float[count]);
            for (var i = 0; i < count; i++)
            {
                var p = place((double)i / Rate) * audio.SampleRate;
                (sound.Left[i], sound.Right[i]) = (TrackAudio.At(audio.Left, p), TrackAudio.At(audio.Right, p));
            }
            return sound;
        }

        // Puts a sound over the deck from one place to another, then silence until the last one.
        void Lay((float[] Left, float[] Right) sound, int from, int to, int silentUntil, int fade, int join = Join, int tail = 0)
        {
            float[] oldL = left[Math.Min(from, length)..Math.Min(from + join, length)], oldR = right[Math.Min(from, length)..Math.Min(from + join, length)];
            for (var i = from; i < Math.Max(Math.Max(silentUntil, to), Math.Min(to + fade, tail)); i++)
            {
                var k = i - from;
                var level = i < to ? 1 : Math.Max(0, 1 - (float)(i - to) / fade);
                float l = k < sound.Left.Length ? sound.Left[k] * level : 0, r = k < sound.Right.Length ? sound.Right[k] * level : 0;
                if (k < oldL.Length)
                {
                    var open = (float)k / join;
                    (l, r) = (l * open + oldL[k] * (1 - open), r * open + oldR[k] * (1 - open));
                }
                (left[i], right[i]) = (l, r);
            }
        }

        // The hand starts and ends each stroke softly. The pitch follows its speed, and a record that hardly moves makes no sound.
        void Stroke(TrackAudio audio, double place, double goal, int from, int end, int until)
        {
            double seconds = (double)(end - from) / Rate;
            for (var i = from; i < Math.Max(until, end) && i < length; i++)
            {
                var x = (double)(i - from) / Math.Max(1, end - from);
                float l = 0, r = 0;
                if (x < 1)
                {
                    var p = (place + (goal - place) * (0.5 - 0.5 * Math.Cos(Math.PI * x))) * audio.SampleRate;
                    var speed = Math.Abs(goal - place) / seconds * Math.PI / 2 * Math.Sin(Math.PI * x);
                    var quiet = (float)(Hand * Math.Min(1, speed * 5));
                    (l, r) = (TrackAudio.At(audio.Left, p) * quiet, TrackAudio.At(audio.Right, p) * quiet);
                }
                if (i - from < Join)
                {
                    var open = (float)(i - from) / Join;
                    (l, r) = (l * open + left[i] * (1 - open), r * open + right[i] * (1 - open));
                }
                (left[i], right[i]) = (l, r);
            }
        }
    }
}
