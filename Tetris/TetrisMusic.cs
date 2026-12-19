using Core.Sounds;

namespace Tetris;

/// <summary>An original tune in the style of a Russian folk dance, in five tempos: faster with the level, and one notch more in danger.</summary>
public static class TetrisMusic
{
    public static readonly Song Dance = new("tetris dance", new Arrangement(
        Chords: "Dm Gm A Dm  Dm Gm A Dm  F C Gm Dm  Gm Dm A A",
        Lead: """
            D5 F5:.5 E5:.5 D5 A4 | G5 Bb5:.5 A5:.5 G5 D5 | E5:.5 G5:.5 A5:.5 G5:.5 E5 C#5 | D5 F5 D5:2 |
            A5 D6:.5 C6:.5 A5 F5 | Bb5 A5:.5 G5:.5 D5 G5 | A5:.5 G5:.5 E5:.5 C#5:.5 E5 G5 | F5:.5 E5:.5 D5 D5:2 |
            A5:1.5 C6:.5 A5 F5 | G5:1.5 C6:.5 G5 E5 | Bb5:1.5 A5:.5 G5 Bb5 | A5:2 F5:2 |
            G5:.5 A5:.5 Bb5 D6 Bb5 | A5:.5 Bb5:.5 A5:.5 F5:.5 D5:2 | E5:.5 F5:.5 E5:.5 C#5:.5 A4 C#5 | E5 G5 A5 -
            """,
        Bass: "r.f.r.f.", Comp: "..#...#...#...#.",
        Drums: "K...S...K...S...", FullDrums: "B.h.X.hhB.h.X.hh"), new double[] { 112, 122, 134, 146, 160 });

    /// <summary>The version for a level: a notch every three levels, and one more when the stack is near the top.</summary>
    public static int Pace(int level, bool danger) => Math.Min(3, (level - 1) / 3) + (danger ? 1 : 0);
}
