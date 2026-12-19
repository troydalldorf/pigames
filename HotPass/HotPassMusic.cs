using Core.Sounds;

namespace HotPass;

/// <summary>Hot Pass's music: a kitchen polka that speeds up for the last minute and again for the last half, and a step early while something burns.</summary>
public static class HotPassMusic
{
    public static readonly Song Polka = new("hot pass polka", new Arrangement(
        Chords: "Am E E Am  Am E E Am  C G G C  F Am E Am",
        Lead: """
            A5:.5 C6:.5 E6:.5 C6:.5 A5 E5 | G#5:.5 B5:.5 E6:.5 B5:.5 G#5 E5 | B5:.5 D6:.5 B5 G#5 B5 | C6 A5 E5:2 |
            A5:.5 C6:.5 E6:.5 C6:.5 A5 C6 | E6:.5 B5:.5 G#5:.5 B5:.5 E6 B5 | G#5 B5 E6 D6 | C6 A5:.5 B5:.5 A5:2 |
            G5:.5 C6:.5 E6 G6 E6 | D6:.5 B5:.5 G5 B5 D6 | G6:.5 F6:.5 D6 B5 D6 | E6 C6 G5:2 |
            F6:.5 C6:.5 A5 C6 F6 | E6:.5 C6:.5 A5 C6 E6 | B5 D6 G#5 B5 | A5:2 -:2
            """,
        Bass: "r.f.r.f.", Comp: "..#...#...#...#.",
        Drums: "K.h.S.h.K.h.S.h.", FullDrums: "B.hhX.hhB.hhX.hh", Voice: Wave.Square, Harmony: true), new double[] { 124, 138, 154 });

    public static int Pace(double secondsLeft, bool fire) => (secondsLeft <= 30 ? 2 : secondsLeft <= 60 ? 1 : 0) + (fire ? 1 : 0);
}
