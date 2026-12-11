using Core.Sounds;

namespace Fingerboard;

/// <summary>Fingerboard's own sounds: the flick of the striker, coins knocking, and a coin dropping into a pocket.</summary>
internal static class FingerboardSounds
{
    /// <summary>The striker snapping off the baseline.</summary>
    public static readonly Sound Flick = Sound.Noise(0.03, 8000, 3000, 0.2f)
        .With(Sound.Tone(Wave.Triangle, 900, 260, 0.06, 0.3f, 0.002, 2)).Named("fingerboard flick");

    /// <summary>Two discs clacking together.</summary>
    public static readonly Sound Clack = Sound.Tone(Wave.Triangle, 1900, 800, 0.025, 0.26f, 0.002, 2)
        .With(Sound.Noise(0.015, 11000, 6000, 0.1f)).Named("fingerboard clack");

    /// <summary>A coin rattling into a pocket and dropping away.</summary>
    public static readonly Sound Pocket = Sound.Tone(Wave.Triangle, 700, 250, 0.05, 0.28f, 0.002, 1.5)
        .Then(Sound.Tone(Wave.Sine, 420, 110, 0.18, 0.3f, 0.002, 2)).With(Sound.Noise(0.06, 5000, 1200, 0.1f)).Named("fingerboard pocket");
}
