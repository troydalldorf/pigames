namespace SalvoRush;

public enum SalvoLevel
{
    Easy,
    Normal,
    Hard,
}

/// <summary>
/// The computer's gunnery officer. It knows only what a player could know: which cells are hit,
/// missed or clear, which ships are sunk, and what its own sonar found.
///   Easy: fires at random, and finishes off a ship it has hit most of the time.
///   Normal: a probability map: counts every way the ships still afloat could lie, and fires where
///           most of them overlap, with a little noise.
///   Hard: the same map without the noise, using what its sonar heard, and it pings when hunting.
/// </summary>
public sealed class SalvoAi
{
    private const int N = SalvoSea.Size;
    private readonly Random random;
    private readonly List<(int X, int Y, int Count)> soundings = new();

    public SalvoAi(SalvoLevel level, Random? random = null)
    {
        Level = level;
        this.random = random ?? new Random();
    }

    public SalvoLevel Level { get; }

    /// <summary>Forget the last round's soundings.</summary>
    public void Reset() => soundings.Clear();

    public void Heard(int x, int y, int count)
    {
        if (count > 0) soundings.Add((x, y, count));
    }

    public (int X, int Y) ChooseTarget(SalvoSea sea)
    {
        var open = new List<(int, int)>();
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
            if (sea.CanFireAt(x, y)) open.Add((x, y));
        if (open.Count == 0) return (0, 0);

        if (Level == SalvoLevel.Easy)
        {
            if (random.NextDouble() < 0.75)
            {
                var near = new List<(int, int)>();
                foreach (var (hx, hy) in OpenHits(sea))
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    if (sea.CanFireAt(hx + dx, hy + dy)) near.Add((hx + dx, hy + dy));
                if (near.Count > 0) return near[random.Next(near.Count)];
            }
            return open[random.Next(open.Count)];
        }

        var score = Density(sea);
        (int X, int Y) best = open[0];
        var bestScore = double.MinValue;
        foreach (var (x, y) in open)
        {
            var s = score[y * N + x];
            s *= Level == SalvoLevel.Hard ? 1 + random.NextDouble() * 0.01 : 0.7 + random.NextDouble() * 0.3;
            if (s > bestScore) { bestScore = s; best = (x, y); }
        }
        return best;
    }

    /// <summary>Where Hard would ping now, or null: only while hunting, over the richest open patch.</summary>
    public (int X, int Y)? SonarSpot(SalvoSea sea)
    {
        if (Level != SalvoLevel.Hard || OpenHits(sea).Any()) return null;
        var score = Density(sea);
        (int X, int Y)? best = null;
        var bestScore = 0.0;
        for (var y = 1; y < N - 1; y++)
        for (var x = 1; x < N - 1; x++)
        {
            double sum = 0;
            var unknown = 0;
            for (var yy = y - 1; yy <= y + 1; yy++)
            for (var xx = x - 1; xx <= x + 1; xx++)
            {
                if (!sea.CanFireAt(xx, yy)) continue;
                unknown++;
                sum += score[yy * N + xx];
            }
            if (unknown < 6 || soundings.Any(s => Math.Abs(s.X - x) <= 1 && Math.Abs(s.Y - y) <= 1)) continue;
            if (sum > bestScore) { bestScore = sum; best = (x, y); }
        }
        return best;
    }

    /// <summary>Hits on ships not yet sunk.</summary>
    public static IEnumerable<(int X, int Y)> OpenHits(SalvoSea sea)
    {
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
            if (sea[x, y] == Cell.Hit && sea.ShipAt(x, y) is { Sunk: false })
                yield return (x, y);
    }

    /// <summary>For each cell, how many ways the ships still afloat could cover it, weighted towards open hits.</summary>
    public double[] Density(SalvoSea sea)
    {
        var score = new double[N * N];
        var hits = OpenHits(sea).ToHashSet();
        var afloat = sea.Ships.Where(s => !s.Sunk).Select(s => s.Length).ToList();
        foreach (var length in afloat)
        foreach (var horizontal in new[] { true, false })
        for (var y0 = 0; y0 <= (horizontal ? N - 1 : N - length); y0++)
        for (var x0 = 0; x0 <= (horizontal ? N - length : N - 1); x0++)
        {
            var covered = 0;
            var ok = true;
            for (var i = 0; i < length && ok; i++)
            {
                var (x, y) = horizontal ? (x0 + i, y0) : (x0, y0 + i);
                var c = sea[x, y];
                if (c == Cell.Hit && hits.Contains((x, y))) covered++;
                else if (c != Cell.Unknown) ok = false;
            }
            if (!ok) continue;
            // Ships don't touch, so a placement can't sit beside an open hit it doesn't cover.
            int w = horizontal ? length : 1, h = horizontal ? 1 : length;
            for (var y = y0 - 1; y <= y0 + h && ok; y++)
            for (var x = x0 - 1; x <= x0 + w && ok; x++)
            {
                var inside = x >= x0 && x < x0 + w && y >= y0 && y < y0 + h;
                if (!inside && hits.Contains((x, y))) ok = false;
            }
            if (!ok) continue;
            var weight = covered == 0 ? 1.0 : Math.Pow(40, covered);
            for (var i = 0; i < length; i++)
            {
                var (x, y) = horizontal ? (x0 + i, y0) : (x0, y0 + i);
                if (sea[x, y] == Cell.Unknown) score[y * N + x] += weight;
            }
        }

        if (Level == SalvoLevel.Hard)
            foreach (var (sx, sy, count) in soundings)
            {
                var known = 0;
                for (var yy = sy - 1; yy <= sy + 1; yy++)
                for (var xx = sx - 1; xx <= sx + 1; xx++)
                    if (SalvoSea.OnSea(xx, yy) && sea[xx, yy] == Cell.Hit) known++;
                var left = count - known;
                if (left <= 0) continue;
                for (var yy = sy - 1; yy <= sy + 1; yy++)
                for (var xx = sx - 1; xx <= sx + 1; xx++)
                    if (SalvoSea.OnSea(xx, yy)) score[yy * N + xx] *= 1 + 0.6 * left;
            }
        return score;
    }
}
