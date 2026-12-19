using Core.Sounds;

namespace Brinepop;

/// <summary>Brinepop's music: a bubbly tune in three keys through the twenty-five rooms. It hurries when the crabs do, and again for the Undertow.</summary>
public static class BrinepopMusic
{
    private const int RoomsEach = 9;

    private static readonly Arrangement Bubbles = new(
        Chords: "C Am F G  C Am Dm G  F C Dm G  F G C C",
        Lead: """
            E5:.5 G5:.5 C6:.5 G5:.5 E6 C6 | C6:.5 A5:.5 E5:.5 A5:.5 C6:2 | F5:.5 A5:.5 C6:.5 A5:.5 F6 C6 | D6:.5 B5:.5 G5:.5 B5:.5 D6:2 |
            E5:.5 G5:.5 C6:.5 G5:.5 E6 C6 | A5 C6:.5 E6:.5 A5:2 | F5 A5 D6 A5 | B5 G5 D5:2 |
            A5:1.5 C6:.5 F5:2 | G5:1.5 C6:.5 E5:2 | F5:1.5 A5:.5 D5:2 | G5 B5 D6:2 |
            C6 A5:.5 C6:.5 F6 C6 | D6 B5:.5 D6:.5 G6 D6 | E6 C6 G5 E5 | C5:2 -:2
            """,
        Bass: "r.o.r.o.", Comp: "..0...1...2...1.",
        Drums: "K.h.S.h.K.h.S.hh", FullDrums: "B.hhX.hhB.hKX.hh", Voice: Wave.Square);

    public static readonly Song[] Grottoes =
    {
        new("brinepop shallows", Bubbles, new double[] { 124, 142, 158 }),
        new("brinepop reef", Bubbles with { Comp = "0.1.2.1.0.1.2.1." }, new double[] { 128, 146, 162 }, 2),
        new("brinepop deep", Bubbles with { Bass = "rr.rrr.f", Comp = "0.1.2.1.0.1.2.1.", Voice = Wave.Pulse25 }, new double[] { 132, 150, 166 }, -3),
    };

    public static Song For(int room) => Grottoes[Math.Min(room / RoomsEach, Grottoes.Length - 1)];
}
