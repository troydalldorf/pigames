using Core.Sounds;

namespace Stormhold;

/// <summary>Stormhold's music: an E minor rock riff that picks up for missions and again for the Tempest multiball, and a gallop for Stormbreak.</summary>
public static class StormholdMusic
{
    public static readonly Song Castle = new("stormhold castle", new Arrangement(
        Chords: "Em Em G A  Em C D B  C D Em Em  C D B B",
        Lead: """
            E5:.5 G5:.5 A5:.5 G5:.5 E5 B4 | E5:.5 G5:.5 A5:.5 B5:.5 B5:2 | D5:.5 G5:.5 B5 G5 D5 | C#5:.5 E5:.5 A5 E5 C#5 |
            E5:.5 G5:.5 A5:.5 G5:.5 E5 G5 | C6:1.5 B5:.5 G5 E5 | D5 F#5 A5 D6 | B5:1.5 A5:.5 F#5 D#5 |
            C6 G5:.5 E5:.5 C6 G5 | D6 A5:.5 F#5:.5 D6 A5 | E6:1.5 D6:.5 B5 G5 | B5 A5:.5 G5:.5 E5:2 |
            E5:.5 G5:.5 C6 G5 E5 | F#5:.5 A5:.5 D6 A5 F#5 | D#5 F#5 B5 D#6 | F#6:2 B5 -
            """,
        Bass: "rr.rrrfo", Comp: "#...#.#...#.#...",
        Drums: "B.h.X.h.BhK.X.h.", FullDrums: "BhhKXhhhBhKhXhho"), new double[] { 116, 127, 140 });

    public static readonly Song Stormbreak = new("stormhold stormbreak", new Arrangement(
        Chords: "Em C D Em  Am Em C B",
        Lead: """
            E5 B5:.5 G5:.5 E6 B5 | C6 G5:.5 E5:.5 C6 E6 | D6 A5:.5 F#5:.5 D6 F#6 | E6:1.5 B5:.5 G5:2 |
            A5 C6:.5 E6:.5 A6 E6 | G5 B5:.5 E6:.5 G6 E6 | E6:1.5 C6:.5 G5 C6 | B5 D#6 F#6:2
            """,
        Bass: "rrrrrrrr", Comp: "0120120120120121",
        Drums: "BhKKXhKKBhKKXhKX", FullDrums: "BhKKXhKKBhKKXhKX"), new double[] { 156 });
}
