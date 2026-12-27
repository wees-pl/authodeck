namespace AuthoDeck;

/// <summary>
/// The five level lamps of each mixer channel. As on the real FLX4 they show the sound after the trim, EQ and filter but
/// before the fader, so a cued track moves its lamps while its fader is still closed.
/// </summary>
public sealed class LevelMeter(int frames)
{
    /// <summary>Readings in a second.</summary>
    public const int Rate = 50;

    /// <summary>The loudness that lights each lamp, in dB below full scale.</summary>
    private static readonly double[] Steps = [-36, -20, -13.5, -10, -6.5];

    /// <summary>How fast the lamps go out again after a hit, in dB a second.</summary>
    private const double Fall = 60;

    private const int Window = DeckMixer.SampleRate / Rate;
    private readonly double[][] _power = [new double[frames / Window + 1], new double[frames / Window + 1]];

    /// <summary>One track's sound on its channel. First is the track's place in the mix.</summary>
    public sealed class Reading(int first, int length)
    {
        internal readonly double[] Power = new double[length / Window + 2];
        internal readonly int Start = first / Window;
        private readonly int _shift = first % Window;
        public void Add(int i, double power) => Power[(i + _shift) / Window] += power / Window;
    }

    public void Add(int deck, Reading reading)
    {
        var power = _power[deck - 1];
        for (var i = 0; i < reading.Power.Length && reading.Start + i < power.Length; i++) power[reading.Start + i] += reading.Power[i];
    }

    /// <summary>How many lamps are lit: channel 1, channel 2, channel 1 and so on, <see cref="Rate"/> times a second.</summary>
    public byte[] Lamps()
    {
        var lamps = new byte[_power[0].Length * 2];
        for (var channel = 0; channel < 2; channel++)
        {
            var shown = -100.0;
            for (var i = 0; i < _power[channel].Length; i++)
            {
                shown = Math.Max(10 * Math.Log10(_power[channel][i] + 1e-10), shown - Fall / Rate);
                lamps[2 * i + channel] = (byte)Steps.Count(s => shown >= s);
            }
        }
        return lamps;
    }
}
