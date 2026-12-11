using Core.Sounds;

namespace Boomtown;

/// <summary>Boomtown's own sounds: dice in a cup, a till ringing for a sale, coins paid out as rent.</summary>
internal static class BoomtownSounds
{
    private static Sound Knock(double hz) => Sound.Tone(Wave.Triangle, hz, hz * 0.45, 0.03, 0.28f, 0.002, 2)
        .With(Sound.Noise(0.02, 9000, 4000, 0.1f));
    private static Sound Gap(double s) => Sound.Tone(Wave.Sine, 100, 100, s, 0f);

    public static readonly Sound Dice = Knock(1400).Then(Gap(0.03)).Then(Knock(1000)).Then(Gap(0.02))
        .Then(Knock(1600)).Then(Gap(0.04)).Then(Knock(1200)).Then(Gap(0.03)).Then(Knock(800)).Named("boomtown dice");

    /// <summary>A sale: till drawer clunk, then the bell.</summary>
    public static readonly Sound Cash = Sound.Noise(0.03, 4000, 1500, 0.2f)
        .Then(Sound.Tone(Wave.Square, 1568, 1568, 0.05, 0.16f, 0.002, 0.5))
        .Then(Sound.Tone(Wave.Square, 2093, 2093, 0.3, 0.16f, 0.002, 1.5)).Echo(0.08, 0.3f, 2).Named("boomtown cash");

    /// <summary>Rent paid: coins sliding away, falling in pitch.</summary>
    public static readonly Sound Rent = Sound.Notes("E6:0.5 C6:0.5 A5:0.5 E5:1", 0.05, Wave.Square, 0.16f, 0.4).Named("boomtown rent");
}
