using Core.Sounds;

namespace Blindside;

/// <summary>Blindside's own sounds: a sonar ping, a rumble of thunder, the tagger's zap.</summary>
internal static class BlindsideSounds
{
    public static readonly Sound Sonar = Sound.Tone(Wave.Sine, 1400, 1300, 0.35, 0.22f, 0.003, 1.6).Echo(0.14, 0.4f, 2).Named("blindside sonar");
    public static readonly Sound Thunder = Sound.Noise(0.8, 1800, 80, 0.3f).With(Sound.Tone(Wave.Sine, 70, 35, 0.7, 0.25f, 0.01, 1.4)).Named("blindside thunder");
    public static readonly Sound Tag = Sound.Tone(Wave.Saw, 1800, 200, 0.14, 0.2f, 0.002, 1.2).With(Sound.Noise(0.1, 8000, 2000, 0.12f)).Named("blindside tag");
}
