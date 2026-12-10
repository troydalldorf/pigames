namespace Loosestone.Bits;

/// <summary>
/// How to generate a cave: its size, what fills it (as fractions of the cells), how many brick walls,
/// gem vaults and bug hollows, the gem quota, the clock and the tools. A race cave is tall and narrow
/// with its lift near the bottom.
/// </summary>
public sealed record CaveSpec(string Name, string Short, int Seed, int Quota, int Time, double Stone, double Gem, double Pocket,
    int Walls, int Vaults, int Bugs, int Props, int Charges, int Width = 40, int Height = 22, bool ExitLow = false)
{
    /// <summary>The prototype's four caves, one from each of the first three strata, in order.</summary>
    public static readonly CaveSpec[] Solo =
    {
        new("TOPSOIL", "TOPSOIL", 11, 12, 150, 0.10, 0.06, 0.03, 2, 0, 0, 3, 1),
        new("BUG HOLLOW", "HOLLOW", 23, 16, 150, 0.10, 0.03, 0.02, 4, 0, 4, 3, 2),
        new("ROCKFALL", "ROCKFALL", 37, 15, 140, 0.24, 0.06, 0.02, 2, 0, 1, 5, 1),
        new("BRICKWORKS", "BRICKS", 51, 18, 160, 0.12, 0.04, 0.02, 9, 3, 2, 3, 4),
    };

    /// <summary>Race caves: 24 wide by 30 deep, dug downward to a lift near the bottom. Each round takes the next one.</summary>
    public static readonly CaveSpec[] Race =
    {
        new("SHAFT", "SHAFT", 61, 8, 120, 0.12, 0.05, 0.03, 2, 0, 0, 2, 1, 24, 30, true),
        new("BUG SHAFT", "BUGS", 73, 10, 120, 0.11, 0.035, 0.02, 3, 0, 3, 2, 2, 24, 30, true),
        new("ROCK SHAFT", "ROCKS", 89, 9, 120, 0.22, 0.05, 0.02, 2, 0, 1, 4, 2, 24, 30, true),
    };
}
