namespace GearWorks;

public enum Wheel { Empty, Small, Medium, Large }
[Flags] public enum Choices { Fixed = 0, Empty = 1, Small = 2, Medium = 4, Large = 8, All = 15 }
public enum Deck { Front, Rear }
public enum MountKind { Motor, Idler, Output, Compound }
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
        var a = Math.Abs(n); var b = d;
        while (b != 0) (a, b) = (b, a % b);
        N = n / a; D = d / a;
    }
    public float Value => N / (float)D;
    public Ratio Mesh(int driveRadius, int drivenRadius) => new(-N * driveRadius, D * drivenRadius);
    public string Label => N == 0 ? "STOP" : $"{(N > 0 ? "CW" : "CCW")} {Math.Abs(N)}{(D == 1 ? "" : $"/{D}")}X";
}

/// <summary>Coordinates are native pixels. All gear pitch radii are 2, 4, 6 pixels (4, 8, 12 teeth).
/// Compound shafts have fixed wheels in both decks which share one angular speed.</summary>
public sealed record Mount(int X, int Y, MountKind Kind, Wheel Initial, Wheel Solution,
    Choices Choices = Choices.Fixed, Deck Deck = Deck.Front, Wheel Rear = Wheel.Empty,
    Ratio? Target = null, Machine Machine = Machine.Flywheel)
{
    public bool Editable => Choices != Choices.Fixed;
    public Wheel WheelAt(uint state, int i) => Editable ? (Wheel)((state >> (i * 2)) & 3) : Initial;
    public int RadiusAt(uint state, int i, Deck deck) =>
        Kind == MountKind.Compound && deck == Deck.Rear ? (int)Rear * 2 :
        (Kind == MountKind.Compound || Deck == deck) ? (int)WheelAt(state, i) * 2 : 0;
    public bool Allows(Wheel w) => Editable && (((int)Choices & (1 << (int)w)) != 0);
    public Wheel Next(Wheel w)
    {
        for (var i = 1; i <= 4; i++)
        {
            var candidate = (Wheel)(((int)w + i) & 3);
            if (Allows(candidate)) return candidate;
        }
        return w;
    }
}

public sealed class GearLevel
{
    public string Name { get; }
    public string Lesson { get; }
    public IReadOnlyList<Mount> Mounts { get; }
    public uint InitialState { get; }
    public uint SolutionState { get; }
    public int Motor { get; }
    public IReadOnlyList<int> Editable { get; }
    public IReadOnlyList<int> Outputs { get; }
    public GearLevel(string name, string lesson, params Mount[] mounts)
    {
        if (mounts.Length is < 3 or > 16) throw new ArgumentException("3 to 16 mounts required");
        if (mounts.Any(m => m.X < 8 || m.X > 55 || m.Y < 16 || m.Y > 49) ||
            mounts.Select(m => (m.X, m.Y)).Distinct().Count() != mounts.Length)
            throw new ArgumentException("Mounts must be distinct, inside the workbench");
        if (mounts.Count(m => m.Kind == MountKind.Motor) != 1 || !mounts.Any(m => m.Kind == MountKind.Output))
            throw new ArgumentException("Exactly one motor and at least one machine required");
        if (mounts.Any(m => m.Kind == MountKind.Output && (m.Target is null || m.Target.Value.N == 0)) ||
            mounts.Any(m => m.Kind == MountKind.Compound && (m.Editable || m.Initial == Wheel.Empty || m.Rear == Wheel.Empty)))
            throw new ArgumentException("Invalid target or compound shaft");
        Name = name; Lesson = lesson; Mounts = Array.AsReadOnly(mounts.ToArray());
        Motor = Array.FindIndex(mounts, m => m.Kind == MountKind.Motor);
        Editable = Array.AsReadOnly(Enumerable.Range(0, mounts.Length).Where(i => mounts[i].Editable).ToArray());
        Outputs = Array.AsReadOnly(Enumerable.Range(0, mounts.Length).Where(i => mounts[i].Kind == MountKind.Output).ToArray());
        if (Editable.Count is < 1 or > 9) throw new ArgumentException("Between one and nine adjustable mounts");
        for (int i = 0; i < mounts.Length; i++)
        {
            var m = mounts[i];
            if (m.Editable && (!m.Allows(m.Initial) || !m.Allows(m.Solution))) throw new ArgumentException("Invalid starting or solution wheel");
            if (!m.Editable && m.Initial != m.Solution) throw new ArgumentException("Fixed wheel differs");
            InitialState = WithWheel(InitialState, i, m.Initial);
            SolutionState = WithWheel(SolutionState, i, m.Solution);
        }
    }

    public static uint WithWheel(uint state, int i, Wheel w) => (state & ~(3u << (i * 2))) | ((uint)w << (i * 2));
    public Wheel WheelAt(uint state, int i) => Mounts[i].WheelAt(state, i);

    /// <summary>Directional selection prefers a nearby socket in the requested direction; if none
    /// is ahead, wrap to the far side. The simulator checks every mount is reachable.</summary>
    public int Neighbor(int from, int dx, int dy)
    {
        var a = Mounts[from];
        int best = -1; double score = double.MaxValue;
        for (int i = 0; i < Mounts.Count; i++)
        {
            if (i == from) continue;
            var b = Mounts[i]; int x = b.X - a.X, y = b.Y - a.Y;
            int forward = x * dx + y * dy, side = Math.Abs(x * dy - y * dx);
            if (forward <= 0) continue;
            double cost = forward + side * 2.4 + side * side / (double)forward;
            if (cost < score) { score = cost; best = i; }
        }
        if (best >= 0) return best;
        for (int i = 0; i < Mounts.Count; i++)
        {
            if (i == from) continue;
            var b = Mounts[i]; int x = b.X - a.X, y = b.Y - a.Y;
            int forward = x * dx + y * dy, side = Math.Abs(x * dy - y * dx);
            double cost = forward + side * 2.4;
            if (cost < score) { score = cost; best = i; }
        }
        return best >= 0 ? best : from;
    }
}

public readonly record struct MeshContact(int A, int B, Deck Deck, int RadiusA, int RadiusB);
public readonly record struct JamContact(int A, int B, Deck Deck, bool LockedLoop);

public sealed record TransmissionResult(IReadOnlyList<Ratio?> Speeds, IReadOnlyList<MeshContact> Meshes,
    IReadOnlyList<JamContact> Jams, IReadOnlySet<int> RunningOutputs, bool Solved);

/// <summary>Deterministic transmission constraints. Non-touching gears don't transmit power.
/// Overlapping pitch circles jam; a driven contradictory cycle locks the transmission. Compound
/// gears are modeled as one axle with a different pitch radius in each deck. No floating-point
/// speed comparisons, no dependence on animation speed.</summary>
public static class Transmission
{
    private static readonly Deck[] Decks = { Deck.Front, Deck.Rear };
    public static TransmissionResult Trace(GearLevel l, uint state)
    {
        var n = l.Mounts.Count;
        var meshes = new List<MeshContact>();
        var jams = new List<JamContact>();
        var speeds = new Ratio?[n];
        for (int a = 0; a < n; a++)
        for (int b = a + 1; b < n; b++)
        foreach (Deck deck in Decks)
        {
            var m = l.Mounts[a]; var o = l.Mounts[b];
            int ra = m.RadiusAt(state, a, deck), rb = o.RadiusAt(state, b, deck);
            if (ra == 0 || rb == 0) continue;
            int d2 = (m.X - o.X) * (m.X - o.X) + (m.Y - o.Y) * (m.Y - o.Y);
            int contact = (ra + rb) * (ra + rb);
            if (d2 == contact) meshes.Add(new(a, b, deck, ra, rb));
            else if (d2 < contact) jams.Add(new(a, b, deck, false));
        }

        var q = new Queue<int>();
        speeds[l.Motor] = new Ratio(1);
        q.Enqueue(l.Motor);
        while (q.TryDequeue(out int a))
        {
            foreach (var mesh in meshes)
            {
                if (mesh.A != a && mesh.B != a) continue;
                bool f = mesh.A == a;
                int b = f ? mesh.B : mesh.A;
                var implied = speeds[a]!.Value.Mesh(f ? mesh.RadiusA : mesh.RadiusB, f ? mesh.RadiusB : mesh.RadiusA);
                if (speeds[b] is null) { speeds[b] = implied; q.Enqueue(b); }
                else if (speeds[b] != implied && !jams.Any(j => j.A == mesh.A && j.B == mesh.B && j.Deck == mesh.Deck))
                    jams.Add(new(mesh.A, mesh.B, mesh.Deck, true));
            }
        }

        var running = new HashSet<int>();
        if (jams.Count == 0)
            foreach (int i in l.Outputs)
                if (speeds[i] is Ratio r && r == l.Mounts[i].Target) running.Add(i);
        return new(Array.AsReadOnly(speeds), meshes.AsReadOnly(), jams.AsReadOnly(), running,
            jams.Count == 0 && running.Count == l.Outputs.Count);
    }

    /// <summary>Find a nearest successful arrangement by number of edited mounts, pruning occupied
    /// wheel overlaps before tracing. Seed with the authored proven solution to bound the search.
    /// Nine editable mounts max, and no search is performed during drawing.</summary>
    public static uint? NearestSolution(GearLevel l, uint state)
    {
        uint? best = null;
        int bestCost = l.Editable.Count + 1;
        if (Trace(l, state).Solved) return state;
        if (Trace(l, l.SolutionState).Solved)
        {
            best = l.SolutionState; bestCost = l.Editable.Count(i => l.WheelAt(state, i) != l.WheelAt(best.Value, i));
        }
        bool[] assigned = new bool[l.Mounts.Count];
        for (int i = 0; i < assigned.Length; i++) assigned[i] = !l.Mounts[i].Editable;
        bool Conflicts(uint s, int index)
        {
            var a = l.Mounts[index];
            for (int i = 0; i < l.Mounts.Count; i++)
            {
                if (i == index || !assigned[i]) continue;
                var b = l.Mounts[i];
                int d2 = (a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y);
                foreach (Deck deck in Decks)
                {
                    int r1 = a.RadiusAt(s, index, deck), r2 = b.RadiusAt(s, i, deck);
                    if (r1 > 0 && r2 > 0 && d2 < (r1 + r2) * (r1 + r2)) return true;
                }
            }
            return false;
        }
        void Search(int at, uint s, int cost)
        {
            if (cost >= bestCost) return;
            if (at == l.Editable.Count)
            {
                if (Trace(l, s).Solved) { best = s; bestCost = cost; }
                return;
            }
            int i = l.Editable[at]; var current = l.WheelAt(state, i);
            var options = new[] { current, Wheel.Empty, Wheel.Small, Wheel.Medium, Wheel.Large }.Distinct();
            foreach (var w in options)
            {
                if (!l.Mounts[i].Allows(w)) continue;
                uint next = GearLevel.WithWheel(s, i, w);
                if (Conflicts(next, i)) continue;
                assigned[i] = true; Search(at + 1, next, cost + (w == current ? 0 : 1)); assigned[i] = false;
            }
        }
        Search(0, state, 0);
        return best;
    }
}
