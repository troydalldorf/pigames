using System.Globalization;

namespace GearWorks;

public enum Deck { Front, Rear }
public enum FixtureKind { Motor, Machine, Bell, Idler }
public enum Machine { Flywheel, Dynamo, Piston }

/// <summary>Exact signed angular speed in motor turns. Positive means clockwise looking at the bench.</summary>
public readonly record struct Ratio
{
    public int N { get; }
    public int D { get; }
    public Ratio(int n, int d = 1)
    {
        if (d == 0) throw new DivideByZeroException();
        if (d < 0) { n = -n; d = -d; }
        int a = Math.Abs(n), b = d;
        while (b != 0) (a, b) = (b, a % b);
        if (a == 0) a = 1;
        N = n / a; D = d / a;
    }
    public float Value => N / (float)D;
    /// <summary>The driven gear turns the other way, scaled by driver radius over driven radius.</summary>
    public Ratio Mesh(int driveRadius, int drivenRadius) => new(-N * driveRadius, D * drivenRadius);
    public string Size => N == 0 ? "0" : $"{Math.Abs(N)}{(D == 1 ? "" : $"/{D}")}";
    public string Label => N == 0 ? "STOP" : $"{(N > 0 ? "CW" : "CCW")} {Size}X";
    public static Ratio Parse(string s)
    {
        var parts = s.Split('/');
        return new Ratio(int.Parse(parts[0], CultureInfo.InvariantCulture),
            parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 1);
    }
}

/// <summary>A part on a peg: a front-deck gear, optionally with a rear-deck gear on the same shaft
/// (a compound). Sizes are 1/2/3 for small/medium/large, pitch radius 2/4/6 px, 4/8/12 teeth.</summary>
public readonly record struct Piece(int Front, int Rear)
{
    public static readonly Piece None = default;
    public bool IsEmpty => Front == 0 && Rear == 0;
    public bool Compound => Front > 0 && Rear > 0;
    public int Radius(Deck d) => 2 * (d == Deck.Front ? Front : Rear);
    public int MaxRadius => 2 * Math.Max(Front, Rear);
    public byte Code => (byte)(Front | (Rear << 2));
    public static Piece FromCode(byte c) => new(c & 3, (c >> 2) & 3);
    public int Kind => Compound ? Inventory.CompoundKind(Front, Rear) : Front - 1;
    public string Name => Compound ? $"{Letter(Front)}/{Letter(Rear)}" : Letter(Front).ToString();
    public static char Letter(int size) => " SML"[size];
    public static Piece Parse(string s) => s.Length == 1
        ? new(" SML".IndexOf(s[0]), 0)
        : new(" SML".IndexOf(s[0]), " SML".IndexOf(s[^1]));
}

/// <summary>Inventory kinds: S, M, L, then compound shafts by their unordered pair of sizes.</summary>
public static class Inventory
{
    public static readonly string[] Names = { "S", "M", "L", "SM", "SL", "ML", "SS", "MM", "LL" };
    public const int Kinds = 9;
    public static int CompoundKind(int a, int b)
    {
        if (a > b) (a, b) = (b, a);
        return (a, b) switch
        {
            (1, 2) => 3, (1, 3) => 4, (2, 3) => 5, (1, 1) => 6, (2, 2) => 7, _ => 8,
        };
    }
    /// <summary>The pieces a kind can be placed as: compound shafts may be flipped front-to-back.</summary>
    public static IEnumerable<Piece> Orientations(int kind)
    {
        if (kind < 3) { yield return new Piece(kind + 1, 0); yield break; }
        var n = Names[kind];
        int a = " SML".IndexOf(n[0]), b = " SML".IndexOf(n[1]);
        yield return new Piece(b, a);
        if (a != b) yield return new Piece(a, b);
    }
}

public sealed record Fixture(FixtureKind Kind, int X, int Y, int Front, int Rear, Ratio Speed, Machine Style = Machine.Flywheel)
{
    public Piece Piece => new(Front, Rear);
    /// <summary>Where a machine's target label sits, relative to its shaft (top-left of the text).</summary>
    public int LabelDx { get; init; }
    public int LabelDy { get; init; }
}

/// <summary>A bolt head (round) or a steel bar (rectangle). Obstacles block both decks.</summary>
public sealed record Obstacle(bool Bolt, int X, int Y, int W, int H)
{
    /// <summary>Does a gear of tip radius <paramref name="tip"/> centred here touch the obstacle?</summary>
    public bool Hits(int x, int y, int tip)
    {
        if (Bolt)
        {
            int dx = x - X, dy = y - Y, r = tip + W;
            return dx * dx + dy * dy <= r * r;
        }
        int ex = Math.Max(0, Math.Max(X - x, x - (X + W - 1)));
        int ey = Math.Max(0, Math.Max(Y - y, y - (Y + H - 1)));
        return ex * ex + ey * ey <= tip * tip;
    }
}

public readonly record struct MeshContact(int A, int B, Deck Deck, int RadiusA, int RadiusB);

public sealed record TransmissionResult(Ratio?[] Speeds, IReadOnlyList<MeshContact> Meshes,
    IReadOnlyList<MeshContact> Locks, IReadOnlySet<int> RunningMachines, IReadOnlySet<int> RingingBells, bool Solved)
{
    public bool Locked => Locks.Count > 0;
}

/// <summary>A workshop. Nodes are the fixtures (indices 0..F-1) followed by the pegs (F..F+H-1).</summary>
public sealed class GearLevel
{
    /// <summary>The bench, in panel pixels: gear tips must stay inside it.</summary>
    public const int BenchLeft = 1, BenchRight = 62, BenchTop = 8, BenchBottom = 55;
    public string Name { get; }
    public string Lesson { get; }
    public int Hall { get; }
    public IReadOnlyList<Fixture> Fixtures { get; }
    public IReadOnlyList<Obstacle> Obstacles { get; }
    public IReadOnlyList<(int X, int Y)> Holes { get; }
    public int[] Stock { get; }
    public IReadOnlyList<byte[]> Solutions { get; }
    public int Par { get; }
    public IReadOnlyList<int> Machines { get; }
    public IReadOnlyList<int> Bells { get; }
    public IReadOnlyList<int> Motors { get; }
    public int F => Fixtures.Count;
    public int NodeCount => Fixtures.Count + Holes.Count;
    public readonly int[] X, Y;
    /// <summary>Pairs of nodes close enough to touch: centre distance squared at most (12+2)^2.</summary>
    public readonly (int A, int B, int D2)[] Near;
    /// <summary>For each peg, the indices into <see cref="Near"/> it takes part in.</summary>
    public readonly int[][] NearOfHole;
    /// <summary>Inventory options in Blue's cycling order (both faces of each compound).</summary>
    public IReadOnlyList<Piece> Options { get; }

    public GearLevel(string name, string lesson, int hall, string spec)
    {
        Name = name; Lesson = lesson; Hall = hall;
        var fixtures = new List<Fixture>(); var obstacles = new List<Obstacle>();
        var holes = new List<(int, int)>(); var stock = new int[Inventory.Kinds];
        var solutions = new List<List<(int X, int Y, Piece P)>>();
        foreach (var raw in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var t = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            (int X, int Y) P(string s) { var a = s.Split(','); return (int.Parse(a[0]), int.Parse(a[1])); }
            (int F, int R) Size(string s) => s[0] == 'r' ? (0, " SML".IndexOf(s[1])) :
                s.Length == 2 ? (" SML".IndexOf(s[0]), " SML".IndexOf(s[1])) : (" SML".IndexOf(s[0]), 0);
            switch (t[0])
            {
                case "motor":
                {
                    var (x, y) = P(t[1]); var (f, r) = Size(t[2]);
                    fixtures.Add(new(FixtureKind.Motor, x, y, f, r, t.Length > 3 ? Ratio.Parse(t[3]) : new Ratio(1)));
                    break;
                }
                case "out":
                {
                    var (x, y) = P(t[1]); var (f, r) = Size(t[2]);
                    var style = t.Length > 4 ? Enum.Parse<Machine>(t[4], true) : Machine.Flywheel;
                    var (lx, ly) = t.Length > 5 ? P(t[5]) : (-5, -9 - 2 * Math.Max(f, r));
                    fixtures.Add(new(FixtureKind.Machine, x, y, f, r, Ratio.Parse(t[3]), style) { LabelDx = lx, LabelDy = ly });
                    break;
                }
                case "bell": { var (x, y) = P(t[1]); var (f, r) = Size(t[2]); fixtures.Add(new(FixtureKind.Bell, x, y, f, r, new Ratio(0))); break; }
                case "idler": { var (x, y) = P(t[1]); var (f, r) = Size(t[2]); fixtures.Add(new(FixtureKind.Idler, x, y, f, r, new Ratio(0))); break; }
                case "bolt": { var (x, y) = P(t[1]); obstacles.Add(new(true, x, y, int.Parse(t[2]), 0)); break; }
                case "bar": { var (x, y) = P(t[1]); obstacles.Add(new(false, x, y, int.Parse(t[2]), int.Parse(t[3]))); break; }
                case "inv":
                    foreach (var item in t.Skip(1))
                    {
                        int split = item.IndexOfAny("0123456789".ToCharArray());
                        stock[Array.IndexOf(Inventory.Names, item[..split])] += int.Parse(item[split..]);
                    }
                    break;
                case "holes": holes.AddRange(t.Skip(1).Select(P)); break;
                case "sol":
                    solutions.Add(t.Skip(1).Select(s => { var e = s.Split('='); var (x, y) = P(e[0]); return (x, y, Piece.Parse(e[1])); }).ToList());
                    break;
                default: throw new FormatException($"{name}: unknown '{t[0]}'");
            }
        }
        Fixtures = fixtures.AsReadOnly(); Obstacles = obstacles.AsReadOnly(); Holes = holes.AsReadOnly(); Stock = stock;
        if (holes.Count is < 1 or > 60) throw new ArgumentException($"{name}: 1 to 60 pegs");
        if (holes.Distinct().Count() != holes.Count) throw new ArgumentException($"{name}: duplicate peg");
        if (!fixtures.Any(f => f.Kind == FixtureKind.Motor) || !fixtures.Any(f => f.Kind == FixtureKind.Machine))
            throw new ArgumentException($"{name}: a motor and a machine are required");
        int n = NodeCount;
        X = new int[n]; Y = new int[n];
        for (int i = 0; i < F; i++) { X[i] = fixtures[i].X; Y[i] = fixtures[i].Y; }
        for (int i = 0; i < holes.Count; i++) { X[F + i] = holes[i].Item1; Y[F + i] = holes[i].Item2; }
        var near = new List<(int, int, int)>();
        for (int a = 0; a < n; a++)
        for (int b = a + 1; b < n; b++)
        {
            int d2 = (X[a] - X[b]) * (X[a] - X[b]) + (Y[a] - Y[b]) * (Y[a] - Y[b]);
            if (d2 <= 14 * 14) near.Add((a, b, d2));
        }
        Near = near.ToArray();
        NearOfHole = new int[holes.Count][];
        for (int h = 0; h < holes.Count; h++)
        {
            int node = F + h;
            NearOfHole[h] = Enumerable.Range(0, Near.Length).Where(k => Near[k].A == node || Near[k].B == node).ToArray();
        }
        Machines = Enumerable.Range(0, F).Where(i => fixtures[i].Kind == FixtureKind.Machine).ToArray();
        Bells = Enumerable.Range(0, F).Where(i => fixtures[i].Kind == FixtureKind.Bell).ToArray();
        Motors = Enumerable.Range(0, F).Where(i => fixtures[i].Kind == FixtureKind.Motor).ToArray();
        var options = new List<Piece>();
        for (int k = 0; k < Inventory.Kinds; k++) if (stock[k] > 0) options.AddRange(Inventory.Orientations(k));
        Options = options.AsReadOnly();
        Solutions = solutions.Select(sol =>
        {
            var arr = new byte[holes.Count];
            foreach (var (x, y, p) in sol)
            {
                int h = holes.IndexOf((x, y));
                if (h < 0) throw new ArgumentException($"{name}: solution peg {x},{y} is not a peg");
                arr[h] = p.Code;
            }
            return arr;
        }).ToList().AsReadOnly();
        Par = Solutions.Count == 0 ? 0 : Solutions.Min(s => s.Count(c => c != 0));
    }

    public Piece PieceAt(byte[] pieces, int node) => node < F ? Fixtures[node].Piece : Piece.FromCode(pieces[node - F]);
    public int TotalStock => Stock.Sum();

    public int[] Remaining(byte[] pieces)
    {
        var left = (int[])Stock.Clone();
        foreach (var c in pieces) if (c != 0) left[Piece.FromCode(c).Kind]--;
        return left;
    }

    /// <summary>What a piece placed on peg <paramref name="hole"/> would hit: -1 if it fits, a node
    /// index for a gear, or -2 - k for obstacle k. Touching pitch circles mesh; otherwise the tips
    /// (pitch radius + 1) of gears in one deck must not overlap.</summary>
    public int Blocker(byte[] pieces, int hole, Piece p)
    {
        int node = F + hole;
        int x = X[node], y = Y[node], tip = p.MaxRadius + 1;
        if (x - tip < BenchLeft || x + tip > BenchRight || y - tip < BenchTop || y + tip > BenchBottom) return -2 - Obstacles.Count;
        for (int k = 0; k < Obstacles.Count; k++)
            if (Obstacles[k].Hits(x, y, p.MaxRadius + 1)) return -2 - k;
        foreach (int k in NearOfHole[hole])
        {
            var (a, b, d2) = Near[k];
            int other = a == node ? b : a;
            var o = PieceAt(pieces, other);
            if (o.IsEmpty) continue;
            for (int deck = 0; deck < 2; deck++)
            {
                int ra = p.Radius((Deck)deck), rb = o.Radius((Deck)deck);
                if (ra == 0 || rb == 0) continue;
                int s = ra + rb;
                if (d2 != s * s && d2 < (s + 2) * (s + 2)) return other;
            }
        }
        return -1;
    }

    /// <summary>Directional selection between pegs: prefer a nearby peg in the requested direction;
    /// if none is ahead, wrap to the far side. The simulator checks every peg is reachable.</summary>
    public int Neighbor(int from, int dx, int dy)
    {
        var a = Holes[from];
        int best = -1; double score = double.MaxValue;
        for (int i = 0; i < Holes.Count; i++)
        {
            if (i == from) continue;
            var b = Holes[i]; int x = b.X - a.X, y = b.Y - a.Y;
            int forward = x * dx + y * dy, side = Math.Abs(x * dy - y * dx);
            if (forward <= 0) continue;
            double cost = forward + side * 2.4 + side * side / (double)forward;
            if (cost < score) { score = cost; best = i; }
        }
        if (best >= 0) return best;
        for (int i = 0; i < Holes.Count; i++)
        {
            if (i == from) continue;
            var b = Holes[i]; int x = b.X - a.X, y = b.Y - a.Y;
            int forward = x * dx + y * dy, side = Math.Abs(x * dy - y * dx);
            double cost = forward + side * 2.4;
            if (cost < score) { score = cost; best = i; }
        }
        return best >= 0 ? best : from;
    }
}

/// <summary>Deterministic transmission constraints. Gears whose pitch circles touch in the same
/// deck mesh; a compound shaft turns both its decks together. Motors drive at fixed speeds; a
/// contradictory loop (odd loop, ratio mismatch, two motors that disagree) locks the bench. Bells
/// must stay still. No floating-point comparisons and no dependence on animation.</summary>
public static class Transmission
{
    public static TransmissionResult Trace(GearLevel l, byte[] pieces)
    {
        int n = l.NodeCount;
        var meshes = new List<MeshContact>();
        foreach (var (a, b, d2) in l.Near)
        {
            var pa = l.PieceAt(pieces, a); if (pa.IsEmpty) continue;
            var pb = l.PieceAt(pieces, b); if (pb.IsEmpty) continue;
            for (int deck = 0; deck < 2; deck++)
            {
                int ra = pa.Radius((Deck)deck), rb = pb.Radius((Deck)deck);
                if (ra > 0 && rb > 0 && d2 == (ra + rb) * (ra + rb)) meshes.Add(new(a, b, (Deck)deck, ra, rb));
            }
        }
        var speeds = new Ratio?[n];
        var locks = new List<MeshContact>();
        var adjacency = new List<int>[n];
        for (int k = 0; k < meshes.Count; k++)
        {
            (adjacency[meshes[k].A] ??= new()).Add(k);
            (adjacency[meshes[k].B] ??= new()).Add(k);
        }
        var q = new Queue<int>();
        foreach (int m in l.Motors) { speeds[m] = l.Fixtures[m].Speed; q.Enqueue(m); }
        while (q.TryDequeue(out int a))
        {
            if (adjacency[a] is null) continue;
            foreach (int k in adjacency[a])
            {
                var mesh = meshes[k];
                bool f = mesh.A == a;
                int b = f ? mesh.B : mesh.A;
                var implied = speeds[a]!.Value.Mesh(f ? mesh.RadiusA : mesh.RadiusB, f ? mesh.RadiusB : mesh.RadiusA);
                if (speeds[b] is null) { speeds[b] = implied; q.Enqueue(b); }
                else if (speeds[b] != implied && !locks.Contains(mesh)) locks.Add(mesh);
            }
        }
        var running = new HashSet<int>();
        var ringing = new HashSet<int>();
        foreach (int b in l.Bells) if (speeds[b] is not null) ringing.Add(b);
        if (locks.Count == 0)
            foreach (int i in l.Machines)
                if (speeds[i] is Ratio r && r == l.Fixtures[i].Speed) running.Add(i);
        bool solved = locks.Count == 0 && ringing.Count == 0 && running.Count == l.Machines.Count;
        return new(speeds, meshes, locks, running, ringing, solved);
    }

    /// <summary>A state is dead when no added part can ever solve it: a lock, a ringing bell, or a
    /// machine already driven at the wrong speed.</summary>
    public static bool Dead(GearLevel l, TransmissionResult r) =>
        r.Locked || r.RingingBells.Count > 0 ||
        l.Machines.Any(i => r.Speeds[i] is Ratio s && s != l.Fixtures[i].Speed);
}
