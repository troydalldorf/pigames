using Core.Sounds;

namespace Blitz;

/// <summary>Blitz's music: a cheeky air-force march, faster in later cities and as the plane gets low.</summary>
public static class BlitzMusic
{
    public static readonly Song March = new("blitz march", new Arrangement(
        Chords: "Bb Bb Eb F  Bb Gm Cm F  Eb Bb F Bb  Eb Eb F Bb",
        Lead: """
            D5:.5 F5:.5 Bb5 F5 D5 | F5:1.5 Bb5:.5 D6:2 | Eb6 Bb5:.5 G5:.5 Bb5 G5 | A5 C6 F5:2 |
            D5:.5 F5:.5 Bb5 D6 Bb5 | D6:1.5 Bb5:.5 G5:2 | Eb6 C6 G5 C6 | C6 A5 F5:2 |
            G5:1.5 Bb5:.5 Eb6 Bb5 | F5:1.5 Bb5:.5 D6 Bb5 | A5:1.5 C6:.5 F6 C6 | D6 Bb5 F5:2 |
            Eb6:.5 Eb6:.5 G6 Eb6 Bb5 | G5 Bb5 Eb6:2 | F6 Eb6 C6 A5 | Bb5:2 -:2
            """,
        Bass: "r.f.r.f.", Comp: "..#...#...#...#.",
        Drums: "K.h.S.h.K.h.S.SS", FullDrums: "B.hhX.hhB.hhX.SS", Voice: Wave.Square, Harmony: true), new double[] { 114, 124, 136, 148 });

    public static int Pace(int level, bool low) => (level >= 6 ? 2 : level >= 3 ? 1 : 0) + (low ? 1 : 0);
}
