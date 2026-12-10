namespace Minesweeper;

public enum CellState : byte
{
    Hidden,
    Flagged,
    Revealed,
}

/// <summary>
/// The rules of a minefield, with no drawing or timing. Cells are numbered row by row
/// (<c>y * Width + x</c>). Mines are laid on the first dig, so the first dig is always safe;
/// <see cref="Lay"/> and <see cref="LayExactly"/> do it.
/// </summary>
public sealed class MineField
{
    private readonly bool[] mine;
    private readonly byte[] number;
    private readonly CellState[] state;
    private readonly int[][] neighbours;

    public MineField(int width, int height, int mines)
    {
        Width = width;
        Height = height;
        MineCount = Math.Clamp(mines, 1, width * height - 1);
        mine = new bool[Cells];
        number = new byte[Cells];
        state = new CellState[Cells];
        neighbours = new int[Cells][];
        for (var c = 0; c < Cells; c++)
        {
            var list = new List<int>(8);
            int cx = c % width, cy = c / width;
            for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int x = cx + dx, y = cy + dy;
                if (x >= 0 && y >= 0 && x < width && y < height) list.Add(y * width + x);
            }
            neighbours[c] = list.ToArray();
        }
    }

    public int Width { get; }
    public int Height { get; }
    public int MineCount { get; }
    public int Cells => Width * Height;
    public bool Laid { get; private set; }
    public int Flags { get; private set; }
    public int Revealed { get; private set; }
    public int SafeLeft => Cells - MineCount - Revealed;
    public bool Cleared => Laid && SafeLeft == 0;

    public int Index(int x, int y) => y * Width + x;
    public bool IsMine(int cell) => mine[cell];
    public int Number(int cell) => number[cell];
    public CellState State(int cell) => state[cell];
    public IReadOnlyList<int> Neighbours(int cell) => neighbours[cell];

    /// <summary>Lays mines at random, keeping <paramref name="safe"/> and (where there's room) its neighbours clear.</summary>
    public void Lay(int safe, Random random)
    {
        var keepClear = new HashSet<int>(neighbours[safe]) { safe };
        if (Cells - keepClear.Count < MineCount) keepClear = new HashSet<int> { safe };
        var spots = Enumerable.Range(0, Cells).Where(c => !keepClear.Contains(c)).ToArray();
        for (var i = 0; i < MineCount; i++)
        {
            var j = random.Next(i, spots.Length);
            (spots[i], spots[j]) = (spots[j], spots[i]);
        }
        LayExactly(spots.Take(MineCount));
    }

    /// <summary>Lays mines at exactly these cells (from the board generator, or a test).</summary>
    public void LayExactly(IEnumerable<int> mines)
    {
        Array.Clear(mine);
        foreach (var c in mines) mine[c] = true;
        for (var c = 0; c < Cells; c++)
        {
            var n = 0;
            foreach (var o in neighbours[c]) if (mine[o]) n++;
            number[c] = (byte)n;
        }
        Laid = true;
    }

    public IEnumerable<int> Mines()
    {
        for (var c = 0; c < Cells; c++) if (mine[c]) yield return c;
    }

    public int FlagsAround(int cell) => neighbours[cell].Count(o => state[o] == CellState.Flagged || state[o] == CellState.Revealed && mine[o]);
    public int HiddenAround(int cell) => neighbours[cell].Count(o => state[o] == CellState.Hidden);

    /// <summary>
    /// Opens a hidden cell. A safe cell with no mines around opens its neighbours too, out in rings:
    /// the result lists every cell opened with how many rings from <paramref name="cell"/> it is.
    /// Opening a mine reveals just that mine; the caller decides what that means.
    /// </summary>
    public List<(int Cell, int Ring)> Open(int cell)
    {
        var opened = new List<(int, int)>();
        if (!Laid || state[cell] != CellState.Hidden) return opened;
        state[cell] = CellState.Revealed;
        opened.Add((cell, 0));
        if (mine[cell]) return opened;
        Revealed++;
        var queue = new Queue<(int Cell, int Ring)>();
        queue.Enqueue((cell, 0));
        while (queue.Count > 0)
        {
            var (c, ring) = queue.Dequeue();
            if (number[c] != 0) continue;
            foreach (var o in neighbours[c])
            {
                if (state[o] != CellState.Hidden || mine[o]) continue;
                state[o] = CellState.Revealed;
                Revealed++;
                opened.Add((o, ring + 1));
                queue.Enqueue((o, ring + 1));
            }
        }
        return opened;
    }

    /// <summary>The hidden cells a dig on a satisfied number would open (empty if its flags don't match it).</summary>
    public List<int> ChordTargets(int cell)
    {
        if (state[cell] != CellState.Revealed || mine[cell] || number[cell] == 0) return new List<int>();
        if (FlagsAround(cell) != number[cell]) return new List<int>();
        return neighbours[cell].Where(o => state[o] == CellState.Hidden).ToList();
    }

    /// <summary>The hidden cells around a number that must all be mines: it needs every one of them.</summary>
    public List<int> ObviousMines(int cell)
    {
        if (state[cell] != CellState.Revealed || mine[cell] || number[cell] == 0) return new List<int>();
        var hidden = neighbours[cell].Where(o => state[o] == CellState.Hidden).ToList();
        return hidden.Count > 0 && hidden.Count + FlagsAround(cell) == number[cell] ? hidden : new List<int>();
    }

    public bool ToggleFlag(int cell)
    {
        switch (state[cell])
        {
            case CellState.Hidden:
                state[cell] = CellState.Flagged;
                Flags++;
                return true;
            case CellState.Flagged:
                state[cell] = CellState.Hidden;
                Flags--;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Flags every mine that isn't flagged yet (the board is won), returning them.</summary>
    public List<int> FlagRemaining()
    {
        var flagged = new List<int>();
        for (var c = 0; c < Cells; c++)
        {
            if (!mine[c] || state[c] != CellState.Hidden) continue;
            state[c] = CellState.Flagged;
            Flags++;
            flagged.Add(c);
        }
        return flagged;
    }

    /// <summary>A copy of the truth, for the generator's checks.</summary>
    internal bool[] MineMap => mine;
    internal byte[] Numbers => number;
}
