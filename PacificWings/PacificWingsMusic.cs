using Core.Sounds;

namespace PacificWings;

/// <summary>Pacific Wings' music: a flying march in a key for each sector, a darker one for the bosses, and a homecoming for the carrier.</summary>
public static class PacificWingsMusic
{
    private static readonly Arrangement March = new(
        Chords: "Bb Bb Eb F  Bb Gm Eb F  Eb Bb Cm F  Eb Bb F Bb",
        Lead: """
            F5:.5 Bb5:.5 D6 Bb5 F5 | D5 F5 Bb5:2 | G5:.5 Bb5:.5 Eb6 Bb5 G5 | F5 A5 C6:2 |
            D6:1.5 C6:.5 Bb5 F5 | G5 Bb5 D6:2 | Eb6:1.5 D6:.5 Bb5 G5 | C6:1.5 A5:.5 F5:2 |
            G5:1.5 Bb5:.5 Eb6 D6 | D6:1.5 Bb5:.5 F5:2 | C6 Eb6 G5 C6 | A5 C6 F5:2 |
            Eb6 D6:.5 C6:.5 Bb5 G5 | F5 Bb5 D6 F6 | Eb6 C6 A5 C6 | Bb5:3 -
            """,
        Bass: "r.f.r.f.", Comp: "..#...#...#...##",
        Drums: "K.S.K.SSK.S.K.SS", FullDrums: "B.S.BSSSB.S.BSSS", Harmony: true);

    /// <summary>One for each of the seven sectors.</summary>
    public static readonly Song[] Sectors = new[] { 0, 2, -2, 3, -3, 4, -1 }
        .Select((key, i) => new Song($"pacific wings sector {i + 1}", March, new[] { 112.0 + i * 2, 124 + i * 2 }, key)).ToArray();

    public static readonly Song Boss = new("pacific wings boss", new Arrangement(
        Chords: "Gm Gm Eb D  Gm Cm Eb D",
        Lead: """
            G5:.5 G5:.5 Bb5:.5 G5:.5 D5 G5 | G5:.5 G5:.5 C6:.5 Bb5:.5 G5:2 | Eb5:.5 Eb5:.5 G5:.5 Eb5:.5 Bb5 G5 | F#5 A5 D6:2 |
            Bb5:1.5 A5:.5 G5 D5 | C6:1.5 Bb5:.5 G5 Eb5 | Bb5 G5 Eb5 G5 | F#5 A5 D6 F#5
            """,
        Bass: "rrrrrrrr", Comp: "#..#..#.#..#..#.",
        Drums: "B.K.X.h.B.K.X.SS", FullDrums: "B.K.X.h.B.K.X.SS"), new double[] { 138 });

    public static readonly Song Home = new("pacific wings home", new Arrangement(
        Chords: "Eb F Bb Gm  Eb F Bb Bb",
        Lead: """
            G5:2 Bb5:2 | A5 C6 F5:2 | D5 F5 Bb5:2 | D6 Bb5 G5:2 |
            G5:1.5 F5:.5 Eb5 G5 | C5 F5 A5:2 | Bb5:2 F5:2 | Bb5:3 -
            """,
        Bass: "r...f...", Comp: "0.1.2.1.0.1.2.1.",
        Drums: "h...h...h...h...", FullDrums: "h...h...h...h..."), new double[] { 92 });
}
