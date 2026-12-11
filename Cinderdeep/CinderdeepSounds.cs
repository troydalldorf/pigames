using Core.Sounds;

namespace Cinderdeep;

internal static class CinderdeepSounds
{
    /// <summary>A spark leaving the tinker's hand: a crackle with a rising fizz.</summary>
    public static readonly Sound Spark = Sound.Noise(0.09, 7000, 2500, 0.16f)
        .With(Sound.Tone(Wave.Pulse25, 700, 1500, 0.08, 0.14f, 0.003, 1.5)).Named("cinderdeep spark");
    /// <summary>A blast in the rock: a dull crump.</summary>
    public static readonly Sound Blast = Sound.Noise(0.25, 2500, 200, 0.3f)
        .With(Sound.Tone(Wave.Sine, 110, 40, 0.2, 0.3f, 0.003, 1.5)).Named("cinderdeep blast");
    /// <summary>Hover jets: a short hiss of fire.</summary>
    public static readonly Sound Hover = Sound.Noise(0.12, 900, 600, 0.1f).Named("cinderdeep hover");
    /// <summary>Scooping or pouring from the flask: a soft gurgle.</summary>
    public static readonly Sound Flask = Sound.Tone(Wave.Triangle, 300, 520, 0.09, 0.15f, 0.005, 1, 0.1, 24).Named("cinderdeep flask");
    /// <summary>The portal taking the tinker.</summary>
    public static readonly Sound Portal = Sound.Notes("C5:0.5 G5:0.5 C6:0.5 E6:0.5 G6:2", 0.06, Wave.Triangle, 0.25f, 0.6)
        .With(Sound.Tone(Wave.Sine, 200, 1600, 0.4, 0.12f, 0.01, 0.6)).Named("cinderdeep portal");
}
