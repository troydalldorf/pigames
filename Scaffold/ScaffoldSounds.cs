using Core.Sounds;

namespace Scaffold;

internal static class ScaffoldSounds
{
    /// <summary>A rivet punched out: a hard clack with a ring.</summary>
    public static readonly Sound Rivet = Sound.Noise(0.03, 9000, 3000, 0.2f)
        .With(Sound.Tone(Wave.Square, 1500, 900, 0.07, 0.17f, 0.002, 2))
        .With(Sound.Tone(Wave.Triangle, 2400, 2300, 0.14, 0.08f, 0.002, 2)).Named("scaffold rivet");
    /// <summary>A spool rolling off the crane onto a girder.</summary>
    public static readonly Sound Roll = Sound.Noise(0.12, 600, 300, 0.14f, 0.005, 1).With(Sound.Tone(Wave.Sine, 90, 70, 0.1, 0.25f)).Named("scaffold roll");
    /// <summary>Feet on a rung.</summary>
    public static readonly Sound Rung = Sound.Tone(Wave.Triangle, 520, 480, 0.03, 0.12f, 0.002, 2).Named("scaffold rung");
}
