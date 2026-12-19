using Core.Sounds;

namespace Breakout;

/// <summary>Breakout's music: one bouncy tune, in a different key for each world, and a tense one for the bosses.</summary>
public static class BreakoutMusic
{
    private static readonly Arrangement Bounce = new(
        Chords: "C Am F G  C Am Dm G  F G Em Am  F G C C",
        Lead: """
            G5:.5 E5:.5 G5:.5 C6:.5 -:.5 B5:.5 G5 | A5:.5 E5:.5 A5:.5 C6:.5 -:.5 B5:.5 A5 | A5:.5 F5:.5 A5:.5 C6:.5 -:.5 D6:.5 C6 | B5 G5 D5:2 |
            G5:.5 E5:.5 G5:.5 C6:.5 -:.5 B5:.5 G5 | A5:.5 E5:.5 A5:.5 C6:.5 -:.5 B5:.5 A5 | D5:.5 F5:.5 A5:.5 D6:.5 -:.5 C6:.5 A5 | G5 B5 D6:2 |
            C6:1.5 A5:.5 F5 A5 | B5:1.5 G5:.5 D5 G5 | G5:1.5 E5:.5 B4 E5 | A5 B5 C6:2 |
            A5:.5 A5:.5 C6:.5 A5:.5 F5 A5 | B5:.5 B5:.5 D6:.5 B5:.5 G5 B5 | C6 G5 E5 G5 | C6 -:3
            """,
        Bass: "r.orf.or", Comp: "..#...#...#...#.",
        Drums: "B.h.S.h.B.h.S.h.", FullDrums: "BhohXhohBhKhXhoh", Voice: Wave.Square);

    /// <summary>A song for each of the four worlds; Endless goes round them again.</summary>
    public static readonly Song[] Worlds = new[] { 0, 3, -2, 5 }
        .Select((key, i) => new Song($"breakout world {i + 1}", Bounce, new[] { 118.0 + i * 4, 132 + i * 4 }, key)).ToArray();

    public static readonly Song Boss = new("breakout boss", new Arrangement(
        Chords: "Am Am F E  Am G F E",
        Lead: """
            A4:.5 C5:.5 E5:.5 A5:.5 G#5 A5 | E5:.5 A5:.5 C6:.5 A5:.5 B5 A5 | F5:.5 A5:.5 C6:.5 A5:.5 F5:2 | E5:.5 G#5:.5 B5:.5 G#5:.5 E5:2 |
            A5:1.5 B5:.5 C6 A5 | B5:1.5 A5:.5 G5 D5 | A5:1.5 G5:.5 F5 C5 | E5:.5 F5:.5 G#5:.5 B5:.5 E6 -
            """,
        Bass: "rrorrror", Comp: "0120120120120121",
        Drums: "B.h.X.h.B.K.X.h.", FullDrums: "BhKhXhKhBhKhXhXo"), new double[] { 138, 152 });
}
