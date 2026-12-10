namespace Blindside;

/// <summary>
/// A generated 15×15 tile arena: a 7×7-cell maze with extra walls knocked out for loops and three
/// 3×3 rooms carved in. 0 is floor, 1 a panel wall, 2 a pipe wall. Each quarter of the map has its
/// own wall colour so players can learn where they are.
/// </summary>
public sealed class Maze
{
    public const int Size = 15;
    private const int Cells = 7;
    private static readonly (int X, int Y)[] Dirs = { (1, 0), (-1, 0), (0, 1), (0, -1) };
    private readonly int[,] tiles = new int[Size, Size];
    private readonly Random rng;

    public Maze(Random rng)
    {
        this.rng = rng;
        Carve();
        var open = OpenTiles().ToList();
        var fromCorner = DistancesFrom(1, 1);
        var a = open.MaxBy(t => fromCorner[t.X, t.Y]);
        var fromA = DistancesFrom(a.X, a.Y);
        var b = open.MaxBy(t => fromA[t.X, t.Y]);
        Spawns = new[] { a, b };
        PadSpots = rooms.Distinct().Where(r => r != a && r != b).ToArray();
    }

    /// <summary>Room centres, where gadget pads sit.</summary>
    public (int X, int Y)[] PadSpots { get; }

    private readonly List<(int X, int Y)> rooms = new();

    /// <summary>Two floor tiles as far apart as the maze allows, one per player.</summary>
    public (int X, int Y)[] Spawns { get; }

    public int this[int x, int y] => x < 0 || y < 0 || x >= Size || y >= Size ? 1 : tiles[x, y];

    public bool IsWall(double x, double y) => this[(int)Math.Floor(x), (int)Math.Floor(y)] != 0;

    /// <summary>Which quarter of the map a tile is in, 0 to 3.</summary>
    public static int Sector(int x, int y) => (x < Size / 2 ? 0 : 1) + (y < Size / 2 ? 0 : 2);

    public IEnumerable<(int X, int Y)> OpenTiles()
    {
        for (int y = 1; y < Size - 1; y++)
            for (int x = 1; x < Size - 1; x++)
                if (tiles[x, y] == 0) yield return (x, y);
    }

    /// <summary>Steps along the floor from a tile to every other; -1 where it can't reach.</summary>
    public int[,] DistancesFrom(int sx, int sy)
    {
        var d = new int[Size, Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                d[x, y] = -1;
        if (this[sx, sy] != 0) return d;
        var queue = new Queue<(int, int)>();
        d[sx, sy] = 0;
        queue.Enqueue((sx, sy));
        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            foreach (var (dx, dy) in Dirs)
            {
                int nx = x + dx, ny = y + dy;
                if (this[nx, ny] != 0 || d[nx, ny] >= 0) continue;
                d[nx, ny] = d[x, y] + 1;
                queue.Enqueue((nx, ny));
            }
        }
        return d;
    }

    /// <summary>The angle of the first open direction from a tile, so a spawn never faces a wall.</summary>
    public double OpenFacing(int x, int y)
    {
        var start = rng.Next(4);
        for (int i = 0; i < 4; i++)
        {
            var (dx, dy) = Dirs[(start + i) % 4];
            if (this[x + dx, y + dy] == 0) return Math.Atan2(dy, dx);
        }
        return 0;
    }

    private void Carve()
    {
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                tiles[x, y] = 1;

        // Depth-first maze over the cells; cell (cx, cy) is tile (2cx+1, 2cy+1).
        var seen = new bool[Cells, Cells];
        var stack = new Stack<(int X, int Y)>();
        seen[0, 0] = true;
        tiles[1, 1] = 0;
        stack.Push((0, 0));
        var next = new List<(int X, int Y, int Dx, int Dy)>(4);
        while (stack.Count > 0)
        {
            var (cx, cy) = stack.Peek();
            next.Clear();
            foreach (var (dx, dy) in Dirs)
            {
                int nx = cx + dx, ny = cy + dy;
                if (nx >= 0 && ny >= 0 && nx < Cells && ny < Cells && !seen[nx, ny]) next.Add((nx, ny, dx, dy));
            }
            if (next.Count == 0)
            {
                stack.Pop();
                continue;
            }
            var pick = next[rng.Next(next.Count)];
            tiles[cx * 2 + 1 + pick.Dx, cy * 2 + 1 + pick.Dy] = 0;
            tiles[pick.X * 2 + 1, pick.Y * 2 + 1] = 0;
            seen[pick.X, pick.Y] = true;
            stack.Push((pick.X, pick.Y));
        }

        // Knock out walls between cells so there are loops to circle round and flank through.
        for (int k = 0; k < 24; k++)
        {
            int x = 1 + rng.Next(Size - 2), y = 1 + rng.Next(Size - 2);
            if ((x + y) % 2 == 1) tiles[x, y] = 0;
        }

        // Rooms give fights somewhere to happen.
        for (int k = 0; k < 3; k++)
        {
            int x = 2 + rng.Next(Size - 6), y = 2 + rng.Next(Size - 6);
            for (int j = 0; j < 3; j++)
                for (int i = 0; i < 3; i++)
                    tiles[x + i, y + j] = 0;
            rooms.Add((x + 1, y + 1));
        }

        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                if (tiles[x, y] == 1 && rng.NextDouble() < 0.25) tiles[x, y] = 2;
    }
}
