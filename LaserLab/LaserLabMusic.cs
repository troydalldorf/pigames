using Core.Sounds;

namespace LaserLab;

/// <summary>Laser Lab's music: a cool, echoing hum of arpeggios that changes key from lab to lab.</summary>
public static class LaserLabMusic
{
    private static readonly Arrangement Hum = new(
        Chords: "Em G D C  Em G C D  Am Em C D  Am C Em Em",
        Lead: """
            E5 B5:.5 G5:.5 E6:2 | D6 B5:.5 G5:.5 D5:2 | F#5 A5:.5 D6:.5 A5:2 | G5 E5:.5 G5:.5 C6:2 |
            E6 B5:.5 E6:.5 G5:2 | D6 G5:.5 B5:.5 D6:2 | E6 C6 G5 E5 | F#5 A5 D6:2 |
            C6:2 A5 E5 | B5:2 G5 E5 | C6:2 E6 C6 | D6:2 A5 F#5 |
            E6 C6 A5 C6 | G5 C6 E6 G5 | B5 G5 E5 G5 | E5:3 -
            """,
        Bass: "r..r..r.", Comp: "0.1.2.1.0.1.2.1.",
        Drums: "K.....h.S.....h.", FullDrums: "K.h...h.S.h...h.", Echo: 0.5);

    private static readonly Song[] Keys =
    {
        new("laser lab hum 1", Hum, new double[] { 96 }),
        new("laser lab hum 2", Hum, new double[] { 100 }, 3),
        new("laser lab hum 3", Hum, new double[] { 104 }, -2),
    };

    public static IReadOnlyList<Song> All => Keys;

    /// <summary>The tune for a lab, counted from 1.</summary>
    public static Song For(int lab) => Keys[Math.Max(0, lab - 1) % Keys.Length];
}
