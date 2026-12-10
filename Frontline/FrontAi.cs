namespace Frontline;

public enum FrontLevel { Easy, Normal, Hard }

/// <summary>An order the computer gives: send from one territory to another, half or all.</summary>
public sealed record Order(int From, int To, bool All);

/// <summary>
/// The computer general. Every so often it looks over the map and gives at most one order:
///   - take a territory it can win, counting what's already on the way, the defenders' growth while
///     its soldiers march, and a margin; cheap neutrals early, the enemy capital whenever it can;
///   - otherwise move troops from safe land behind the lines to a border under threat.
/// Easy thinks slowly, sends half and sometimes misjudges; Hard thinks fast and combines attacks.
/// </summary>
public sealed class FrontAi
{
    private readonly Random random;
    public FrontLevel Level { get; }

    public FrontAi(FrontLevel level, Random random)
    {
        Level = level;
        this.random = random;
    }

    /// <summary>Steps between looks at the map.</summary>
    public int ThinkSteps => Level switch { FrontLevel.Easy => 75, FrontLevel.Normal => 42, _ => 20 } + random.Next(15);

    public Order? Decide(FrontWorld w, int me, int elapsedSteps)
    {
        var map = w.Map;
        var rival = FrontWorld.Rival(me);
        var mine = Enumerable.Range(0, FrontMap.Count).Where(t => w.Owner(t) == me).ToList();
        Order? best = null;
        var bestScore = 0.0;
        var margin = Level switch { FrontLevel.Easy => 1, FrontLevel.Normal => 3, _ => 2 };

        foreach (var from in mine)
        {
            var have = w.Troops(from);
            if (have < 4) continue;
            for (var to = 0; to < FrontMap.Count; to++)
            {
                if (w.Owner(to) == me) continue;
                var route = w.Route(from, to);
                if (route == null) continue;
                var fromCapital = from == w.CapitalOf(me);
                var send = Level == FrontLevel.Easy || fromCapital ? have / 2 : have - 1;
                var travel = RouteLength(w, route) / FrontWorld.MarchSpeed + send * FrontWorld.LeaveEvery;
                var defenders = w.Troops(to) - w.Incoming(to, me);
                if (w.Owner(to) != 0) defenders += (int)(travel / w.GrowEvery * (w.IsCapital(to) ? 2 : 1));
                if (w.IsCapital(to)) defenders = (int)(defenders * 1.5);
                var need = defenders + margin;
                if (Level == FrontLevel.Easy) need += random.Next(-3, 4);
                if (send < need) continue;
                // Would leaving home open us up? Keep the capital safe on Normal and Hard, unless the
                // target is the only enemy next door, or the capital is nearly full (it only ever sends half).
                var onlyThreat = w.Owner(to) == rival && map.Neighbours(from).Count(n => w.Owner(n) == rival) == 1 && map.Adjacent(from, to);
                if (Level != FrontLevel.Easy && fromCapital && !onlyThreat && have < 70 && ThreatTo(w, from, me) > have - send + 2) continue;

                var score = 10.0 / (need + 2);
                if (w.Owner(to) == 0) score *= elapsedSteps < 60 * 30 ? 2.0 : 1.2;
                if (w.Owner(to) == rival) score *= 1.6;
                if (w.IsCapital(to) && w.Owner(to) == rival) score *= 6;
                score *= 1.0 / route.Count;
                if (score > bestScore)
                {
                    bestScore = score;
                    // Half if half will do (with a little to spare), otherwise everything but one.
                    best = new Order(from, to, Level != FrontLevel.Easy && !fromCapital && have / 2 < need + 2);
                }
            }
        }
        if (best != null) return best;

        // Nothing to take: shore up the border in most danger from land that's safe.
        var threatened = mine.Select(t => (t, gap: ThreatTo(w, t, me) - w.Troops(t) - w.Incoming(t, me)))
            .Where(x => x.gap > 0).OrderByDescending(x => x.gap + (w.IsCapital(x.t) ? 20 : 0)).ToList();
        foreach (var (t, _) in threatened)
        {
            var donor = mine.Where(d => d != t && w.Troops(d) >= 6 && ThreatTo(w, d, me) < w.Troops(d) / 2 && w.Route(d, t) != null)
                .OrderByDescending(d => w.Troops(d)).FirstOrDefault(-1);
            if (donor >= 0) return new Order(donor, t, false);
        }

        // Hard: pile up troops on the front nearest the enemy capital.
        if (Level == FrontLevel.Hard)
        {
            var enemyCap = w.CapitalOf(rival);
            var front = mine.OrderBy(t => map.Hops(t, enemyCap)).First();
            var back = mine.Where(t => t != front && w.Troops(t) >= 10 && ThreatTo(w, t, me) == 0 && w.Route(t, front) != null)
                .OrderByDescending(t => w.Troops(t)).FirstOrDefault(-1);
            if (back >= 0) return new Order(back, front, false);
        }
        return null;
    }

    /// <summary>The most the enemy could throw at <paramref name="t"/> from next door.</summary>
    public static int ThreatTo(FrontWorld w, int t, int me)
    {
        var rival = FrontWorld.Rival(me);
        var max = w.Incoming(t, rival);
        foreach (var n in w.Map.Neighbours(t))
            if (w.Owner(n) == rival) max = Math.Max(max, w.Troops(n) - 1 + w.Incoming(t, rival));
        return max;
    }

    private static float RouteLength(FrontWorld w, List<int> route)
    {
        float total = 0;
        for (var i = 1; i < route.Count; i++)
        {
            var (ax, ay) = w.Map.Heart(route[i - 1]);
            var (bx, by) = w.Map.Heart(route[i]);
            total += MathF.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
        }
        return total;
    }
}
