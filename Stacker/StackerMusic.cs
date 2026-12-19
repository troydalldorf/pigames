using Core.Sounds;

namespace Stacker;

/// <summary>Stacker's music: a bright climbing tune, faster and fuller in each zone on the way up to space.</summary>
public static class StackerMusic
{
    public static readonly Song Climb = new("stacker climb", new Arrangement(
        Chords: "A F#m D E  A C#m D E  F#m D A E  D E A A",
        Lead: """
            A5 E5:.5 A5:.5 C#6:2 | C#6 A5:.5 C#6:.5 F#5:2 | D6 A5:.5 D6:.5 F#6 D6 | E6 B5 G#5:2 |
            A5 C#6:.5 E6:.5 C#6 A5 | G#5 C#6:.5 E6:.5 C#6:2 | F#5 A5 D6 A5 | B5 G#5 E5:2 |
            F#5:.5 A5:.5 C#6 F#6 C#6 | F#5:.5 A5:.5 D6 F#6 D6 | E6 C#6 A5 C#6 | B5 E6 G#5:2 |
            D6:1.5 F#6:.5 A5 D6 | E6:1.5 G#6:.5 B5 E6 | C#6 E6 A6 E6 | A5:2 -:2
            """,
        Bass: "r.r.r.rf", Comp: "0.1.2.1.0.1.2.1.",
        Drums: "K.h.S.h.K.h.S.h.", FullDrums: "B.hhX.hhB.hKX.hh"), new double[] { 104, 114, 125, 137 });
}
