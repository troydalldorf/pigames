using Core.Sounds;

namespace Delvebound;

/// <summary>Delvebound's music: a warm tune at the camp, an echoing one below that quickens when a room's gates close, and one for the Bell.</summary>
public static class DelveboundMusic
{
    public static readonly Song Camp = new("delvebound camp", new Arrangement(
        Chords: "F C Dm Bb  F Bb C F",
        Lead: """
            A5:1.5 G5:.5 F5:2 | G5:1.5 E5:.5 C5:2 | F5 A5 D6 A5 | Bb5:3 - |
            C6:1.5 A5:.5 F5:2 | D6 Bb5 F5:2 | E5 G5 C6 E5 | F5:3 -
            """,
        Bass: "r...f...", Comp: "0...1...2...1...",
        Drums: "K.....h.S.....h.", FullDrums: "K.....h.S.....h.", Voice: Wave.Square), new double[] { 92 });

    public static readonly Song Delve = new("delvebound delve", new Arrangement(
        Chords: "Em Em C B  Em Am C B  Am Em C G  Am C B B",
        Lead: """
            E5:1.5 F#5:.5 G5:2 | B5 G5 E5:2 | C6:1.5 B5:.5 G5:2 | F#5 D#5 B4:2 |
            E5:1.5 G5:.5 B5:2 | C6 A5 E5:2 | G5:1.5 E5:.5 C5 E5 | D#5 F#5 B5:2 |
            A5 C6 E6 C6 | B5 G5 E5 G5 | C6 E6 G5:2 | D6 B5 G5:2 |
            E6:1.5 C6:.5 A5 C6 | E6:1.5 C6:.5 G5 C6 | D#6 B5 F#5 B5 | B5:3 -
            """,
        Bass: "r..r..f.", Comp: "0...1...2...1...",
        Drums: "K.....h.S...K...", FullDrums: "B.hKX.h.B.KhX.hh", Echo: 0.75), new double[] { 102, 122 });

    public static readonly Song Bell = new("delvebound bell", new Arrangement(
        Chords: "Em F Em Bb  Em C F B",
        Lead: """
            E6 E5:.5 G5:.5 B5 G5 | F6 F5:.5 A5:.5 C6 A5 | E6 E5:.5 G5:.5 B5 E5 | D6 Bb5 F5:2 |
            B5:.5 B5:.5 G5 E5 G5 | C6:.5 C6:.5 G5 E5 G5 | A5 C6 F6 C6 | D#6 B5 F#5:2
            """,
        Bass: "rrrrrrrr", Comp: "#..#..#.#..#..#.",
        Drums: "B.K.X.h.B.K.X.hK", FullDrums: "BhKhXhKhBhKhXhXX"), new double[] { 130, 146 });
}
