using Core.Sounds;

namespace DragonEgg;

internal static class DragonEggSounds
{
    /// <summary>The plunger: a spring thunk and a rising launch.</summary>
    public static readonly Sound Plunger = Sound.Tone(Wave.Triangle, 140, 60, 0.1, 0.3f, 0.003, 2)
        .Then(Sound.Tone(Wave.Square, 300, 1100, 0.14, 0.18f, 0.003, 1)).Named("dragon egg plunger");
    /// <summary>The egg cracking open: a crunch, then a rising roar.</summary>
    public static readonly Sound Crack = Sound.Noise(0.12, 9000, 2000, 0.28f).With(Sound.Tone(Wave.Square, 900, 300, 0.1, 0.15f, 0.003, 2))
        .Then(Sound.Tone(Wave.Saw, 90, 260, 0.35, 0.2f, 0.01, 0.6, 0.06, 22)).Named("dragon egg crack");
}
