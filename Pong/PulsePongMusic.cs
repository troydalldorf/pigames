using Core.Sounds;

namespace Pong;

/// <summary>Pulse Pong's music: a clipped electronic loop that speeds up with the rally, as the ball does.</summary>
public static class PulsePongMusic
{
    public static readonly Song Rally = new("pulse pong rally", new Arrangement(
        Chords: "Am Am F F  C C G E",
        Lead: """
            A5:.5 -:.5 E5:.5 -:.5 A5 C6 | E6:.5 -:.5 C6:.5 -:.5 A5:2 | F5:.5 -:.5 C6:.5 -:.5 A5 C6 | F6:.5 -:.5 C6:.5 -:.5 A5:2 |
            G5:.5 -:.5 E5:.5 -:.5 G5 C6 | E6:.5 -:.5 C6:.5 -:.5 G5:2 | D6:.5 -:.5 B5:.5 -:.5 G5 B5 | E6:.5 -:.5 B5:.5 -:.5 G#5:2
            """,
        Bass: "rrrrrrrr", Comp: "0.1.2.1.0.1.2.1.",
        Drums: "K.h.K.h.K.h.K.h.", FullDrums: "B.o.X.o.B.o.X.oh"), new double[] { 112, 124, 138, 152 });

    /// <summary>The version for a rally: a step at the 4th, 10th and 20th return.</summary>
    public static int Pace(int rally) => rally >= 20 ? 3 : rally >= 10 ? 2 : rally >= 4 ? 1 : 0;
}
