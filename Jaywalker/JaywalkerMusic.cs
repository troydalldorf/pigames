using Core.Sounds;

namespace Jaywalker;

/// <summary>Jaywalker's music: a daft ragtime that hurries up the further you get.</summary>
public static class JaywalkerMusic
{
    public static readonly Song Rag = new("jaywalker rag", new Arrangement(
        Chords: "C C F C  G C D G  Am E F C  F C G C",
        Lead: """
            G5:.5 E5:.5 G5:.5 A5:.5 G5 E5 | C6:.5 G5:.5 E5:.5 G5:.5 C6 - | A5:.5 F5:.5 A5:.5 C6:.5 A5 F5 | G5 E5 C5:2 |
            B5:.5 G5:.5 B5:.5 D6:.5 B5 G5 | C6:.5 G5:.5 E5:.5 G5:.5 C6 G5 | A5:.5 F#5:.5 D5:.5 F#5:.5 A5 C6 | B5 G5 D5 - |
            A5:.5 C6:.5 E6 C6 A5 | G#5:.5 B5:.5 E6 B5 G#5 | A5:.5 C6:.5 F6 C6 A5 | G5:.5 C6:.5 E6:2 G5 |
            F6:.5 C6:.5 A5:.5 C6:.5 F6 C6 | E6:.5 C6:.5 G5:.5 C6:.5 E6 C6 | D6 B5 G5 F5 | C6 - C6 -
            """,
        Bass: "r.f.r.f.", Comp: "..#...#...#...#.",
        Drums: "K...S...K...S..S", FullDrums: "B.hSX.h.B.hSX.hS", Voice: Wave.Square), new double[] { 122, 133, 145 });

    /// <summary>The version for how many rows up the street the player has got; a rush hour adds one.</summary>
    public static int Pace(int row, bool rush) => Math.Min(2, row / 50) + (rush ? 1 : 0);
}
