using Core;
using Core.Sounds;

namespace Recall;

/// <summary>The sounds that belong to Echo: one musical tone for each pad, and a soft "wrong".</summary>
internal static class RecallSounds
{
    private static Sound Pad(string note, int n)
    {
        var f = Sound.Frequency(note);
        return Sound.Tone(Wave.Triangle, f, f, 0.34, 0.3f, 0.006, 1.6)
            .With(Sound.Tone(Wave.Sine, f * 2, f * 2, 0.34, 0.08f, 0.006, 2.2))
            .Named($"echo tone {n}");
    }

    // A major pentatonic set, so any order the pads come in sounds pleasant.
    public static readonly Sound EchoRed = Pad("G4", 1);
    public static readonly Sound EchoYellow = Pad("E5", 2);
    public static readonly Sound EchoGreen = Pad("E4", 3);
    public static readonly Sound EchoBlue = Pad("C5", 4);

    /// <summary>The pad's tone, for the button colour.</summary>
    public static Sound EchoPad(Buttons b) => b switch
    {
        Buttons.Red => EchoRed,
        Buttons.Yellow => EchoYellow,
        Buttons.Green => EchoGreen,
        _ => EchoBlue,
    };

    /// <summary>A wrong or missed pad: a low, falling buzz.</summary>
    public static readonly Sound EchoWrong = Sound.Tone(Wave.Saw, 220, 110, 0.32, 0.22f, 0.004, 1)
        .With(Sound.Tone(Wave.Square, 233, 117, 0.32, 0.1f, 0.004, 1)).Named("echo wrong");
}
