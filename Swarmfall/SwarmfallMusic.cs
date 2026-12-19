using Core.Sounds;

namespace Swarmfall;

/// <summary>Swarmfall's music: a marching E minor tune for the waves, and a stabbing riff for the Hive Mother.</summary>
public static class SwarmfallMusic
{
    public static readonly Song Waves = new("swarmfall waves", new Arrangement(
        Chords: "Em Em C D  Em Em C B  Am Am Em Em  C D B B",
        Lead: """
            E5:1.5 G5:.5 B5 A5:.5 G5:.5 | E5:1.5 D5:.5 E5:2 | C5:1.5 E5:.5 G5 F#5:.5 E5:.5 | D5:1.5 E5:.5 F#5:2 |
            E5:1.5 G5:.5 B5 A5:.5 G5:.5 | B5 D6 B5:2 | C6 B5:.5 A5:.5 G5 E5 | D#5 F#5 B5:2 |
            A5:.5 C6:.5 A5:.5 E5:.5 A5:2 | A5:.5 C6:.5 E6:.5 C6:.5 A5:2 | G5:.5 B5:.5 G5:.5 E5:.5 G5:2 | G5:.5 B5:.5 E6:.5 B5:.5 G5:2 |
            E5 G5 C6:2 | F#5 A5 D6:2 | D#6:1.5 C6:.5 B5:2 | B5:.5 A5:.5 F#5:.5 D#5:.5 B4 -
            """,
        Bass: "rrorrror", Comp: "0.1.2.1.0.1.2.1.",
        Drums: "K...h...S...h...", FullDrums: "BhohXhohBhKhXhoh"), new double[] { 118, 130, 144 });

    public static readonly Song Boss = new("swarmfall boss", new Arrangement(
        Chords: "Em F Em F  Em G F B",
        Lead: """
            E5:.5 E5:.5 -:.5 E5:.5 F5:.5 E5:.5 B4 | F5:.5 F5:.5 -:.5 F5:.5 A5:.5 F5:.5 C5 |
            E5:.5 E5:.5 -:.5 E5:.5 G5:.5 F5:.5 E5 | A5 G5 F5:2 |
            B5:1.5 A5:.5 G5 E5 | D5:.5 G5:.5 B5 D6:2 | C6 A5 F5 A5 | B5 F#5 D#5:2
            """,
        Bass: "rrrrrrrr", Comp: "#..#..#.#..#..#.",
        Drums: "B.K.X.h.B.K.X.hK", FullDrums: "BhKhXhKhBhKhXhXX"), new double[] { 140, 150, 162 });
}
