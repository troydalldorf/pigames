using Core.Sounds;

namespace Topple;

/// <summary>Topple's music: a monster-movie stomp that gets faster as sunrise nears.</summary>
public static class ToppleMusic
{
    public static readonly Song Stomp = new("topple stomp", new Arrangement(
        Chords: "Gm Gm Eb D  Gm Cm Eb D  Cm Gm Cm D  Eb Cm D Gm",
        Lead: """
            G5 -:.5 G5:.5 Bb5 G5 | D5:1.5 F5:.5 G5:2 | Bb5 G5 Eb5 G5 | F#5 A5 D5:2 |
            G5 -:.5 G5:.5 Bb5 D6 | Eb6:1.5 D6:.5 C6 G5 | Bb5 G5 Eb5 Bb5 | A5 F#5 D5:2 |
            C6:.5 C6:.5 Eb6 C6 G5 | Bb5:.5 Bb5:.5 D6 Bb5 G5 | C6:.5 D6:.5 Eb6 G6 Eb6 | D6 A5 F#5:2 |
            G5:1.5 Bb5:.5 Eb6 Bb5 | G5:1.5 C6:.5 Eb6 C6 | D6 C6 A5 F#5 | G5:2 -:2
            """,
        Bass: "r.r.f.ro", Comp: "#..#....#..#....",
        Drums: "K.h.X.h.KKh.X.h.", FullDrums: "BhhhXhhKBKhhXhho", Voice: Wave.Square, Harmony: true), new double[] { 112, 124, 138 });

    /// <summary>The version for how much of the night has gone, from 0 to 1.</summary>
    public static int Pace(float nightDone) => nightDone > 0.8f ? 2 : nightDone > 0.5f ? 1 : 0;
}
