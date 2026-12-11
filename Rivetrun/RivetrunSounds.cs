using Core.Sounds;

namespace Rivetrun;

internal static class RivetrunSounds
{
    /// <summary>The rivet gun: a hard thunk and a ringing ping.</summary>
    public static readonly Sound Rivet = Sound.Noise(0.025, 8000, 3000, 0.18f, 0.001, 2)
        .With(Sound.Tone(Wave.Square, 900, 260, 0.06, 0.16f, 0.001, 2))
        .With(Sound.Tone(Wave.Pulse25, 2600, 1800, 0.05, 0.06f, 0.001, 2)).Named("rivetrun rivet");
    /// <summary>Overdrive kicking in: an engine winding up.</summary>
    public static readonly Sound Overdrive = Sound.Tone(Wave.Saw, 120, 700, 0.4, 0.18f, 0.01, 0.8, 0.04, 22)
        .With(Sound.Noise(0.35, 1500, 6000, 0.08f, 0.02, 1)).Named("rivetrun overdrive");
    /// <summary>A rust wall smashed: a long metallic crunch.</summary>
    public static readonly Sound Smash = Sound.Noise(0.4, 4000, 300, 0.32f, 0.002, 1.2)
        .With(Sound.Tone(Wave.Square, 600, 150, 0.2, 0.12f, 0.002, 1.5)).With(Sound.Tone(Wave.Triangle, 1800, 1700, 0.3, 0.07f, 0.002, 2)).Named("rivetrun smash");
}
