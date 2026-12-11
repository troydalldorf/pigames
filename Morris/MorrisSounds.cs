using Core.Sounds;

namespace Morris;

/// <summary>Morris's own sounds: a bright chime when a mill closes, a crisp snap when a man is taken.</summary>
internal static class MorrisSounds
{
    public static readonly Sound Mill = Sound.Notes("C5:0.5 E5:0.5 G5:0.5 C6:1.5", 0.06, Wave.Triangle, 0.3f, 0.6)
        .With(Sound.Notes("C4:3", 0.06, Wave.Triangle, 0.2f, 0.8)).Echo(0.1, 0.25f, 2).Named("morris mill");
    public static readonly Sound Take = Sound.Noise(0.08, 7000, 1500, 0.22f).With(Sound.Tone(Wave.Square, 700, 180, 0.1, 0.15f, 0.003, 2, 0, 8)).Named("morris take");
}
