namespace Tinmarch.Bits;

/// <summary>
/// One level: its terrain (drawn by <see cref="Shape"/>), where walkers come out and go home, how many
/// there are and how many must get home, and how many of each job it gives. Jobs are in
/// <see cref="Job"/> order: Block, Dig, Ram, Stair, Brolly, Climb, Pop.
/// </summary>
public sealed class Level
{
    public required string Name { get; init; }
    public int Width { get; init; } = 128;
    public int Count { get; init; }
    public int Need { get; init; }
    /// <summary>Ticks between walkers leaving the hatch.</summary>
    public int Rate { get; init; } = 36;
    public int[] Jobs { get; init; } = new int[7];
    public (int X, int Y, int Dir)[] Hatches { get; init; } = Array.Empty<(int, int, int)>();
    public (int X, int Y) Exit { get; init; }
    /// <summary>Night shift: the terrain is dark except where walkers, doors and lava light it.</summary>
    public bool Dark { get; init; }
    public int Seconds { get; init; } = 180;
    public required Action<Shaper> Shape { get; init; }
    /// <summary>Puts walkers down directly (the job board's demos).</summary>
    public Action<World>? Setup { get; init; }
}

/// <summary>
/// The twelve levels, in play order. Each one has a recorded solution in tests/TinmarchSim that
/// the sim replays to prove it can be won with its job counts. Walkers die after falling more than
/// <see cref="World.Splat"/> pixels without a brolly, and the bottom row is a drop out of the world.
/// The top five rows stay clear of anything important: in co-op, player 2's job bar sits there.
/// </summary>
public static class Levels
{
    private static int[] J(int block = 0, int dig = 0, int ram = 0, int stair = 0, int brolly = 0, int climb = 0, int pop = 0) =>
        new[] { block, dig, ram, stair, brolly, climb, pop };

    public static readonly Level[] All =
    {
        // ---- Morning shift: one job at a time.
        new()
        {
            Name = "STEP UP", Count = 10, Need = 8, Rate = 80, Jobs = J(stair: 2),
            Hatches = new[] { (14, 30, 1) }, Exit = (110, 36),
            Shape = s =>
            {
                s.Ground(1, 126, 45);
                s.Ground(60, 66, 37);
            },
        },
        new()
        {
            Name = "HOLD THE LINE", Count = 11, Need = 9, Rate = 40, Jobs = J(block: 1),
            Hatches = new[] { (60, 30, 1) }, Exit = (12, 44),
            Shape = s =>
            {
                s.Ground(1, 77, 45);
                s.Ground(86, 40, 45);
            },
        },
        new()
        {
            Name = "DOWN WE GO", Count = 12, Need = 10, Jobs = J(dig: 2),
            Hatches = new[] { (20, 12, 1) }, Exit = (100, 42),
            Shape = s =>
            {
                s.Fill(1, 25, 126, 8, Cell.Dirt);
                s.Ground(1, 126, 43);
            },
        },
        new()
        {
            Name = "BREAK THROUGH", Count = 12, Need = 10, Jobs = J(ram: 3),
            Hatches = new[] { (14, 30, 1) }, Exit = (115, 44),
            Shape = s =>
            {
                s.Ground(1, 126, 45);
                s.Fill(50, 30, 6, 15, Cell.Dirt);
                s.Fill(85, 18, 6, 27, Cell.Dirt);
            },
        },
        new()
        {
            Name = "MORNING RUSH", Count = 20, Need = 14, Jobs = J(block: 2, dig: 2, ram: 3, stair: 4, pop: 2),
            Hatches = new[] { (12, 12, 1) }, Exit = (118, 40),
            Shape = s =>
            {
                s.Ground(1, 49, 31);
                s.Ground(58, 46, 31);
                s.Fill(84, 15, 6, 16, Cell.Dirt);
                s.Ground(104, 22, 41);
            },
        },

        // ---- Steel yard: groups, steel and long drops.
        new()
        {
            Name = "HIGH SHELF", Count = 16, Need = 10, Rate = 20, Jobs = J(block: 1, ram: 2, stair: 2, brolly: 10, climb: 10, pop: 2),
            Hatches = new[] { (10, 10, 1) }, Exit = (114, 52),
            Shape = s =>
            {
                s.Fill(1, 21, 69, 2, Cell.Steel);
                s.Ground(1, 126, 53);
                s.Fill(92, 41, 4, 12, Cell.Dirt);
            },
        },
        new()
        {
            Name = "TWO DOORS", Count = 16, Need = 12, Rate = 24, Jobs = J(brolly: 12, pop: 2),
            Hatches = new[] { (20, 10, 1), (108, 10, -1) }, Exit = (64, 52),
            Shape = s =>
            {
                s.Fill(1, 21, 50, 2, Cell.Steel);
                s.Fill(78, 21, 48, 2, Cell.Steel);
                s.Ground(1, 126, 53);
            },
        },
        new()
        {
            Name = "STEEL TRAP", Count = 12, Need = 10, Jobs = J(block: 1, dig: 2, ram: 1, pop: 1),
            Hatches = new[] { (14, 16, 1) }, Exit = (110, 46),
            Shape = s =>
            {
                s.Fill(1, 31, 126, 2, Cell.Steel);
                s.Fill(66, 31, 8, 4, Cell.Dirt);
                s.Ground(1, 126, 47);
                s.Fill(88, 36, 5, 11, Cell.Dirt);
            },
        },
        new()
        {
            Name = "LONG WAY ROUND", Count = 16, Need = 12, Seconds = 210, Jobs = J(block: 2, stair: 4, pop: 2),
            Hatches = new[] { (14, 30, 1) }, Exit = (110, 38),
            Shape = s =>
            {
                s.Ground(1, 40, 45);
                s.Ground(59, 67, 39);
            },
        },

        // ---- Furnace and night shift.
        new()
        {
            Name = "FURNACE FLOOR", Count = 20, Need = 12, Jobs = J(block: 2, dig: 2, ram: 2, stair: 4, pop: 2),
            Hatches = new[] { (10, 28, 1) }, Exit = (116, 50),
            Shape = s =>
            {
                s.Ground(1, 39, 45);
                s.Fill(40, 50, 10, 8, Cell.Lava);
                s.Ground(50, 30, 35);
                s.Ground(80, 20, 45);
                s.Fill(96, 16, 4, 32, Cell.Steel);
                s.Ground(100, 27, 51);
            },
        },
        new()
        {
            Name = "CHIMNEY", Count = 16, Need = 11, Rate = 30, Dark = true, Jobs = J(block: 1, climb: 16, pop: 1),
            Hatches = new[] { (55, 34, 1) }, Exit = (112, 36),
            Shape = s =>
            {
                s.Ground(1, 126, 51);
                s.Fill(1, 42, 39, 9, Cell.Lava);
                s.Fill(40, 38, 4, 13, Cell.Dirt);
                s.Fill(70, 37, 4, 14, Cell.Dirt);
                s.Ground(74, 52, 37);
            },
        },
        new()
        {
            Name = "NIGHT SHIFT", Count = 16, Need = 12, Dark = true, Jobs = J(block: 2, dig: 1, ram: 2, stair: 3, pop: 2),
            Hatches = new[] { (12, 26, 1) }, Exit = (115, 40),
            Shape = s =>
            {
                s.Ground(1, 50, 41);
                s.Fill(30, 26, 5, 15, Cell.Dirt);
                s.Ground(61, 65, 41);
            },
        },
    };
}
