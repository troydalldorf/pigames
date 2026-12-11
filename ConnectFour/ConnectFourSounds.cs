using Core.Sounds;

namespace ConnectFour;

/// <summary>Connect Four's own sounds: a falling whistle as the disc drops, then a thunk as it lands.</summary>
internal static class ConnectFourSounds
{
    public static readonly Sound Drop = Sound.Tone(Wave.Sine, 1500, 500, 0.22, 0.14f, 0.01, 1.2).Named("connect four drop");
    public static readonly Sound Thunk =
        Sound.Tone(Wave.Triangle, 260, 110, 0.09, 0.35f, 0.002, 2)
            .With(Sound.Noise(0.04, 3000, 800, 0.12f)).Named("connect four thunk");
}
