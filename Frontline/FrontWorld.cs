namespace Frontline;

/// <summary>One soldier on the march: a dot following a path of points.</summary>
public sealed class Unit
{
    public int Owner;
    public int Target;
    public (float X, float Y)[] Path = Array.Empty<(float, float)>();
    public int Leg;                 // heading for Path[Leg]
    public float X, Y;
    public float Offset;            // a little to one side of the path, so a column looks like a column
    public bool Dead;
}

/// <summary>What happened to one arriving soldier, for the game to show.</summary>
public enum Arrival { Reinforced, Traded, Blocked, Captured }

/// <summary>
/// The rules of Frontline, with no drawing: who owns each territory, how many troops it holds,
/// troops growing, columns marching between territories, fights where they arrive and where two
/// columns meet, and who has won. Players are 1 and 2; 0 is neutral.
/// </summary>
public sealed class FrontWorld
{
    public const int MaxTroops = 99;
    public const float MarchSpeed = 0.55f;
    public const int StartCapital = 20;      // pixels a step
    public const int LeaveEvery = 2;           // a column leaves one soldier every this many steps

    private readonly Random random;
    private readonly int[] owner = new int[FrontMap.Count];
    private readonly int[] troops = new int[FrontMap.Count];
    private readonly int[] growth = new int[FrontMap.Count];
    private readonly List<Column> columns = new();

    public FrontMap Map { get; }
    public List<Unit> Units { get; } = new();
    public int GrowEvery { get; set; } = 30;      // steps per troop; capitals twice as fast
    public int CapitalFallenBy { get; private set; }

    private sealed class Column
    {
        public int Owner, From, Target, Left, Next;
        public (float X, float Y)[] Path = Array.Empty<(float, float)>();
        public int Count;
    }

    public FrontWorld(FrontMap map, Random random)
    {
        Map = map;
        this.random = random;
        for (var k = 0; k < FrontMap.Count; k++)
        {
            if (k >= FrontMap.Half) continue;
            var garrison = 2 + random.Next(7);   // neutrals hold 2..8, the same in each mirrored pair
            troops[k] = troops[FrontMap.Mirror(k)] = garrison;
        }
        owner[map.Capital1] = 1;
        owner[map.Capital2] = 2;
        troops[map.Capital1] = troops[map.Capital2] = StartCapital;
    }

    public int Owner(int t) => owner[t];
    public int Troops(int t) => troops[t];
    public bool IsCapital(int t) => t == Map.Capital1 || t == Map.Capital2;
    public int CapitalOf(int player) => player == 1 ? Map.Capital1 : Map.Capital2;
    public int Land(int player) => owner.Count(o => o == player);
    public int Marching(int player) => Units.Count(u => u.Owner == player && !u.Dead) + columns.Where(c => c.Owner == player).Sum(c => c.Left);
    public int Strength(int player) => Enumerable.Range(0, FrontMap.Count).Where(t => owner[t] == player).Sum(t => troops[t]) + Marching(player);
    public static int Rival(int player) => 3 - player;

    /// <summary>For tests and tools.</summary>
    public void Set(int t, int player, int count)
    {
        owner[t] = player;
        troops[t] = count;
    }

    /// <summary>
    /// The territories a column from <paramref name="from"/> passes through to reach <paramref name="to"/>:
    /// through the sender's own land only, ending at the target. Null if it can't get there.
    /// </summary>
    public List<int>? Route(int from, int to)
    {
        var player = owner[from];
        if (player == 0 || from == to) return null;
        var prev = new int[FrontMap.Count];
        Array.Fill(prev, -2);
        prev[from] = -1;
        var queue = new Queue<int>();
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            var a = queue.Dequeue();
            foreach (var b in Map.Neighbours(a))
            {
                if (prev[b] != -2) continue;
                prev[b] = a;
                if (b == to)
                {
                    var route = new List<int>();
                    for (var t = to; t != -1; t = prev[t]) route.Add(t);
                    route.Reverse();
                    return route;
                }
                if (owner[b] == player) queue.Enqueue(b);
            }
        }
        return null;
    }

    public bool CanSend(int from, int to) => troops[from] >= 2 && Route(from, to) != null;

    /// <summary>
    /// Sends troops from <paramref name="from"/> toward <paramref name="to"/>: half, or all but one.
    /// Returns how many set off (0 if it can't).
    /// </summary>
    public int Send(int from, int to, bool all)
    {
        var route = Route(from, to);
        if (route == null || troops[from] < 2) return 0;
        var count = all ? troops[from] - 1 : troops[from] / 2;
        if (count <= 0) return 0;
        troops[from] -= count;
        columns.Add(new Column { Owner = owner[from], From = from, Target = to, Left = count, Count = count, Path = PathPoints(route, owner[to] == owner[from]) });
        return count;
    }

    // Heart to gate to heart through each border; an attack stops at the target's border.
    private (float X, float Y)[] PathPoints(List<int> route, bool friendly)
    {
        var points = new List<(float, float)> { Map.Heart(route[0]) };
        for (var i = 1; i < route.Count; i++)
        {
            var (gx, gy) = Map.Gate(route[i - 1], route[i]);
            points.Add((gx, gy));
            if (i < route.Count - 1 || friendly) points.Add(Map.Heart(route[i]));
        }
        return points.ToArray();
    }

    /// <summary>The events of one step, for effects.</summary>
    public sealed record StepEvents(List<(Unit Unit, Arrival What)> Arrivals, List<(float X, float Y, int A, int B)> Clashes, List<int> Grew);

    public StepEvents Step(int step)
    {
        var events = new StepEvents(new(), new(), new());

        // Growth.
        for (var t = 0; t < FrontMap.Count; t++)
        {
            if (owner[t] == 0) continue;
            growth[t] += IsCapital(t) ? 2 : 1;
            if (growth[t] < GrowEvery) continue;
            growth[t] -= GrowEvery;
            if (troops[t] < MaxTroops) { troops[t]++; events.Grew.Add(t); }
        }

        // Columns leave a soldier at a time, as long as the sender still holds the start.
        for (var i = columns.Count - 1; i >= 0; i--)
        {
            var c = columns[i];
            if (step < c.Next) continue;
            c.Next = step + LeaveEvery;
            var (x, y) = c.Path[0];
            var lane = (c.Count - c.Left) % 3 - 1;
            Units.Add(new Unit { Owner = c.Owner, Target = c.Target, Path = c.Path, Leg = 1, X = x, Y = y, Offset = lane });
            if (--c.Left <= 0) columns.RemoveAt(i);
        }

        // March.
        foreach (var u in Units)
        {
            if (u.Dead) continue;
            var step1 = MarchSpeed;
            while (step1 > 0 && u.Leg < u.Path.Length)
            {
                var (tx, ty) = u.Path[u.Leg];
                var dx = tx - u.X;
                var dy = ty - u.Y;
                var d = MathF.Sqrt(dx * dx + dy * dy);
                if (d <= step1)
                {
                    u.X = tx;
                    u.Y = ty;
                    step1 -= d;
                    u.Leg++;
                }
                else
                {
                    u.X += dx / d * step1;
                    u.Y += dy / d * step1;
                    step1 = 0;
                }
            }
            if (u.Leg >= u.Path.Length) events.Arrivals.Add((u, Arrive(u)));
        }

        // Two columns of different sides meeting: soldiers fight one for one.
        var live = Units.Where(u => !u.Dead).ToList();
        for (var i = 0; i < live.Count; i++)
        {
            var a = live[i];
            if (a.Dead) continue;
            for (var j = i + 1; j < live.Count; j++)
            {
                var b = live[j];
                if (b.Dead || b.Owner == a.Owner) continue;
                var dx = a.X - b.X;
                var dy = a.Y - b.Y;
                if (dx * dx + dy * dy > 2.25f) continue;
                a.Dead = b.Dead = true;
                events.Clashes.Add(((a.X + b.X) / 2, (a.Y + b.Y) / 2, a.Owner, b.Owner));
                break;
            }
        }
        Units.RemoveAll(u => u.Dead);
        return events;
    }

    // A soldier reaching its target: adds to its own side, or fights. A capital's defenders turn
    // away one attacker in three for free.
    private Arrival Arrive(Unit u)
    {
        u.Dead = true;
        var t = u.Target;
        if (owner[t] == u.Owner)
        {
            if (troops[t] < MaxTroops) troops[t]++;
            return Arrival.Reinforced;
        }
        if (troops[t] > 0)
        {
            if (IsCapital(t) && random.Next(3) == 0) return Arrival.Blocked;
            troops[t]--;
            return Arrival.Traded;
        }
        var was = owner[t];
        owner[t] = u.Owner;
        troops[t] = 1;
        growth[t] = 0;
        if (IsCapital(t) && was != 0 && CapitalOf(was) == t) CapitalFallenBy = u.Owner;
        return Arrival.Captured;
    }

    /// <summary>The winner on the clock: more land, then more troops; 0 for a draw.</summary>
    public int Leader()
    {
        int l1 = Land(1), l2 = Land(2);
        if (l1 != l2) return l1 > l2 ? 1 : 2;
        int s1 = Strength(1), s2 = Strength(2);
        return s1 == s2 ? 0 : s1 > s2 ? 1 : 2;
    }

    /// <summary>Soldiers already marching on <paramref name="t"/> by <paramref name="player"/>.</summary>
    public int Incoming(int t, int player) =>
        Units.Count(u => !u.Dead && u.Target == t && u.Owner == player) + columns.Where(c => c.Target == t && c.Owner == player).Sum(c => c.Left);
}
