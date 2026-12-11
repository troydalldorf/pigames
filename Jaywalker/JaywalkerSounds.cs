using Core.Sounds;

namespace Jaywalker;

/// <summary>Jaywalker's own sounds; the rest are stock.</summary>
internal static class JaywalkerSounds
{
    /// <summary>A little rubbery hop.</summary>
    public static readonly Sound Hop = Sound.Tone(Wave.Square, 380, 760, 0.07, 0.17f, 0.003, 1).Named("jaywalker hop");

    /// <summary>A car horn blared at a near miss.</summary>
    public static readonly Sound Honk = Sound.Tone(Wave.Saw, 330, 320, 0.16, 0.14f, 0.005, 0.5)
        .With(Sound.Tone(Wave.Saw, 415, 410, 0.16, 0.12f, 0.005, 0.5)).Named("jaywalker honk");

    /// <summary>Being run over: a wet thump and a squeak.</summary>
    public static readonly Sound Splat = Sound.Tone(Wave.Sine, 180, 40, 0.25, 0.4f, 0.002, 1.5)
        .With(Sound.Noise(0.12, 3000, 500, 0.2f, 0.002, 1.5))
        .Then(Sound.Tone(Wave.Triangle, 900, 300, 0.12, 0.14f, 0.002, 1)).Named("jaywalker splat");

    /// <summary>A rocket whistling in.</summary>
    public static readonly Sound Rocket = Sound.Tone(Wave.Saw, 1400, 300, 0.4, 0.12f, 0.01, 0.8)
        .With(Sound.Noise(0.4, 6000, 1500, 0.1f, 0.01, 1)).Named("jaywalker rocket");
}
