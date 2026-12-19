using Core.Sounds;

namespace Skyburst;

/// <summary>Skyburst's own sounds; the rest are stock.</summary>
internal static class SkyburstSounds
{
    /// <summary>A shell bursting: a soft thump, then a shower of crackle.</summary>
    public static readonly Sound Burst = Sound.Tone(Wave.Sine, 150, 50, 0.22, 0.32f, 0.002, 1.5)
        .With(Sound.Noise(0.35, 9000, 2500, 0.2f, 0.01, 1.6)).Named("skyburst burst");

    /// <summary>A smaller burst, for a shot that was only close.</summary>
    public static readonly Sound Pop = Sound.Tone(Wave.Sine, 200, 80, 0.12, 0.25f, 0.002, 2)
        .With(Sound.Noise(0.18, 8000, 3000, 0.14f, 0.005, 1.6)).Named("skyburst pop");

    /// <summary>A white rocket's salute: a hard bang.</summary>
    public static readonly Sound Salute = Sound.Noise(0.4, 4000, 150, 0.4f, 0.001, 1.4)
        .With(Sound.Tone(Wave.Square, 220, 40, 0.2, 0.2f, 0.001, 2)).Named("skyburst salute");

    /// <summary>A perfect shot's chime, made at A5 and played an octave above the rocket's note in the music.</summary>
    public static readonly Sound Chime = Sound.Tone(Wave.Pulse12, 880, 880, 0.16, 0.12f, 0.002, 1.6).Echo(0.07, 0.35f, 1).Named("skyburst chime");

    /// <summary>A rocket that fizzled.</summary>
    public static readonly Sound Fizzle = Sound.Noise(0.25, 5000, 800, 0.12f, 0.01, 1)
        .With(Sound.Tone(Wave.Saw, 700, 150, 0.25, 0.08f, 0.01, 1)).Named("skyburst fizzle");

    /// <summary>A willow pouring gold: a bright crackle.</summary>
    public static readonly Sound Crackle = Sound.Noise(0.1, 10000, 6000, 0.1f, 0.003, 1.2).Named("skyburst crackle");
}
