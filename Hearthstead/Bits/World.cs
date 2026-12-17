namespace Hearthstead.Bits;

public enum GameKind { GoldRush, Paintball, HideAndSeek, NightRaid }

/// <summary>A block the crosshair or a line of sight runs into, and the side it was hit on.</summary>
public readonly record struct Hit(int X, int Y, int Z, int Nx, int Ny, int Nz, double T);

/// <summary>
/// The floating island: 48×48×48 blocks with two sides. Gravity pulls towards the core plane
/// (<see cref="Core"/>) from above and below, so the Underside is a second, upside-down world, and
/// the well is a shaft right through. Light is worked out per block on a background task and swapped
/// in, so digging never holds up a frame.
/// </summary>
public sealed class World
{
    public const int W = 48, D = 48, H = 48, N = W * D * H, Core = 20, Mid = 24;
    private const int Layer = W * D;

    public readonly byte[] Cells = new byte[N];
    /// <summary>Paint per block face: 0 none, else player + 1 in bits 0-1, splat shape in 2-3, bit 4 for a direct hit.</summary>
    public readonly byte[] Paint = new byte[N * 6];
    public readonly byte[] Damage = new byte[N];
    /// <summary>Natural ground height of each column on the two sides, or -1 off the island.</summary>
    public readonly int[] Top = new int[Layer], Bottom = new int[Layer];
    public readonly GameKind Kind;
    public readonly int WellX, Radius, HearthY;
    public readonly bool HasHearth;

    /// <summary>Light 0..15: sky from above, sky from below, and glowing blocks.</summary>
    public sealed class Light
    {
        public readonly byte[] Sky = new byte[N], Under = new byte[N], Glow = new byte[N];
    }

    public Light Lit { get; private set; } = new();
    private Light spare = new();
    private readonly byte[] snapshot = new byte[N];
    private Task? lighting;
    private bool stale;

    public static int At(int x, int y, int z) => (y * D + z) * W + x;
    public static (int X, int Y, int Z) Where(int i) => (i % W, i / Layer, i / W % D);
    public static bool Inside(int x, int y, int z) => (uint)x < W && (uint)y < H && (uint)z < D;
    public static readonly (int X, int Y, int Z)[] Sides = { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) };

    private static double Dist(double x, double z) => Math.Sqrt(x * x + z * z);
    public bool NearHome(int x, int z) => HasHearth && Dist(x - Mid, z - Mid) < 5.5 || Dist(x - WellX, z - Mid) < 3.6;
    public int TopAt(int x, int z) => (uint)x < W && (uint)z < D ? Top[z * W + x] : -1;
    public int BottomAt(int x, int z) => (uint)x < W && (uint)z < D ? Bottom[z * W + x] : -1;
    public bool Solid(int x, int y, int z) => Inside(x, y, z) && Cells[At(x, y, z)] != 0;

    public void Set(int i, byte b)
    {
        Cells[i] = b;
        Damage[i] = 0;
        Array.Clear(Paint, i * 6, 6);
        stale = true;
    }

    // ---------- Making an island ----------

    public World(GameKind kind, Random r)
    {
        Kind = kind;
        HasHearth = kind is GameKind.GoldRush or GameKind.NightRaid;
        Radius = HasHearth ? 21 : 14;
        WellX = HasHearth ? 15 : Mid;
        Array.Fill(Top, -1);
        Array.Fill(Bottom, -1);
        Func<int, int, double> n1 = Noise(r, 9), n2 = Noise(r, 5), n3 = Noise(r, 8);
        var amp = HasHearth ? 5 : 3;
        double Height(int x, int z, double q) => Core + 7 + n1(x, z) * amp + (1 - q) * 2 - Math.Max(0, q - .85) * 20;
        HearthY = (int)Math.Round(Height(Mid, Mid, 0));
        for (var z = 0; z < D; z++)
        for (var x = 0; x < W; x++)
        {
            var q = Dist(x + .5 - Mid, z + .5 - Mid) / Radius * (1 + (n2(x, z) - .5) * .3);
            if (q >= 1) continue;
            var k = Math.Clamp((Dist(x - Mid, z - Mid) - 4.5) / 3, 0, 1);
            var t = (int)Math.Round(HearthY * (1 - k) + Height(x, z, q) * k);
            var b = Core - (int)Math.Round(3 + n3(x, z) * (HasHearth ? 4 : 2) + (1 - q) * 2 - Math.Max(0, q - .85) * 10);
            var beach = q > .86;
            for (var y = b; y <= t; y++)
                Cells[At(x, y, z)] = y == t ? beach ? Blocks.Sand : Blocks.Grass : y > t - 3 ? beach ? Blocks.Sand : Blocks.Dirt
                    : y == b ? Blocks.Moss : y < b + 3 ? Blocks.Slate : Blocks.Stone;
            Top[z * W + x] = t;
            Bottom[z * W + x] = b;
        }
        for (var z = Mid - 2; z <= Mid + 2; z++)
        for (var x = WellX - 2; x <= WellX + 2; x++)
        {
            if (Math.Abs(x - WellX) == 2 || Math.Abs(z - Mid) == 2)
            {
                Cells[At(x, TopAt(x, z), z)] = Blocks.Planks;
                Cells[At(x, BottomAt(x, z), z)] = Blocks.Planks;
            }
            else
                for (var y = 0; y < H; y++) Cells[At(x, y, z)] = 0;
        }
        if (HasHearth)
        {
            Cells[At(Mid, HearthY + 1, Mid)] = Blocks.Hearth;
            foreach (var (a, b) in new[] { (-3, -3), (3, -3), (-3, 3), (3, 3) })
            {
                for (var y = 1; y < 3; y++) Cells[At(Mid + a, HearthY + y, Mid + b)] = Blocks.Brick;
                if (a == b) Cells[At(Mid + a, HearthY + 3, Mid + b)] = Blocks.Lantern;
            }
        }
        Plant(r);
        if (!HasHearth) Cover(r);
        if (kind == GameKind.GoldRush)
            foreach (var ore in Blocks.Ores)
                for (var i = 0; i < 16; i++) Vein(r, ore);
        RelightNow();
    }

    private static Func<int, int, double> Noise(Random r, int cell)
    {
        var gw = W / cell + 3;
        var g = Enumerable.Range(0, gw * gw).Select(_ => r.NextDouble()).ToArray();
        double S(double t) => t * t * (3 - 2 * t);
        return (x, z) =>
        {
            int a = x / cell, b = z / cell;
            double sx = S(x / (double)cell - a), sz = S(z / (double)cell - b);
            double G(int p, int q) => g[q * gw + p];
            return (G(a, b) * (1 - sx) + G(a + 1, b) * sx) * (1 - sz) + (G(a, b + 1) * (1 - sx) + G(a + 1, b + 1) * sx) * sz;
        };
    }

    private bool Free(int x, int z) => x > 2 && z > 2 && x < W - 3 && z < D - 3 && TopAt(x, z) > 0 && !NearHome(x, z);

    private void PutIfAir(int x, int y, int z, byte b)
    {
        if (Inside(x, y, z) && Cells[At(x, y, z)] == 0) Cells[At(x, y, z)] = b;
    }

    /// <summary>Trees on top and glowing mushrooms underneath.</summary>
    private void Plant(Random r)
    {
        var trees = Kind == GameKind.Paintball ? .014 : HasHearth ? .028 : .035;
        for (var z = 4; z < D - 4; z++)
        for (var x = 4; x < W - 4; x++)
        {
            if (!Free(x, z) || HasHearth && Dist(x - Mid, z - Mid) < 7) continue;
            int t = TopAt(x, z), b = BottomAt(x, z);
            if (Cells[At(x, t, z)] == Blocks.Grass && r.NextDouble() < trees)
            {
                var h = 4 + r.Next(2);
                for (var y = 1; y <= h; y++) Cells[At(x, t + y, z)] = Blocks.Log;
                for (var a = -2; a < 3; a++)
                for (var e = -2; e < 3; e++)
                for (var q = -2; q < 3; q++)
                    if (a * a + e * e * 1.4 + q * q < 5.4) PutIfAir(x + a, t + h + e, z + q, Blocks.Leaves);
            }
            else if (r.NextDouble() < .018 && Dist(x - WellX, z - Mid) > 5)
            {
                var h = 3 + r.Next(2);
                for (var y = 1; y < h; y++) Cells[At(x, b - y, z)] = Blocks.Stem;
                for (var a = -1; a < 2; a++)
                for (var q = -1; q < 2; q++) PutIfAir(x + a, b - h, z + q, Blocks.Cap);
            }
        }
    }

    /// <summary>Low walls on both sides, and for Hide and Seek loose blocks for a disguise to blend in with.</summary>
    private void Cover(Random r)
    {
        int Y(int x, int z, int side, int h) => side > 0 ? TopAt(x, z) + h : BottomAt(x, z) - h;
        for (var n = 0; n < (Kind == GameKind.Paintball ? 26 : 18); n++)
        {
            var side = n % 3 != 0 ? 1 : -1;
            var id = side > 0 ? n % 2 == 1 ? Blocks.Brick : Blocks.Stone : Blocks.Slate;
            var dx = r.Next(2);
            int x = 10 + r.Next(28), z = 10 + r.Next(28), len = 2 + r.Next(3);
            for (var k = 0; k < len; k++, x += dx, z += 1 - dx)
                if (Free(x, z))
                    for (var h = 1; h < 3; h++) PutIfAir(x, Y(x, z, side, h), z, id);
        }
        if (Kind != GameKind.HideAndSeek) return;
        byte[] above = { Blocks.Stone, Blocks.Log, Blocks.Planks, Blocks.Brick, Blocks.Leaves, Blocks.Stone }, below = { Blocks.Slate, Blocks.Cap, Blocks.Crystal };
        for (var n = 0; n < 70; n++)
        {
            var side = n % 3 != 0 ? 1 : -1;
            int x = 10 + r.Next(28), z = 10 + r.Next(28);
            if (Free(x, z)) PutIfAir(x, Y(x, z, side, 1), z, side > 0 ? above[r.Next(above.Length)] : below[r.Next(below.Length)]);
        }
    }

    /// <summary>One vein of 3 to 6 touching ores: silver and gold each break the surface somewhere, crystals stand on the Underside.</summary>
    private void Vein(Random r, byte ore)
    {
        for (var tries = 0; tries < 30; tries++)
        {
            int x = 4 + r.Next(40), z = 4 + r.Next(40);
            if (TopAt(x, z) < 0 || NearHome(x, z)) continue;
            var y = ore == Blocks.Crystal ? BottomAt(x, z) - 1 : TopAt(x, z);
            int left = 3 + r.Next(4), made = 0;
            for (var k = 0; k < 60 && left > 0; k++)
            {
                if (Inside(x, y, z) && TopAt(x, z) >= 0 && !NearHome(x, z))
                {
                    var i = At(x, y, z);
                    var b = Cells[i];
                    var ok = ore == Blocks.Crystal
                        ? b == 0 && y < BottomAt(x, z) && (y == BottomAt(x, z) - 1 || Cells[i + Layer] == Blocks.Crystal)
                        : b is Blocks.Grass or Blocks.Dirt or Blocks.Stone or Blocks.Sand;
                    if (ok) { Cells[i] = ore; left--; made++; }
                }
                // Gold runs down more than silver does.
                var d = ore == Blocks.Gold && r.NextDouble() < .3 ? Sides[3] : Sides[r.Next(6)];
                int nx = x + d.X, nz = z + d.Z;
                if (nx > 2 && nz > 2 && nx < W - 2 && nz < D - 2 && TopAt(nx, nz) >= 0) { x = nx; z = nz; y = Math.Min(y + d.Y, TopAt(nx, nz)); }
                if (ore == Blocks.Crystal) y = Math.Clamp(y, BottomAt(x, z) - 2, BottomAt(x, z) - 1);
            }
            if (made > 2) return;
        }
    }

    // ---------- Light ----------

    /// <summary>Starts a relight if blocks changed and swaps in a finished one. Call once a frame.</summary>
    public void Relight()
    {
        if (lighting != null)
        {
            if (!lighting.IsCompleted) return;
            if (lighting.IsCompletedSuccessfully) (Lit, spare) = (spare, Lit);
            lighting = null;
        }
        if (!stale) return;
        stale = false;
        Buffer.BlockCopy(Cells, 0, snapshot, 0, N);
        var target = spare;
        lighting = Task.Run(() => Shine(snapshot, target));
    }

    public void RelightNow()
    {
        lighting?.Wait();
        lighting = null;
        stale = false;
        Shine(Cells, Lit);
    }

    private readonly Queue<int> queue = new(8192);

    private void Shine(byte[] cells, Light to)
    {
        Array.Clear(to.Sky);
        Array.Clear(to.Under);
        Array.Clear(to.Glow);
        for (var c = 0; c < Layer; c++)
        {
            var l = 15;
            for (var i = N - Layer + c; i >= 0 && l > 0; i -= Layer)
            {
                var b = cells[i];
                if (Blocks.Opaque(b)) break;
                if (b == Blocks.Leaves) l -= 2;
                to.Sky[i] = (byte)Math.Max(0, l);
            }
            for (var i = c; i < N && !Blocks.Opaque(cells[i]); i += Layer) to.Under[i] = 15;
        }
        foreach (var a in new[] { to.Sky, to.Under })
        {
            for (var i = 0; i < N; i++)
            {
                var l = a[i] - 1;
                if (l < 1) continue;
                var x = i % W;
                // Only cells with a darker neighbour can spread anything.
                if (x > 0 && a[i - 1] < l || x < W - 1 && a[i + 1] < l || i >= W && a[i - W] < l || i < N - W && a[i + W] < l
                    || i >= Layer && a[i - Layer] < l || i < N - Layer && a[i + Layer] < l) queue.Enqueue(i);
            }
            Spread(cells, a);
        }
        for (var i = 0; i < N; i++)
        {
            var e = Blocks.Emits(cells[i]);
            if (e == 0) continue;
            var (x, y, z) = Where(i);
            foreach (var d in Sides)
            {
                if (!Inside(x + d.X, y + d.Y, z + d.Z)) continue;
                var n = At(x + d.X, y + d.Y, z + d.Z);
                if (Blocks.Opaque(cells[n]) || to.Glow[n] >= e - 1) continue;
                to.Glow[n] = (byte)(e - 1);
                queue.Enqueue(n);
            }
        }
        Spread(cells, to.Glow);
    }

    private void Spread(byte[] cells, byte[] a)
    {
        while (queue.TryDequeue(out var i))
        {
            int l = a[i];
            if (l < 2) continue;
            int x = i % W, z = i / W % D;
            if (x > 0) Go(i - 1);
            if (x < W - 1) Go(i + 1);
            if (z > 0) Go(i - W);
            if (z < D - 1) Go(i + W);
            if (i >= Layer) Go(i - Layer);
            if (i < N - Layer) Go(i + Layer);
            void Go(int n)
            {
                var b = cells[n];
                if (Blocks.Opaque(b)) return;
                var v = l - (b == Blocks.Leaves ? 2 : 1);
                if (a[n] >= v) return;
                a[n] = (byte)v;
                queue.Enqueue(n);
            }
        }
    }

    // ---------- Space ----------

    public const double HalfWide = .3, HalfTall = .87;

    /// <summary>Whether a player centred here would be inside a block.</summary>
    public bool Blocked(double px, double py, double pz)
    {
        int x1 = (int)Math.Floor(px + HalfWide), y1 = (int)Math.Floor(py + HalfTall), z1 = (int)Math.Floor(pz + HalfWide);
        for (var x = (int)Math.Floor(px - HalfWide); x <= x1; x++)
        for (var z = (int)Math.Floor(pz - HalfWide); z <= z1; z++)
        for (var y = (int)Math.Floor(py - HalfTall); y <= y1; y++)
            if (Solid(x, y, z)) return true;
        return false;
    }

    /// <summary>The first solid block along a ray, ignoring cell <paramref name="skip"/>.</summary>
    public Hit? Cast(double ox, double oy, double oz, double dx, double dy, double dz, double max, int skip = -1)
    {
        int x = (int)Math.Floor(ox), y = (int)Math.Floor(oy), z = (int)Math.Floor(oz);
        int sx = dx > 0 ? 1 : -1, sy = dy > 0 ? 1 : -1, sz = dz > 0 ? 1 : -1;
        double tdx = Math.Abs(1 / dx), tdy = Math.Abs(1 / dy), tdz = Math.Abs(1 / dz);
        double tx = (dx > 0 ? x + 1 - ox : ox - x) * tdx, ty = (dy > 0 ? y + 1 - oy : oy - y) * tdy, tz = (dz > 0 ? z + 1 - oz : oz - z) * tdz;
        if (dx == 0) tx = double.MaxValue;
        if (dy == 0) ty = double.MaxValue;
        if (dz == 0) tz = double.MaxValue;
        while (true)
        {
            int nx = 0, ny = 0, nz = 0;
            double t;
            if (tx < ty && tx < tz) { t = tx; x += sx; tx += tdx; nx = -sx; }
            else if (ty < tz) { t = ty; y += sy; ty += tdy; ny = -sy; }
            else { t = tz; z += sz; tz += tdz; nz = -sz; }
            if (!(t <= max)) return null;
            if (Solid(x, y, z) && At(x, y, z) != skip) return new Hit(x, y, z, nx, ny, nz, t);
        }
    }
}
