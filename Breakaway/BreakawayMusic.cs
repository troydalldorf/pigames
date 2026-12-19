using Core.Sounds;

namespace Breakaway;

/// <summary>Breakaway's music: bright synth for Neon Strait, a dark chase for Stormline, a calypso for Island Run. The last lap is faster.</summary>
public static class BreakawayMusic
{
    /// <summary>In the order of the game's tracks.</summary>
    public static readonly Song[] Tracks =
    {
        new("breakaway neon", new Arrangement(
            Chords: "Am F C G  Am F C E  F G Am Am  F G E E",
            Lead: """
                A5:1.5 E5:.5 C5 E5 | F5:1.5 A5:.5 C6 A5 | G5:1.5 E5:.5 C5 E5 | D5:1.5 G5:.5 B5:2 |
                A5:1.5 E5:.5 C5 E5 | F5:1.5 A5:.5 C6 A5 | E5 G5 C6 G5 | B5:1.5 G#5:.5 E5:2 |
                C6:.5 A5:.5 F5:.5 A5:.5 C6 A5 | D6:.5 B5:.5 G5:.5 B5:.5 D6 B5 | E6:1.5 C6:.5 A5:2 | C6 B5 A5:2 |
                F5:.5 A5:.5 C6 A5 F5 | G5:.5 B5:.5 D6 B5 G5 | E5 G#5 B5 G#5 | E6:3 -
                """,
            Bass: "rorororo", Comp: "0120120120120121",
            Drums: "B.o.X.o.B.o.X.o.", FullDrums: "BhohXhohBhKhXhoh"), new double[] { 138, 150 }),
        new("breakaway storm", new Arrangement(
            Chords: "Dm Dm Bb C  Dm Gm Bb A  Gm Dm Bb F  Gm Dm A A",
            Lead: """
                D5 F5:.5 D5:.5 A5:2 | F5:.5 G5:.5 A5 D5:2 | D5 F5 Bb5 F5 | G5 E5 C5:2 |
                D5 F5:.5 D5:.5 A5:2 | Bb5 A5:.5 G5:.5 D5:2 | F5 Bb5 D6 Bb5 | C#6 A5 E5:2 |
                G5:1.5 A5:.5 Bb5 D6 | A5:1.5 F5:.5 D5:2 | Bb5:1.5 C6:.5 D6 Bb5 | C6 A5 F5:2 |
                G5:1.5 A5:.5 Bb5 G5 | A5 D6 F6 D6 | E6 C#6 A5 E5 | A5:3 -
                """,
            Bass: "rrrrrrrr", Comp: "0.0.1.0.2.0.1.0.",
            Drums: "B.hKX.h.B.hKX.h.", FullDrums: "BhKhXhhKBhKhXhKh"), new double[] { 134, 146 }),
        new("breakaway island", new Arrangement(
            Chords: "F Bb C F  F Bb C F  Dm Bb F C  Bb C F F",
            Lead: """
                F5:.5 A5 F5:.5 C6 A5 | Bb5:.5 D6 Bb5:.5 F5:2 | G5:.5 C6 G5:.5 E5 G5 | A5 C6 F5:2 |
                F5:.5 A5 F5:.5 C6 A5 | Bb5:.5 D6 Bb5:.5 F5 Bb5 | C6:.5 Bb5:.5 G5:.5 E5:.5 C5 E5 | F5:2 -:2 |
                D5:.5 F5 A5:.5 D6 A5 | D6:.5 Bb5 F5:.5 D5 F5 | C6:.5 A5 F5:.5 A5 C6 | G5 E5 G5 C6 |
                D6 Bb5 F5 Bb5 | E5 G5 C6 E6 | F6 C6 A5 C6 | F5:2 -:2
                """,
            Bass: "r..f.r.f", Comp: "..#..#....#..#..",
            Drums: "B.hhX.hhB.hKX.hh", FullDrums: "BhhKXhhoBhhKXhho", Voice: Wave.Square, Harmony: true), new double[] { 124, 136 }),
    };
}
