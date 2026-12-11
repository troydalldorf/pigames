using Core.Sounds;

namespace Tetris;

/// <summary>Tetris's own sounds: a soft shift and turn, a hold swap, a heavy garbage landing.</summary>
internal static class TetrisSounds
{
    public static readonly Sound Move = Sound.Tone(Wave.Pulse25, 900, 850, 0.02, 0.1f, 0.002, 2).Named("tetris move");
    public static readonly Sound Rotate = Sound.Tone(Wave.Square, 700, 1100, 0.04, 0.14f, 0.002, 1.5).Named("tetris rotate");
    public static readonly Sound Hold = Sound.Tone(Wave.Triangle, 500, 800, 0.05, 0.2f, 0.003, 1)
        .Then(Sound.Tone(Wave.Triangle, 800, 500, 0.05, 0.2f, 0.003, 1.5)).Named("tetris hold");
    public static readonly Sound Garbage = Sound.Tone(Wave.Saw, 140, 50, 0.22, 0.28f, 0.003, 1.5)
        .With(Sound.Noise(0.12, 2500, 400, 0.18f)).Named("tetris garbage");
    public static readonly Sound Quad = Sfx.BigClear.With(Sound.Noise(0.35, 6000, 300, 0.2f)).Named("tetris quad");
}
