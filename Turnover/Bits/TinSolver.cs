namespace Turnover.Bits;

/// <summary>A route through a room. Turns is -1 if there isn't one (or the search ran out of room).</summary>
public sealed record Route(int Turns, TinAction[] Actions, int States)
{
    public bool Found => Turns >= 0;
}

/// <summary>
/// Finds the route with the fewest turns, and among those the fewest moves. The room ends the moment the last
/// sweet is gone, so with the cherry wanted it has to be taken on the way.
/// </summary>
public static class TinSolver
{
    private static readonly TinAction[] All = Enum.GetValues<TinAction>();
    private static readonly TinAction[] Spins = { TinAction.Cw, TinAction.Ccw };

    public static TinState Start(string[] rows)
    {
        var s = TinState.Parse(rows);
        TinRules.Settle(s);
        return s;
    }

    /// <param name="cherry">The route must take the gold cherry too.</param>
    /// <param name="spinsOnly">Only turns, no walking: for weeding out rooms that fall to button mashing.</param>
    public static Route Solve(TinState start, bool cherry, int cap = 400_000, bool spinsOnly = false)
    {
        var nodes = new List<(TinState S, int Parent, TinAction By)> { (start, -1, default) };
        var best = new Dictionary<ulong, int> { [start.Key()] = start.Turns };
        var layer = new List<int> { 0 };
        while (layer.Count > 0)
        {
            var next = new List<int>();
            for (var i = 0; i < layer.Count; i++)
            {
                var s = nodes[layer[i]].S;
                if (best[s.Key()] < s.Turns) continue;
                if (s.Cleared)
                {
                    if (!cherry || s.Cherry) return new Route(s.Turns - start.Turns, Path(nodes, layer[i]), best.Count);
                    continue;
                }
                foreach (var a in spinsOnly ? Spins : All)
                {
                    var n = TinRules.Apply(s, a);
                    if (n == null || n.Dead != Death.None) continue;
                    var k = n.Key();
                    if (best.TryGetValue(k, out var b) && b <= n.Turns) continue;
                    best[k] = n.Turns;
                    if (best.Count > cap) return new Route(-1, Array.Empty<TinAction>(), best.Count);
                    nodes.Add((n, layer[i], a));
                    (n.Turns > s.Turns ? next : layer).Add(nodes.Count - 1);
                }
            }
            layer = next;
        }
        return new Route(-1, Array.Empty<TinAction>(), best.Count);
    }

    private static TinAction[] Path(List<(TinState S, int Parent, TinAction By)> nodes, int at)
    {
        var path = new List<TinAction>();
        for (; nodes[at].Parent >= 0; at = nodes[at].Parent) path.Add(nodes[at].By);
        path.Reverse();
        return path.ToArray();
    }
}
