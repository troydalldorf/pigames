using Core.Sounds;

namespace Brinepop;

internal static class BrinepopSounds
{
    /// <summary>An axolotl blowing a bubble: a soft rising blup.</summary>
    public static readonly Sound Blow = Sound.Tone(Wave.Sine, 280, 760, 0.1, 0.28f, 0.005, 1.2, 0.08, 20)
        .With(Sound.Noise(0.05, 3000, 6000, 0.04f)).Named("brinepop blow");
    /// <summary>A bubble bursting: a wet pop.</summary>
    public static readonly Sound Pop = Sound.Tone(Wave.Sine, 1500, 500, 0.06, 0.3f, 0.001, 2)
        .With(Sound.Noise(0.04, 9000, 3000, 0.1f)).Named("brinepop pop");
    /// <summary>A crab swallowed by a bubble: a gloopy bloop.</summary>
    public static readonly Sound Trap = Sound.Tone(Wave.Triangle, 600, 250, 0.16, 0.22f, 0.004, 1, 0.15, 26).Named("brinepop trap");
    /// <summary>The Undertow rising: a low swirl.</summary>
    public static readonly Sound Swirl = Sound.Tone(Wave.Saw, 70, 140, 0.5, 0.18f, 0.05, 0.6, 0.1, 9)
        .With(Sound.Noise(0.5, 400, 1200, 0.1f, 0.05, 1)).Named("brinepop swirl");
}
