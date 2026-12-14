namespace LaserLab;

/// <summary>What sits in a bench cell. Emitters, targets, sensors and walls are fixtures; mirrors,
/// splitters and filters come from the tray (or are bolted down as fixtures in later chambers).</summary>
public enum Kind : byte { Empty, Wall, Emitter, Target, Sensor, Mirror, Splitter, Filter }

/// <summary>Travel direction of a beam (or the side a target's window faces).</summary>
public enum Direction { East, South, West, North }

/// <summary>The five kinds of tray part, in tray order.</summary>
public enum Part { Mirror, Splitter, FilterR, FilterG, FilterB }

/// <summary>Light bands as bits: red 1, green 2, blue 4. Mixes are unions: yellow 3, magenta 5, cyan 6, white 7.</summary>
public static class Bands
{
    public const int R = 1, G = 2, B = 4, All = 7;
    public static int Of(char c) => char.ToLowerInvariant(c) switch
    {
        'r' => R, 'g' => G, 'b' => B, 'y' => R | G, 'm' => R | B, 'c' => G | B, 'w' => All,
        _ => throw new ArgumentException($"Unknown colour '{c}'.")
    };
    public static string Name(int bands) => bands switch
    {
        R => "RED", G => "GREEN", B => "BLUE", R | G => "YELLOW", R | B => "MAGENTA", G | B => "CYAN", All => "WHITE", _ => "DARK"
    };
}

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

/// <summary>One cell's content. <paramref name="Bands"/> is the emitter's band, the target's required
/// mix or the filter's band. <paramref name="Facing"/> is the emitter's aim or the side the target's window
/// faces. <paramref name="Back"/> is a backslash (\) rather than slash (/) diagonal. Fixed pieces can't be
/// picked up or turned.</summary>
public readonly record struct Piece(Kind Kind, int Bands = 0, Direction Facing = Direction.East, bool Back = false, bool Fixed = true)
{
    public static readonly Piece Empty = new(Kind.Empty);
    public bool IsPart => Kind is Kind.Mirror or Kind.Splitter or Kind.Filter;
    public bool Turnable => Kind is Kind.Mirror or Kind.Splitter;

    public Part? AsPart => Kind switch
    {
        Kind.Mirror => Part.Mirror, Kind.Splitter => Part.Splitter,
        Kind.Filter => Bands == LaserLab.Bands.R ? Part.FilterR : Bands == LaserLab.Bands.G ? Part.FilterG : Part.FilterB,
        _ => null
    };

    public static Piece Of(Part part, bool back = false) => part switch
    {
        Part.Mirror => new(Kind.Mirror, Back: back, Fixed: false),
        Part.Splitter => new(Kind.Splitter, Back: back, Fixed: false),
        Part.FilterR => new(Kind.Filter, LaserLab.Bands.R, Fixed: false),
        Part.FilterG => new(Kind.Filter, LaserLab.Bands.G, Fixed: false),
        _ => new(Kind.Filter, LaserLab.Bands.B, Fixed: false),
    };
}

/// <summary>A part at a cell: one placement of a solution.</summary>
public readonly record struct Placement(int Cell, Piece Piece);

/// <summary>
/// One chamber. Rows are 9 two-character tokens each, 7 rows:
/// <list type="bullet">
/// <item><c>..</c> empty, <c>##</c> wall, <c>!!</c> keep-dark sensor</item>
/// <item>emitter: aim then band, <c>&gt;R</c> <c>^G</c> <c>vB</c> <c>&lt;R</c></item>
/// <item>target: colour (r g b y m c w) then the side its window faces, <c>y&lt;</c> takes light arriving from the west</item>
/// <item>the stored solution (stripped from the bench, its parts go in the tray): <c>M/ M\ S/ S\ FR FG FB</c></item>
/// <item>bolted-down fixtures: <c>m/ m\ s/ s\ fr fg fb</c></item>
/// </list>
/// The tray holds the stored solution's parts plus <paramref name="spare"/> decoys ("M1 FB1").
/// </summary>
public sealed class LabLevel
{
    public const int Width = 9, Height = 7, Cells = Width * Height;
    private readonly Piece[] fixtures = new Piece[Cells];

    public string Name { get; }
    public string Lesson { get; }
    public IReadOnlyList<Placement> Solution { get; }
    /// <summary>Count of each <see cref="Part"/> in the tray at the start.</summary>
    public IReadOnlyList<int> Tray { get; }
    public IReadOnlyList<int> Targets { get; }
    public IReadOnlyList<int> Sensors { get; }
    public IReadOnlyList<int> Emitters { get; }
    public int TrayTotal => Tray.Sum();

    public LabLevel(string name, string lesson, string[] rows, string spare = "")
    {
        Name = name; Lesson = lesson;
        rows = rows.Select(r => r.Replace(" ", "")).ToArray();
        if (rows.Length != Height || rows.Any(r => r.Length != Width * 2)) throw new ArgumentException($"{name}: bench must be 9x7 tokens.");
        var solution = new List<Placement>();
        for (var i = 0; i < Cells; i++)
        {
            var token = rows[i / Width].Substring(i % Width * 2, 2);
            var (piece, solved) = Parse(token, name);
            if (solved) { solution.Add(new(i, piece with { Fixed = false })); fixtures[i] = Piece.Empty; }
            else fixtures[i] = piece;
        }
        Solution = solution.AsReadOnly();
        var tray = new int[5];
        foreach (var p in solution) tray[(int)p.Piece.AsPart!.Value]++;
        foreach (var s in spare.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var part = s[..^1] switch
            {
                "M" => Part.Mirror, "S" => Part.Splitter, "FR" => Part.FilterR, "FG" => Part.FilterG, "FB" => Part.FilterB,
                _ => throw new ArgumentException($"{name}: bad spare '{s}'.")
            };
            tray[(int)part] += s[^1] - '0';
        }
        Tray = Array.AsReadOnly(tray);
        Targets = Enumerable.Range(0, Cells).Where(i => fixtures[i].Kind == Kind.Target).ToArray();
        Sensors = Enumerable.Range(0, Cells).Where(i => fixtures[i].Kind == Kind.Sensor).ToArray();
        Emitters = Enumerable.Range(0, Cells).Where(i => fixtures[i].Kind == Kind.Emitter).ToArray();
        if (Targets.Count == 0 || Emitters.Count == 0) throw new ArgumentException($"{name}: bench needs an emitter and a target.");
    }

    private static Direction Dir(char c, string name) => c switch
    {
        '>' => Direction.East, 'v' => Direction.South, '<' => Direction.West, '^' => Direction.North,
        _ => throw new ArgumentException($"{name}: bad direction '{c}'.")
    };

    private static (Piece, bool Solution) Parse(string t, string name)
    {
        switch (t)
        {
            case "..": return (Piece.Empty, false);
            case "##": return (new(Kind.Wall), false);
            case "!!": return (new(Kind.Sensor), false);
            case "M/": return (new(Kind.Mirror), true);
            case "M\\": return (new(Kind.Mirror, Back: true), true);
            case "S/": return (new(Kind.Splitter), true);
            case "S\\": return (new(Kind.Splitter, Back: true), true);
            case "FR": case "FG": case "FB": return (new(Kind.Filter, Bands.Of(t[1])), true);
            case "m/": return (new(Kind.Mirror), false);
            case "m\\": return (new(Kind.Mirror, Back: true), false);
            case "s/": return (new(Kind.Splitter), false);
            case "s\\": return (new(Kind.Splitter, Back: true), false);
            case "fr": case "fg": case "fb": return (new(Kind.Filter, Bands.Of(t[1])), false);
        }
        if (t[0] is '>' or '<' or '^' or 'v' && t[1] is 'R' or 'G' or 'B')
            return (new(Kind.Emitter, Bands.Of(t[1]), Dir(t[0], name)), false);
        if ("rgbymcw".Contains(t[0]) && t[1] is '<' or '>' or '^' or 'v')
            return (new(Kind.Target, Bands.Of(t[0]), Dir(t[1], name)), false);
        throw new ArgumentException($"{name}: unknown token '{t}'.");
    }

    public Piece Fixture(int cell) => fixtures[cell];

    /// <summary>The bench with the stored solution in place.</summary>
    public Piece[] SolvedBench()
    {
        var b = (Piece[])fixtures.Clone();
        foreach (var p in Solution) b[p.Cell] = p.Piece;
        return b;
    }

    public Piece[] EmptyBench() => (Piece[])fixtures.Clone();
}

/// <summary>A drawn stretch of beam: from the centre of one cell to the centre of the next.</summary>
public readonly record struct Ray(int From, Direction Dir, int Bands);

public sealed record BeamTrace(IReadOnlyList<Ray> Rays, int[] Received, IReadOnlySet<int> TrippedSensors, bool Solved)
{
    /// <summary>A target counts only if exactly its mix arrives through its window.</summary>
    public bool Satisfied(LabLevel level, int target) => Received[target] == level.Fixture(target).Bands;
}

/// <summary>Pure ray optics on the bench: mirrors reflect, splitters pass and reflect, filters pass one band
/// and absorb the rest, targets only see light entering through their window, sensors must stay dark.
/// Bands trace independently; each directed cell is visited once per band so loops terminate.</summary>
public static class Optics
{
    public static Direction Reflect(Direction d, bool back) => (Direction)(back ? (int)d ^ 1 : 3 - (int)d);
    public static Direction Opposite(Direction d) => (Direction)(((int)d + 2) & 3);

    /// <summary>Does a beam travelling <paramref name="d"/> come in through a window facing <paramref name="window"/>?</summary>
    public static bool ThroughWindow(Direction d, Direction window) => Opposite(d) == window;

    public static BeamTrace Trace(LabLevel level, Piece[] bench)
    {
        var received = new int[LabLevel.Cells];
        var tripped = new HashSet<int>();
        // Merge same-direction stretches of different bands into one ray so mixes draw as one beam.
        var rayBands = new Dictionary<(int, Direction), int>();
        var order = new List<(int, Direction)>();
        var visited = new bool[LabLevel.Cells * 4];
        var stack = new Stack<(int Cell, Direction Dir)>();
        foreach (var band in new[] { Bands.R, Bands.G, Bands.B })
        {
            Array.Clear(visited);
            foreach (var e in level.Emitters)
                if (bench[e].Bands == band) stack.Push((e, bench[e].Facing));
            while (stack.TryPop(out var s))
            {
                // Leaving cell s.Cell in direction s.Dir.
                var key = s.Cell * 4 + (int)s.Dir;
                if (visited[key]) continue;
                visited[key] = true;
                if (!rayBands.TryGetValue((s.Cell, s.Dir), out var had)) order.Add((s.Cell, s.Dir));
                rayBands[(s.Cell, s.Dir)] = had | band;
                var next = Cell.At(s.Cell).Ahead(s.Dir);
                if (!next.Inside) continue;
                var n = next.Index;
                var p = bench[n];
                switch (p.Kind)
                {
                    case Kind.Empty: stack.Push((n, s.Dir)); break;
                    case Kind.Target:
                        if (ThroughWindow(s.Dir, p.Facing)) received[n] |= band;
                        break;
                    case Kind.Sensor: tripped.Add(n); break;
                    case Kind.Mirror: stack.Push((n, Reflect(s.Dir, p.Back))); break;
                    case Kind.Splitter:
                        stack.Push((n, s.Dir));
                        stack.Push((n, Reflect(s.Dir, p.Back)));
                        break;
                    case Kind.Filter:
                        if (p.Bands == band) stack.Push((n, s.Dir));
                        break;
                }
            }
        }
        var rays = order.Select(k => new Ray(k.Item1, k.Item2, rayBands[k])).ToList();
        var solved = tripped.Count == 0 && level.Targets.All(t => received[t] == bench[t].Bands);
        return new(rays, received, tripped, solved);
    }
}
