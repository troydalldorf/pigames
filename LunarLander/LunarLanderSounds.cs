using Core.Sounds;

namespace LunarLander;

/// <summary>Lunar Lander's own sounds: the engine burst, the low-fuel alarm, the touchdown.</summary>
internal static class LunarLanderSounds
{
    public static readonly Sound Engine = Sound.Noise(0.14, 500, 380, 0.16f, 0.01, 0.5)
        .With(Sound.Tone(Wave.Saw, 70, 60, 0.14, 0.08f, 0.01, 0.5)).Named("lander thrust");
    public static readonly Sound AbortBurn = Sound.Noise(0.2, 900, 500, 0.2f, 0.01, 0.6)
        .With(Sound.Tone(Wave.Saw, 110, 80, 0.2, 0.1f, 0.01, 0.6)).Named("lander abort");
    public static readonly Sound LowFuel = Sound.Tone(Wave.Square, 1000, 1000, 0.07, 0.15f, 0.002, 0.5)
        .Then(Sound.Tone(Wave.Square, 750, 750, 0.07, 0.15f, 0.002, 0.5)).Named("lander low fuel");
    public static readonly Sound Touchdown = Sound.Tone(Wave.Triangle, 200, 90, 0.08, 0.3f, 0.002, 2)
        .Then(Sound.Notes("C5:0.5 G5:1.5", 0.06, Wave.Triangle, 0.3f, 0.8)).Named("lander touchdown");
    public static readonly Sound Perfect = Sound.Tone(Wave.Triangle, 200, 90, 0.08, 0.3f, 0.002, 2)
        .Then(Sound.Notes("C5:0.5 E5:0.5 G5:0.5 C6:2", 0.06, Wave.Square, 0.18f, 0.7)).Named("lander perfect");
}
