namespace Rivetrun.Bits;

/// <summary>What fills one 4x4 block of a level.</summary>
public static class Tile
{
    public const byte Empty = 0, Metal = 1, Plank = 2, Spikes = 3, Spring = 4, BoltCrate = 5, SpreadCrate = 6, BounceCrate = 7;
    public const byte Rust = 8, BeltLeft = 9, BeltRight = 10, Bolt = 11;

    private static readonly bool[] SolidTiles = { false, true, false, false, false, true, true, true, true, true, true, false };

    /// <summary>Blocks you can't walk through. Planks only hold you up from above; springs and spikes are things you touch.</summary>
    public static bool IsSolid(byte t) => SolidTiles[t];
    public static bool IsCrate(byte t) => t is >= BoltCrate and <= BounceCrate;
}

public enum FoeKind { Snail, Bee, Turret }

public readonly record struct FoeSpawn(FoeKind Kind, int X, int Y);

/// <summary>
/// One act: a strip of tiles 14 high (56 pixels, under the 8-row HUD) and as wide as it needs to be.
/// Off the left and right ends is solid metal; above the top is open air; below the bottom is a fall.
/// Crates, bolts and rust walls are taken out of the grid as they're used, so each game gets its own copy.
/// </summary>
public sealed class Yard
{
    public const int T = 4, Rows = 14, Top = 8, Height = Rows * T;

    private readonly byte[] grid;

    private Yard(string name, int width)
    {
        Name = name;
        Width = width;
        grid = new byte[width * Rows];
    }

    public string Name { get; }
    public int Width { get; }
    public List<FoeSpawn> Foes { get; } = new();
    /// <summary>Columns of the flags, the first being the start.</summary>
    public int[] Checkpoints { get; set; } = Array.Empty<int>();
    /// <summary>The column of the exit sign: reach it to clear the act.</summary>
    public int ExitX { get; set; }

    public byte this[int x, int y]
    {
        get => x < 0 || x >= Width ? Tile.Metal : y < 0 || y >= Rows ? Tile.Empty : grid[y * Width + x];
        set { if (x >= 0 && x < Width && y >= 0 && y < Rows) grid[y * Width + x] = value; }
    }

    public bool Solid(int x, int y) => Tile.IsSolid(this[x, y]);

    public int Count(byte t) => grid.Count(v => v == t);

    // ---------- Building ----------

    /// <summary>An empty strip, for tests and new acts: start at column 2, exit at the far end.</summary>
    public static Yard Blank(string name, int width) => new(name, width) { Checkpoints = new[] { 2 }, ExitX = width - 4 };


    public void Ground(int x0, int x1, int h, byte t = Tile.Metal)
    {
        for (var x = x0; x < x1; x++)
        for (var y = Rows - h; y < Rows; y++)
            this[x, y] = t;
    }

    public void Row(int x0, int x1, int y, byte t)
    {
        for (var x = x0; x < x1; x++) this[x, y] = t;
    }

    public void Col(int x, int y0, int y1, byte t)
    {
        for (var y = y0; y <= y1; y++) this[x, y] = t;
    }

    public void Foe(FoeKind k, int x, int y) => Foes.Add(new FoeSpawn(k, x, y));

    /// <summary>Zone 1, act 1: the slice from the proposal page, block for block.</summary>
    public static Yard ScrapyardSprint()
    {
        var y = new Yard("SCRAPYARD", 232);
        // Warm-up.
        y.Ground(0, 20, 2); y.Row(6, 11, 10, Tile.Bolt); y.Foe(FoeKind.Snail, 13, 11);
        // The first gap, then a step up.
        y.Ground(24, 32, 2); y[28, 11] = Tile.BoltCrate; y.Ground(32, 40, 4); y.Row(33, 38, 8, Tile.Bolt); y.Foe(FoeKind.Bee, 37, 5);
        // A spike pit with planks over it.
        y.Ground(40, 47, 1); y.Row(40, 47, 12, Tile.Spikes); y.Row(42, 45, 8, Tile.Plank); y[43, 7] = Tile.Bolt;
        // A five-block spring pad up to the high road, a turret under it. Hop the pad to take the low road.
        y.Ground(47, 64, 3); y.Row(51, 56, 10, Tile.Spring); y.Foe(FoeKind.Turret, 58, 10);
        y.Row(53, 64, 4, Tile.Plank); y.Row(54, 63, 3, Tile.Bolt); y.Row(64, 76, 4, Tile.Metal); y.Row(65, 75, 3, Tile.Bolt);
        // The low road: a rust wall under the high road. Only Overdrive gets through.
        y.Ground(60, 76, 2); y.Col(70, 5, 11, Tile.Rust); y.Col(71, 5, 11, Tile.Rust); y.Row(66, 69, 11, Tile.Bolt);
        // Conveyors running against you.
        y.Ground(76, 100, 2); y.Row(80, 93, 12, Tile.BeltLeft); y.Foe(FoeKind.Snail, 85, 11); y.Foe(FoeKind.Snail, 95, 11); y[97, 11] = Tile.SpreadCrate;
        // Plank hops over a pit.
        y.Row(102, 105, 10, Tile.Plank); y.Row(107, 110, 8, Tile.Plank); y.Row(112, 115, 9, Tile.Plank); y.Row(117, 120, 10, Tile.Plank);
        y[108, 7] = Tile.Bolt; y[113, 8] = Tile.Bolt; y.Foe(FoeKind.Bee, 111, 4);
        // The speedway: two rust walls, and a plank high road off a spring.
        y.Ground(122, 152, 2); y[126, 11] = Tile.Spring; y.Row(128, 153, 4, Tile.Plank);
        y.Col(134, 5, 11, Tile.Rust); y.Col(135, 5, 11, Tile.Rust); y.Col(146, 5, 11, Tile.Rust); y.Col(147, 5, 11, Tile.Rust);
        for (var x = 124; x < 146; x += 2) if (x is not (126 or 134)) y[x, 11] = Tile.Bolt;
        for (var x = 130; x < 152; x += 3) y[x, 3] = Tile.Bolt;
        y.Foe(FoeKind.Bee, 141, 1); y.Foe(FoeKind.Snail, 140, 11);
        // The turret nest.
        y.Ground(152, 176, 3); y[154, 10] = Tile.BounceCrate; y.Foe(FoeKind.Turret, 160, 10); y.Row(163, 166, 10, Tile.Spikes); y.Foe(FoeKind.Turret, 171, 10);
        y.Row(162, 167, 6, Tile.Plank); y.Row(163, 166, 5, Tile.Bolt);
        // A spring over the big wall.
        y.Ground(176, 196, 2); y[182, 11] = Tile.Spring;
        for (var x = 187; x <= 189; x++) y.Col(x, 4, 11, Tile.Metal);
        y.Row(187, 190, 3, Tile.Bolt);
        // The home stretch.
        y.Ground(196, 232, 2); y.Foe(FoeKind.Snail, 202, 11); y.Foe(FoeKind.Bee, 208, 6);
        for (var i = 0; i < 7; i++) y[203 + i * 2, 10 - (i < 4 ? i : 6 - i)] = Tile.Bolt;
        y.Col(231, 0, 11, Tile.Metal);
        y.Checkpoints = new[] { 2, 77, 122, 177 };
        y.ExitX = 222;
        return y;
    }
}
