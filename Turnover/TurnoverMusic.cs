using Core.Sounds;

namespace Turnover;

/// <summary>Turnover's music: a tiptoe tune for the night baker, in a new key for each kitchen. A race is quicker once someone is a round from winning or time is short.</summary>
public static class TurnoverMusic
{
    private static readonly Arrangement Baker = new(
        Chords: "F Dm Gm C  F Dm Bb C  Bb F Gm Dm  Bb C F F",
        Lead: """
            C6 A5:.5 C6:.5 F5 A5 | D6 A5:.5 D6:.5 F5:2 | Bb5 G5:.5 Bb5:.5 D5 G5 | E5 G5 C6:2 |
            C6 A5:.5 C6:.5 F6 C6 | D6:1.5 A5:.5 F5:2 | D6 Bb5 F5 Bb5 | G5 E5 C5:2 |
            F6:1.5 D6:.5 Bb5 D6 | C6:1.5 A5:.5 F5:2 | Bb5:.5 D6:.5 G6 D6 Bb5 | A5 F5 D5:2 |
            D6 F6:.5 D6:.5 Bb5 D6 | E6 G6:.5 E6:.5 C6 E6 | F6 C6 A5 C6 | F5:2 -:2
            """,
        Bass: "r...f...", Comp: "..0...1...2...1.",
        Drums: "K.....h.S.....h.", FullDrums: "K.h.S.h.K.hKS.hh", Voice: Wave.Square);

    /// <summary>One for each kitchen.</summary>
    public static readonly Song[] Kitchens =
    {
        new("turnover kitchen 1", Baker, new double[] { 102, 122 }),
        new("turnover kitchen 2", Baker with { Comp = "0.1.2.1.0.1.2.1.", Bass = "r..f.r.f" }, new double[] { 108, 128 }, 2),
        new("turnover kitchen 3", Baker with { Voice = Wave.Pulse25, Echo = 0.75 }, new double[] { 112, 132 }, -3),
    };
}
