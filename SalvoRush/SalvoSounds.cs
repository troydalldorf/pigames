using Core.Sounds;

namespace SalvoRush;

/// <summary>Salvo Rush's own sounds: a shell whistling in, a sonar ping, and a ship going down.</summary>
internal static class SalvoSounds
{
    public static readonly Sound Whistle =
        Sound.Tone(Wave.Sine, 2000, 700, 0.25, 0.13f, 0.01, 1.2)
            .With(Sound.Noise(0.08, 6000, 2000, 0.08f)).Named("salvo whistle");
    public static readonly Sound Sonar =
        Sound.Tone(Wave.Sine, 1100, 1100, 0.3, 0.2f, 0.004, 1.8).Echo(0.12, 0.35f, 2).Named("salvo sonar");
    public static readonly Sound Sunk =
        Sound.Notes("G4:1 Eb4:1 C4:1 G3:3", 0.08, Wave.Triangle, 0.3f, 0.7).Named("salvo sunk");
}
