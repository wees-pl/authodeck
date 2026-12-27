namespace AuthoDeck;

/// <summary>A moment of the party. The numbers are costs for each style of transition, so a negative one makes it more likely.</summary>
public sealed record Moment(string Name, double Blend, double Build, double Cut)
{
    public double CostOf(string style) => style switch { "blend" => Blend, "build" => Build, _ => Cut };
}

/// <summary>
/// A party needs different transitions at different times: smooth blends while people arrive, build-ups that raise
/// the energy, quick cuts and drops at the peak, and a calm end.
/// </summary>
public static class PartyEnergy
{
    private static readonly Moment
        WarmUp = new("warm-up", -1, 0, 2),
        Build = new("build", 0.5, -3, 1),
        Peak = new("peak", 1.5, -1, -2),
        Close = new("close", -1.5, 0, 1);

    private static readonly Moment[] Moments = [WarmUp, Build, Peak, Close];

    public static readonly string[] Modes = ["party", .. Moments.Select(m => m.Name), "off"];

    /// <summary>How energetic a song should be, from 0 for the calmest song on offer to 1 for the wildest, or null when it should not matter.</summary>
    /// <param name="index">Which song of the set, from 0.</param>
    public static double? Level(string mode, int index, int songs)
    {
        var x = index / Math.Max(1.0, songs - 1);
        return mode switch
        {
            "off" => null,
            "warm-up" => 0.4 * x,
            "build" => 0.2 + 0.8 * x,
            "peak" => 1,
            "close" => 0.7 - 0.7 * x,
            _ => x < Top ? 0.1 + 0.9 * x / Top : 1 - 0.6 * (x - Top) / (1 - Top) // up to the peak, then down again
        };
    }

    private const double Top = 0.75; // the wildest song comes after three quarters of the set

    /// <summary>The moment of a transition, or null when the energy should not matter.</summary>
    /// <param name="mode">"party" goes through all moments. The name of one moment keeps the whole set there, and "off" ignores the energy.</param>
    /// <param name="index">Which transition of the set, from 0.</param>
    public static Moment? At(string mode, int index, int transitions) => mode switch
    {
        "off" => null,
        "party" => ((index + 0.5) / transitions) switch { < 0.15 => WarmUp, < 0.6 => Build, < 0.9 => Peak, _ => Close },
        _ => Moments.FirstOrDefault(m => m.Name == mode) ?? throw new ArgumentException($"There is no energy called {mode}. Choose one of: {string.Join(", ", Modes)}.")
    };
}
