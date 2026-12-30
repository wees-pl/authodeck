using AuthoDeck;

namespace AuthoDeck.App;

/// <summary>
/// A player with a volume slider in front of it. Volume is for the fades of the program, the slider belongs to the person,
/// and what comes out is both together.
/// </summary>
public sealed class Fader(ITransport player, double slider) : ITransport
{
    private double _volume = 1, _slider = slider;

    public double Seconds => player.Seconds;
    public bool Playing => player.Playing;
    public double Volume { get => _volume; set { _volume = value; Apply(); } }
    public double Slider { set { _slider = value; Apply(); } }

    public void Play() { Apply(); player.Play(); }
    public void Pause() => player.Pause();
    public void Seek(double seconds) => player.Seek(seconds);
    public void Dispose() => player.Dispose();

    /// <summary>Half of the way on a slider should sound like half, and ears need about a quarter of the level for that.</summary>
    public static double Gain(double slider) => slider * slider;

    private void Apply() => player.Volume = _volume * Gain(_slider);
}
