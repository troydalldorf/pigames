using Core.Sounds;
using Sunstrike.Bits;

namespace Sunstrike;

/// <summary>Sunstrike's music: a soaring 80s tune in a key for each stage, a boss riff, and a calm one for the carrier.</summary>
public static class SunstrikeMusic
{
    private static readonly Arrangement Soar = new(
        Chords: "Am F G Am  Am F G G  F G Em Am  F G A A",
        Lead: """
            A4:.5 C5:.5 E5:1.5 D5:.5 E5 | F5:1.5 E5:.5 C5:2 | D5:.5 E5:.5 G5:1.5 E5:.5 D5 | E5:3 - |
            A4:.5 C5:.5 E5:1.5 G5:.5 A5 | A5:1.5 G5:.5 F5:2 | G5 A5:.5 B5:1.5 G5 | D5:3 - |
            C6:1.5 A5:.5 F5 A5 | B5:1.5 G5:.5 D5 G5 | G5:1.5 B5:.5 E5:2 | A5 C6 B5 A5 |
            A5:1.5 C6:.5 A5:2 | B5:1.5 D6:.5 B5:2 | C#6:2 A5 C#6 | E6:3 -
            """,
        Bass: "rrrrrror", Comp: "0.0.1.0.2.0.1.0.",
        Drums: "B.h.X.h.BhK.X.h.", FullDrums: "BhhhXhhhBhKhXhho");

    /// <summary>One for each of the six stages.</summary>
    public static readonly Song[] StageSongs = new[] { 0, 2, -2, -4, 3, 5 }
        .Select((key, i) => new Song($"sunstrike stage {i + 1}", Soar, new[] { 126.0 + i * 2, 138 + i * 2 }, key)).ToArray();

    public static readonly Song Boss = new("sunstrike boss", new Arrangement(
        Chords: "Dm Dm Bb C  Dm F Gm A",
        Lead: """
            D5:.5 D5:.5 F5:.5 D5:.5 G5:.5 F5:.5 D5 | D5:.5 D5:.5 A5:.5 D5:.5 G#5:.5 G5:.5 F5 | Bb5 A5:.5 F5:.5 D5:2 | C6 Bb5:.5 G5:.5 E5:2 |
            D6:1.5 C6:.5 A5 F5 | C6:1.5 A5:.5 F5 A5 | Bb5 D6 G5 Bb5 | A5:.5 C#6:.5 E6 C#6 A5
            """,
        Bass: "rrrrrrrr", Comp: "#..#..#.#..#..#.",
        Drums: "BhKhXhhhBhKhXhKh", FullDrums: "BhKhXhKhBhKhXhXX"), new double[] { 148 });

    public static readonly Song Landing = new("sunstrike landing", new Arrangement(
        Chords: "F G C Am  F G C C",
        Lead: """
            A4 C5 F5:2 | G5:1.5 F5:.5 D5:2 | E5 G5 C6:2 | B5 A5 E5:2 |
            A5:1.5 G5:.5 F5 A5 | G5 B5 D6:2 | C6 G5 E5:2 | C5:3 -
            """,
        Bass: "r...f...", Comp: "0.1.2.1.0.1.2.1.",
        Drums: "h...h...h...h...", FullDrums: "K...h...S...h..."), new double[] { 96 });

    /// <summary>What the flight calls for now, or null for quiet (a jet lost, or the sortie over).</summary>
    public static (Song Song, int Intensity)? For(Flight f) => f.Stage switch
    {
        Stage.Intro or Stage.WavesA or Stage.Tanker => (StageSongs[f.StageIndex % StageSongs.Length], 0),
        Stage.WavesB => (StageSongs[f.StageIndex % StageSongs.Length], 1),
        Stage.Boss => (Boss, 0),
        Stage.Approach or Stage.Deck or Stage.Finale or Stage.Done => (Landing, 0),
        _ => null,
    };
}
