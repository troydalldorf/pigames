using Core.Sounds;

namespace Tetris;

/// <summary>The tune everyone knows from this game: Korobeiniki, a traditional 19th-century Russian song, arranged here in five tempos: faster with the level, and one notch more in danger.</summary>
public static class TetrisMusic
{
    public static readonly Song Korobeiniki = new("tetris korobeiniki", new Arrangement(
        Chords: "E Am E Am  Dm C E Am  Am E Am E  Am E Am E",
        Lead: """
            E5 B4:.5 C5:.5 D5 C5:.5 B4:.5 | A4 A4:.5 C5:.5 E5 D5:.5 C5:.5 | B4:1.5 C5:.5 D5 E5 | C5 A4 A4:2 |
            -:.5 D5 F5:.5 A5 G5:.5 F5:.5 | E5:1.5 C5:.5 E5 D5:.5 C5:.5 | B4 B4:.5 C5:.5 D5 E5 | C5 A4 A4 - |
            E5:2 C5:2 | D5:2 B4:2 | C5:2 A4:2 | G#4:2 B4:2 |
            E5:2 C5:2 | D5:2 B4:2 | C5 E5 A5:2 | G#5:3 -
            """,
        Bass: "rorororo", Comp: "..#...#...#...#.",
        Drums: "K...h...K...h...", FullDrums: "B.h.X.h.B.h.X.hh", Harmony: true), new double[] { 146, 152, 160, 170, 182 });

    /// <summary>The version for a level: a notch every three levels, and one more when the stack is near the top.</summary>
    public static int Pace(int level, bool danger) => Math.Min(3, (level - 1) / 3) + (danger ? 1 : 0);
}
