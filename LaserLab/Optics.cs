using System.Numerics;

namespace LaserLab;

public enum Optic { Empty, Emitter, Receiver, Mirror, Splitter, Wall }
public enum Band { Ruby, Aqua }
public enum Direction { East, South, West, North }

public readonly record struct Cell(int X, int Y)
{
    public int Index => Y * LabLevel.Width + X;
    public bool Inside => X >= 0 && X < LabLevel.Width && Y >= 0 && Y < LabLevel.Height;
    public Cell Ahead(Direction d) => d switch
    {
        Direction.East => this with { X = X + 1 }, Direction.South => this with { Y = Y + 1 },
        Direction.West => this with { X = X - 1 }, _ => this with { Y = Y - 1 }
    };
    public static Cell At(int index) => new(index % LabLevel.Width, index / LabLevel.Width);
}

public readonly record struct Tile(Optic Kind, Band Band = Band.Ruby, Direction Facing = Direction.East,
    bool Backslash = false);
public readonly record struct Ray(Cell From, Cell To, Band Band);
public readonly record struct Impact(Cell At, Band Band, bool Correct);

/// <summary>Immutable optical bench. The bits in a mask flip the corresponding adjustable optic.</summary>
public sealed class LabLevel
{
    public const int Width = 7, Height = 6;
    private readonly Tile[] tiles;
    private readonly int[] adjustable;
    private readonly int[] bitAt = Enumerable.Repeat(-1, Width * Height).ToArray();
    public string Name { get; }
    public string Lesson { get; }
    public IReadOnlyList<int> Adjustable { get; }
    public uint InitialMask { get; }
    public int Receivers { get; }

    public LabLevel(string name, string lesson, string[] rows, uint initialMask)
    {
        Name = name; Lesson = lesson;
        if (rows.Length != Height || rows.Any(r => r.Length != Width)) throw new ArgumentException("Bench must be 7x6.");
        tiles = string.Concat(rows).Select(Parse).ToArray();
        adjustable = Enumerable.Range(0, tiles.Length).Where(i => tiles[i].Kind is Optic.Mirror or Optic.Splitter).ToArray();
        if (adjustable.Length > 12) throw new ArgumentException("At most 12 adjustable optics per bench.");
        Adjustable = Array.AsReadOnly(adjustable);
        for (var i = 0; i < adjustable.Length; i++) bitAt[adjustable[i]] = i;
        if (initialMask >= (1u << adjustable.Length)) throw new ArgumentOutOfRangeException(nameof(initialMask));
        InitialMask = initialMask;
        Receivers = tiles.Count(t => t.Kind == Optic.Receiver);
        if (Receivers == 0 || !tiles.Any(t => t.Kind == Optic.Emitter)) throw new ArgumentException("Bench needs source and receiver.");
    }

    private static Tile Parse(char c) => c switch
    {
        '.' => new(Optic.Empty), '#' => new(Optic.Wall),
        '/' => new(Optic.Mirror), '\\' => new(Optic.Mirror, Backslash: true),
        's' => new(Optic.Splitter), 'z' => new(Optic.Splitter, Backslash: true),
        'R' => new(Optic.Receiver, Band.Ruby), 'C' => new(Optic.Receiver, Band.Aqua),
        '>' => new(Optic.Emitter), 'v' => new(Optic.Emitter, Facing: Direction.South),
        '<' => new(Optic.Emitter, Facing: Direction.West), '^' => new(Optic.Emitter, Facing: Direction.North),
        'E' => new(Optic.Emitter, Band.Aqua), 'S' => new(Optic.Emitter, Band.Aqua, Direction.South),
        'W' => new(Optic.Emitter, Band.Aqua, Direction.West), 'N' => new(Optic.Emitter, Band.Aqua, Direction.North),
        _ => throw new ArgumentException($"Unknown optic '{c}'.")
    };

    public Tile TileAt(int index, uint mask = 0)
    {
        var t = tiles[index];
        var bit = bitAt[index];
        return bit >= 0 && (mask & (1u << bit)) != 0 ? t with { Backslash = !t.Backslash } : t;
    }
    public int BitAt(int index) => bitAt[index];
}

public sealed record BeamTrace(IReadOnlyList<Ray> Rays, IReadOnlySet<int> Powered, IReadOnlyList<Impact> Impacts, bool Solved);

/// <summary>Pure ray tracing; no frame-rate dependence or rendering. Each directed cell/band is
/// visited at most once, so even cycles and chains of splitters terminate.</summary>
public static class Optics
{
    public static Direction Reflect(Direction d, bool backslash) =>
        (Direction)(backslash ? (int)d ^ 1 : 3 - (int)d);

    public static BeamTrace Trace(LabLevel level, uint mask) => Trace(level, mask, true);

    private static BeamTrace Trace(LabLevel level, uint mask, bool visuals)
    {
        var rays = new List<Ray>();
        var powered = new HashSet<int>();
        var impacts = new List<Impact>();
        var visited = new bool[LabLevel.Width * LabLevel.Height * 8];
        var queue = new Queue<(Cell Cell, Direction Dir, Band Band)>();
        for (var i = 0; i < LabLevel.Width * LabLevel.Height; i++)
        {
            var tile = level.TileAt(i, mask);
            if (tile.Kind == Optic.Emitter) queue.Enqueue((Cell.At(i), tile.Facing, tile.Band));
        }
        while (queue.TryDequeue(out var ray))
        {
            var key = ray.Cell.Index * 8 + (int)ray.Band * 4 + (int)ray.Dir;
            if (visited[key]) continue;
            visited[key] = true;
            var next = ray.Cell.Ahead(ray.Dir);
            if (visuals) rays.Add(new(ray.Cell, next, ray.Band));
            if (!next.Inside) continue;
            var tile = level.TileAt(next.Index, mask);
            switch (tile.Kind)
            {
                case Optic.Receiver:
                    var correct = tile.Band == ray.Band;
                    if (correct) powered.Add(next.Index);
                    if (visuals) impacts.Add(new(next, ray.Band, correct));
                    break;
                case Optic.Wall:
                case Optic.Emitter:
                    if (visuals) impacts.Add(new(next, ray.Band, false));
                    break;
                case Optic.Splitter:
                    queue.Enqueue((next, ray.Dir, ray.Band)); // transmission as well as reflection
                    goto case Optic.Mirror;
                case Optic.Mirror:
                    queue.Enqueue((next, Reflect(ray.Dir, tile.Backslash), ray.Band));
                    break;
                default:
                    queue.Enqueue((next, ray.Dir, ray.Band));
                    break;
            }
        }
        return new(rays, powered, impacts, powered.Count == level.Receivers);
    }

    /// <summary>Finds a nearest winning mask, not necessarily the author's original solution. Called
    /// once when entering a room or requesting a hint. The 12-bit bound keeps it cheap on the Pi.</summary>
    public static uint? NearestSolution(LabLevel level, uint mask)
    {
        uint? best = null;
        var distance = int.MaxValue;
        for (uint m = 0; m < (1u << level.Adjustable.Count); m++)
        {
            var d = BitOperations.PopCount(m ^ mask);
            if (d >= distance || !Trace(level, m, false).Solved) continue;
            best = m; distance = d;
            if (d == 0) break;
        }
        return best;
    }
}
