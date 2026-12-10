namespace Frontline;

/// <summary>
/// A generated map of territories on the panel's playfield (rows <see cref="Top"/> to <see cref="Bottom"/>).
///
/// The map is point-symmetric: seven seeds are scattered over the near half and each is mirrored
/// through the centre, so the far player sees exactly the map the near player sees, turned round.
/// Territory k's mirror is <see cref="Mirror"/>(k). Pixels go to the nearest seed, with a little
/// noise on the distance so borders wander like real ones. Maps with a territory too small, split
/// in two, without room for its troop count, or with capitals too close together are thrown away.
/// </summary>
public sealed class FrontMap
{
    public const int Width = 64;
    public const int Top = 6;
    public const int Bottom = 57;          // inclusive
    public const int Height = Bottom - Top + 1;
    public const int Half = 7;
    public const int Count = Half * 2;
    public const int MinArea = 110;
    public const int LabelW = 9, LabelH = 7;   // room for a two-digit count with a pixel of margin

    private readonly int[,] owner = new int[Width, 64];        // territory per pixel, -1 off the playfield
    private readonly bool[,] border = new bool[Width, 64];     // a dark line between territories
    private readonly bool[,] edge = new bool[Width, 64];       // just inside a border: the outline
    private readonly List<int>[] neighbours = new List<int>[Count];
    private readonly Dictionary<(int, int), (int X, int Y)> gates = new();

    public (int X, int Y)[] Label { get; } = new (int, int)[Count];
    public (float X, float Y)[] Centroid { get; } = new (float, float)[Count];
    public int[] Area { get; } = new int[Count];
    public List<(int X, int Y)>[] Pixels { get; } = new List<(int, int)>[Count];
    public int Capital1 { get; private set; }
    public int Capital2 => Mirror(Capital1);
    public int Seed { get; }
    public int Attempts { get; private set; }

    public int this[int x, int y] => x is >= 0 and < Width && y is >= Top and <= Bottom ? owner[x, y] : -1;
    public bool IsBorder(int x, int y) => border[x, y];
    public bool IsEdge(int x, int y) => edge[x, y];
    public IReadOnlyList<int> Neighbours(int t) => neighbours[t];
    public bool Adjacent(int a, int b) => neighbours[a].Contains(b);

    /// <summary>A point on the border between two neighbours, where marching troops cross.</summary>
    public (int X, int Y) Gate(int a, int b) => gates[(Math.Min(a, b), Math.Max(a, b))];

    public static int Mirror(int t) => (t + Half) % Count;
    public static (int X, int Y) MirrorPoint(int x, int y) => (Width - 1 - x, 63 - y);

    private FrontMap(int seed) => Seed = seed;

    /// <summary>Generates a map from <paramref name="seed"/>, trying again until one passes every check.</summary>
    public static FrontMap Generate(int seed)
    {
        var random = new Random(seed);
        for (var attempt = 1; ; attempt++)
        {
            var map = new FrontMap(seed) { Attempts = attempt };
            if (map.TryBuild(random)) return map;
        }
    }

    private bool TryBuild(Random random)
    {
        // Seven seeds in the near half (rows 32..57), at least 11 pixels apart, and from their mirrors.
        var seeds = new List<(float X, float Y)>();
        for (var tries = 0; seeds.Count < Half && tries < 400; tries++)
        {
            var p = (X: 3 + random.NextSingle() * 58, Y: 33 + random.NextSingle() * 22);
            var m = (X: Width - 1 - p.X, Y: 63 - p.Y);
            if (seeds.Any(s => Dist(s, p) < 11) || Dist(p, m) < 11 || seeds.Any(s => Dist((Width - 1 - s.X, 63 - s.Y), p) < 11)) continue;
            seeds.Add(p);
        }
        if (seeds.Count < Half) return false;
        var all = seeds.Concat(seeds.Select(s => (X: Width - 1 - s.X, Y: 63 - s.Y))).ToArray();

        // Two rounds of relaxing the seeds toward their regions' centres evens out the sizes.
        var noise = random.Next();
        for (var round = 0; round < 3; round++)
        {
            Assign(all, noise);
            if (round == 2) break;
            for (var k = 0; k < Half; k++)
            {
                var px = Pixels[k];
                if (px.Count == 0) return false;
                var c = (X: (float)px.Average(p => p.X), Y: (float)px.Average(p => p.Y));
                all[k] = c;
                all[k + Half] = (Width - 1 - c.X, 63 - c.Y);
            }
        }

        for (var k = 0; k < Count; k++)
        {
            if (Area[k] < MinArea) return false;
            if (!Connected(k)) return false;
        }
        MarkBorders();
        BuildNeighbours();
        if (!FindLabels()) return false;

        // Player 1's capital: the territory whose label sits lowest (nearest them); ties to the middle.
        Capital1 = Enumerable.Range(0, Count).OrderByDescending(k => Label[k].Y).ThenBy(k => Math.Abs(Label[k].X - 31.5)).First();
        if (Hops(Capital1, Capital2) < 3) return false;
        if (neighbours.Any(n => n.Count == 0)) return false;
        return true;
    }

    private static float Dist((float X, float Y) a, (float X, float Y) b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static float Noise(int x, int y, int salt)
    {
        unchecked
        {
            var h = (uint)(x * 374761393 + y * 668265263 + salt * 2246822519);
            h = (h ^ (h >> 13)) * 1274126177;
            return (h ^ (h >> 16)) % 1000 / 1000f;
        }
    }

    // Smooth noise: value noise on a 6-pixel lattice, so borders bend instead of fraying.
    private static float Smooth(int x, int y, int salt)
    {
        float gx = x / 6f, gy = y / 6f;
        int x0 = (int)MathF.Floor(gx), y0 = (int)MathF.Floor(gy);
        float fx = gx - x0, fy = gy - y0;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        var a = Noise(x0, y0, salt) + (Noise(x0 + 1, y0, salt) - Noise(x0, y0, salt)) * fx;
        var b = Noise(x0, y0 + 1, salt) + (Noise(x0 + 1, y0 + 1, salt) - Noise(x0, y0 + 1, salt)) * fx;
        return a + (b - a) * fy;
    }

    private void Assign((float X, float Y)[] seeds, int salt)
    {
        for (var k = 0; k < Count; k++) { Pixels[k] = new List<(int, int)>(); Area[k] = 0; }
        for (var x = 0; x < Width; x++)
        for (var y = 0; y < 64; y++)
            owner[x, y] = -1;
        // Work out the near half and mirror it, so the map is exactly symmetric.
        for (var y = 32; y <= Bottom; y++)
        for (var x = 0; x < Width; x++)
        {
            var best = 0;
            var bestD = float.MaxValue;
            for (var k = 0; k < Count; k++)
            {
                var d = Dist(seeds[k], (x, y)) + (Smooth(x, y, salt + k * 7919) - 0.5f) * 7f;
                if (d < bestD) { bestD = d; best = k; }
            }
            owner[x, y] = best;
            var (mx, my) = MirrorPoint(x, y);
            owner[mx, my] = Mirror(best);
        }
        for (var x = 0; x < Width; x++)
        for (var y = Top; y <= Bottom; y++)
        {
            var k = owner[x, y];
            Pixels[k].Add((x, y));
            Area[k]++;
        }
        for (var k = 0; k < Count; k++)
            if (Pixels[k].Count > 0)
                Centroid[k] = ((float)Pixels[k].Average(p => p.X), (float)Pixels[k].Average(p => p.Y));
    }

    private bool Connected(int k)
    {
        var start = Pixels[k][0];
        var seen = new HashSet<(int, int)> { start };
        var queue = new Queue<(int X, int Y)>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            foreach (var (dx, dy) in Dirs4)
            {
                var n = (x + dx, y + dy);
                if (this[n.Item1, n.Item2] == k && seen.Add(n)) queue.Enqueue(n);
            }
        }
        return seen.Count == Area[k];
    }

    private static readonly (int, int)[] Dirs4 = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    // One dark line between any two territories: in the near half a pixel is a border if its right
    // or lower neighbour is another territory, in the far half its left or upper one, so the
    // lines mirror like the map.
    private void MarkBorders()
    {
        for (var x = 0; x < Width; x++)
        for (var y = Top; y <= Bottom; y++)
        {
            var k = owner[x, y];
            bool Differs(int nx, int ny) => nx >= 0 && nx < Width && ny >= Top && ny <= Bottom && owner[nx, ny] != k;
            border[x, y] = y >= 32
                ? Differs(x + 1, y) || Differs(x, y + 1) || y == 32 && Differs(x, y - 1)
                : Differs(x - 1, y) || Differs(x, y - 1);
        }
        for (var x = 0; x < Width; x++)
        for (var y = Top; y <= Bottom; y++)
        {
            if (border[x, y]) continue;
            var k = owner[x, y];
            foreach (var (dx, dy) in Dirs4)
            {
                var nx = x + dx;
                var ny = y + dy;
                if (nx < 0 || nx >= Width || ny < Top || ny > Bottom) { edge[x, y] = true; break; }
                if (border[nx, ny] || owner[nx, ny] != k) { edge[x, y] = true; break; }
            }
        }
    }

    private void BuildNeighbours()
    {
        var shared = new Dictionary<(int, int), List<(int X, int Y)>>();
        for (var x = 0; x < Width; x++)
        for (var y = Top; y <= Bottom; y++)
        {
            var k = owner[x, y];
            foreach (var (dx, dy) in new[] { (1, 0), (0, 1) })
            {
                var nx = x + dx;
                var ny = y + dy;
                if (nx >= Width || ny > Bottom) continue;
                var j = owner[nx, ny];
                if (j == k) continue;
                var key = (Math.Min(j, k), Math.Max(j, k));
                if (!shared.TryGetValue(key, out var list)) shared[key] = list = new List<(int, int)>();
                list.Add((x, y));
            }
        }
        for (var k = 0; k < Count; k++) neighbours[k] = new List<int>();
        foreach (var (key, list) in shared)
        {
            if (list.Count < 3) continue;      // a corner touch isn't a front
            neighbours[key.Item1].Add(key.Item2);
            neighbours[key.Item2].Add(key.Item1);
            var ax = list.Average(p => p.X);
            var ay = list.Average(p => p.Y);
            gates[key] = list.OrderBy(p => (p.X - ax) * (p.X - ax) + (p.Y - ay) * (p.Y - ay)).First();
        }
        // Mirror the gates too, so a column's path from either end is the same length.
        foreach (var key in gates.Keys.ToList())
        {
            var (a, b) = (Mirror(key.Item1), Mirror(key.Item2));
            var twin = (Math.Min(a, b), Math.Max(a, b));
            if (twin.CompareTo(key) <= 0 || !gates.ContainsKey(twin)) continue;
            var (gx, gy) = gates[key];
            gates[twin] = MirrorPoint(gx, gy);
        }
    }

    // Labels are found for the near seven and mirrored, so both players' troop counts sit in the
    // same places on their own maps (and columns march the same distances).
    private bool FindLabels()
    {
        for (var k = 0; k < Half; k++)
        {
            var (cx, cy) = Centroid[k];
            (int X, int Y)? best = null;
            var bestD = float.MaxValue;
            foreach (var (x, y) in Pixels[k])
            {
                // (x, y) is the label's top-left digit pixel; the box adds a pixel all round.
                if (!BoxInside(k, x - 1, y - 1, LabelW, LabelH)) continue;
                var d = Dist((x + 3, y + 2), (cx, cy));
                if (d < bestD) { bestD = d; best = (x, y); }
            }
            if (best == null) return false;
            Label[k] = best.Value;
            var m = (X: 57 - best.Value.X, Y: 59 - best.Value.Y);
            if (!BoxInside(Mirror(k), m.X - 1, m.Y - 1, LabelW, LabelH)) return false;
            Label[Mirror(k)] = m;
        }
        return true;
    }

    private bool BoxInside(int k, int x0, int y0, int w, int h)
    {
        for (var y = y0; y < y0 + h; y++)
        for (var x = x0; x < x0 + w; x++)
            if (this[x, y] != k || border[x, y]) return false;
        return true;
    }

    /// <summary>The fewest borders between two territories.</summary>
    public int Hops(int from, int to)
    {
        var dist = new int[Count];
        Array.Fill(dist, -1);
        dist[from] = 0;
        var queue = new Queue<int>();
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            var a = queue.Dequeue();
            foreach (var b in neighbours[a])
            {
                if (dist[b] >= 0) continue;
                dist[b] = dist[a] + 1;
                queue.Enqueue(b);
            }
        }
        return dist[to];
    }

    /// <summary>The middle of a territory's troop count, for effects and marching.</summary>
    public (float X, float Y) Heart(int k) => (Label[k].X + 3, Label[k].Y + 2);
}
