using Core.Sounds;

namespace Emberhold;

/// <summary>Emberhold's own sounds; the rest are stock.</summary>
internal static class EmberholdSounds
{
    /// <summary>A sword or axe swing: a short hiss through the air.</summary>
    public static readonly Sound Swing = Sound.Noise(0.11, 2500, 7000, 0.15f, 0.01, 1)
        .With(Sound.Tone(Wave.Triangle, 260, 520, 0.09, 0.1f)).Named("emberhold swing");

    /// <summary>Steel biting into a foe.</summary>
    public static readonly Sound Slash = Sound.Noise(0.07, 7000, 2000, 0.22f, 0.002, 2)
        .With(Sound.Tone(Wave.Square, 520, 200, 0.07, 0.14f, 0.002, 2)).Named("emberhold slash");

    /// <summary>Gathering a spell: a rising shimmer.</summary>
    public static readonly Sound Charge = Sound.Tone(Wave.Triangle, 200, 1200, 0.5, 0.2f, 0.05, 0, 0.03, 12)
        .With(Sound.Tone(Wave.Sine, 400, 2400, 0.5, 0.1f, 0.05, 0)).Named("emberhold charge");

    /// <summary>The spell breaking: a crack of fire and lightning.</summary>
    public static readonly Sound Blast = Sound.Noise(0.5, 6000, 200, 0.35f, 0.002, 1.3)
        .With(Sound.Tone(Wave.Saw, 1800, 90, 0.4, 0.2f, 0.002, 1.2, 0.1, 40)).Named("emberhold blast");
}
