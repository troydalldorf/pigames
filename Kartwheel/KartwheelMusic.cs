using Core.Sounds;

namespace Kartwheel;

/// <summary>Kartwheel's music: four racing tunes shared out so no two races in a row in a cup sound the same. The last lap is faster.</summary>
public static class KartwheelMusic
{
    public static readonly Song Sunny = new("kartwheel sunny", new Arrangement(
        Chords: "C F C G  C F G C  Am F C G  F G C C",
        Lead: """
            G5 E5:.5 G5:.5 C6 G5 | A5 F5:.5 A5:.5 C6:2 | G5 E5:.5 G5:.5 E5 C5 | D5 G5 B5:2 |
            G5 E5:.5 G5:.5 C6 G5 | A5 C6 F6 C6 | B5:.5 D6:.5 B5 G5 D5 | C6:2 -:2 |
            E6:1.5 C6:.5 A5 C6 | A5:1.5 C6:.5 F5:2 | G5:.5 C6:.5 E6 C6 G5 | D6:1.5 B5:.5 G5:2 |
            A5 C6:.5 A5:.5 F5 A5 | B5 D6:.5 B5:.5 G5 B5 | C6 E6 G6 E6 | C6:2 -:2
            """,
        Bass: "r.f.r.f.", Comp: "..#...#...#...#.",
        Drums: "B.h.X.h.B.h.X.hh", FullDrums: "B.hhX.hhB.hKX.hh", Voice: Wave.Square, Harmony: true), new double[] { 138, 154 });

    public static readonly Song Seaside = new("kartwheel seaside", new Arrangement(
        Chords: "G C D G  G Em C D  Em C G D  C D G G",
        Lead: """
            D5:.5 G5 B5:.5 D6 B5 | E5:.5 G5 C6:.5 E6 C6 | D6:.5 A5 F#5:.5 A5 D5 | B5 G5 D5:2 |
            D5:.5 G5 B5:.5 D6 B5 | E6:.5 B5 G5:.5 E5:2 | E5 G5 C6 E6 | D6 A5 F#5:2 |
            G5:1.5 E5:.5 B5 G5 | G5:1.5 E5:.5 C6 G5 | B5:1.5 D6:.5 G6 D6 | A5 F#5 D5:2 |
            E6 C6 G5 C6 | F#6 D6 A5 D6 | G6 D6 B5 D6 | G5:2 -:2
            """,
        Bass: "r..f.r.f", Comp: "..#..#....#..#..",
        Drums: "B.hhX.hhB.hKX.hh", FullDrums: "BhhKXhhoBhhKXhho", Harmony: true), new double[] { 130, 145 });

    public static readonly Song Storm = new("kartwheel storm", new Arrangement(
        Chords: "Am Am G E  Am F G E  Dm Am F E  F G Am E",
        Lead: """
            A5:.5 E5:.5 A5:.5 B5:.5 C6 A5 | E6:1.5 D6:.5 C6 A5 | B5 D6 G5:2 | G#5 B5 E5:2 |
            A5:.5 E5:.5 A5:.5 B5:.5 C6 E6 | F6:1.5 E6:.5 C6 A5 | D6 B5 G5 B5 | E6 B5 G#5:2 |
            D6:.5 A5:.5 F5:.5 A5:.5 D6 F6 | E6:.5 C6:.5 A5:.5 C6:.5 E6:2 | C6 A5 F5 A5 | B5 G#5 E5:2 |
            F5 A5 C6 F6 | G5 B5 D6 G6 | E6 C6 A5 C6 | B5 E6 G#5 B5
            """,
        Bass: "rrorrror", Comp: "0.1.2.1.0.1.2.1.",
        Drums: "B.h.X.h.B.hKX.h.", FullDrums: "BhhKXhhKBhKhXhho"), new double[] { 142, 157 });

    public static readonly Song Night = new("kartwheel night", new Arrangement(
        Chords: "Dm C Bb A  Dm C Bb A  Gm Dm Bb C  Gm Bb A A",
        Lead: """
            D5:.5 F5:.5 A5 D6 A5 | E5:.5 G5:.5 C6 G5 E5 | D5:.5 F5:.5 Bb5 D6 Bb5 | C#6 A5 E5:2 |
            F6:1.5 E6:.5 D6 A5 | E6:1.5 D6:.5 C6 G5 | D6 Bb5 F5 Bb5 | A5 C#6 E6:2 |
            G5 Bb5 D6 Bb5 | A5 F5 D5:2 | F5 Bb5 D6 F6 | E6 C6 G5:2 |
            D6:1.5 Bb5:.5 G5 Bb5 | D6:1.5 F6:.5 Bb5 D6 | E6 C#6 A5 C#6 | A5:3 -
            """,
        Bass: "rorororo", Comp: "0120120120120121",
        Drums: "B.o.X.o.B.o.X.o.", FullDrums: "BhohXhohBhKhXhoh"), new double[] { 134, 148 });

    /// <summary>In the order of Track.All: the Ember Cup's four, then the Storm Cup's.</summary>
    private static readonly Song[] ByTrack = { Sunny, Seaside, Storm, Seaside, Sunny, Night, Storm, Night };

    /// <summary>The tune for a track, by its place in Track.All; the battle bowl (not in it) gets the night one.</summary>
    public static Song For(int track) => track < 0 ? Night : ByTrack[track % ByTrack.Length];
}
