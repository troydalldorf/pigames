using Core.Sounds;

namespace Shunt;

/// <summary>Shunt's music: an easy goods-train shuffle, in a new key for each yard. Duels, and the end of a Night Run, are quicker.</summary>
public static class ShuntMusic
{
    private static readonly Arrangement Shuffle = new(
        Chords: "G G C G  Em C D G  C G Em D  C D G G",
        Lead: """
            D5:.5 G5:.5 B5 G5 D5 | B5:1.5 D6:.5 B5:2 | E5:.5 G5:.5 C6 G5 E5 | D5 B4 G5:2 |
            B5:1.5 G5:.5 E5 G5 | C6:1.5 G5:.5 E5:2 | F#5 A5 D6 A5 | G5:3 - |
            E6:1.5 C6:.5 G5 C6 | D6:1.5 B5:.5 G5:2 | E5 G5 B5 G5 | A5 F#5 D5:2 |
            G5:.5 C6:.5 E6 C6 G5 | A5:.5 D6:.5 F#6 D6 A5 | B5 D6 G5 B5 | G5:2 -:2
            """,
        Bass: "r.f.r.f.", Comp: "..#...#...#...#.",
        Drums: "K..hS..hK..hS..h", FullDrums: "B.hhX.hhB.hhX.hh", Voice: Wave.Square);

    /// <summary>One for each yard; Cold Store and Night Yard echo.</summary>
    public static readonly Song[] Yards =
    {
        new("shunt dockside", Shuffle, new double[] { 98, 116 }),
        new("shunt sinkholes", Shuffle with { Comp = "0.1.2.1.0.1.2.1." }, new double[] { 102, 120 }, 2),
        new("shunt cold store", Shuffle with { Comp = "0...1...2...1...", Voice = Wave.Pulse25, Echo = 0.75 }, new double[] { 92, 110 }, 4),
        new("shunt night yard", Shuffle with { Comp = "0.1.2.1.0.1.2.1.", Voice = Wave.Pulse25, Echo = 0.75 }, new double[] { 94, 114 }, -3),
    };
}
