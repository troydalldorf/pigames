namespace Kartwheel.Bits;

public enum Surface : byte { Grass, Road, Kerb, Pad, Dirt, Wall, Water, Lava, Shortcut }

public enum Skyline { Hills, Volcano, Peaks, City, Spires, Void }

public enum DecorKind { Tree, Palm, Rock, Pine, Lamp, Spire, Pylon, Pillar, Post }

public readonly record struct Decor(float X, float Y, DecorKind Kind, float Size);

/// <summary>How a track looks and behaves, apart from its shape.</summary>
public sealed record Theme(
    int Sky0, int Sky1, int Haze, int Hill1, int Hill2,
    int Ground1, int Ground2, int Road, int Kerb1, int Kerb2, int Dirt,
    Skyline Skyline, DecorKind Decor, int DecorCount,
    bool Night = false, float Grip = 1f, bool KerbsGlow = false);

/// <summary>One course: a closed spline through <see cref="Points"/> on a 512×512 floor.</summary>
public sealed record TrackDef(
    string Key, string Name, Theme Theme, float[][] Points, float HalfWidth,
    float[] Pads, float[] Crates, float[]? Shortcut = null, bool Arena = false)
{
    public bool Ice => Theme.Grip < 1f;
}

/// <summary>
/// A course built in code: the centre line resampled every 3 units, and a 512×512 map of surfaces
/// and colours. The floor view reads one texel per panel pixel; the karts read the surface under them.
/// </summary>
public sealed class Track
{
    public const int Size = 512;
    public const float Spacing = 3f;

    public readonly TrackDef Def;
    public readonly int N;
    public readonly float[] CX, CY, CA;
    public readonly float Length;
    public readonly Surface[] Surf = new Surface[Size * Size];
    public readonly int[] Tex = new int[Size * Size];
    public readonly float[] Dist = new float[Size * Size];
    public readonly List<Decor> Decor = new();
    public readonly List<(float X, float Y)> CrateSpots = new();
    public readonly (float X1, float Y1, float X2, float Y2)? ShortcutLine;
    /// <summary>How far ahead (in centre-line samples) a kart's progress may jump when it rejoins the road.</summary>
    public readonly int SkipWindow;

    public Theme Theme => Def.Theme;
    public bool Arena => Def.Arena;
    public float HalfWidth => Def.HalfWidth;

    public Track(TrackDef def)
    {
        Def = def;
        var rng = new Random(def.Key.GetHashCode() & 0xffff ^ 7919);
        Array.Fill(Dist, 99f);
        if (def.Arena)
        {
            N = 1;
            CX = new[] { 256f };
            CY = new[] { 256f };
            CA = new[] { 0f };
            Length = 1;
            BuildArena(rng);
            return;
        }

        // Catmull-Rom through the points, then resampled by arc length.
        var raw = new List<(float X, float Y)>();
        var p = def.Points;
        var n = p.Length;
        for (var i = 0; i < n; i++)
        {
            float[] p0 = p[(i + n - 1) % n], p1 = p[i], p2 = p[(i + 1) % n], p3 = p[(i + 2) % n];
            for (var s = 0; s < 40; s++)
            {
                float t = s / 40f, t2 = t * t, t3 = t2 * t;
                float At(int j) => .5f * (2 * p1[j] + (p2[j] - p0[j]) * t + (2 * p0[j] - 5 * p1[j] + 4 * p2[j] - p3[j]) * t2 + (3 * p1[j] - p0[j] - 3 * p2[j] + p3[j]) * t3);
                raw.Add((At(0), At(1)));
            }
        }
        var cum = new float[raw.Count + 1];
        for (var i = 1; i <= raw.Count; i++)
        {
            var a = raw[i - 1];
            var b = raw[i % raw.Count];
            cum[i] = cum[i - 1] + MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        }
        Length = cum[raw.Count];
        N = (int)MathF.Round(Length / Spacing);
        CX = new float[N];
        CY = new float[N];
        CA = new float[N];
        var sg = 0;
        for (var k = 0; k < N; k++)
        {
            var d = k * Length / N;
            while (cum[sg + 1] < d) sg++;
            var a = raw[sg];
            var b = raw[(sg + 1) % raw.Count];
            var t = (d - cum[sg]) / Math.Max(1e-4f, cum[sg + 1] - cum[sg]);
            CX[k] = a.X + (b.X - a.X) * t;
            CY[k] = a.Y + (b.Y - a.Y) * t;
        }
        for (var k = 0; k < N; k++)
            CA[k] = MathF.Atan2(CY[(k + 1) % N] - CY[(k + N - 1) % N], CX[(k + 1) % N] - CX[(k + N - 1) % N]);

        if (def.Shortcut is { } sc)
        {
            int a = NearestAnywhere(sc[0], sc[1]), b = NearestAnywhere(sc[2], sc[3]);
            ShortcutLine = (CX[a], CY[a], CX[b], CY[b]);
            SkipWindow = (b - a + N) % N + 20;
        }
        else SkipWindow = 60;
        BuildFloor(rng);
        foreach (var f in def.Crates)
        {
            var k = (int)(f * N) % N;
            foreach (var l in new[] { -.66f, -.22f, .22f, .66f }) CrateSpots.Add(Side(k, l * HalfWidth));
        }
        BuildDecor(rng);
    }

    private int NearestAnywhere(float x, float y)
    {
        var bi = 0;
        var best = float.MaxValue;
        for (var j = 0; j < N; j++)
        {
            var e = (CX[j] - x) * (CX[j] - x) + (CY[j] - y) * (CY[j] - y);
            if (e < best) { best = e; bi = j; }
        }
        return bi;
    }

    public (float X, float Y) Side(int k, float lateral) =>
        (CX[k] - MathF.Sin(CA[k]) * lateral, CY[k] + MathF.Cos(CA[k]) * lateral);

    public Surface SurfaceAt(float x, float y)
    {
        if (x < 0 || y < 0 || x >= Size || y >= Size) return Arena ? Surface.Wall : Outside;
        return Surf[(int)y * Size + (int)x];
    }

    private Surface Outside => Theme.Decor == DecorKind.Post ? Surface.Water : Def.Key == "glass" ? Surface.Wall : Surface.Grass;

    /// <summary>The centre-line sample nearest (x, y), searching a window around <paramref name="from"/>.</summary>
    public int Nearest(int from, float x, float y)
    {
        if (Arena) return 0;
        float best = float.MaxValue;
        var bi = from;
        for (var d = -6; d <= 18; d++)
        {
            var j = ((from + d) % N + N) % N;
            var e = (CX[j] - x) * (CX[j] - x) + (CY[j] - y) * (CY[j] - y);
            if (e < best) { best = e; bi = j; }
        }
        if (best <= 900) return bi;
        // Off the road (a shortcut, or lost on the grass): look further ahead.
        for (var d = 0; d < SkipWindow; d++)
        {
            var j = (from + d) % N;
            var e = (CX[j] - x) * (CX[j] - x) + (CY[j] - y) * (CY[j] - y);
            if (e < best) { best = e; bi = j; }
        }
        return bi;
    }

    /// <summary>Where grid slot <paramref name="slot"/> (0 at the front) starts, facing down the track.</summary>
    public (float X, float Y, float Ang, int Idx) Grid(int slot)
    {
        if (Arena)
        {
            var corners = new (float X, float Y)[] { (196, 196), (316, 316), (316, 196), (196, 316) };
            var c = corners[slot % 4];
            return (c.X, c.Y, MathF.Atan2(256 - c.Y, 256 - c.X), 0);
        }
        int row = slot >> 1, col = slot & 1;
        var k = ((N - 3 - row * 3 - col) % N + N) % N;
        var (x, y) = Side(k, (col == 0 ? -1 : 1) * HalfWidth * .45f);
        return (x, y, CA[k], k);
    }

    /// <summary>How sharply the track bends over the next <paramref name="ahead"/> samples, in radians.</summary>
    public float Bend(int k, int ahead)
    {
        var a = CA[k];
        var b = CA[(k + ahead) % N];
        return MathF.Abs(Wrap(b - a));
    }

    public static float Wrap(float a)
    {
        while (a > MathF.PI) a -= 2 * MathF.PI;
        while (a < -MathF.PI) a += 2 * MathF.PI;
        return a;
    }

    // ---------- Building the floor ----------

    private void BuildFloor(Random rng)
    {
        var hw = HalfWidth;
        var lat = new float[Size * Size];
        var near = new short[Size * Size];
        for (var k = 0; k < N; k++)
        {
            float x0 = CX[k], y0 = CY[k], r = hw + 12, sn = MathF.Sin(CA[k]), cs = MathF.Cos(CA[k]);
            for (var y = Math.Max(0, (int)(y0 - r)); y <= Math.Min(Size - 1, (int)(y0 + r)); y++)
            for (var x = Math.Max(0, (int)(x0 - r)); x <= Math.Min(Size - 1, (int)(x0 + r)); x++)
            {
                float dx = x + .5f - x0, dy = y + .5f - y0, d = MathF.Sqrt(dx * dx + dy * dy);
                var j = y * Size + x;
                if (d >= Dist[j]) continue;
                Dist[j] = d;
                near[j] = (short)k;
                lat[j] = -dx * sn + dy * cs;
            }
        }
        var th = Theme;
        var pads = Def.Pads.Select(f => (int)(f * N) % N).ToArray();
        for (var j = 0; j < Size * Size; j++)
        {
            float d = Dist[j];
            int k = near[j], x = j % Size, y = j / Size;
            var stripe = ((x + y) >> 3 & 1) == 1;
            if (d < hw - 1)
            {
                Surf[j] = Surface.Road;
                var n = rng.Next(10) - 5;
                Tex[j] = Pal.Rgb(Pal.R(th.Road) + n, Pal.G(th.Road) + n, Pal.B(th.Road) + n);
                if (Def.Key == "grid")
                {
                    if (Math.Abs(lat[j]) < .5f && (k >> 1) % 3 == 0) Tex[j] = Pal.Rgb(40, 120, 255) | Pal.Glow;
                }
                if (k < 2) Tex[j] = ((k + ((int)MathF.Floor(lat[j] + 20) >> 1)) & 1) == 1 ? Pal.Rgb(236, 236, 236) | Pal.Glow : Pal.Rgb(20, 20, 24);
                foreach (var pk in pads)
                {
                    var o = ((k - pk) % N + N) % N;
                    if (o < 4 && Math.Abs(lat[j]) < hw * .5f)
                    {
                        Surf[j] = Surface.Pad;
                        Tex[j] = o | Pal.Live | Pal.Glow;
                    }
                }
            }
            else if (d < hw + .8f)
            {
                Surf[j] = Surface.Kerb;
                Tex[j] = ((k >> 1) & 1) == 1 ? th.Kerb1 : th.Kerb2;
                if (th.KerbsGlow) Tex[j] |= Pal.Glow;
            }
            else if (d < hw + 2.6f)
            {
                Surf[j] = Def.Key == "glass" ? Surface.Road : Surface.Dirt;
                Tex[j] = Pal.Mix(th.Dirt, Pal.Scale(th.Dirt, .8f), (float)rng.NextDouble() * .6f);
            }
            else Ground(j, x, y, d, stripe, rng);
        }
        if (ShortcutLine is { } s) PaintShortcut(s);
    }

    private void Ground(int j, int x, int y, float d, bool stripe, Random rng)
    {
        var th = Theme;
        Surf[j] = Surface.Grass;
        Tex[j] = stripe ? th.Ground1 : th.Ground2;
        switch (Def.Key)
        {
            case "tide" when d > HalfWidth + 9:
                Surf[j] = Surface.Water;
                Tex[j] = Pal.Live | Pal.Rgb(30, 100, 150);
                break;
            case "glass" when d < HalfWidth + 4.5f:
                Surf[j] = Surface.Road;
                Tex[j] = Pal.Rgb(70, 60, 86);
                break;
            case "glass":
                Surf[j] = Surface.Wall;
                var band = (int)(d - HalfWidth) % 6;
                Tex[j] = band < 2 ? Pal.Rgb(190, 140, 230) : band < 4 ? Pal.Rgb(130, 84, 170) : Pal.Rgb(96, 60, 130);
                break;
            case "cinder" when d > HalfWidth + 4:
                var crack = MathF.Abs(MathF.Sin(x * .07f + MathF.Sin(y * .045f) * 2.2f) + MathF.Sin(y * .05f + x * .01f) * .4f);
                if (crack < .09f)
                {
                    Surf[j] = Surface.Lava;
                    Tex[j] = Pal.Live | Pal.Glow;
                }
                break;
            case "grid":
                Tex[j] = x % 16 == 0 || y % 16 == 0 ? Pal.Rgb(18, 30, 90) | Pal.Glow : Pal.Rgb(0, 0, 0);
                break;
            case "neon":
                Tex[j] = (x % 24 < 2 || y % 24 < 2) ? Pal.Rgb(40, 30, 70) : stripe ? th.Ground1 : th.Ground2;
                break;
            case "frost":
                if (rng.Next(23) == 0) Tex[j] = Pal.Rgb(200, 214, 232);
                break;
        }
    }

    private void PaintShortcut((float X1, float Y1, float X2, float Y2) s)
    {
        float dx = s.X2 - s.X1, dy = s.Y2 - s.Y1, len2 = dx * dx + dy * dy;
        int x0 = (int)Math.Min(s.X1, s.X2) - 6, x1 = (int)Math.Max(s.X1, s.X2) + 6;
        int y0 = (int)Math.Min(s.Y1, s.Y2) - 6, y1 = (int)Math.Max(s.Y1, s.Y2) + 6;
        for (var y = Math.Max(0, y0); y <= Math.Min(Size - 1, y1); y++)
        for (var x = Math.Max(0, x0); x <= Math.Min(Size - 1, x1); x++)
        {
            var t = Math.Clamp(((x - s.X1) * dx + (y - s.Y1) * dy) / len2, 0, 1);
            float px = s.X1 + dx * t - x, py = s.Y1 + dy * t - y;
            var j = y * Size + x;
            if (px * px + py * py > 16 || Surf[j] is Surface.Road or Surface.Kerb or Surface.Pad) continue;
            Surf[j] = Surface.Shortcut;
            Tex[j] = Pal.Live | Pal.Rgb(176, 150, 100);
        }
    }

    private void BuildArena(Random rng)
    {
        // A walled bowl, 160 across, with four pillars to hide behind and lantern-coloured tiles.
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var j = y * Size + x;
            int ax = Math.Abs(x - 256), ay = Math.Abs(y - 256);
            var inside = ax < 80 && ay < 80;
            var pillar = 99;
            foreach (var (px, py) in new[] { (226, 226), (286, 226), (226, 286), (286, 286) })
                pillar = Math.Min(pillar, (x - px) * (x - px) + (y - py) * (y - py));
            if (!inside || pillar < 64)
            {
                // Dark beyond the walls, so the bowl's edge reads clearly; a thin glowing rim on walls and pillars.
                Surf[j] = Surface.Wall;
                Tex[j] = ((x >> 3) + (y >> 3) & 1) == 1 ? Pal.Rgb(22, 14, 28) : Pal.Rgb(30, 20, 36);
                var rim = inside ? pillar >= 36 : ax < 82 && ay < 82;
                if (rim) Tex[j] = Pal.Rgb(255, 150, 40) | Pal.Glow;
                continue;
            }
            Surf[j] = Surface.Road;
            var tile = ((x >> 4) + (y >> 4) & 1) == 1;
            var n = rng.Next(6);
            Tex[j] = tile ? Pal.Rgb(64 + n, 58 + n, 70 + n) : Pal.Rgb(52 + n, 48 + n, 60 + n);
            if (x % 16 == 0 || y % 16 == 0) Tex[j] = Pal.Rgb(36, 30, 40);
            Dist[j] = 0;
        }
        foreach (var (x, y) in new[] { (256, 256), (206, 256), (306, 256), (256, 206), (256, 306), (200, 200), (312, 200), (200, 312), (312, 312) })
            CrateSpots.Add((x, y));
        for (var i = 0; i < 16; i++)
        {
            var a = i * MathF.PI / 8;
            Decor.Add(new(256 + MathF.Cos(a) * 118, 256 + MathF.Sin(a) * 118, DecorKind.Lamp, 3));
        }
    }

    private void BuildDecor(Random rng)
    {
        var kind = Theme.Decor;
        if (kind is DecorKind.Lamp or DecorKind.Pylon)
        {
            // In rows along the road, alternating sides.
            for (var k = 0; k < N; k += 9)
            {
                var side = (k / 9 & 1) == 0 ? 1 : -1;
                var (x, y) = Side(k, side * (HalfWidth + 3.5f));
                Decor.Add(new(x, y, kind, kind == DecorKind.Lamp ? 3.2f : 2.6f));
            }
            if (kind == DecorKind.Lamp) return;
        }
        for (var t = 0; t < 8000 && Decor.Count < Theme.DecorCount; t++)
        {
            float x = 12 + (float)rng.NextDouble() * 488, y = 12 + (float)rng.NextDouble() * 488;
            var j = (int)y * Size + (int)x;
            if (Dist[j] < HalfWidth + 9 || Surf[j] is Surface.Water or Surface.Lava or Surface.Shortcut) continue;
            if (Decor.Any(q => (q.X - x) * (q.X - x) + (q.Y - y) * (q.Y - y) < 81)) continue;
            var k2 = kind == DecorKind.Pylon ? DecorKind.Spire : kind;
            Decor.Add(new(x, y, k2, 3f + (float)rng.NextDouble() * 2.2f));
        }
    }

    // ---------- The courses ----------

    private static float[][] Pts(params int[] xy) => Enumerable.Range(0, xy.Length / 2).Select(i => new float[] { xy[2 * i], xy[2 * i + 1] }).ToArray();

    private static int H(string s) => Pal.Hex(s);

    public static readonly TrackDef Orchard = new("orchard", "ORCHARD LOOP",
        new Theme(H("285cc8"), H("b0d6f0"), H("96bac8"), H("466080"), H("306e46"),
            H("2c7a34"), H("368a3c"), H("4a4852"), H("d42c28"), H("e4e4e4"), H("80623e"),
            Skyline.Hills, DecorKind.Tree, 70),
        Pts(90, 250, 110, 120, 200, 70, 300, 110, 330, 200, 420, 170, 450, 300, 380, 420, 250, 440, 200, 350, 120, 400),
        7f, new[] { .2f, .57f }, new[] { .3f, .66f, .9f });

    public static readonly TrackDef Tidewater = new("tide", "TIDEWATER",
        new Theme(H("3c82d2"), H("c8e6f5"), H("a0c8dc"), H("5a7896"), H("c8b48a"),
            H("c4aa6e"), H("baa064"), H("56525c"), H("2a6ad8"), H("e8e8e8"), H("b49a68"),
            Skyline.Hills, DecorKind.Post, 40),
        Pts(90, 90, 420, 80, 460, 250, 420, 430, 90, 440, 60, 330, 180, 300, 185, 215, 60, 190),
        6.5f, new[] { .12f, .45f }, new[] { .25f, .55f, .8f }, new float[] { 60, 325, 60, 195 });

    public static readonly TrackDef Cinder = new("cinder", "CINDER PASS",
        new Theme(H("280a0a"), H("963220"), H("5a2418"), H("1e1414"), H("3a2018"),
            H("281c1a"), H("30201c"), H("463e3c"), H("ff7a1a"), H("1a1414"), H("4a3428"),
            Skyline.Volcano, DecorKind.Rock, 45, KerbsGlow: true),
        Pts(70, 80, 250, 60, 300, 150, 200, 210, 330, 260, 450, 200, 470, 330, 350, 450, 150, 460, 60, 350, 150, 250, 60, 180),
        6.5f, new[] { .35f, .7f }, new[] { .2f, .5f, .85f });

    public static readonly TrackDef Glass = new("glass", "GLASS CANYON",
        new Theme(H("3a1a5a"), H("f0a0d0"), H("b48cc8"), H("5a3a7a"), H("7a4a9a"),
            H("5a3a7a"), H("5a3a7a"), H("4e465a"), H("ff4fa0"), H("f2e0ff"), H("6a5a7a"),
            Skyline.Peaks, DecorKind.Tree, 0),
        Pts(90, 60, 400, 60, 440, 110, 400, 160, 160, 160, 120, 210, 160, 260, 400, 260, 440, 310, 400, 360, 130, 370, 50, 340, 35, 220, 45, 110),
        5.5f, new[] { .07f, .3f, .5f, .7f, .87f }, new[] { .18f, .42f, .62f, .8f });

    public static readonly TrackDef Frostline = new("frost", "FROSTLINE",
        new Theme(H("5a82be"), H("bed2e6"), H("a6b8cc"), H("8296b4"), H("aabed6"),
            H("96aac3"), H("8ca0b9"), H("5f7389"), H("3a7ae8"), H("e8f0ff"), H("7a8ca0"),
            Skyline.Peaks, DecorKind.Pine, 80, Grip: .07f),
        Pts(100, 100, 300, 60, 420, 120, 380, 220, 450, 330, 380, 440, 220, 400, 160, 300, 60, 260),
        7.5f, new[] { .25f, .7f }, new[] { .15f, .5f, .8f });

    public static readonly TrackDef NeonHarbor = new("neon", "NEON HARBOR",
        new Theme(H("05050f"), H("281a46"), H("140f24"), H("1a1430"), H("281e46"),
            H("0e101e"), H("10121f"), H("1e1e2c"), H("ff4fa0"), H("33d6ff"), H("26222e"),
            Skyline.City, DecorKind.Lamp, 0, Night: true, KerbsGlow: true),
        Pts(80, 80, 430, 80, 440, 200, 300, 220, 290, 320, 440, 340, 430, 440, 80, 440, 60, 260),
        6.5f, new[] { .1f, .52f }, new[] { .3f, .6f, .85f });

    public static readonly TrackDef StormSpire = new("storm", "STORM SPIRE",
        new Theme(H("0f121c"), H("373c4a"), H("282c38"), H("1e2230"), H("2a3040"),
            H("22282e"), H("262c32"), H("32343c"), H("ffe040"), H("1a1a1a"), H("383028"),
            Skyline.Spires, DecorKind.Spire, 40, Night: true, KerbsGlow: true),
        Pts(250, 40, 440, 120, 460, 260, 330, 250, 300, 330, 440, 400, 300, 470, 100, 440, 60, 300, 200, 280, 180, 180, 60, 150, 120, 60),
        6f, new[] { .15f, .62f }, new[] { .25f, .5f, .78f });

    public static readonly TrackDef MidnightGrid = new("grid", "MIDNIGHT GRID",
        new Theme(H("000000"), H("0a0a1e"), H("06060e"), H("101030"), H("000000"),
            H("000000"), H("000000"), H("0a0a10"), H("ff5b1f"), H("ff5b1f"), H("14141c"),
            Skyline.Void, DecorKind.Pylon, 20, KerbsGlow: true),
        Pts(70, 70, 440, 70, 450, 240, 330, 250, 320, 140, 200, 150, 190, 330, 440, 330, 450, 450, 70, 450, 60, 260),
        6.5f, new[] { .2f, .45f, .75f }, new[] { .1f, .38f, .62f, .88f });

    public static readonly TrackDef Bowl = new("bowl", "LANTERN BOWL",
        new Theme(H("1a0e2a"), H("6a3a50"), H("40283a"), H("2a1a30"), H("3a2234"),
            H("000000"), H("000000"), H("403848"), H("ff9628"), H("ff9628"), H("403848"),
            Skyline.Hills, DecorKind.Pillar, 0),
        Array.Empty<float[]>(), 80, Array.Empty<float>(), Array.Empty<float>(), Arena: true);

    public static readonly TrackDef[] EmberCup = { Orchard, Tidewater, Cinder, Glass };
    public static readonly TrackDef[] StormCup = { Frostline, NeonHarbor, StormSpire, MidnightGrid };
    public static readonly TrackDef[] All = EmberCup.Concat(StormCup).ToArray();

    private static readonly Dictionary<string, Track> Built = new();

    /// <summary>Tracks take a moment to build, so each is built once and kept.</summary>
    public static Track Get(TrackDef def)
    {
        lock (Built)
        {
            if (!Built.TryGetValue(def.Key, out var t)) Built[def.Key] = t = new Track(def);
            return t;
        }
    }
}
