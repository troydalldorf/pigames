using Core.Sounds;

namespace PacMan;

/// <summary>PacMan's own sounds: the two alternating "waka" notes of eating a dot.</summary>
internal static class PacManSounds
{
    public static readonly Sound WakaUp = Sound.Tone(Wave.Triangle, 300, 600, 0.07, 0.3f, 0.004, 1, 0, 0).Named("pacman waka up");
    public static readonly Sound WakaDown = Sound.Tone(Wave.Triangle, 600, 300, 0.07, 0.3f, 0.004, 1, 0, 0).Named("pacman waka down");
    public static readonly Sound Gobble = Sound.Tone(Wave.Square, 200, 1000, 0.25, 0.2f, 0.004, 1, 0.1, 30).Named("pacman gobble");
}
