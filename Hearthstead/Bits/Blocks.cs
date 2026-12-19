namespace Hearthstead.Bits;

/// <summary>Block ids, how they behave, and their 16×16 textures with four smaller averaged copies each.</summary>
public static class Blocks
{
    public const byte Air = 0, Grass = 1, Dirt = 2, Stone = 3, Log = 4, Leaves = 5, Planks = 6, Sand = 7, Silver = 8, Gold = 9,
        Lantern = 10, Brick = 11, Moss = 13, Slate = 14, Crystal = 15, Cap = 16, Stem = 17, Hearth = 18;
    public const int Count = 19, T = 16, Stride = 5;

    /// <summary>The ores an order can ask for.</summary>
    public static readonly byte[] Ores = { Silver, Gold, Crystal };

    public static bool IsOre(byte b) => b is Silver or Gold or Crystal;
    public static bool Opaque(byte b) => b is not (Air or Leaves);
    public static int Emits(byte b) => b switch { Lantern or Hearth => 15, Crystal => 9, Cap => 8, Gold or Moss => 3, _ => 0 };
    public static string OreName(byte b) => b switch { Silver => "SILVER", Gold => "GOLD", _ => "CRYSTAL" };

    /// <summary>Seconds to dig through a block.</summary>
    public static readonly double[] Hard = { 0, .2, .2, .38, .3, .08, .3, .15, .3, .35, .15, .4, .1, .22, .35, .35, .15, .2, 1e9 };

    // Texture numbers.
    private const int GrassTop = 0, GrassSide = 1, DirtT = 2, StoneT = 3, Bark = 4, LogEnd = 5, LeafT = 6, PlankT = 7, SandT = 8, SilverT = 9, GoldT = 10,
        LampT = 11, LampCap = 12, BrickT = 13, MossT = 14, MossEdge = 15, SlateT = 16, CrystalT = 17, CapT = 18, StemT = 19, HearthT = 20;

    // The palettes come first: static fields are set in the order they're written.
    private readonly record struct Px(double R, double G, double B, double A = 1, double Glow = 0)
    {
        public Px Lit(double k) => this with { R = R * k, G = G * k, B = B * k };
    }

    private static readonly Px[] GrassC = { new(78, 148, 52), new(96, 172, 64), new(110, 186, 72), new(70, 134, 48), new(88, 160, 58) };
    private static readonly Px[] DirtC = { new(122, 86, 58), new(108, 74, 50), new(134, 96, 64), new(96, 66, 45) };
    private static readonly Px[] LeafC = { new(52, 120, 44), new(64, 140, 52), new(44, 104, 38), new(80, 156, 60) };
    private static readonly Px[] SandC = { new(222, 206, 150), new(210, 192, 136), new(232, 218, 166), new(200, 182, 128) };
    private static readonly Px[] BrickC = { new(160, 62, 46), new(146, 54, 40), new(176, 74, 52) };
    private static readonly Px[] SlateC = { new(66, 60, 86), new(58, 54, 78), new(74, 68, 96) };
    private static readonly Px[] MossC = { new(58, 40, 104), new(70, 48, 122), new(48, 34, 90), new(84, 56, 138) };
    private static readonly Px Spark = new(110, 245, 225, 1, 1);

    /// <summary>[block * 3 + face], face 0 top, 1 side, 2 bottom.</summary>
    public static readonly int[] Face = Faces();
    /// <summary>[texture][level]: level 0 is 16×16, level 4 is one pixel. Five floats a texel: r, g, b, alpha, glow.</summary>
    public static readonly float[][][] Tex = Build();
    /// <summary>Four paint splat shapes on a 16×16 face.</summary>
    public static readonly bool[][] Splats = BuildSplats();
    /// <summary>Digging cracks, five stages.</summary>
    public static readonly bool[][] Cracks = BuildCracks();

    /// <summary>The block's average side colour, 0..255.</summary>
    public static Rgb Average(byte b)
    {
        var t = Tex[Face[b * 3 + 1]][4];
        return new Rgb(t[0] * 255, t[1] * 255, t[2] * 255);
    }

    private static int[] Faces()
    {
        var f = new int[Count * 3];
        void Set(int b, int top, int side, int bottom) => (f[b * 3], f[b * 3 + 1], f[b * 3 + 2]) = (top, side, bottom);
        void All(int b, int t) => Set(b, t, t, t);
        Set(Grass, GrassTop, GrassSide, DirtT);
        All(Dirt, DirtT); All(Stone, StoneT); Set(Log, LogEnd, Bark, LogEnd); All(Leaves, LeafT); All(Planks, PlankT); All(Sand, SandT);
        All(Silver, SilverT); All(Gold, GoldT); Set(Lantern, LampCap, LampT, LampCap); All(Brick, BrickT);
        Set(Moss, SlateT, MossEdge, MossT); All(Slate, SlateT); All(Crystal, CrystalT); All(Cap, CapT); All(Stem, StemT);
        Set(Hearth, LampCap, HearthT, LampCap);
        return f;
    }

    private static float[][][] Build()
    {
        var r = new Random(101);
        double U() => r.NextDouble();
        Px Pick(Px[] a) => a[r.Next(a.Length)];
        double J(double k = .1) => 1 - k / 2 + U() * k;
        Func<int, int, double> Field(int cells)
        {
            var g = Enumerable.Range(0, cells * cells).Select(_ => U()).ToArray();
            double S(double t) => t * t * (3 - 2 * t);
            return (x, y) =>
            {
                double fx = x / (double)T * cells, fy = y / (double)T * cells;
                int a = (int)fx, b = (int)fy;
                double sx = S(fx - a), sy = S(fy - b);
                double G(int p, int q) => g[q % cells * cells + p % cells];
                return (G(a, b) * (1 - sx) + G(a + 1, b) * sx) * (1 - sy) + (G(a, b + 1) * (1 - sx) + G(a + 1, b + 1) * sx) * sy;
            };
        }
        Func<int, int, Px> StoneF()
        {
            var a = Field(4);
            var b = Field(8);
            return (x, y) =>
            {
                var v = a(x, y) * .6 + b(x, y) * .4;
                var c = v < .32 ? 102 : v < .5 ? 115 : v < .68 ? 129 : 143;
                return new Px(c, c, c + 4).Lit(J());
            };
        }
        Func<int, int, Px> OreF(Px rim, Px core, double glow)
        {
            var stone = StoneF();
            var spots = Enumerable.Range(0, 5).Select(_ => (X: 2 + U() * 12, Y: 2 + U() * 12, R: 1.7 + U() * 1.2)).ToArray();
            return (x, y) =>
            {
                foreach (var s in spots)
                {
                    var d = Math.Sqrt((x + .5 - s.X) * (x + .5 - s.X) + (y + .5 - s.Y) * (y + .5 - s.Y));
                    if (d < s.R) return (d < s.R * .55 ? core : rim).Lit(J(.15)) with { Glow = glow };
                }
                return stone(x, y);
            };
        }
        int[] Fringe() => Enumerable.Range(0, T).Select(_ => 2 + r.Next(3)).ToArray();
        double Mid(int x, int y) => Math.Sqrt((x - 7.5) * (x - 7.5) + (y - 7.5) * (y - 7.5));

        var edge = Fringe();
        var mossEdge = Fringe();
        var barkK = Enumerable.Range(0, T).Select(_ => .85 + U() * .25).ToArray();
        var barkG = Enumerable.Range(0, T).Select(_ => U() < .28).ToArray();
        var plankK = Enumerable.Range(0, T).Select(_ => .9 + U() * .12).ToArray();
        var bricks = Enumerable.Range(0, 20).Select(_ => Pick(BrickC)).ToArray();
        Px DirtAt() => U() < .05 ? new Px(150, 140, 128) : Pick(DirtC).Lit(J());
        Px GrassAt() => U() < .06 ? new Px(132, 202, 86) : Pick(GrassC).Lit(J());
        var defs = new Func<int, int, Px>[]
        {
            (_, _) => GrassAt(),
            (x, y) => y < edge[x] ? GrassAt() : y == edge[x] && U() < .5 ? new Px(66, 112, 42) : DirtAt(),
            (_, _) => DirtAt(),
            StoneF(),
            (x, _) => (barkG[x] ? new Px(68, 48, 30) : new Px(106, 79, 50)).Lit(barkK[x] * J()),
            (x, y) => Mid(x, y) > 6.6 ? new Px(92, 68, 44).Lit(J(.15)) : ((int)(Mid(x, y) * 1.25) % 2 == 1 ? new Px(180, 144, 96) : new Px(152, 116, 74)).Lit(J(.08)),
            (_, _) => U() < .22 ? new Px(0, 0, 0, 0) : Pick(LeafC).Lit(J(.14)),
            (x, y) => (y & 3) == 3 ? new Px(112, 80, 48) : x == ((y >> 2) * 7 + 3) % 16 ? new Px(128, 92, 56) : new Px(192, 148, 94).Lit(plankK[y] * J(.07)),
            (_, _) => Pick(SandC).Lit(J(.08)),
            OreF(new Px(176, 188, 208), new Px(240, 246, 255), .6),
            OreF(new Px(224, 162, 26), new Px(255, 228, 96), .75),
            (x, y) => x < 2 || x > 13 || y < 2 || y > 13 ? x == 0 || y == 0 ? new Px(86, 80, 70) : new Px(52, 48, 44)
                : x is 7 or 8 || y is 7 or 8 ? new Px(44, 40, 38) : Mid(x, y) < 3.6 ? new Px(255, 228, 150, 1, 1) : new Px(255, 168, 70, 1, 1),
            (x, y) => Mid(x, y) < 2.2 ? new Px(255, 210, 120, 1, 1) : Mid(x, y) < 4 ? new Px(96, 88, 76) : x == 0 || y == 0 ? new Px(86, 80, 70) : new Px(58, 54, 48),
            (x, y) =>
            {
                int row = y >> 2, off = row % 2 * 4;
                return (y & 3) == 3 || ((x + off) & 7) == 7 ? new Px(188, 180, 168).Lit(J(.08)) : bricks[row * 3 + ((x + off) >> 3)].Lit(J());
            },
            (_, _) => U() < .09 ? Spark : Pick(MossC).Lit(J()),
            (x, y) => y < mossEdge[x] ? U() < .12 ? Spark : new Px(78, 52, 130) : Pick(SlateC).Lit(J()),
            (x, y) => (y + (x >> 3) * 2) % 5 == 0 ? new Px(42, 38, 60) : Pick(SlateC).Lit(J()),
            (x, y) => (x + y) % 8 == 0 || (x - y + 16) % 8 == 0 ? new Px(214, 255, 250, 1, 1) : (x + y) % 8 < 4 ? new Px(70, 214, 220, 1, .9) : new Px(40, 150, 190, 1, .8),
            (x, y) => Math.Sqrt((x % 8 - 3.5) * (x % 8 - 3.5) + (y % 8 - 3.5) * (y % 8 - 3.5)) < 2 ? new Px(255, 214, 240, 1, 1) : new Px(226, 70, 150, 1, .55).Lit(J(.15)),
            (x, _) => new Px(196, 180, 206).Lit(x % 4 == 0 ? .75 : J()),
            (x, y) =>
            {
                if (x < 2 || x > 13 || y > 13 || y < 2) return new Px(112, 98, 92).Lit(J(.2));
                var h = 12 - Math.Abs(x - 7.5) * 1.5;
                return 14 - y < h ? 14 - y < h * .5 ? new Px(255, 236, 150, 1, 1) : new Px(255, 130, 40, 1, 1) : new Px(40, 14, 10);
            },
        };
        return defs.Select(Levels).ToArray();
    }

    private static float[][] Levels(Func<int, int, Px> at)
    {
        var l0 = new float[T * T * Stride];
        for (var y = 0; y < T; y++)
        for (var x = 0; x < T; x++)
        {
            var c = at(x, y);
            var k = (y * T + x) * Stride;
            l0[k] = (float)(c.R / 255);
            l0[k + 1] = (float)(c.G / 255);
            l0[k + 2] = (float)(c.B / 255);
            l0[k + 3] = (float)c.A;
            l0[k + 4] = (float)c.Glow;
        }
        var levels = new List<float[]> { l0 };
        for (var n = T; n > 1; n /= 2)
        {
            var p = levels[^1];
            var m = n / 2;
            var o = new float[m * m * Stride];
            for (var y = 0; y < m; y++)
            for (var x = 0; x < m; x++)
            {
                float r = 0, g = 0, b = 0, a = 0, e = 0;
                for (var i = 0; i < 4; i++)
                {
                    var k = ((y * 2 + i / 2) * n + x * 2 + i % 2) * Stride;
                    var al = p[k + 3];
                    r += p[k] * al; g += p[k + 1] * al; b += p[k + 2] * al; a += al; e += p[k + 4];
                }
                var q = (y * m + x) * Stride;
                if (a > 0) (o[q], o[q + 1], o[q + 2]) = (r / a, g / a, b / a);
                o[q + 3] = a / 4;
                o[q + 4] = e / 4;
            }
            levels.Add(o);
        }
        return levels.ToArray();
    }

    private static bool[][] BuildSplats() => Enumerable.Range(0, 4).Select(n =>
    {
        var r = new Random(900 + n);
        var c = new List<(double X, double Y, double R)> { (8, 8, 5.2) };
        for (var i = 0; i < 7; i++)
        {
            double a = r.NextDouble() * Math.Tau, d = 4 + r.NextDouble() * 4;
            c.Add((8 + Math.Cos(a) * d, 8 + Math.Sin(a) * d, .8 + r.NextDouble() * 1.9));
        }
        return Enumerable.Range(0, 256).Select(i => c.Any(q => Math.Pow(i % 16 + .5 - q.X, 2) + Math.Pow(i / 16 + .5 - q.Y, 2) < q.R * q.R)).ToArray();
    }).ToArray();

    private static bool[][] BuildCracks()
    {
        var r = new Random(77);
        var c = Enumerable.Range(0, 5).Select(_ => new bool[256]).ToArray();
        for (var w = 0; w < 4; w++)
        {
            int x = 8, y = 8;
            for (var s = 0; s < 40; s++)
            {
                for (var k = Math.Min(4, s >> 3); k < 5; k++) c[k][y * 16 + x] = true;
                var d = r.Next(4);
                x = Math.Clamp(x + (d == 0 ? 1 : d == 1 ? -1 : 0), 0, 15);
                y = Math.Clamp(y + (d == 2 ? 1 : d == 3 ? -1 : 0), 0, 15);
            }
        }
        return c;
    }
}

/// <summary>A colour as 0..255 floats.</summary>
public readonly record struct Rgb(float R, float G, float B)
{
    public Rgb(double r, double g, double b) : this((float)r, (float)g, (float)b) { }
    public Rgb Times(double k) => new(R * k, G * k, B * k);
    public Rgb Mix(Rgb o, double t) => new(R + (o.R - R) * t, G + (o.G - G) * t, B + (o.B - B) * t);
}
