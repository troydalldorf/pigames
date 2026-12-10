namespace Patchbay;

/// <summary>One wire: its two jacks and the route the generator cut it from (one known solution).</summary>
public sealed record Wire(int A, int B, int[] Route)
{
    public int Other(int jack) => jack == A ? B : A;
}

/// <summary>
/// A Patchbay board: a square of cells, pairs of jacks to connect, and maybe some dead cells
/// (holes that need no wire) and bridges (cells two wires cross: one straight across, one
/// straight up and down).
///
/// Boards are made by laying one path that snakes through every cell, shuffling it with
/// "backbite" moves (which keep it a single path through every cell), then cutting it into pieces.
/// Optionally the first piece becomes dead cells; every other piece becomes a wire whose ends are
/// its jacks. So every board has at least one solution, the cut itself, and that's the hint.
///
/// A bridge is made from a cut board with one wire too many: find a cell a wire runs straight
/// through whose two neighbours across it are jacks of two other wires, and join those two wires
/// through it. The joined wire crosses the first one there, so the cut still solves the board.
/// </summary>
public sealed class PatchBoard
{
    private readonly int[] jackOf;

    private PatchBoard(int size, int seed, IReadOnlyList<Wire> wires, bool[] dead, bool[] bridge)
    {
        Size = size;
        Seed = seed;
        Wires = wires;
        Dead = dead;
        Bridge = bridge;
        BridgeCount = bridge.Count(b => b);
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
    /// <summary>Cells two wires cross: one straight across, one straight up and down.</summary>
    public IReadOnlyList<bool> Bridge { get; }
    public int BridgeCount { get; }
    public int Cells => Size * Size;
    public int LiveCells => Cells - DeadCount;

    public int X(int cell) => cell % Size;
    public int Y(int cell) => cell / Size;
    public int Index(int x, int y) => y * Size + x;
    public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size;

    /// <summary>The wire whose jack sits on <paramref name="cell"/>, or -1.</summary>
    public int JackAt(int cell) => jackOf[cell];

    public bool Adjacent(int a, int b) => Math.Abs(X(a) - X(b)) + Math.Abs(Y(a) - Y(b)) == 1;

    /// <summary>True when a step between two neighbouring cells goes across (same row).</summary>
    public bool Across(int a, int b) => Y(a) == Y(b);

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
    /// wires, <paramref name="dead"/> dead cells and <paramref name="bridges"/> bridges. The same
    /// arguments always give the same board.
    /// </summary>
    public static PatchBoard Generate(int size, int wires, int dead = 0, int seed = 1, int bridges = 0)
    {
        if (size < 3) throw new ArgumentOutOfRangeException(nameof(size));
        var pieces = wires + bridges;
        if (dead + pieces * 3 > size * size) throw new ArgumentException("Too many wires for the board.");
        var random = new Random(seed);
        var n = size * size;
        for (var attempt = 0; attempt < 400; attempt++)
        {
            var path = SnakePath(size, random);
            // A snake is slow to shuffle and cheap to cut, so try several cuts of each.
            for (var cut = 0; cut < 20; cut++)
            {
                // Piece lengths: the dead piece, then every wire at least 3 long, the rest shared out.
                var lengths = Enumerable.Repeat(3, pieces).ToArray();
                for (var spare = n - dead - 3 * pieces; spare > 0; spare--) lengths[random.Next(pieces)]++;

                var deadCells = new bool[n];
                for (var i = 0; i < dead; i++) deadCells[path[i]] = true;
                var list = new List<int[]>();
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
                    list.Add(route);
                }
                var bridge = new bool[n];
                for (var i = 0; i < bridges && ok; i++) ok = AddBridge(size, list, deadCells, bridge, random);
                if (ok) return new PatchBoard(size, seed, list.Select(r => new Wire(r[0], r[^1], r)).ToArray(), deadCells, bridge);
            }
        }
        throw new InvalidOperationException($"No {size}x{size} board with {wires} wires from seed {seed}.");
    }

    /// <summary>
    /// Turns one cell into a bridge by joining two wires through it (see the class summary).
    /// Bridges never sit side by side. False if this cut has nowhere to put one.
    /// </summary>
    private static bool AddBridge(int size, List<int[]> routes, bool[] dead, bool[] bridge, Random random)
    {
        var n = size * size;
        var jackOf = new Dictionary<int, int>();
        var routeOf = new int[n];
        var at = new int[n];
        Array.Fill(routeOf, -1);
        for (var r = 0; r < routes.Count; r++)
        {
            jackOf[routes[r][0]] = r;
            jackOf[routes[r][^1]] = r;
            for (var k = 0; k < routes[r].Length; k++)
            {
                if (bridge[routes[r][k]]) continue;
                routeOf[routes[r][k]] = r;
                at[routes[r][k]] = k;
            }
        }
        var order = Enumerable.Range(0, n).OrderBy(_ => random.Next()).ToArray();
        foreach (var b in order)
        {
            if (dead[b] || bridge[b] || jackOf.ContainsKey(b)) continue;
            int bx = b % size, by = b / size;
            if (bx > 0 && bridge[b - 1] || bx < size - 1 && bridge[b + 1] || by > 0 && bridge[b - size] || by < size - 1 && bridge[b + size]) continue;
            var x = routeOf[b];
            if (x < 0) continue;
            var route = routes[x];
            var i = at[b];
            if (i == 0 || i >= route.Length - 1 || route[i - 1] + route[i + 1] != 2 * b) continue;
            var across = route[i - 1] / size == by;
            int p1, p2;
            if (across)
            {
                if (by == 0 || by == size - 1) continue;
                (p1, p2) = (b - size, b + size);
            }
            else
            {
                if (bx == 0 || bx == size - 1) continue;
                (p1, p2) = (b - 1, b + 1);
            }
            if (!jackOf.TryGetValue(p1, out var y1) || !jackOf.TryGetValue(p2, out var y2)) continue;
            if (y1 == y2 || y1 == x || y2 == x) continue;
            var first = routes[y1][^1] == p1 ? routes[y1] : routes[y1].Reverse().ToArray();
            var second = routes[y2][0] == p2 ? routes[y2] : routes[y2].Reverse().ToArray();
            // Two wires that already cross on a bridge would make one wire crossing itself.
            if (first.Intersect(second).Any()) continue;
            var joined = first.Append(b).Concat(second).ToArray();
            int a0 = joined[0], a1 = joined[^1];
            if (Math.Abs(a0 % size - a1 % size) + Math.Abs(a0 / size - a1 / size) < 2) continue;
            routes[Math.Min(y1, y2)] = joined;
            routes.RemoveAt(Math.Max(y1, y2));
            bridge[b] = true;
            return true;
        }
        return false;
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
