using Core.Sounds;

namespace Stormhold;

internal static class StormholdSounds
{
    /// <summary>The spring plunger: a thunk and a rising whistle.</summary>
    public static readonly Sound Plunger = Sound.Tone(Wave.Triangle, 150, 70, 0.08, 0.3f, 0.003, 2)
        .Then(Sound.Tone(Wave.Square, 260, 900, 0.16, 0.16f, 0.003, 1)).Named("stormhold plunger");
    /// <summary>A slingshot kick: a sharp, dry snap.</summary>
    public static readonly Sound Sling = Sound.Tone(Wave.Square, 1500, 400, 0.05, 0.22f, 0.002, 2)
        .With(Sound.Noise(0.03, 9000, 3000, 0.12f)).Named("stormhold sling");
    /// <summary>A rune target: a clear chime.</summary>
    public static readonly Sound Target = Sound.Tone(Wave.Triangle, 1318, 1318, 0.14, 0.3f, 0.002, 2)
        .With(Sound.Tone(Wave.Sine, 2637, 2637, 0.1, 0.1f, 0.002, 2)).Named("stormhold target");
    /// <summary>The spinner: a quick flutter.</summary>
    public static readonly Sound Spinner = Sound.Tone(Wave.Pulse25, 1100, 1500, 0.04, 0.14f, 0.002, 1)
        .Then(Sound.Tone(Wave.Pulse25, 1500, 1100, 0.04, 0.14f, 0.002, 1)).Named("stormhold spinner");
    /// <summary>Skybridge: a fast rising sweep with a sparkle.</summary>
    public static readonly Sound Ramp = Sound.Tone(Wave.Square, 300, 1500, 0.22, 0.17f, 0.005, 0.7)
        .With(Sound.Noise(0.2, 2000, 9000, 0.08f)).Then(Sound.Notes("E6:0.5 B6:1", 0.05, Wave.Triangle, 0.2f, 0.8)).Named("stormhold ramp");
    /// <summary>Thunderclap: a crack and a rumble.</summary>
    public static readonly Sound Thunder = Sound.Noise(0.5, 8000, 150, 0.32f, 0.001, 1.3)
        .With(Sound.Tone(Wave.Sine, 80, 35, 0.5, 0.28f, 0.01, 1.5)).Named("stormhold thunder");
    /// <summary>The bell tower saucer taking the ball: a low bell.</summary>
    public static readonly Sound Toll = Sound.Tone(Wave.Sine, 392, 388, 0.5, 0.3f, 0.002, 2.5)
        .With(Sound.Tone(Wave.Sine, 588, 584, 0.4, 0.14f, 0.002, 3)).Named("stormhold toll");
}
