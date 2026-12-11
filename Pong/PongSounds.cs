using Core.Sounds;

namespace Pong;

internal static class PongSounds
{
    /// <summary>A gold pulse return: a bright paddle hit with a zap on top.</summary>
    public static readonly Sound Pulse = Sound.Tone(Wave.Square, 780, 1560, 0.1, 0.24f, 0.003, 1, 0, 0)
        .With(Sound.Tone(Wave.Pulse25, 1170, 2340, 0.14, 0.14f, 0.003, 1, 0.1, 40)).Named("pulse pong pulse");
}
