namespace SalvoRush;

/// <summary>What is known about one cell of a sea.</summary>
public enum Cell : byte
{
    /// <summary>Not fired at, nothing known.</summary>
    Unknown,
    /// <summary>Fired at: open water.</summary>
    Miss,
    /// <summary>Fired at: part of a ship.</summary>
    Hit,
    /// <summary>Not fired at, but known to be open water: next to a sunk ship, or in a sonar sweep that found nothing.</summary>
    Clear,
}

public enum FireResult
{
    /// <summary>The cell was already fired at or known clear: nothing happens.</summary>
    Wasted,
    Miss,
    Hit,
    /// <summary>A hit that finished a ship.</summary>
    Sunk,
}

public sealed class Ship
{
    public Ship(int x, int y, int length, bool horizontal)
    {
        X = x;
        Y = y;
        Length = length;
        Horizontal = horizontal;
    }

    public int X { get; }
    public int Y { get; }
    public int Length { get; }
    public bool Horizontal { get; }
    public int Hits { get; internal set; }
    public bool Sunk => Hits >= Length;
    /// <summary>Width and height in cells.</summary>
    public int W => Horizontal ? Length : 1;
    public int H => Horizontal ? 1 : Length;

    public IEnumerable<(int X, int Y)> Cells()
    {
        for (var i = 0; i < Length; i++) yield return Horizontal ? (X + i, Y) : (X, Y + i);
    }
}

/// <summary>
/// One player's sea: a 10x10 grid with a hidden fleet of 4, 3, 3, 2 and 2. Ships never touch, not
/// even corner to corner, so a sunk ship clears the water round it. Nobody sees a fleet until it's
/// hit (not even its owner), which is what lets both players share one screen.
/// </summary>
public sealed class SalvoSea
{
    public const int Size = 10;
    public static readonly int[] FleetLengths = { 4, 3, 3, 2, 2 };
    public static readonly int FleetCells = FleetLengths.Sum();

    private readonly List<Ship> ships = new();
    private readonly int[] shipAt = new int[Size * Size];
    private readonly Cell[] cells = new Cell[Size * Size];

    /// <summary>A sea with the standard fleet placed at random.</summary>
    public SalvoSea(Random random)
    {
        while (!TryPlace(random)) { }
    }

    /// <summary>A sea with these ships (for tests). They must fit and not touch.</summary>
    public SalvoSea(params Ship[] fleet)
    {
        Array.Fill(shipAt, -1);
        foreach (var s in fleet)
            if (!Fits(s)) throw new ArgumentException($"Ship at {s.X},{s.Y} doesn't fit");
            else Add(s);
    }

    public IReadOnlyList<Ship> Ships => ships;
    public Cell this[int x, int y] => cells[y * Size + x];
    public int ShotsFired { get; private set; }
    public int HitsTaken { get; private set; }
    public int ShipsLeft => ships.Count(s => !s.Sunk);
    public bool AllSunk => ships.All(s => s.Sunk);

    public static bool OnSea(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size;

    /// <summary>The ship covering (x, y), or null for open water. Hidden from players: for drawing reveals and for tests.</summary>
    public Ship? ShipAt(int x, int y) => OnSea(x, y) && shipAt[y * Size + x] >= 0 ? ships[shipAt[y * Size + x]] : null;

    public bool CanFireAt(int x, int y) => OnSea(x, y) && cells[y * Size + x] == Cell.Unknown;

    /// <summary>
    /// Fires at (x, y). On a sinking, the water round the ship becomes <see cref="Cell.Clear"/>,
    /// and <paramref name="cleared"/> lists those cells.
    /// </summary>
    public FireResult Fire(int x, int y, out Ship? ship, List<(int X, int Y)>? cleared = null)
    {
        ship = null;
        if (!CanFireAt(x, y)) return FireResult.Wasted;
        ShotsFired++;
        var i = y * Size + x;
        if (shipAt[i] < 0)
        {
            cells[i] = Cell.Miss;
            return FireResult.Miss;
        }
        cells[i] = Cell.Hit;
        HitsTaken++;
        ship = ships[shipAt[i]];
        ship.Hits++;
        if (!ship.Sunk) return FireResult.Hit;
        for (var yy = ship.Y - 1; yy <= ship.Y + ship.H; yy++)
        for (var xx = ship.X - 1; xx <= ship.X + ship.W; xx++)
        {
            if (!OnSea(xx, yy) || cells[yy * Size + xx] != Cell.Unknown) continue;
            cells[yy * Size + xx] = Cell.Clear;
            cleared?.Add((xx, yy));
        }
        return FireResult.Sunk;
    }

    /// <summary>
    /// A sonar sweep of the 3x3 round (x, y): how many ship cells are in it, hit or not. A sweep that
    /// finds nothing marks the unknown cells in it <see cref="Cell.Clear"/> (listed in <paramref name="cleared"/>).
    /// </summary>
    public int Sonar(int x, int y, List<(int X, int Y)>? cleared = null)
    {
        var count = 0;
        for (var yy = y - 1; yy <= y + 1; yy++)
        for (var xx = x - 1; xx <= x + 1; xx++)
            if (OnSea(xx, yy) && shipAt[yy * Size + xx] >= 0) count++;
        if (count > 0) return count;
        for (var yy = y - 1; yy <= y + 1; yy++)
        for (var xx = x - 1; xx <= x + 1; xx++)
        {
            if (!OnSea(xx, yy) || cells[yy * Size + xx] != Cell.Unknown) continue;
            cells[yy * Size + xx] = Cell.Clear;
            cleared?.Add((xx, yy));
        }
        return 0;
    }

    private bool TryPlace(Random random)
    {
        ships.Clear();
        Array.Fill(shipAt, -1);
        foreach (var length in FleetLengths)
        {
            var placed = false;
            for (var attempt = 0; attempt < 200 && !placed; attempt++)
            {
                var horizontal = random.Next(2) == 0;
                var s = new Ship(random.Next(horizontal ? Size - length + 1 : Size), random.Next(horizontal ? Size : Size - length + 1),
                    length, horizontal);
                if (!Fits(s)) continue;
                Add(s);
                placed = true;
            }
            if (!placed) return false;
        }
        return true;
    }

    private bool Fits(Ship s)
    {
        if (!OnSea(s.X, s.Y) || !OnSea(s.X + s.W - 1, s.Y + s.H - 1)) return false;
        for (var y = s.Y - 1; y <= s.Y + s.H; y++)
        for (var x = s.X - 1; x <= s.X + s.W; x++)
            if (OnSea(x, y) && shipAt[y * Size + x] >= 0) return false;
        return true;
    }

    private void Add(Ship s)
    {
        foreach (var (x, y) in s.Cells()) shipAt[y * Size + x] = ships.Count;
        ships.Add(s);
    }
}
