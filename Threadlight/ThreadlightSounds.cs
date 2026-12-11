using Core.Sounds;

namespace Threadlight;

/// <summary>Threadlight's own sounds; the rest are stock.</summary>
internal static class ThreadlightSounds
{
    /// <summary>A flare igniting: a bright fizz rising into a soft glow.</summary>
    public static readonly Sound Flare = Sound.Noise(0.18, 2500, 9000, 0.12f)
        .With(Sound.Tone(Wave.Triangle, 500, 1500, 0.3, 0.2f, 0.01, 1.5)).Named("threadlight flare");

    /// <summary>The thread being cut: a short snip.</summary>
    public static readonly Sound Snip = Sound.Tone(Wave.Square, 2400, 1800, 0.03, 0.2f, 0.002, 2)
        .Then(Sound.Tone(Wave.Square, 2000, 1500, 0.04, 0.18f, 0.002, 2)).Named("threadlight snip");

    /// <summary>The Warden catching the scent: a low, rising growl.</summary>
    public static readonly Sound Scent = Sound.Tone(Wave.Saw, 70, 130, 0.35, 0.2f, 0.02, 1, 0.08, 18).Named("threadlight scent");
}
