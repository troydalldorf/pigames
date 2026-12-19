using Core.Sounds;

namespace Minesweeper;

/// <summary>Mine Sweeper's music: quiet, careful footsteps in A minor, a little quicker when the board is nearly clear or a hunt is nearly won.</summary>
public static class MinesweeperMusic
{
    public static readonly Song Footsteps = new("mine sweeper footsteps", new Arrangement(
        Chords: "Am E Am E  Dm Am E Am  F C Dm Am  F Dm E Am",
        Lead: """
            A5:.5 -:.5 C6:.5 -:.5 E6 C6 | B5:.5 -:.5 G#5:.5 -:.5 E5:2 | A5:.5 -:.5 E5:.5 -:.5 A5 C6 | B5:.5 -:.5 D6:.5 -:.5 G#5:2 |
            D6:.5 -:.5 A5:.5 -:.5 F5 A5 | C6:.5 -:.5 A5:.5 -:.5 E5:2 | G#5 B5 E6 B5 | A5:2 -:2 |
            C6:1.5 A5:.5 F5 A5 | G5:1.5 E5:.5 C5:2 | F5 A5 D6 A5 | C6 A5 E5:2 |
            A5 C6 F6 C6 | D6 A5 F5:2 | G#5 B5 D6 B5 | A5:2 -:2
            """,
        Bass: "r...f...", Comp: "....0.......1...",
        Drums: "K.......h.......", FullDrums: "K...h...K...h.h.", Voice: Wave.Square), new double[] { 92, 108 });
}
