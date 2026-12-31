using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Multimedia;

namespace AuthoDeck.App;

/// <summary>
/// Turns the MIDI messages of a DDJ-FLX4 into controls of the 3D deck, with the same names and values from 0 to 1. Jog wheels
/// count turns. The numbers come from the FLX4 mapping of Mixxx and were compared with Pioneer's list of MIDI messages.
/// </summary>
public sealed class Flx4Reader
{
    private const int JogSteps = 720; // for one turn

    // Knobs and faders send 14 bits: the upper half with these numbers, the lower half with 0x20 more.
    private static readonly Dictionary<int, string> Mixer = new() { [0x00] = "tempo", [0x04] = "trim", [0x07] = "eq_hi", [0x0B] = "eq_mid", [0x0F] = "eq_low", [0x13] = "fader" };
    private static readonly Dictionary<int, string> Shared = new() { [0x17] = "ch1.cfx", [0x18] = "ch2.cfx", [0x1F] = "crossfader" };
    // The second number of a mode button is the one with SHIFT.
    private static readonly Dictionary<int, string> Buttons = new()
    {
        [0x0B] = "play", [0x47] = "play", [0x0E] = "play", [0x0C] = "cue", [0x48] = "cue", [0x3F] = "shift", [0x58] = "sync", [0x60] = "sync",
        [0x10] = "loop_in", [0x4C] = "loop_in", [0x11] = "loop_out", [0x4E] = "loop_out", [0x4D] = "loop_4beat", [0x50] = "loop_4beat",
        [0x51] = "loop_half", [0x3E] = "loop_half", [0x53] = "loop_double", [0x3D] = "loop_double",
        [0x1B] = "mode_hotcue", [0x69] = "mode_hotcue", [0x1E] = "mode_padfx", [0x6B] = "mode_padfx", [0x20] = "mode_beatjump", [0x6D] = "mode_beatjump", [0x22] = "mode_sampler", [0x6F] = "mode_sampler"
    };
    private static readonly Dictionary<int, string> Effects = new() { [0x47] = "fx.on", [0x43] = "fx.on", [0x63] = "fx.select", [0x64] = "fx.select", [0x4A] = "fx.beat_down", [0x4B] = "fx.beat_up" };

    private readonly Dictionary<string, (int High, int Low)> _halves = [];
    private readonly Dictionary<string, double> _turns = [];
    private bool _one = true, _two; // the channel switch of the effects

    /// <returns>The control and its value, or null for a message that means nothing here.</returns>
    public (string Control, double Value)? Read(byte status, byte number, byte value)
    {
        int kind = status & 0xF0, channel = status & 0x0F;
        if (kind == 0x80) (kind, value) = (0x90, 0);
        if (kind == 0xB0)
        {
            if (channel < 2 && number is 0x21 or 0x22 or 0x23 or 0x29)
            {
                var jog = $"deck{channel + 1}.jog";
                return (jog, _turns[jog] = _turns.GetValueOrDefault(jog) + (value - 64) / (double)JogSteps);
            }
            var low = number >= 0x20;
            var half = low ? number - 0x20 : number;
            var control = channel < 2 ? Mixer.GetValueOrDefault(half) is { } name ? $"{(name == "tempo" ? "deck" : "ch")}{channel + 1}.{name}" : null
                : channel == 6 ? Shared.GetValueOrDefault(half) : channel == 4 && half == 0x02 ? "fx.depth" : null;
            if (control is null) return null;
            var both = _halves.GetValueOrDefault(control);
            both = low ? (both.High, value) : (value, both.Low);
            _halves[control] = both;
            var all = both.High == 127 && !low ? 1 : ((both.High << 7) + both.Low) / 16383.0;
            return (control, control.EndsWith("tempo") ? 1 - all : all); // the slider sends 0 at the end that is closest to the DJ, where it is fastest
        }
        if (kind != 0x90) return null;
        var pressed = value > 0 ? 1.0 : 0;
        switch (channel)
        {
            case 0 or 1 when number == 0x54: return ($"ch{channel + 1}.cue", pressed);
            case 0 or 1 when Buttons.TryGetValue(number, out var button): return ($"deck{channel + 1}.{button}", pressed);
            case 4 when number == 0x10: _one = value > 0; return Switch();
            case 5 when number == 0x11: _two = value > 0; return Switch();
            case 4 or 5 when Effects.TryGetValue(number, out var effect): return (effect, pressed);
            case >= 7 and <= 10: return ($"deck{(channel < 9 ? 1 : 2)}.pad{(number & 7) + 1}", pressed); // every pad mode has its own numbers, in rows of eight
            default: return null;
        }

        // While the switch moves, both can be off for a moment.
        (string, double)? Switch() => _one || _two ? ("fx.channel", _one && _two ? 1 : _two ? 0.5 : 0) : null;
    }
}

/// <summary>Waits for a DDJ-FLX4 on USB and passes on what its controls do. It never changes anything on the controller.</summary>
public sealed class Flx4(Action<string, double> touched, Action<string?> connected, Action<Exception> failed) : IDisposable
{
    // Mixxx sends this question at the start and then again and again. The controller answers with the places of its knobs and faders.
    private static readonly byte[] WhereIsEverything = [0x00, 0x40, 0x05, 0x00, 0x00, 0x04, 0x05, 0x00, 0x50, 0x02, 0xF7];

    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<string, (double Value, DateTime At)> _last = [];
    private Task _work = Task.CompletedTask;

    public void Start() => _work = Task.Run(Watch);

    private async Task Watch()
    {
        InputDevice? input = null;
        OutputDevice? output = null;
        var looked = DateTime.MinValue;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                if ((DateTime.UtcNow - looked).TotalSeconds >= 2)
                {
                    looked = DateTime.UtcNow;
                    var name = Find(InputDevice.GetAll());
                    if (name is null && input is not null)
                    {
                        Close();
                        connected(null);
                    }
                    if (name is not null && input is null)
                    {
                        var reader = new Flx4Reader();
                        input = InputDevice.GetByName(name);
                        input.EventReceived += (_, e) => Receive(reader, e.Event);
                        input.StartEventsListening();
                        if (Find(OutputDevice.GetAll()) is { } back) output = OutputDevice.GetByName(back);
                        connected(name);
                    }
                }
                output?.SendEvent(new NormalSysExEvent(WhereIsEverything));
                await Task.Delay(200, _stop.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { connected(null); failed(e); } // no MIDI on this computer, or the cable was pulled at a bad moment
        finally { Close(); }

        void Close()
        {
            try { input?.Dispose(); output?.Dispose(); }
            catch (Exception e) when (e is MidiDeviceException or ObjectDisposedException) { }
            (input, output) = (null, null);
        }
    }

    private static string? Find<T>(ICollection<T> devices) where T : MidiDevice
    {
        string? found = null;
        foreach (var device in devices)
        {
            if (device.Name.Contains("DDJ-FLX4", StringComparison.OrdinalIgnoreCase)) found ??= device.Name;
            device.Dispose();
        }
        return found;
    }

    private void Receive(Flx4Reader reader, MidiEvent message)
    {
        var read = message switch
        {
            NoteOnEvent n => reader.Read((byte)(0x90 | n.Channel), n.NoteNumber, n.Velocity),
            NoteOffEvent n => reader.Read((byte)(0x80 | n.Channel), n.NoteNumber, 0),
            ControlChangeEvent c => reader.Read((byte)(0xB0 | c.Channel), c.ControlNumber, c.ControlValue),
            _ => null
        };
        if (read is not var (control, value)) return;
        lock (_last)
        {
            // The answers to our question repeat places that are known, and the effect button speaks for each channel.
            var known = _last.TryGetValue(control, out var last);
            if (known && Math.Abs(last.Value - value) < 1e-6) return;
            _last[control] = (value, DateTime.UtcNow);
        }
        touched(control, value);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _work.Wait(TimeSpan.FromSeconds(1));
    }
}
