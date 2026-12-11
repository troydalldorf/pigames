using Core.Sounds;

namespace Chess;

/// <summary>Chess's own sounds: a two-note warning for check.</summary>
internal static class ChessSounds
{
    public static readonly Sound Check = Sound.Notes("A5:1 E5:1.5", 0.06, Wave.Square, 0.2f, 0.5)
        .With(Sound.Tone(Wave.Triangle, 220, 220, 0.14, 0.2f, 0.004, 1)).Named("chess check");
}
