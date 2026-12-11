using Core.Sounds;

namespace Othello;

/// <summary>Othello's own sounds: a dry click for each disc turned, pitched up along a run.</summary>
internal static class OthelloSounds
{
    public static readonly Sound Flip =
        Sound.Tone(Wave.Triangle, 1800, 900, 0.035, 0.2f, 0.002, 2)
            .With(Sound.Noise(0.015, 9000, 5000, 0.07f)).Named("othello flip");
}
