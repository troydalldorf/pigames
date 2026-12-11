using Core.Sounds;

namespace Skyspring;

internal static class SkyspringSounds
{
    /// <summary>A bounce off a ledge: a soft spring boing.</summary>
    public static readonly Sound Boing = Sound.Tone(Wave.Triangle, 260, 520, 0.14, 0.2f, 0.004, 1.2, 0.12, 18).Named("skyspring boing");
    /// <summary>A spring pad: a bigger, springier boing.</summary>
    public static readonly Sound Spring = Sound.Tone(Wave.Triangle, 200, 900, 0.3, 0.25f, 0.004, 1, 0.2, 22)
        .With(Sound.Tone(Wave.Sine, 400, 1400, 0.25, 0.1f, 0.004, 1.5)).Named("skyspring spring");
    /// <summary>A rocket lighting: a rising roar.</summary>
    public static readonly Sound Rocket = Sound.Noise(0.5, 800, 3500, 0.2f, 0.01, 0.8)
        .With(Sound.Tone(Wave.Saw, 150, 500, 0.45, 0.1f, 0.01, 0.8)).Named("skyspring rocket");
    /// <summary>A star collected: a twinkle.</summary>
    public static readonly Sound Star = Sound.Notes("E6:0.5 B6:0.5 E7:1.5", 0.045, Wave.Triangle, 0.22f, 0.7).Named("skyspring star");
}
