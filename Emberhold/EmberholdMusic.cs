using Core.Sounds;

namespace Emberhold;

/// <summary>Emberhold's music: a marching tune for the road, in a new key each stage, which picks up for every fight; and one for the bosses.</summary>
public static class EmberholdMusic
{
    private static readonly Arrangement March = new(
        Chords: "Dm C Dm Am  Bb C Dm Dm  F C Gm Dm  Bb C A Dm",
        Lead: """
            D5:1.5 E5:.5 F5 A5 | G5:1.5 E5:.5 C5:2 | D5:.5 F5:.5 A5 D6 A5 | C6 A5 E5:2 |
            D6:1.5 C6:.5 Bb5 F5 | E6:1.5 D6:.5 C6 G5 | F6 E6 D6 A5 | D6:3 - |
            C6:1.5 A5:.5 F5 A5 | G5:1.5 C6:.5 E6 C6 | D6 Bb5 G5 Bb5 | A5 F5 D5:2 |
            Bb5 D6 F6 D6 | C6 E6 G6 E6 | C#6 E6 A5 C#6 | D6:3 -
            """,
        Bass: "r.rrr.rf", Comp: "#.0.#.0.#.0.#.0.",
        Drums: "K...S...K.K.S...", FullDrums: "B.K.X.hKB.K.X.hh");

    /// <summary>One for each stage; Fenmire's is lower and echoes.</summary>
    public static readonly Song[] Stages =
    {
        new("emberhold stage 1", March, new double[] { 112, 126 }),
        new("emberhold stage 2", March with { Comp = "0.1.2.1.0.1.2.1." }, new double[] { 118, 132 }, 2),
        new("emberhold stage 3", March with { Comp = "0...1...2...1...", Echo = 0.75 }, new double[] { 106, 122 }, -3),
    };

    public static readonly Song Boss = new("emberhold boss", new Arrangement(
        Chords: "Dm Dm Bb A  Gm Dm Eb A",
        Lead: """
            D5:.5 D5:.5 F5:.5 D5:.5 A5 F5 | D5:.5 D5:.5 F5:.5 A5:.5 D6 A5 | Bb5 F5:.5 Bb5:.5 D6 Bb5 | C#6 A5 E5:2 |
            G5:.5 Bb5:.5 D6 G6 D6 | F6:.5 D6:.5 A5 D6:2 | Eb6 Bb5 G5 Bb5 | E6 C#6 A5 C#6
            """,
        Bass: "rrrrrrrr", Comp: "#..#..#.#..#..#.",
        Drums: "B.K.X.h.B.K.X.hK", FullDrums: "BhKhXhKhBhKhXhXX"), new double[] { 136, 150 });
}
