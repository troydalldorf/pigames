using Core.Sounds;

namespace Rivetrun;

/// <summary>Rivetrun's music: a fast, funky run in E minor that shifts up a gear in Overdrive.</summary>
public static class RivetrunMusic
{
    public static readonly Song Sprint = new("rivetrun sprint", new Arrangement(
        Chords: "Em Em G A  Em Em C D  G D Em C  G D B B",
        Lead: """
            E5:.5 G5:.5 A5:.5 B5:.5 E6 B5 | B5:.5 D6:.5 B5:.5 A5:.5 G5 E5 | D5:.5 G5:.5 B5 D6 B5 | C#6 A5 E5:2 |
            E5:.5 G5:.5 A5:.5 B5:.5 E6 B5 | E6:1.5 D6:.5 B5 G5 | C6 G5 E5 G5 | F#5 A5 D6:2 |
            B5:1.5 D6:.5 G6 D6 | A5:1.5 D6:.5 F#6 D6 | G6:.5 F#6:.5 E6 B5 E6 | E6 C6 G5:2 |
            D6:.5 B5:.5 G5 B5 D6 | D6:.5 A5:.5 F#5 A5 D6 | D#6 F#6 B5 D#6 | B5:3 -
            """,
        Bass: "r.orr.of", Comp: "..#..#....#..#..",
        Drums: "B.hhX.hhB.hKX.hh", FullDrums: "BhhKXhhKBhKhXhho"), new double[] { 140, 158 });
}
