using Core.Sounds;

namespace Minesweeper;

/// <summary>Minesweeper's own sounds: a dry reveal, a flag planted, a flood of cells opening, the boom.</summary>
internal static class MinesweeperSounds
{
    public static readonly Sound Reveal = Sound.Tone(Wave.Triangle, 1100, 700, 0.03, 0.2f, 0.002, 2)
        .With(Sound.Noise(0.02, 7000, 3000, 0.07f)).Named("mines reveal");
    public static readonly Sound Flag = Sound.Tone(Wave.Square, 500, 500, 0.04, 0.17f, 0.002, 1)
        .Then(Sound.Tone(Wave.Square, 750, 750, 0.06, 0.17f, 0.002, 1.5)).Named("mines flag");
    public static readonly Sound Unflag = Sound.Tone(Wave.Square, 750, 750, 0.04, 0.14f, 0.002, 1)
        .Then(Sound.Tone(Wave.Square, 480, 480, 0.05, 0.14f, 0.002, 1.5)).Named("mines unflag");
    public static readonly Sound Flood = Sound.Noise(0.4, 2000, 9000, 0.12f, 0.002, 1)
        .With(Sound.Tone(Wave.Triangle, 300, 1200, 0.4, 0.15f, 0.01, 1)).Named("mines flood");
    public static readonly Sound Boom = Sound.Noise(0.7, 3500, 90, 0.4f, 0.002, 1.3)
        .With(Sound.Tone(Wave.Sine, 110, 35, 0.5, 0.35f, 0.003, 1.5)).Named("mines boom");
}
