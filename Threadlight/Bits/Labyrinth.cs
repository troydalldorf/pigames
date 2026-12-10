namespace Threadlight.Bits;

/// <summary>
/// A maze of W x H cells. On the panel each cell is 3x3 LEDs of floor with a 1-LED wall line between cells, so a
/// maze is 4W+1 by 4H+1 LEDs. Each cell keeps a 4-bit mask of its open sides: up, right, down, left.
///
/// Built from a seed: a recursive backtracker (one route between any two cells), then some dead ends braided open
/// into loops. The start is the bottom-left cell, the gate the cell farthest from it, and the embers sit at dead
/// ends spread across the distances from the start.
/// </summary>
public sealed class Labyrinth
{
    public static readonly int[] DX = { 0, 1, 0, -1 }, DY = { -1, 0, 1, 0 };

    public readonly MazeSpec Spec;
    public readonly int W, H, N;
    public readonly byte[] Pas;
    /// <summary>Cells the lamp or a flare has shown: their walls stay faintly lit.</summary>
    public readonly bool[] Seen;
    public readonly bool[] Ember;
    public int Start { get; private set; }
    public int Gate { get; private set; }
    public int EmberCount { get; private set; }
    private readonly int[] queue;

    private Labyrinth(MazeSpec spec)
    {
        Spec = spec;
        W = spec.W;
        H = spec.H;
        N = W * H;
        Pas = new byte[N];
        Seen = new bool[N];
        Ember = new bool[N];
        queue = new int[N];
    }

    public bool Opens(int c, int d) => ((Pas[c] >> d) & 1) != 0;
    public int Next(int c, int d) => c + DX[d] + DY[d] * W;
    public int X(int c) => c % W;
    public int Y(int c) => c / W;
    public static int Exits(byte v) => (v & 1) + ((v >> 1) & 1) + ((v >> 2) & 1) + ((v >> 3) & 1);
    private bool Inside(int x, int y) => x >= 0 && y >= 0 && x < W && y < H;

    public void Carve(int c, int d)
    {
        var n = Next(c, d);
        Pas[c] |= (byte)(1 << d);
        Pas[n] |= (byte)(1 << ((d + 2) & 3));
    }

    public void Wall(int c, int d)
    {
        var n = Next(c, d);
        Pas[c] &= (byte)~(1 << d);
        Pas[n] &= (byte)~(1 << ((d + 2) & 3));
    }

    /// <summary>Steps along open halls from <paramref name="src"/>, up to <paramref name="max"/>; -1 where unreached.</summary>
    public int[] Distances(int src, int max, int[] into)
    {
        Array.Fill(into, -1);
        into[src] = 0;
        queue[0] = src;
        var tail = 1;
        for (var head = 0; head < tail; head++)
        {
            var c = queue[head];
            if (into[c] >= max) continue;
            for (var d = 0; d < 4; d++)
            {
                if (!Opens(c, d)) continue;
                var n = Next(c, d);
                if (into[n] >= 0) continue;
                into[n] = into[c] + 1;
                queue[tail++] = n;
            }
        }
        return into;
    }

    public static Labyrinth Build(MazeSpec spec, int seed)
    {
        var r = new Random(seed);
        var l = new Labyrinth(spec);
        var visited = new bool[l.N];
        var stack = new Stack<int>();
        var ops = new int[4];
        var s0 = r.Next(l.N);
        stack.Push(s0);
        visited[s0] = true;
        while (stack.Count > 0)
        {
            var c = stack.Peek();
            int x = l.X(c), y = l.Y(c), n = 0;
            for (var d = 0; d < 4; d++)
            {
                int nx = x + DX[d], ny = y + DY[d];
                if (l.Inside(nx, ny) && !visited[ny * l.W + nx]) ops[n++] = d;
            }
            if (n == 0)
            {
                stack.Pop();
                continue;
            }
            var go = ops[r.Next(n)];
            l.Carve(c, go);
            var next = l.Next(c, go);
            visited[next] = true;
            stack.Push(next);
        }

        // Braid: some dead ends get a second way out, making loops.
        for (var c = 0; c < l.N; c++)
        {
            if (Exits(l.Pas[c]) != 1 || r.NextDouble() >= spec.Braid) continue;
            int x = l.X(c), y = l.Y(c), n = 0;
            for (var d = 0; d < 4; d++)
                if (!l.Opens(c, d) && l.Inside(x + DX[d], y + DY[d])) ops[n++] = d;
            if (n > 0) l.Carve(c, ops[r.Next(n)]);
        }

        l.Start = (l.H - 1) * l.W;
        var ds = l.Distances(l.Start, int.MaxValue, new int[l.N]);
        var gate = 0;
        for (var c = 0; c < l.N; c++)
            if (ds[c] > ds[gate]) gate = c;
        l.Gate = gate;

        var ends = Enumerable.Range(0, l.N)
            .Where(c => Exits(l.Pas[c]) == 1 && c != l.Start && c != gate && ds[c] > 5)
            .OrderByDescending(c => ds[c]).ThenBy(c => c).ToList();
        for (var i = 0; i < spec.Embers && ends.Count > 0; i++)
        {
            var c = ends[i * ends.Count / spec.Embers];
            if (l.Ember[c]) continue;
            l.Ember[c] = true;
            l.EmberCount++;
        }
        while (l.EmberCount < spec.Embers)
        {
            var c = r.Next(l.N);
            if (c == l.Start || c == gate || l.Ember[c]) continue;
            l.Ember[c] = true;
            l.EmberCount++;
        }
        if (spec.Lit) Array.Fill(l.Seen, true);
        return l;
    }

    /// <summary>Every cell reachable from the start, the right number of embers, none on the start or gate.</summary>
    public bool Valid
    {
        get
        {
            var d = Distances(Start, int.MaxValue, new int[N]);
            return d.All(v => v >= 0) && EmberCount == Spec.Embers && Gate != Start && !Ember[Gate] && !Ember[Start];
        }
    }

    public bool Connected => Distances(Start, int.MaxValue, new int[N]).All(v => v >= 0);

    /// <summary>A passage to close (C, D) and a wall to open (A, K) so every cell stays reachable.</summary>
    public sealed record Swap(int C, int D, int A, int K);

    /// <summary>
    /// Picks a passage to close and a wall to open in its place. If closing the passage cuts the maze in two, the
    /// new opening joins the halves again; otherwise it can be anywhere. Cells for which keepOut is true, and
    /// passages for which keepEdge is true, are left alone.
    /// </summary>
    public Swap? PlanSwap(Random r, Func<int, bool> keepOut, Func<int, int, bool> keepEdge)
    {
        var reach = new int[N];
        var cands = new List<(int A, int K)>();
        for (var tries = 0; tries < 80; tries++)
        {
            int c = r.Next(N), d = r.Next(4);
            if (!Opens(c, d)) continue;
            var nc = Next(c, d);
            if (keepOut(c) || keepOut(nc) || keepEdge(c, nc)) continue;
            Wall(c, d);
            Distances(c, int.MaxValue, reach);
            var split = reach[nc] < 0;
            cands.Clear();
            for (var a = 0; a < N; a++)
            {
                foreach (var k in new[] { 1, 2 })
                {
                    int x2 = X(a) + DX[k], y2 = Y(a) + DY[k];
                    if (!Inside(x2, y2) || Opens(a, k)) continue;
                    var b = y2 * W + x2;
                    if ((a == c && b == nc) || (a == nc && b == c) || keepOut(a) || keepOut(b)) continue;
                    if (!split || (reach[a] >= 0) != (reach[b] >= 0)) cands.Add((a, k));
                }
            }
            Carve(c, d);
            if (cands.Count == 0) continue;
            var (ca, ck) = cands[r.Next(cands.Count)];
            return new Swap(c, d, ca, ck);
        }
        return null;
    }

    public void Apply(Swap s)
    {
        Wall(s.C, s.D);
        Carve(s.A, s.K);
    }

    /// <summary>The three LEDs of the wall line on side <paramref name="d"/> of cell <paramref name="c"/>, in maze pixels.</summary>
    public IEnumerable<(int X, int Y)> SidePixels(int c, int d)
    {
        int x = X(c) * 4, y = Y(c) * 4;
        for (var j = 1; j < 4; j++)
            yield return d switch
            {
                0 => (x + j, y),
                1 => (x + 4, y + j),
                2 => (x + j, y + 4),
                _ => (x, y + j),
            };
    }
}
