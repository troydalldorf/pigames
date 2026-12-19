using Core.Sounds;

namespace MetroRush;

/// <summary>Metro Rush's music: a funky G minor groove that gets quicker as the line does.</summary>
public static class MetroMusic
{
    public static readonly Song Groove = new("metro groove", new Arrangement(
        Chords: "Gm Gm C C  Gm Gm Eb F  Eb F Gm Gm  Eb F D D",
        Lead: """
            G5:.5 -:.5 Bb5:.5 G5:.5 -:.5 F5:.5 G5 | D5:.5 F5:.5 G5 -:2 | E5:.5 -:.5 G5:.5 E5:.5 -:.5 C5:.5 E5 | G5:.5 A5:.5 Bb5:.5 A5:.5 G5:2 |
            G5:.5 -:.5 Bb5:.5 G5:.5 -:.5 F5:.5 G5 | D5:.5 G5:.5 Bb5:.5 D6:.5 -:2 | Bb5 G5 Eb5:2 | C6 A5 F5:2 |
            G5:.5 Bb5 G5:.5 Bb5 G5 | A5:.5 C6 A5:.5 C6 A5 | Bb5:.5 D6 Bb5:.5 G5:2 | - G5:.5 Bb5:.5 D6:.5 Bb5:.5 G5 |
            Eb6 D6:.5 Bb5:.5 G5:2 | F5:.5 A5:.5 C6 A5:2 | D6:1.5 C6:.5 A5 F#5 | D5:.5 F#5:.5 A5:.5 C6:.5 D6 -
            """,
        Bass: "r.or.fro", Comp: "..#..#....#..#..",
        Drums: "B.h.X.hKh.K.X.h.", FullDrums: "BhhoXhhKhhBhXhoh", Voice: Wave.Square), new double[] { 106, 116, 127, 140 });

    /// <summary>The version for a running speed, spread evenly from the slowest to the fastest.</summary>
    public static int Pace(float speed, float slowest, float fastest) =>
        Math.Clamp((int)((speed - slowest) / (fastest - slowest) * Groove.Versions), 0, Groove.Versions - 1);
}
