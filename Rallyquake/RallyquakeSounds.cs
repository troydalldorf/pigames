using Core.Sounds;

namespace Rallyquake;

internal static class RallyquakeSounds
{
    /// <summary>The court-shaking quake: a low rumble with a crack.</summary>
    public static readonly Sound Quake = Sound.Noise(0.5, 900, 150, 0.3f).With(Sound.Tone(Wave.Sine, 70, 38, 0.5, 0.3f, 0.01, 1, 0.1, 18)).Named("rallyquake quake");
}
