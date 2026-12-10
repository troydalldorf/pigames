namespace DigDug.Bits;

internal static class Mines
{
    // Each character is an 8×8 cell. Dots and spawn markers are open passages.
    public static readonly string[][] Rounds =
    {
        new[] { "#S######", "#.##O###", "#..P###O", "#.######", "#.###P.#", "#####.##", "##.F..##" },
        new[] { "S.######", "#.####O#", "#.#P..##", "#...F..#", "##O##.##", "####P.##", "#.P.####" },
        new[] { "###S.###", "#P.#####", "##.O##F#", "##.###.#", "#F..#..#", "#####.##", "#P..#P.#" }
    };
}
