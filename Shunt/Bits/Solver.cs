namespace Shunt.Bits;

public enum SolveStatus { Solved, Unsolvable, GaveUp }

public sealed class Solution
{
    public SolveStatus Status;
    /// <summary>Every move, as directions (0 up, 1 right, 2 down, 3 left).</summary>
    public int[] Moves = Array.Empty<int>();
    public int Pushes;
    public int Nodes;
    public int MoveCount => Moves.Length;
}

/// <summary>
/// Solves one-robot rooms of plain crates (with ice and pits) in the fewest moves. It searches the
/// positions after each push, keeping the robot's exact cell; each push costs the walk to it plus one, so
/// a cheapest-first search gives the fewest moves overall. Crates stranded on cells from which no socket
/// or pit can be reached are cut early. Gives up after <c>nodeLimit</c> positions.
/// </summary>
public static class Solver
{
    public static bool CanSolve(Yard y, YardState s) =>
        s.Bots.Length == 1 && s.Pallets.Count == 0 && s.Crates.All(c => c.Kind == CrateKind.Plain) && y.Cells <= Yard.MaxCells;

    private readonly record struct Key(UInt128 Crates, uint Filled, int Player);

    private struct Node
    {
        public UInt128 Crates;
        public uint Filled;
        public int Player, G, Parent, PushCell, PushDir, Pushes;
    }

    public static Solution Solve(Yard y, YardState s, int nodeLimit = 200_000, CancellationToken cancel = default)
    {
        var result = new Solution { Status = SolveStatus.GaveUp };
        if (!CanSolve(y, s)) return result;
        var n = y.Cells;
        UInt128 crates = 0;
        foreach (var c in s.Crates) crates |= (UInt128)1 << c.Cell;
        UInt128 goal = 0;
        for (var i = 0; i < n; i++)
            if (y.Sockets[i] == Socket.Plain) goal |= (UInt128)1 << i;
        var dead = DeadCells(y);
        var spare = s.Crates.Count - y.PlainSockets;

        var nodes = new List<Node> { new() { Crates = crates, Filled = s.Filled, Player = s.Bots[0], Parent = -1, PushCell = -1 } };
        var best = new Dictionary<Key, int> { [new Key(crates, s.Filled, s.Bots[0])] = 0 };
        var open = new PriorityQueue<int, int>();
        open.Enqueue(0, 0);
        var dist = new int[n];
        var queue = new int[n];

        while (open.TryDequeue(out var at, out var g))
        {
            if (cancel.IsCancellationRequested) return result;
            var node = nodes[at];
            if (node.G != g) continue;
            if ((node.Crates & goal) == goal)
            {
                result.Status = SolveStatus.Solved;
                result.Moves = Rebuild(y, nodes, at, dist, queue);
                result.Pushes = node.Pushes;
                result.Nodes = nodes.Count;
                return result;
            }
            if (nodes.Count > nodeLimit)
            {
                result.Nodes = nodes.Count;
                return result;
            }
            Reach(y, node.Crates, node.Filled, node.Player, dist, queue);
            for (var c = 0; c < n; c++)
            {
                if ((node.Crates >> c & 1) == 0) continue;
                for (var d = 0; d < 4; d++)
                {
                    var behind = y.Step(c, (d + 2) % 4);
                    if (behind < 0 || dist[behind] < 0) continue;
                    var target = y.Step(c, d);
                    if (y.Solid(target) || (node.Crates >> target & 1) != 0) continue;
                    var rest = node.Crates & ~((UInt128)1 << c);
                    var filled = node.Filled;
                    var cur = target;
                    var gone = false;
                    while (true)
                    {
                        var pit = y.PitIndex[cur];
                        if (pit >= 0 && (filled >> pit & 1) == 0)
                        {
                            filled |= 1u << pit;
                            gone = true;
                            break;
                        }
                        if (y.Tiles[cur] != Tile.Ice) break;
                        var next = y.Step(cur, d);
                        if (y.Solid(next) || (rest >> next & 1) != 0) break;
                        cur = next;
                    }
                    var after = gone ? rest : rest | (UInt128)1 << cur;
                    if (dead != null && !gone && dead[cur] && DeadCount(after, dead, n) > spare) continue;
                    var ng = g + dist[behind] + 1;
                    var key = new Key(after, filled, c);
                    if (best.TryGetValue(key, out var old) && old <= ng) continue;
                    best[key] = ng;
                    nodes.Add(new Node { Crates = after, Filled = filled, Player = c, G = ng, Parent = at, PushCell = c, PushDir = d, Pushes = node.Pushes + 1 });
                    open.Enqueue(nodes.Count - 1, ng);
                }
            }
        }
        result.Status = SolveStatus.Unsolvable;
        result.Nodes = nodes.Count;
        return result;
    }

    private static int DeadCount(UInt128 crates, bool[] dead, int n)
    {
        var k = 0;
        for (var i = 0; i < n; i++)
            if (dead[i] && (crates >> i & 1) != 0) k++;
        return k;
    }

    /// <summary>Walking distances from the robot; -1 where it can't go.</summary>
    private static void Reach(Yard y, UInt128 crates, uint filled, int from, int[] dist, int[] queue)
    {
        Array.Fill(dist, -1);
        int head = 0, tail = 0;
        dist[from] = 0;
        queue[tail++] = from;
        while (head < tail)
        {
            var c = queue[head++];
            for (var d = 0; d < 4; d++)
            {
                var m = y.Step(c, d);
                if (m < 0 || dist[m] >= 0 || y.Solid(m) || (crates >> m & 1) != 0) continue;
                var pit = y.PitIndex[m];
                if (pit >= 0 && (filled >> pit & 1) == 0) continue;
                dist[m] = dist[c] + 1;
                queue[tail++] = m;
            }
        }
    }

    private static int[] Rebuild(Yard y, List<Node> nodes, int at, int[] dist, int[] queue)
    {
        var chain = new List<int>();
        for (var i = at; i >= 0; i = nodes[i].Parent) chain.Add(i);
        chain.Reverse();
        var moves = new List<int>();
        for (var k = 1; k < chain.Count; k++)
        {
            var prev = nodes[chain[k - 1]];
            var cur = nodes[chain[k]];
            var stand = y.Step(cur.PushCell, (cur.PushDir + 2) % 4);
            moves.AddRange(Walk(y, prev.Crates, prev.Filled, prev.Player, stand, dist, queue));
            moves.Add(cur.PushDir);
        }
        return moves.ToArray();
    }

    /// <summary>The shortest walk between two cells, as directions.</summary>
    private static List<int> Walk(Yard y, UInt128 crates, uint filled, int from, int to, int[] dist, int[] queue)
    {
        Reach(y, crates, filled, to, dist, queue); // distances to the target, walked backwards
        var path = new List<int>();
        var c = from;
        while (c != to)
        {
            var moved = false;
            for (var d = 0; d < 4; d++)
            {
                var m = y.Step(c, d);
                if (m >= 0 && dist[m] >= 0 && dist[m] == dist[c] - 1)
                {
                    path.Add(d);
                    c = m;
                    moved = true;
                    break;
                }
            }
            if (!moved) break;
        }
        return path;
    }

    /// <summary>
    /// Cells a crate could never be pushed off towards a socket or a pit (walls and outside excluded).
    /// Null for rooms with ice, where slides make this hard to work out.
    /// </summary>
    public static bool[]? DeadCells(Yard y)
    {
        if (y.HasIce) return null;
        var n = y.Cells;
        var live = new bool[n];
        var stack = new Stack<int>();
        for (var i = 0; i < n; i++)
            if (y.Sockets[i] == Socket.Plain || y.Tiles[i] == Tile.Pit)
            {
                live[i] = true;
                stack.Push(i);
            }
        while (stack.Count > 0)
        {
            var t = stack.Pop();
            for (var d = 0; d < 4; d++)
            {
                // A crate at x = t - d pushed in direction d lands on t; the robot stands at x - d.
                var x = y.Step(t, (d + 2) % 4);
                if (x < 0 || live[x] || y.Solid(x)) continue;
                var stand = y.Step(x, (d + 2) % 4);
                if (y.Solid(stand)) continue;
                live[x] = true;
                stack.Push(x);
            }
        }
        var dead = new bool[n];
        for (var i = 0; i < n; i++) dead[i] = !live[i] && !y.Solid(i) && y.Tiles[i] != Tile.Pit;
        return dead;
    }
}
