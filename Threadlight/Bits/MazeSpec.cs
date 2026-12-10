namespace Threadlight.Bits;

/// <summary>One maze: its ring (0 Lit Halls, 1 Lamplight, 2 The Warden, 3 Shifting Halls), size in cells, embers,
/// seconds of oil, how many dead ends become loops, and how often (in ticks) a passage swaps, 0 for never.</summary>
public sealed record MazeSpec(int Ring, int W, int H, int Embers, int Oil, double Braid, int ShiftEvery, int Seed)
{
    public bool Lit => Ring == 0;
    public bool Warden => Ring >= 2;
    public string Name => MazeSpecs.RingNames[Ring];
}

public static class MazeSpecs
{
    public static readonly string[] RingNames = { "LIT HALLS", "LAMPLIGHT", "THE WARDEN", "SHIFTING" };

    /// <summary>Twelve mazes, three a ring. After the last, the run goes round again from the fourth with less oil.
    /// Lit Halls fit the screen (15x13 is 61x53 LEDs); the rest scroll.</summary>
    public static readonly MazeSpec[] Solo =
    {
        new(0, 11, 9, 3, 60, 0, 0, 7),
        new(0, 13, 11, 3, 75, 0, 0, 12),
        new(0, 15, 13, 3, 90, 0.05, 0, 17),
        new(1, 17, 17, 3, 100, 0.08, 0, 19),
        new(1, 19, 19, 4, 120, 0.08, 0, 23),
        new(1, 21, 19, 4, 130, 0.1, 0, 29),
        new(2, 17, 17, 4, 120, 0.2, 0, 31),
        new(2, 19, 19, 4, 130, 0.2, 0, 37),
        new(2, 21, 21, 4, 150, 0.2, 0, 41),
        new(3, 19, 19, 4, 140, 0.22, 420, 43),
        new(3, 21, 21, 5, 150, 0.22, 420, 47),
        new(3, 23, 23, 5, 170, 0.22, 420, 53),
    };

    public const int LoopFrom = 3;

    /// <summary>Race rounds: 7 cells wide fits a 32-LED window (29 LEDs); tall, so the view scrolls up.</summary>
    public static readonly MazeSpec[] Race =
    {
        new(1, 7, 15, 3, 120, 0.1, 0, 61),
        new(1, 7, 17, 3, 130, 0.12, 0, 67),
        new(1, 7, 19, 4, 140, 0.12, 0, 71),
    };

    /// <summary>Hunt: one maze on the whole screen, with plenty of loops to run round.</summary>
    public static readonly MazeSpec Hunt = new(2, 15, 13, 3, 70, 0.3, 0, 79);
}
