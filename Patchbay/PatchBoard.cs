namespace Patchbay;

/// <summary>One wire: its two jacks and the route the generator cut it from (one known solution).</summary>
public sealed record Wire(int A, int B, int[] Route)
{
    public int Other(int jack) => jack == A ? B : A;
}

/// <summary>
/// A Patchbay board: a square of cells, pairs of jacks to connect, and maybe some dead cells
/// (holes that need no wire).
///
/// Boards are made by laying one path that snakes through every cell, shuffling it with
/// "backbite" moves (which keep it a single path through every cell), then cutting it into pieces.
/// Optionally the first piece becomes dead cells; every other piece becomes a wire whose ends are
/// its jacks. So every board has at least one solution, the cut itself, and that's the hint.
/// </summary>
public sealed class PatchBoard
{
    private readonly int[] jackOf;

    private PatchBoard(int size, int seed, IReadOnlyList<Wire> wires, bool[] dead)
    {
        Size = size;
        Seed = seed;
        Wires = wires;
        Dead = dead;
        jackOf = Enumerable.Repeat(-1, size * size).ToArray();
        for (var w = 0; w < wires.Count; w++)
        {
            jackOf[wires[w].A] = w;
            jackOf[wires[w].B] = w;
        }
        DeadCount = dead.Count(d => d);
    }

    public int Size { get; }
    public int Seed { get; }
    public IReadOnlyList<Wire> Wires { get; }
    public IReadOnlyList<bool> Dead { get; }
    public int DeadCount { get; }
    public int Cells => Size * Size;
    public int LiveCells => Cells - DeadCount;

    public int X(int cell) => cell % Size;
    public int Y(int cell) => cell / Size;
    public int Index(int x, int y) => y * Size + x;
    public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size;

    /// <summary>The wire whose jack sits on <paramref name="cell"/>, or -1.</summary>
    public int JackAt(int cell) => jackOf[cell];

    public bool Adjacent(int a, int b) => Math.Abs(X(a) - X(b)) + Math.Abs(Y(a) - Y(b)) == 1;

    public IEnumerable<int> Neighbours(int cell)
    {
        int x = X(cell), y = Y(cell);
        if (x > 0) yield return cell - 1;
        if (x < Size - 1) yield return cell + 1;
        if (y > 0) yield return cell - Size;
        if (y < Size - 1) yield return cell + Size;
    }

    /// <summary>
    /// Makes a board of <paramref name="size"/>×<paramref name="size"/> with <paramref name="wires"/>
    /// wires and <paramref name="dead"/> dead cells. The same arguments always give the same board.
    /// </summary>
    public static PatchBoard Generate(int size, int wires, int dead = 0, int seed = 1)
    {
        if (size < 3) throw new ArgumentOutOfRangeException(nameof(size));
        if (dead + wires * 3 > size * size) throw new ArgumentException("Too many wires for the board.");
        var random = new Random(seed);
        var n = size * size;
        for (var attempt = 0; attempt < 400; attempt++)
        {
            var path = SnakePath(size, random);

            // Piece lengths: the dead piece, then every wire at least 3 long, the rest shared out.
            var lengths = Enumerable.Repeat(3, wires).ToArray();
            for (var spare = n - dead - 3 * wires; spare > 0; spare--) lengths[random.Next(wires)]++;

            var deadCells = new bool[n];
            for (var i = 0; i < dead; i++) deadCells[path[i]] = true;
            var list = new List<Wire>();
            var at = dead;
            var ok = true;
            foreach (var length in lengths)
            {
                var route = path.Skip(at).Take(length).ToArray();
                at += length;
                int a = route[0], b = route[^1];
                // Jacks side by side make a wire with nothing to solve.
                if (Math.Abs(a % size - b % size) + Math.Abs(a / size - b / size) < 2)
                {
                    ok = false;
                    break;
                }
                list.Add(new Wire(a, b, route));
            }
            if (ok) return new PatchBoard(size, seed, list, deadCells);
        }
        throw new InvalidOperationException($"No {size}x{size} board with {wires} wires from seed {seed}.");
    }

    /// <summary>A random path through every cell of the square, each step to a neighbour.</summary>
    private static int[] SnakePath(int size, Random random)
    {
        var n = size * size;
        var path = new int[n];
        var pos = new int[n];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var i = y * size + x;
            path[i] = y % 2 == 0 ? i : y * size + size - 1 - x;
        }
        for (var i = 0; i < n; i++) pos[path[i]] = i;

        Span<int> near = stackalloc int[4];
        for (var t = 0; t < n * 60; t++)
        {
            // Backbite from either end: reversing the path makes the head the other end.
            if (random.Next(2) == 0)
            {
                Array.Reverse(path);
                for (var i = 0; i < n; i++) pos[path[i]] = i;
            }
            var end = path[n - 1];
            int ex = end % size, ey = end / size, count = 0;
            if (ex > 0) near[count++] = end - 1;
            if (ex < size - 1) near[count++] = end + 1;
            if (ey > 0) near[count++] = end - size;
            if (ey < size - 1) near[count++] = end + size;
            var j = pos[near[random.Next(count)]];
            if (j == n - 2) continue;
            // Join the end to that neighbour and reverse the stretch after it.
            Array.Reverse(path, j + 1, n - 1 - j);
            for (var i = j + 1; i < n; i++) pos[path[i]] = i;
        }
        return path;
    }
}
