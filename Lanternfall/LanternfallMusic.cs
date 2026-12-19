using Core.Sounds;

namespace Lanternfall;

/// <summary>Lanternfall's music: a sparse, echoing D minor tune, lower and busier with each depth, and quicker when the oil runs low.</summary>
public static class LanternfallMusic
{
    private static readonly Arrangement Mine = new(
        Chords: "Dm Dm Bb A  Dm Gm Bb A",
        Lead: """
            D5:2 F5 E5 | A4:3 - | Bb4:2 D5 F5 | E5:2 C#5:2 |
            D5 A5:2 G5 | Bb5:2 G5 D5 | F5 D5 Bb4:2 | A4:3 -
            """,
        Bass: "r.....f.", Comp: "0.......1.......",
        Drums: "K.............h.", FullDrums: "K..Kh...K..Kh.h.", Echo: 0.75);

    /// <summary>One for each depth.</summary>
    public static readonly Song[] Depths =
    {
        new("lanternfall depth 1", Mine, new double[] { 80, 94 }),
        new("lanternfall depth 2", Mine with { Comp = "0.1.2.1.0.1.2.1.", Drums = "K.......h.....h." }, new double[] { 86, 100 }, -2),
        new("lanternfall depth 3", Mine with { Bass = "rr.rrr.f", Comp = "0.1.2.1.0.1.2.1.", Drums = "K..K....K..K..h." }, new double[] { 94, 110 }, -4),
    };
}
