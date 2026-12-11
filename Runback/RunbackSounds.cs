using Core.Sounds;

namespace Runback;

/// <summary>Runback's own sounds: dice rattling in a cup, and a hit checker knocked to the bar.</summary>
internal static class RunbackSounds
{
    private static Sound Knock(double hz) => Sound.Tone(Wave.Triangle, hz, hz * 0.45, 0.03, 0.28f, 0.002, 2)
        .With(Sound.Noise(0.02, 9000, 4000, 0.1f));
    private static Sound Gap(double s) => Sound.Tone(Wave.Sine, 100, 100, s, 0f);

    public static readonly Sound Dice = Knock(1500).Then(Gap(0.03)).Then(Knock(1100)).Then(Gap(0.02))
        .Then(Knock(1700)).Then(Gap(0.04)).Then(Knock(1300)).Then(Gap(0.03)).Then(Knock(900)).Named("runback dice");
}
