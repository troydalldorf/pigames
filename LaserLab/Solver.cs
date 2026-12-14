using System.Runtime.CompilerServices;

namespace LaserLab;

/// <summary>What the solver found for a chamber and tray.</summary>
public sealed record SolveReport(int Solutions, int MinParts, int MinSolutions, long Nodes, bool Complete,
    IReadOnlyList<IReadOnlyList<Placement>> Found);

/// <summary>
/// Exhaustive placement search. It follows the light: the first time any beam reaches an undecided cell the
/// search decides that cell for good (leave it empty, or put a tray part there in either orientation), then
/// carries every beam on to the next undecided cell. A useful part is always lit, so every solution is reached,
/// and exactly once (two branches differ at a cell that holds a part in at least one of them). Because a decided
/// cell never changes, light that has arrived somewhere is final: a lit sensor or a wrong band through a
/// target's window prunes the branch at once.
/// </summary>
public sealed class Solver
{
    private const int States = LabLevel.Cells * 4;
    private readonly LabLevel level;
    private readonly Piece[] bench;
    private readonly bool[] decided = new bool[LabLevel.Cells];
    private readonly int[] tray = new int[5];
    private readonly bool[][] visited = { new bool[States], new bool[States], new bool[States] };
    // Pending arrivals at undecided cells: bit (band index * 4 + direction travelled).
    private readonly int[] pending = new int[LabLevel.Cells];
    private readonly int[] received = new int[LabLevel.Cells];
    private readonly List<(int Kind, int Index, int Old)> log = new();
    private readonly List<Placement> placed = new();
    private readonly List<IReadOnlyList<Placement>> found = new();
    private bool conflict;
    private long nodes, nodeLimit;
    private int keep, solutions, minParts = int.MaxValue, minCount;
    private bool aborted;

    private Solver(LabLevel level, Piece[] start, IReadOnlyList<int> trayCounts)
    {
        this.level = level;
        bench = (Piece[])start.Clone();
        for (var i = 0; i < 5; i++) tray[i] = trayCounts[i];
        for (var i = 0; i < LabLevel.Cells; i++) decided[i] = bench[i].Kind != Kind.Empty;
    }

    /// <summary>Enumerates every solution of the chamber with its tray (up to <paramref name="nodeLimit"/> search
    /// nodes), keeping the first <paramref name="keep"/> found.</summary>
    public static SolveReport Solve(LabLevel level, long nodeLimit = 50_000_000, int keep = 64) =>
        Solve(level, level.EmptyBench(), level.Tray, nodeLimit, keep);

    public static SolveReport Solve(LabLevel level, Piece[] start, IReadOnlyList<int> tray, long nodeLimit, int keep)
    {
        var s = new Solver(level, start, tray) { nodeLimit = nodeLimit, keep = keep };
        foreach (var e in level.Emitters)
        {
            var band = BandIndex(s.bench[e].Bands);
            s.Leave(e, s.bench[e].Facing, band);
        }
        if (!s.conflict) s.Search();
        return new(s.solutions, s.solutions == 0 ? 0 : s.minParts, s.minCount, s.nodes, !s.aborted, s.found);
    }

    /// <summary>Can light still come in through a target's window? Walking out from the window past empty cells,
    /// the first thing met must be undecided or an optic that could still send light back along the line.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool WindowOpen(int target)
    {
        var w = bench[target].Facing;
        var c = Cell.At(target).Ahead(w);
        while (c.Inside)
        {
            var i = c.Index;
            if (!decided[i]) return true;
            var p = bench[i];
            switch (p.Kind)
            {
                case Kind.Empty: c = c.Ahead(w); continue;
                case Kind.Mirror or Kind.Splitter or Kind.Filter: return true;
                case Kind.Emitter: return p.Facing == Optics.Opposite(w);
                default: return false;
            }
        }
        return false;
    }

    private static int BandIndex(int bands) => bands == Bands.R ? 0 : bands == Bands.G ? 1 : 2;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Search()
    {
        if (aborted) return;
        if (++nodes > nodeLimit) { aborted = true; return; }
        var cell = -1;
        var frontier = 0;
        for (var i = 0; i < LabLevel.Cells; i++)
        {
            if (pending[i] == 0 || decided[i]) continue;
            if (cell < 0) cell = i;
            frontier |= pending[i];
        }
        // All future light grows out of the frontier: a band a target still lacks must be on it somewhere.
        var available = ((frontier & 0xF) != 0 ? Bands.R : 0) | ((frontier & 0xF0) != 0 ? Bands.G : 0) | ((frontier & 0xF00) != 0 ? Bands.B : 0);
        foreach (var t in level.Targets)
        {
            var missing = bench[t].Bands & ~received[t];
            if (missing == 0) continue;
            if ((missing & ~available) != 0 || !WindowOpen(t)) return;
        }
        if (cell < 0)
        {
            foreach (var t in level.Targets)
                if (received[t] != bench[t].Bands) return;
            solutions++;
            if (placed.Count < minParts) { minParts = placed.Count; minCount = 0; }
            if (placed.Count == minParts) minCount++;
            if (found.Count < keep) found.Add(placed.ToArray());
            else if (placed.Count < found.Max(f => f.Count))
                found[found.FindIndex(f => f.Count == found.Max(g => g.Count))] = placed.ToArray();
            return;
        }
        Try(cell, Piece.Empty, -1);
        for (var part = 0; part < 5; part++)
        {
            if (tray[part] == 0) continue;
            var piece = Piece.Of((Part)part);
            Try(cell, piece, part);
            if (piece.Turnable) Try(cell, piece with { Back = true }, part);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Try(int cell, Piece piece, int part)
    {
        var mark = log.Count;
        decided[cell] = true;
        bench[cell] = piece;
        if (part >= 0) { tray[part]--; placed.Add(new(cell, piece)); }
        var arrivals = pending[cell];
        Set(1, cell, 0);
        for (var bit = 0; bit < 12 && !conflict; bit++)
            if ((arrivals & (1 << bit)) != 0) Arrive(cell, (Direction)(bit & 3), bit >> 2);
        if (!conflict) Search();
        conflict = false;
        Undo(mark);
        if (part >= 0) { tray[part]++; placed.RemoveAt(placed.Count - 1); }
        bench[cell] = Piece.Empty;
        decided[cell] = false;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Set(int kind, int index, int value)
    {
        switch (kind)
        {
            case 1: log.Add((1, index, pending[index])); pending[index] = value; break;
            case 2: log.Add((2, index, received[index])); received[index] = value; break;
            default: log.Add((kind, index, 0)); visited[kind - 3][index] = true; break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Undo(int mark)
    {
        for (var i = log.Count - 1; i >= mark; i--)
        {
            var (kind, index, old) = log[i];
            if (kind == 1) pending[index] = old;
            else if (kind == 2) received[index] = old;
            else visited[kind - 3][index] = false;
        }
        log.RemoveRange(mark, log.Count - mark);
    }

    /// <summary>A beam of band <paramref name="b"/> leaves <paramref name="cell"/> travelling <paramref name="d"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Leave(int cell, Direction d, int b)
    {
        while (!conflict)
        {
            var key = cell * 4 + (int)d;
            if (visited[b][key]) return;
            Set(3 + b, key, 0);
            var next = Cell.At(cell).Ahead(d);
            if (!next.Inside) return;
            cell = next.Index;
            if (!decided[cell])
            {
                Set(1, cell, pending[cell] | 1 << (b * 4 + (int)d));
                return;
            }
            var p = bench[cell];
            if (p.Kind == Kind.Empty) continue;
            Arrive(cell, d, b);
            return;
        }
    }

    /// <summary>A beam arrives in a decided, non-empty (or freshly decided) cell.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Arrive(int cell, Direction d, int b)
    {
        var p = bench[cell];
        var band = 1 << b;
        switch (p.Kind)
        {
            case Kind.Empty: Leave(cell, d, b); break;
            case Kind.Target:
                if (!Optics.ThroughWindow(d, p.Facing)) break;
                if ((p.Bands & band) == 0) { conflict = true; break; }
                if ((received[cell] & band) == 0) Set(2, cell, received[cell] | band);
                break;
            case Kind.Sensor: conflict = true; break;
            case Kind.Mirror: Leave(cell, Optics.Reflect(d, p.Back), b); break;
            case Kind.Splitter:
                Leave(cell, d, b);
                Leave(cell, Optics.Reflect(d, p.Back), b);
                break;
            case Kind.Filter:
                if (p.Bands == band) Leave(cell, d, b);
                break;
        }
    }
}
