using Core.Sounds;

namespace Blitz;

/// <summary>Blitz's own sounds: the bomb's falling whistle, the plane's engine hum on takeoff.</summary>
internal static class BlitzSounds
{
    public static readonly Sound BombDrop = Sound.Tone(Wave.Sine, 1500, 500, 0.3, 0.12f, 0.01, 1.2, 0.02, 14).Named("blitz bomb drop");
    public static readonly Sound MegaDrop = Sound.Tone(Wave.Triangle, 900, 250, 0.4, 0.18f, 0.01, 1.2, 0.03, 12).Named("blitz mega drop");
    public static readonly Sound Takeoff = Sound.Tone(Wave.Saw, 80, 260, 0.6, 0.1f, 0.05, 1, 0.04, 22).Named("blitz takeoff");
}
