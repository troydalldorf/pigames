using Core.Sounds;

namespace Starfall;

/// <summary>Starfall's music: an echoing space theme in a new key and a quicker tempo for each sector, and a heavier one for the capital ships.</summary>
public static class StarfallMusic
{
    private static readonly Arrangement Flight = new(
        Chords: "Em C G D  Em C Am B  C D Em G  Am C B B",
        Lead: """
            E5:2 B5 G5 | E5:1.5 G5:.5 C6:2 | B5:2 G5 D5 | F#5:1.5 A5:.5 D6:2 |
            E6:2 B5 G5 | C6:1.5 B5:.5 G5:2 | A5 C6 E6 C6 | D#6:2 B5 F#5 |
            G5:1.5 C6:.5 E6:2 | F#5:1.5 A5:.5 D6 A5 | B5 E6 G6 E6 | D6:2 B5:2 |
            C6:1.5 B5:.5 A5 E5 | E5 G5 C6 E6 | D#6 B5 F#5 B5 | B5:3 -
            """,
        Bass: "r.rrr.ro", Comp: "0.1.2.0.1.2.0.1.",
        Drums: "B.h.X.h.B.hKX.h.", FullDrums: "BhhKXhhhBhKhXhho", Echo: 0.75);

    /// <summary>One for each sector.</summary>
    public static readonly Song[] Sectors = new[] { (Key: 0, Bpm: 122), (-2, 127), (3, 132), (1, 138) }
        .Select((s, i) => new Song($"starfall sector {i + 1}", Flight, new double[] { s.Item2, s.Item2 + 12 }, s.Item1)).ToArray();

    public static readonly Song Boss = new("starfall boss", new Arrangement(
        Chords: "Em F Em B  Em C F B",
        Lead: """
            E5:.5 E5:.5 G5 E5 B5 | F5:.5 F5:.5 A5 F5 C6 | G5:1.5 B5:.5 E6 B5 | D#6 B5 F#5:2 |
            E6:1.5 D6:.5 B5 G5 | C6:1.5 B5:.5 G5 E5 | A5 C6 F6 C6 | D#6 F#6 B5 D#6
            """,
        Bass: "rrrrrrrr", Comp: "#..#..#.#..#..#.",
        Drums: "B.K.X.h.B.K.X.hK", FullDrums: "BhKhXhKhBhKhXhXX"), new double[] { 138, 152 });
}
