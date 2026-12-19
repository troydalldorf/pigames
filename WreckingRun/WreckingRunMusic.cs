using Core.Sounds;

namespace WreckingRun;

/// <summary>Wrecking Run's music: a swaggering desert-rock riff that picks up as the base comes apart.</summary>
public static class WreckingRunMusic
{
    public static readonly Song Convoy = new("wrecking run convoy", new Arrangement(
        Chords: "Em Em G A  Em Em C D  G D Am Em  C G D Em",
        Lead: """
            E5:1.5 G5:.5 B5 G5 | E5:.5 E5:.5 G5 B5:2 | D6:1.5 B5:.5 G5 B5 | C#6 A5 E5:2 |
            E5:1.5 G5:.5 B5 G5 | E6:.5 D6:.5 B5 G5:2 | C6:1.5 B5:.5 G5 E5 | F#5 A5 D6:2 |
            B5:1.5 D6:.5 G6 D6 | A5:1.5 D6:.5 F#6 D6 | C6 E6 A5 C6 | B5:.5 A5:.5 G5 E5:2 |
            G5 C6 E6 C6 | D6:1.5 B5:.5 G5 B5 | A5 F#5 D5 F#5 | E5:2 -:2
            """,
        Bass: "rrorrrfo", Comp: "..#...#...#..#..",
        Drums: "K.h.X.h.K.h.X.h.", FullDrums: "BhhhXhhhBhBhXhho", Voice: Wave.Square, Harmony: true), new double[] { 120, 132, 144 });

    /// <summary>Calm outside, quicker once you're breaking things, flat out while something big is falling.</summary>
    public static int Pace(int levelled, bool falling) => falling ? 2 : levelled >= 8 ? 1 : 0;
}
