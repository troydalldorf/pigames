using Core.Sounds;

namespace DeadMansDice;

/// <summary>The table's own sounds: dice rattling in a cup, the cup coming down, and the sting of an accusation.</summary>
internal static class DiceSounds
{
    private static Sound Click(double hz) => Sound.Noise(0.018, hz, hz * 0.6, 0.2f).With(Sound.Tone(Wave.Triangle, hz / 6, hz / 8, 0.02, 0.12f));

    public static readonly Sound Rattle = Click(5200).Then(Sound.Silence(0.035)).Then(Click(3900)).Then(Sound.Silence(0.02))
        .Then(Click(6100)).Then(Sound.Silence(0.045)).Then(Click(4500)).Then(Sound.Silence(0.03)).Repeat(4).Named("dice rattle");
    public static readonly Sound CupDown = Sound.Tone(Wave.Triangle, 150, 45, 0.16, 0.4f).With(Sound.Noise(0.06, 2400, 500, 0.22f)).Named("cup down");
    public static readonly Sound Accuse = Sound.Notes("A4:1 D#4:3", 0.11, Wave.Square, 0.2f)
        .With(Sound.Notes("A2:1 D#2:3", 0.11, Wave.Triangle, 0.3f)).Echo(0.12, 0.3f, 2).Named("liar");
    public static readonly Sound Found = Sound.Tone(Wave.Pulse25, 440, 440, 0.09, 0.2f).Named("die found");
}
