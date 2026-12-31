using AuthoDeck;

namespace AuthoDeck.App;

/// <summary>
/// Guide mode: one transition of the set, slowed down, with every move explained. The 3D deck makes the moves until a
/// person touches a control, with keys, the mouse or a real DDJ-FLX4. From then on they are the person's, and every step gets a score.
/// </summary>
public sealed partial class Studio
{
    private static readonly double[] Speeds = [0.5, 0.75, 1];
    private const double StopBefore = 0.05; // beats before a step where the lesson waits, so that the move has not begun
    private const double RunUp = 4;         // beats to hear before a chosen step

    private sealed class Learning(int place, string id, Mix mix, Lesson lesson, byte[] lamps, string name, string says, string[] songs)
    {
        public int Place => place;
        public string Id => id;
        public Mix Mix => mix;
        public Lesson Lesson => lesson;
        public byte[] Lamps => lamps;
        public string Name => name;
        public string Says => says;
        public string[] Songs => songs; // the old one and the new one
        public Dictionary<double, float[]> Sounds { get; } = [];
        public double Speed { get; set; }
        public Fader? Player { get; set; }        // counts in seconds of the slowed sound
        public SlowTransport Transport { get; set; } = null!;
        public int Passed { get; set; } = -1;     // the last step that the lesson has gone past, or where it waits
        public int First { get; set; }            // the first step that is judged, those before were skipped
        public int? Waiting { get; set; }         // the step it waits in front of
        public Practice? Practice { get; set; }   // null while the deck makes the moves
        public bool Real { get; set; }            // the hands are on the real controller, not on the keys or the mouse
        public Dictionary<string, double> Heard { get; } = []; // where the real controller has its knobs
        public Dictionary<string, double> Rest { get; } = [];  // where they were before a person touched them
        public double Beat => Math.Clamp(lesson.Score.BeatAt(Transport.Seconds), 0, lesson.Score.Beats);
    }

    private readonly object _lessonWork = new(); // one change of the sound at a time, outside of the lock for the state
    private Learning? _learning;
    private double _lessonSpeed = 0.5;
    private bool _stepByStep;
    private Flx4? _controller;
    private string? _controllerName;

    /// <summary>A control was moved by a person. The deck page shows it at once.</summary>
    public event Action<string, double>? Touched;

    private object? DescribeLesson()
    {
        if (_learning is not { } l) return null;
        return new
        {
            place = l.Place, name = l.Name, says = l.Says, songs = l.Songs,
            speed = l.Speed, speeds = Speeds, stops = _stepByStep, waiting = l.Waiting, helps = l.Lesson.Helps,
            practise = l.Practice is not null, controller = _controllerName, total = l.Practice?.Total,
            before = l.Lesson.Before.Select(b => new { control = b.Key, value = b.Value }),
            off = Misplaced(l).Select(c => new { control = c, value = l.Lesson.Score.Start[c] }),
            steps = l.Lesson.Steps.Select((s, i) => new { beat = s.Beat, at = l.Lesson.Score.SecondsAt(s.Beat), says = s.Says, why = s.Why, moves = s.Moves, result = l.Practice?.Results[i] })
        };
    }

    /// <summary>Knobs and faders of the real controller that are not where the lesson begins, or have not said yet where they are.</summary>
    private List<string> Misplaced(Learning l)
    {
        if (_controllerName is null || l.Transport.Playing || l.Beat > 1) return [];
        var used = l.Lesson.Score.Moves.Select(m => m.Control).ToHashSet();
        return [.. l.Lesson.Score.Start.Where(s => Lesson.IsPosition(s.Key) && !l.Lesson.Helps.Contains(s.Key) && (!s.Key.StartsWith("fx.") || used.Contains("fx.on"))
            && !(l.Heard.TryGetValue(s.Key, out var hand) && Math.Abs(hand - s.Value) < 0.06)).Select(s => s.Key).Order()];
    }

    /// <summary>Opens one transition of the set as a lesson. The set waits where it is.</summary>
    public bool Learn(int place)
    {
        lock (_lessonWork)
        {
            Mix? mix;
            lock (_gate)
            {
                mix = _mix;
                if (mix is null || _closed || _break is { Calm: false } || place < 0 || place >= mix.Set.Plans.Count) return false;
            }
            var lesson = Lesson.Cut(mix.Score, place);
            if (lesson.Steps.Count == 0) return false;
            var technique = TechniqueLibrary.Get(mix.Set.Plans[place].Trick);
            var next = new Learning(place, Guid.NewGuid().ToString("N"), mix, lesson, lesson.Lamps(mix.Score, mix.Lamps), technique.Name, technique.Says ?? "",
                [mix.Set.Sides[place].Track.Title, mix.Set.Sides[place + 1].Track.Title]);
            var sound = next.Sounds[_lessonSpeed] = LessonSound(mix, lesson, place, _lessonSpeed);
            CloseAudition();
            EndCalm(quick: true);
            lock (_gate)
            {
                if (_closed) return false;
                EndSample();
                CloseLesson();
                _transport?.Pause();
                OpenLesson(next, sound, _lessonSpeed, 0);
                _learning = next;
                _controller = new(Hear, NameController, Log);
                _controller.Start();
            }
            _ = GuideAlong(next);
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>Back to the set, which stands where it was.</summary>
    public void EndLesson()
    {
        lock (_gate) CloseLesson();
        Changed?.Invoke();
    }

    private void CloseLesson()
    {
        _learning?.Player?.Dispose();
        _learning = null;
        StopListening();
    }

    private void OpenLesson(Learning l, float[] sound, double speed, double beat)
    {
        l.Player?.Dispose();
        l.Player = Player(sound);
        l.Speed = speed;
        l.Transport = new SlowTransport(l.Player, speed);
        l.Transport.Seek(l.Lesson.Score.SecondsAt(beat));
    }

    private static float[] LessonSound(Mix mix, Lesson lesson, int place, double speed) =>
        lesson.Sound(mix.Score, mix.Stereo, speed, speed < 1 ? SlowScratch.Render(mix.Score, SetMaker.Sources(mix.Set), place, speed, mix.Gain) : null);

    public bool SetLessonSpeed(double speed)
    {
        if (!Speeds.Contains(speed)) return false;
        lock (_lessonWork)
        {
            Learning? l;
            float[]? sound;
            lock (_gate)
            {
                if ((l = _learning) is null) return false;
                l.Sounds.TryGetValue(speed, out sound);
            }
            sound ??= LessonSound(l.Mix, l.Lesson, l.Place, speed);
            lock (_gate)
            {
                if (!ReferenceEquals(l, _learning)) return false;
                l.Sounds[speed] = sound;
                var (beat, playing) = (l.Beat, l.Transport.Playing);
                OpenLesson(l, sound, speed, beat);
                if (playing) l.Transport.Play();
                _lessonSpeed = speed;
            }
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>Stop in front of every step until the person goes on.</summary>
    public void SetStepByStep(bool on)
    {
        lock (_gate)
        {
            _stepByStep = on;
            if (_learning is { } l) { l.Waiting = null; l.Passed = LastBefore(l, l.Beat); }
        }
        Changed?.Invoke();
    }

    /// <summary>Plays from a little before a step.</summary>
    public bool GoToStep(int step)
    {
        lock (_gate)
        {
            if (_learning is not { } l || step < 0 || step >= l.Lesson.Steps.Count) return false;
            SeekLesson(l, Math.Max(0, l.Lesson.Steps[step].Beat - RunUp));
            l.Passed = Math.Max(l.Passed, step - 1); // the steps on the way there are not asked for
            l.First = step;
            l.Transport.Play();
        }
        Changed?.Invoke();
        return true;
    }

    private void PlayLesson(Learning l)
    {
        if (l.Beat >= l.Lesson.Score.Beats - 0.1) SeekLesson(l, 0);
        l.Waiting = null;
        l.Transport.Play();
        Task.Run(() => Changed?.Invoke()); // the caller holds the lock
    }

    private void SeekLesson(Learning l, double beat)
    {
        l.Transport.Seek(l.Lesson.Score.SecondsAt(beat));
        (l.Waiting, l.Passed) = (null, LastBefore(l, beat));
        l.First = l.Passed + 1;
        if (l.Practice is null) return;
        if (!l.Real) PlaceHands(l, beat);
        l.Practice.Rewind(beat);
    }

    private static int LastBefore(Learning l, double beat) => l.Lesson.Steps.TakeWhile(s => s.Beat - StopBefore < beat - 1e-3).Count() - 1;

    /// <summary>Stops in front of the steps and judges those that are over.</summary>
    private async Task GuideAlong(Learning l)
    {
        var steps = l.Lesson.Steps;
        while (true)
        {
            await Task.Delay(10);
            var changed = false;
            lock (_gate)
            {
                if (_closed || !ReferenceEquals(l, _learning)) return;
                var beat = l.Beat;
                var over = beat >= l.Lesson.Score.Beats - 0.1;
                if (l.Transport.Playing && l.Passed + 1 < steps.Count && beat >= steps[l.Passed + 1].Beat - StopBefore)
                {
                    l.Passed++;
                    changed = true;
                    if (_stepByStep && l.Lesson.Asks(steps[l.Passed]))
                    {
                        l.Transport.Pause();
                        l.Transport.Seek(l.Lesson.Score.SecondsAt(Math.Max(0, steps[l.Passed].Beat - StopBefore)));
                        l.Waiting = l.Passed;
                    }
                }
                if (l.Practice is { } p && (l.Transport.Playing || over))
                    for (var i = l.First; i <= l.Passed; i++)
                        if (p.Results[i] is null && (over || beat > p.JudgeAt(i))) { p.Judge(i); changed = true; }
            }
            if (changed) Changed?.Invoke();
        }
    }

    // ---- the hands of a person

    /// <summary>With true the moves are the person's from this beat on. That also happens by itself with the first touch. With false the deck makes them again.</summary>
    public bool Practise(bool on)
    {
        lock (_gate)
        {
            if (_learning is not { } l) return false;
            if (on == l.Practice is not null) return true;
            if (on) TakeOver(l);
            else
            {
                l.Practice = null;
                l.Rest.Clear();
                foreach (var (control, value) in l.Heard) l.Rest[control] = value;
            }
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>From here on the moves count. A step that has only just begun counts too.</summary>
    private void TakeOver(Learning l)
    {
        var (beat, steps) = (l.Beat, l.Lesson.Steps);
        var step = l.Waiting ?? (l.Passed >= 0 && beat <= steps[l.Passed].Beat + 1 ? l.Passed : l.Passed + 1);
        l.First = step;
        l.Practice = new(l.Lesson);
        if (l.Real) foreach (var (control, value) in l.Heard) l.Practice.Touch(control, value, double.NegativeInfinity);
        else PlaceHands(l, step < steps.Count ? Math.Clamp(steps[step].Beat - StopBefore, 0, beat) : beat);
    }

    /// <summary>For keys and mouse. Everything is where it belongs at this beat, as if the steps before were made well.</summary>
    private void PlaceHands(Learning l, double beat)
    {
        foreach (var control in l.Lesson.Score.Start.Keys.Where(Lesson.IsPosition))
        {
            var value = l.Lesson.Score.ValueAt(control, beat);
            l.Practice!.Touch(control, value, double.NegativeInfinity);
            Touched?.Invoke(control, value); // only puts it in a queue for the page
        }
    }

    private void NameController(string? name)
    {
        lock (_gate)
        {
            if (_controllerName == name) return;
            _controllerName = name;
            if (_learning is { } l) { l.Heard.Clear(); l.Rest.Clear(); l.Real = false; }
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// A message of the real controller. It also says where its knobs are when nobody touches them, so the moves become the person's
    /// only when a knob has left its place, or with a button or a jog wheel.
    /// </summary>
    private void Hear(string control, double value)
    {
        var changed = false;
        lock (_gate)
        {
            if (_learning is not { } l) return;
            var off = Misplaced(l).Count;
            if (Lesson.IsPosition(control) && l.Heard.TryGetValue(control, out var was) && Math.Abs(value - was) < 0.002) return; // only says again where it is
            l.Heard[control] = value;
            var moved = Lesson.IsPosition(control) ? !l.Rest.TryAdd(control, value) && Math.Abs(value - l.Rest[control]) > 0.02 : value > 0.5 || control.EndsWith(".jog");
            if (l.Practice is null && !moved) changed = Misplaced(l).Count != off;
            else if (l.Practice is null || l.Real || moved)
            {
                l.Real = true;
                changed = TouchNow(l, control, value) || Misplaced(l).Count != off;
            }
            else return;
        }
        if (changed) Changed?.Invoke();
    }

    private void StopListening()
    {
        var old = _controller;
        (_controller, _controllerName) = (null, null);
        if (old is not null) Task.Run(old.Dispose); // it may be waiting for the lock that is held here
    }

    /// <summary>A person has moved a control with the keys or the mouse.</summary>
    public void Touch(string control, double value)
    {
        if (!double.IsFinite(value)) return;
        var changed = false;
        lock (_gate)
        {
            if (_learning is not { } l) return;
            l.Real = false;
            changed = TouchNow(l, control, value);
        }
        if (changed) Changed?.Invoke();
    }

    private bool TouchNow(Learning l, string control, double value)
    {
        var first = l.Practice is null;
        if (first) TakeOver(l);
        l.Practice!.Touch(control, value, l.Beat);
        Touched?.Invoke(control, value);
        // The first move of a step that waits also starts the music again.
        if (l.Waiting is { } step && l.Lesson.Steps[step].Moves.Any(m => m.Control == control) && (Lesson.IsPosition(control) || value > 0.5 || control.EndsWith(".jog"))) PlayLesson(l);
        return first;
    }

    /// <summary>Where the hands are, or null when nobody practises.</summary>
    public Dictionary<string, double>? Hands() { lock (_gate) return _learning?.Practice is { } p ? new(p.Hands) : null; }

    /// <summary>For the deck page: how fast the lesson runs, and if a person makes the moves.</summary>
    public (double Speed, bool Practise) Pace() { lock (_gate) return _learning is { } l ? (l.Speed, l.Practice is not null) : (1, false); }
}
