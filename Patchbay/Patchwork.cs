namespace Patchbay;

public enum StepResult
{
    Blocked,  // Nothing changed.
    Moved,    // The wire grew by a cell.
    Backed,   // The wire went back over itself and was shortened.
    Cut,      // The wire grew through another wire's unfinished end and cut it there.
    Closed,   // The wire reached its other jack.
}

/// <summary>
/// The wires laid on a <see cref="PatchBoard"/> and the rules for laying them.
///
/// A wire is drawn from either of its jacks (or picked up anywhere along it, which shortens it to
/// there). It grows one neighbouring cell at a time. It can't enter a dead cell or another wire's
/// jack. Going back over itself shortens it. Running into another wire cuts that wire where it
/// was entered. Once it reaches its other jack it's closed and only backs up. The board is solved
/// when every wire is closed and every live cell carries one.
///
/// With <see cref="LockClosed"/> (Claim), a closed wire belongs to whoever closed it and can't be
/// cut, picked up or pulled.
/// </summary>
public sealed class Patchwork
{
    private readonly List<int>[] paths;
    private readonly int[] onCell;   // Wire on each cell, jacks included; -1 when empty.
    private readonly int[] owner;

    public Patchwork(PatchBoard board, bool lockClosed = false)
    {
        Board = board;
        LockClosed = lockClosed;
        paths = board.Wires.Select(_ => new List<int>()).ToArray();
        owner = new int[board.Wires.Count];
        onCell = new int[board.Cells];
        Rebuild();
    }

    public PatchBoard Board { get; }
    public bool LockClosed { get; }

    public IReadOnlyList<int> Path(int wire) => paths[wire];
    public int WireOn(int cell) => onCell[cell];
    /// <summary>Claim: who closed the wire (1 or 2), or 0.</summary>
    public int Owner(int wire) => owner[wire];

    public bool Closed(int wire)
    {
        var p = paths[wire];
        return p.Count > 1 && p[^1] == Board.Wires[wire].Other(p[0]);
    }

    public int ClosedCount => Enumerable.Range(0, paths.Length).Count(Closed);
    public bool AllClosed => ClosedCount == paths.Length;
    /// <summary>Live cells carrying a wire or a jack.</summary>
    public int Filled { get; private set; }
    public bool Solved => AllClosed && Filled == Board.LiveCells;
    /// <summary>Claim: cells in the wires each player closed.</summary>
    public int Claimed(int player) => Enumerable.Range(0, paths.Length).Where(w => owner[w] == player).Sum(w => paths[w].Count);

    private bool Locked(int wire) => LockClosed && Closed(wire);

    /// <summary>
    /// Picks up a wire at <paramref name="cell"/>: on a jack it starts afresh from there, on a
    /// wire it's cut back to that cell. Returns the wire, or -1 if there's nothing to pick up.
    /// </summary>
    public int Begin(int cell)
    {
        var jack = Board.JackAt(cell);
        if (jack >= 0)
        {
            if (Locked(jack)) return -1;
            // Picking up the end you were drawing towards keeps the wire, so it can be backed up.
            var p = paths[jack];
            if (p.Count > 0 && p[^1] == cell) return jack;
            p.Clear();
            p.Add(cell);
            Rebuild();
            return jack;
        }
        var wire = onCell[cell];
        if (wire < 0 || Locked(wire)) return -1;
        var path = paths[wire];
        path.RemoveRange(path.IndexOf(cell) + 1, path.Count - path.IndexOf(cell) - 1);
        Rebuild();
        return wire;
    }

    /// <summary>The wire's drawing end: where it grows from next.</summary>
    public int Head(int wire) => paths[wire].Count == 0 ? -1 : paths[wire][^1];

    /// <summary>Grows <paramref name="wire"/> from its head into <paramref name="cell"/>.</summary>
    public StepResult Extend(int wire, int cell, out int cutWire)
    {
        cutWire = -1;
        var p = paths[wire];
        if (p.Count == 0 || !Board.Adjacent(p[^1], cell) || Board.Dead[cell]) return StepResult.Blocked;
        var i = p.IndexOf(cell);
        if (i >= 0)
        {
            p.RemoveRange(i + 1, p.Count - i - 1);
            Rebuild();
            return StepResult.Backed;
        }
        if (Closed(wire)) return StepResult.Blocked;
        var jack = Board.JackAt(cell);
        if (jack >= 0 && jack != wire) return StepResult.Blocked;
        if (jack == wire)
        {
            if (cell == p[0]) return StepResult.Blocked;
            p.Add(cell);
            Rebuild();
            return StepResult.Closed;
        }
        var other = onCell[cell];
        if (other >= 0 && other != wire)
        {
            if (Locked(other)) return StepResult.Blocked;
            var q = paths[other];
            q.RemoveRange(q.IndexOf(cell), q.Count - q.IndexOf(cell));
            if (q.Count == 1) q.Clear();
            owner[other] = 0;
            cutWire = other;
        }
        p.Add(cell);
        Rebuild();
        return cutWire >= 0 ? StepResult.Cut : StepResult.Moved;
    }

    /// <summary>Pulls a wire out completely. False if it's locked or already empty.</summary>
    public bool Pull(int wire)
    {
        if (Locked(wire) || paths[wire].Count == 0) return false;
        paths[wire].Clear();
        owner[wire] = 0;
        Rebuild();
        return true;
    }

    public void PullAll()
    {
        for (var w = 0; w < paths.Length; w++)
        {
            paths[w].Clear();
            owner[w] = 0;
        }
        Rebuild();
    }

    /// <summary>Claim: marks a just-closed wire as <paramref name="player"/>'s.</summary>
    public void Claim(int wire, int player)
    {
        if (Closed(wire)) owner[wire] = player;
    }

    /// <summary>
    /// The first wire that isn't laid along its known route (either way round), or -1 when they all
    /// are. A hint lays this one.
    /// </summary>
    public int FirstOffRoute()
    {
        for (var w = 0; w < paths.Length; w++)
        {
            var route = Board.Wires[w].Route;
            var p = paths[w];
            if (p.Count != route.Length) return w;
            if (!p.SequenceEqual(route) && !p.SequenceEqual(route.Reverse())) return w;
        }
        return -1;
    }

    /// <summary>Lays a wire along its known route, cutting whatever was in the way.</summary>
    public void LayRoute(int wire)
    {
        var route = Board.Wires[wire].Route;
        foreach (var cell in route)
        {
            var other = onCell[cell];
            if (other < 0 || other == wire) continue;
            var q = paths[other];
            var at = q.IndexOf(cell);
            if (at >= 0) q.RemoveRange(at, q.Count - at);
            if (q.Count == 1) q.Clear();
            owner[other] = 0;
        }
        paths[wire].Clear();
        paths[wire].AddRange(route);
        Rebuild();
    }

    /// <summary>
    /// True while <paramref name="wire"/> could still be closed: some route joins its jacks without
    /// crossing a dead cell, another jack or a locked wire. Only locked wires can make this false.
    /// </summary>
    public bool Routable(int wire)
    {
        if (Closed(wire)) return true;
        var w = Board.Wires[wire];
        var seen = new bool[Board.Cells];
        var queue = new Queue<int>();
        queue.Enqueue(w.A);
        seen[w.A] = true;
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            if (c == w.B) return true;
            foreach (var n in Board.Neighbours(c))
            {
                if (seen[n] || Board.Dead[n]) continue;
                var jack = Board.JackAt(n);
                if (jack >= 0 && jack != wire) continue;
                var on = onCell[n];
                if (on >= 0 && on != wire && Locked(on)) continue;
                seen[n] = true;
                queue.Enqueue(n);
            }
        }
        return false;
    }

    private void Rebuild()
    {
        Array.Fill(onCell, -1);
        for (var w = 0; w < paths.Length; w++)
        {
            foreach (var c in paths[w]) onCell[c] = w;
            onCell[Board.Wires[w].A] = w;
            onCell[Board.Wires[w].B] = w;
        }
        var filled = 0;
        for (var c = 0; c < onCell.Length; c++)
            if (onCell[c] >= 0 && !Board.Dead[c]) filled++;
        Filled = filled;
        for (var w = 0; w < paths.Length; w++)
            if (!Closed(w)) owner[w] = 0;
    }
}
