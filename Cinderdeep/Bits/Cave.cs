namespace Cinderdeep.Bits;

/// <summary>Where things start in a freshly generated cave.</summary>
public sealed class CaveLayout
{
    public int SpawnX, SpawnY;
    /// <summary>Top-left of the 5×7 portal.</summary>
    public int PortalX, PortalY;
    public readonly List<(int X, int Y)> Mites = new();
}

/// <summary>
/// Builds a cave from a seed: cellular-automaton caverns, a winding tunnel carved from the top-left
/// start to the bottom-right portal, rock patches, moss on dirt floors, planks, sand pockets, gunpowder
/// veins, gold, and pools of water, oil, acid and lava. Then it lets everything settle for a few
/// seconds so the cave starts at rest. The same seed always makes the same cave, settling included.
/// Rock never blocks the tunnel near the start or the portal, so every cave can be dug through with
/// sparks alone.
/// </summary>
public static class Cave
{
    public const int StartX = 11, StartY = 10;
    private const int SettleTicks = 220;

    public static CaveLayout Generate(Grid grid, int seed, int depth)
    {
        const int W = Grid.W, H = Grid.H, N = Grid.N;
        var r = new Rng(seed);
        var g = new byte[N];
        for (var i = 0; i < N; i++) g[i] = r.F() < .545f ? (byte)1 : (byte)0;
        static bool Border(int x, int y) => x < 2 || y < 2 || x > W - 3 || y > H - 3;

        var next = new byte[N];
        for (var it = 0; it < 5; it++)
        {
            for (var y = 0; y < H; y++)
            for (var x = 0; x < W; x++)
            {
                var i = y * W + x;
                if (Border(x, y)) { next[i] = 1; continue; }
                var c = 0;
                for (var v = -1; v <= 1; v++)
                for (var u = -1; u <= 1; u++)
                    if ((u != 0 || v != 0) && g[i + v * W + u] == 1) c++;
                next[i] = c >= 5 ? (byte)1 : c <= 3 ? (byte)0 : g[i];
            }
            (g, next) = (next, g);
        }

        void Carve(float cx, float cy, float rr)
        {
            for (var y = (int)MathF.Floor(cy - rr); y <= cy + rr; y++)
            for (var x = (int)MathF.Floor(cx - rr); x <= cx + rr; x++)
                if (x >= 0 && y >= 0 && x < W && y < H && !Border(x, y) && (x - cx) * (x - cx) + (y - cy) * (y - cy) <= rr * rr)
                    g[y * W + x] = 0;
        }

        // The tunnel: a walker that heads for the portal with a wandering bias.
        float wx = StartX, wy = StartY, wobble = 0;
        int tx = W - 16, ty = H - 14;
        Carve(wx, wy, 5);
        for (var s = 0; s < 1600 && MathF.Sqrt((tx - wx) * (tx - wx) + (ty - wy) * (ty - wy)) > 3; s++)
        {
            wobble = Math.Clamp(wobble + (r.F() - .5f) * .5f, -1.3f, 1.3f);
            var a = MathF.Atan2(ty - wy, tx - wx) + wobble;
            wx = Math.Clamp(wx + MathF.Cos(a), 4, W - 5);
            wy = Math.Clamp(wy + MathF.Sin(a), 5, H - 5);
            Carve(wx, wy, 3.2f);
            if (r.F() < .02f) Carve(wx, wy, 5 + r.F() * 3);
        }
        Carve(tx, ty, 5);

        // Rock where a coarse noise is high, dirt elsewhere.
        var cn = new float[26 * 14];
        for (var k = 0; k < cn.Length; k++) cn[k] = r.F();
        float Noise(int x, int y)
        {
            float fx = x / 8f, fy = y / 8f;
            int ix = (int)fx, iy = (int)fy;
            float ux = fx - ix, uy = fy - iy;
            float Q(int a, int b) => cn[b % 14 * 26 + a % 26];
            return (Q(ix, iy) * (1 - ux) + Q(ix + 1, iy) * ux) * (1 - uy) + (Q(ix, iy + 1) * (1 - ux) + Q(ix + 1, iy + 1) * ux) * uy;
        }

        var m = grid.M;
        Array.Clear(m);
        Array.Clear(grid.Life);
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            var i = y * W + x;
            m[i] = g[i] == 0 ? Mat.Empty : Border(x, y) || Noise(x, y) > .64f ? Mat.Rock : Mat.Dirt;
            grid.Shade[i] = (byte)r.Next();
        }

        (int, int) Open()
        {
            for (var k = 0; k < 200; k++)
            {
                var x = 3 + r.Int(W - 6);
                var y = 3 + r.Int(H - 6);
                if (m[y * W + x] == Mat.Empty) return (x, y);
            }
            return (0, 0);
        }
        (int, int) Anywhere() => (3 + r.Int(W - 6), 3 + r.Int(H - 6));
        void Blob(float cx, float cy, float rr, Mat mat, params Mat[] on)
        {
            for (var y = (int)MathF.Floor(cy - rr); y <= cy + rr; y++)
            for (var x = (int)MathF.Floor(cx - rr); x <= cx + rr; x++)
            {
                if (x < 0 || y < 0 || x >= W || y >= H || Border(x, y) || (x - cx) * (x - cx) + (y - cy) * (y - cy) > rr * rr) continue;
                var i = y * W + x;
                if (Array.IndexOf(on, m[i]) >= 0) m[i] = mat;
            }
        }
        static float Dist(int x, int y, int x2, int y2) => MathF.Sqrt((x - x2) * (x - x2) + (y - y2) * (y - y2));
        bool NearStart(int x, int y) => Dist(x, y, StartX, StartY) < 22;

        for (var k = 0; k < 14; k++) { var (a, b) = Anywhere(); Blob(a, b, 2 + r.F() * 2.5f, Mat.Sand, Mat.Dirt); }
        // Gunpowder well away from the start: a vein that slides into the first tunnel kills new players.
        for (var k = 0; k < 9; k++) { var (a, b) = Anywhere(); if (Dist(a, b, StartX, StartY) > 40) Blob(a, b, 1.5f + r.F(), Mat.Powder, Mat.Dirt); }
        for (var k = 0; k < 26; k++) { var (a, b) = Anywhere(); Blob(a, b, 1 + r.F() * .9f, Mat.Gold, Mat.Dirt, Mat.Rock); }
        for (var k = 0; k < 18; k++)
        {
            var (a, b) = Open();
            if (a == 0 || m[(b + 1) * W + a] != Mat.Empty) continue;
            int left = a, right = a;
            while (left > a - 8 && m[b * W + left - 1] == Mat.Empty) left--;
            while (right < a + 8 && m[b * W + right + 1] == Mat.Empty) right++;
            if (right - left is >= 5 and < 16)
                for (var x = left; x <= right; x++) m[b * W + x] = Mat.Wood;
        }
        void Pool(Mat mat, int count, int halfW, int h, float minY)
        {
            for (var k = 0; k < count; k++)
            {
                int a, b, tries = 0;
                do { (a, b) = Open(); tries++; } while (tries < 30 && (b < minY || a == 0 || NearStart(a, b)));
                if (a == 0) continue;
                for (var y = b; y < b + h; y++)
                for (var x = a - halfW; x < a + halfW; x++)
                {
                    if (x < 0 || y < 0 || x >= W || y >= H || Border(x, y)) continue;
                    if (m[y * W + x] == Mat.Empty) m[y * W + x] = mat;
                }
            }
        }
        Pool(Mat.Water, 13, 5, 4, 0);
        Pool(Mat.Oil, 4, 4, 3, 0);
        Pool(Mat.Acid, Math.Min(6, 1 + depth), 3, 3, 20);
        Pool(Mat.Lava, Math.Min(8, 2 + depth), 4, 3, H * .55f);
        for (var k = 0; k < 10; k++) { var (a, b) = Open(); if (a != 0 && !NearStart(a, b)) Blob(a, b, 1.2f, Mat.Gold, Mat.Empty); }
        for (var i = W; i < N - W; i++)
            if (m[i] == Mat.Dirt && m[i - W] == Mat.Empty && r.F() < .55f) m[i] = Mat.Moss;

        // Settle, on a random source seeded from the cave, so two worlds with one seed settle alike.
        grid.Rng.Reseed(seed ^ 0x5eed);
        for (var k = 0; k < SettleTicks; k++) grid.Step();
        grid.ClearGases();

        var layout = new CaveLayout { SpawnX = StartX - 1 };
        var sy = 6;
        while (sy < H - 8 && !(Free(grid, StartX - 1, sy, 3, 5) && !Free(grid, StartX - 1, sy + 1, 3, 5))) sy++;
        layout.SpawnY = sy;

        var py = ty;
        while (py < H - 4 && !grid.BlocksAt(tx, py + 1)) py++;
        for (var y = py - 7; y <= py; y++)
        for (var x = tx - 3; x <= tx + 3; x++)
            m[y * W + x] = Mat.Empty;
        for (var x = tx - 4; x <= tx + 4; x++)
        {
            m[(py + 1) * W + x] = Mat.Rock;
            if (py + 2 < H - 2) m[(py + 2) * W + x] = Mat.Rock;
        }
        // Soften rock around the portal and the start into dirt, keeping the portal's own pad.
        foreach (var (ox, oy) in new[] { (tx, py - 3), (StartX, sy + 2) })
            for (var y = oy - 9; y <= oy + 9; y++)
            for (var x = ox - 9; x <= ox + 9; x++)
            {
                if (x < 0 || y < 0 || x >= W || y >= H || Border(x, y) || (x - ox) * (x - ox) + (y - oy) * (y - oy) > 81) continue;
                var i = y * W + x;
                if (m[i] == Mat.Rock && !(y > py && Math.Abs(x - tx) <= 4)) m[i] = Mat.Dirt;
            }
        layout.PortalX = tx - 2;
        layout.PortalY = py - 6;

        var mites = Math.Min(20, 6 + depth * 3);
        for (var k = 0; k < 400 && layout.Mites.Count < mites; k++)
        {
            var (a, b) = Open();
            if (a == 0 || Dist(a, b, StartX, StartY) < 40) continue;
            if (grid.BlocksAt(a, b + 1) && Free(grid, a - 1, b - 1, 3, 2)) layout.Mites.Add((a - 1, b - 1));
        }

        // Light one plank near the start, so the cave is already alive when it opens.
        int best = -1;
        var bestD = 60f;
        for (var i = 0; i < N; i++)
        {
            if (m[i] != Mat.Wood) continue;
            var d = Dist(i % W, i / W, StartX, StartY);
            if (d < bestD && d > 14) { bestD = d; best = i; }
        }
        if (best >= 0) grid.Ignite(best);
        return layout;
    }

    /// <summary>True when a w×h box at (x, y) overlaps nothing that blocks a body.</summary>
    public static bool Free(Grid grid, float px, float py, int w, int h)
    {
        var x0 = (int)MathF.Floor(px);
        var y0 = (int)MathF.Floor(py);
        for (var y = y0; y < y0 + h; y++)
        for (var x = x0; x < x0 + w; x++)
            if (grid.BlocksAt(x, y)) return false;
        return true;
    }
}
