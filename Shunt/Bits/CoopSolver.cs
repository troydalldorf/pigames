namespace Shunt.Bits;

/// <summary>
/// Checks rooms for two robots (with pallets) can be solved. It searches the positions after each push:
/// between pushes each robot can walk anywhere it can reach, so a position is the crates and pallets plus
/// which open area each robot is in. A robot is never counted as blocking the other's walk (in play one of
/// them can always step aside), so this is for checking rooms in tests and tools, not an exact solver.
/// </summary>
public static class CoopSolver
{
    public sealed class Result
    {
        public SolveStatus Status = SolveStatus.GaveUp;
        public int Pushes;
        public int PairedPushes;
        public int States;
    }

    private sealed record Entry(YardState State, int Pushes, int Paired);

    public static Result Solve(Yard y, YardState start, int stateLimit = 2_000_000)
    {
        var result = new Result();
        var seen = new HashSet<string>();
        var queue = new Queue<Entry>();
        var first = start.Clone();
        seen.Add(Key(y, first));
        queue.Enqueue(new Entry(first, 0, 0));
        while (queue.Count > 0)
        {
            var (s, pushes, paired) = queue.Dequeue();
            if (Rules.Solved(y, s))
            {
                result.Status = SolveStatus.Solved;
                result.Pushes = pushes;
                result.PairedPushes = paired;
                result.States = seen.Count;
                return result;
            }
            if (seen.Count > stateLimit)
            {
                result.States = seen.Count;
                return result;
            }
            var regions = s.Bots.Select((_, b) => Region(y, s, b)).ToArray();
            for (var b = 0; b < s.Bots.Length; b++)
            {
                foreach (var stand in regions[b])
                {
                    if (s.BotAt(stand) >= 0 && s.BotAt(stand) != b) continue;
                    for (var d = 0; d < 4; d++)
                    {
                        var t = y.Step(stand, d);
                        if (t < 0 || (s.CrateAt(t) < 0 && s.PalletAt(t) < 0)) continue;
                        var n = s.Clone();
                        n.Bots[b] = stand;
                        var m = Rules.Apply(y, n, b, d);
                        if (m.Kind is not (MoveKind.Push or MoveKind.PalletPush)) continue;
                        if (Hopeless(y, n)) continue;
                        if (seen.Add(Key(y, n))) queue.Enqueue(new Entry(n, pushes + 1, paired));
                    }
                }
            }
            if (s.Bots.Length < 2) continue;
            // Broadside pallet pushes: one robot behind each half.
            foreach (var p in s.Pallets)
            for (var d = 0; d < 4; d++)
            {
                if (y.Step(p.A, d) == p.B || y.Step(p.B, d) == p.A) continue;
                int sa = y.Step(p.A, (d + 2) % 4), sb = y.Step(p.B, (d + 2) % 4);
                if (sa < 0 || sb < 0) continue;
                foreach (var (x0, x1) in new[] { (sa, sb), (sb, sa) })
                {
                    if (!regions[0].Contains(x0) || !regions[1].Contains(x1)) continue;
                    var n = s.Clone();
                    n.Bots[0] = x0;
                    n.Bots[1] = x1;
                    var m = Rules.ApplyPair(y, n, d);
                    if (m.Kind != MoveKind.PalletPush) continue;
                    if (seen.Add(Key(y, n))) queue.Enqueue(new Entry(n, pushes + 1, paired + 1));
                    break;
                }
            }
        }
        result.Status = SolveStatus.Unsolvable;
        result.States = seen.Count;
        return result;
    }

    /// <summary>A plain crate cornered off a socket, when there are no spare crates to lose.</summary>
    private static bool Hopeless(Yard y, YardState s)
    {
        var plain = s.Crates.Count(c => c.Kind == CrateKind.Plain);
        var needed = y.PlainSockets - s.Pallets.Count * 2;
        var stuck = s.Crates.Count(c => c.Kind == CrateKind.Plain && Rules.Cornered(y, c));
        return plain - stuck < needed;
    }

    private static string Key(Yard y, YardState s)
    {
        var regions = s.Bots.Select((_, b) => Region(y, s, b).Min()).OrderBy(r => r);
        var crates = s.Crates.Select(c => c.Cell * 4 + (int)c.Kind).OrderBy(c => c);
        var pallets = s.Pallets.Select(p => p.A * 2 + (p.Horizontal ? 0 : 1)).OrderBy(p => p);
        return $"{string.Join(',', regions)}|{string.Join(',', crates)}|{string.Join(',', pallets)}|{s.Filled}";
    }

    /// <summary>Cells robot <paramref name="b"/> can walk to (the other robot ignored).</summary>
    private static HashSet<int> Region(Yard y, YardState s, int b)
    {
        var seen = new HashSet<int> { s.Bots[b] };
        var stack = new Stack<int>();
        stack.Push(s.Bots[b]);
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            for (var d = 0; d < 4; d++)
            {
                var n = y.Step(c, d);
                if (n < 0 || seen.Contains(n) || y.Solid(n) || s.PitOpen(y, n) || s.CrateAt(n) >= 0 || s.PalletAt(n) >= 0) continue;
                seen.Add(n);
                stack.Push(n);
            }
        }
        return seen;
    }
}
