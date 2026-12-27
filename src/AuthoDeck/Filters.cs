namespace AuthoDeck;

/// <summary>Splits audio into bass and the rest. Added together they give a flat response (Linkwitz-Riley, 24 dB/octave).</summary>
public sealed class BassSplit(double sampleRate, double frequency = 220)
{
    private readonly Biquad _low1 = Biquad.Create(sampleRate, frequency, highPass: false);
    private readonly Biquad _low2 = Biquad.Create(sampleRate, frequency, highPass: false);
    private readonly Biquad _high1 = Biquad.Create(sampleRate, frequency, highPass: true);
    private readonly Biquad _high2 = Biquad.Create(sampleRate, frequency, highPass: true);

    public (double Bass, double Upper) Next(double x) =>
        (_low2.Next(_low1.Next(x)), _high2.Next(_high1.Next(x)));
}

public sealed class Biquad
{
    private double _b0, _b1, _b2, _a1, _a2, _z1, _z2;

    public static Biquad Create(double sampleRate, double frequency, bool highPass)
    {
        var w = 2 * Math.PI * frequency / sampleRate;
        var alpha = Math.Sin(w) / Math.Sqrt(2);
        var cos = Math.Cos(w);
        var a0 = 1 + alpha;
        var side = (highPass ? 1 + cos : 1 - cos) / 2 / a0;
        return new Biquad
        {
            _b0 = side, _b1 = (highPass ? -2 : 2) * side, _b2 = side,
            _a1 = -2 * cos / a0, _a2 = (1 - alpha) / a0
        };
    }

    public double Next(double x)
    {
        var y = _b0 * x + _z1;
        _z1 = _b1 * x - _a1 * y + _z2;
        _z2 = _b2 * x - _a2 * y;
        return y;
    }
}
