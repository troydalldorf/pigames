using Core.Sounds;

namespace Round42;

/// <summary>Round 42's music: a driving C minor tune that speeds up over the forty-two rounds, and a heavier one for the three bosses.</summary>
public static class Round42Music
{
    public static readonly Song Rounds = new("round 42 rounds", new Arrangement(
        Chords: "Cm Cm Ab Bb  Cm Cm Ab G  Fm Cm Fm G  Ab Bb Cm G",
        Lead: """
            C5:.5 Eb5:.5 G5 Eb5 C5 | G5:1.5 F5:.5 Eb5:2 | Ab5 G5:.5 Eb5:.5 C5:2 | D5 F5 Bb5:2 |
            C5:.5 Eb5:.5 G5 Eb5 G5 | C6:1.5 Bb5:.5 G5:2 | Ab5 C6 Eb6 C6 | B5 G5 D5:2 |
            F5:.5 Ab5:.5 C6 Ab5 F5 | G5:.5 C6:.5 Eb6 C6 G5 | Ab5 C6 F6 C6 | D6 B5 G5:2 |
            Eb6:1.5 C6:.5 Ab5:2 | F6:1.5 D6:.5 Bb5:2 | G5 C6 Eb6 D6 | D6 B5 G5 -
            """,
        Bass: "rrorrrfo", Comp: "0.1.2.1.0.1.2.1.",
        Drums: "B.h.X.h.B.h.X.h.", FullDrums: "BhhhXhhKBhKhXhho"), new double[] { 118, 127, 137, 148 });

    public static readonly Song Boss = new("round 42 boss", new Arrangement(
        Chords: "Cm Db Cm G  Cm Ab Fm G",
        Lead: """
            C5:.5 C5:.5 Eb5:.5 C5:.5 G5 Eb5 | Db5:.5 Db5:.5 F5:.5 Db5:.5 Ab5 F5 | C5:.5 C5:.5 Eb5:.5 C5:.5 C6 G5 | B5 G5 D5:2 |
            Eb6:1.5 D6:.5 C6 G5 | C6:1.5 Ab5:.5 Eb5 Ab5 | F5 Ab5 C6 F6 | D6 B5 G5 B5
            """,
        Bass: "rrrrrrrr", Comp: "#..#..#.#..#..#.",
        Drums: "B.K.X.h.B.K.X.hK", FullDrums: "BhKhXhKhBhKhXhXX"), new double[] { 138, 152 });

    /// <summary>The version for a round: a step every eleven rounds, and one more for the last few aliens.</summary>
    public static int Pace(int round, bool few) => Math.Max(0, round - 1) / 11 + (few ? 1 : 0);
}
