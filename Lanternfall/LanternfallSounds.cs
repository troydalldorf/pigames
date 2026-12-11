using Core.Sounds;

namespace Lanternfall;

internal static class LanternfallSounds
{
    /// <summary>A brazier catching: a whoomph and a warm rising chime.</summary>
    public static readonly Sound Ignite = Sound.Noise(0.3, 1200, 400, 0.2f, 0.01, 1.2)
        .With(Sound.Notes("G5:0.5 C6:0.5 E6:1.5", 0.07, Wave.Triangle, 0.22f, 0.8)).Named("lanternfall ignite");
    /// <summary>The lantern blazing up: a bright swell.</summary>
    public static readonly Sound Blaze = Sound.Tone(Wave.Triangle, 300, 1200, 0.35, 0.2f, 0.04, 0.8, 0.05, 12)
        .With(Sound.Noise(0.3, 2000, 6000, 0.08f, 0.05, 1)).Named("lanternfall blaze");
    /// <summary>A key picked up: a little jingle.</summary>
    public static readonly Sound Key = Sound.Notes("A5:0.5 E6:0.5 A6:0.5 E7:1.5", 0.045, Wave.Square, 0.16f, 0.6).Named("lanternfall key");
    /// <summary>A flare thrown: a short hiss.</summary>
    public static readonly Sound Flare = Sound.Noise(0.2, 3000, 1500, 0.14f, 0.005, 1).With(Sound.Tone(Wave.Saw, 200, 500, 0.15, 0.06f)).Named("lanternfall flare");
}
