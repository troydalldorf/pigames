using System.Drawing;
using Core.Display;

namespace PacificWings.Bits;

/// <summary>
/// The scrolling sea or land under the planes. Midway keeps today's hand-placed islands on a
/// 256-row loop. The other sectors generate theirs from noise, one world row at a time, cached:
/// coral shallows, storm whitecaps, an atoll lagoon, open convoy water, jungle and lava, a grey fleet sea.
/// </summary>
internal sealed class Terrain
{
    private const int Period = 256;
    private static readonly Color Deep = Color.FromArgb(8, 46, 77);
    private static readonly Color Swell = Color.FromArgb(13, 61, 89);
    private static readonly Color Ripple = Color.FromArgb(24, 79, 99);
    private static readonly Color Reef = Color.FromArgb(20, 90, 105);
    private static readonly Color Shoal = Color.FromArgb(44, 117, 117);
    private static readonly Color Sand = Color.FromArgb(156, 145, 99);
    private static readonly Color Grass = Color.FromArgb(68, 105, 70);
    private static readonly Color Trees = Color.FromArgb(38, 85, 64);
    private static readonly float[][] MidwayRows = BuildMidway();
    private readonly Dictionary<int, float[]> cache = new();
    private SectorStyle style = SectorStyle.Midway;
    private int tick;

    /// <summary>Rows scrolled so far; goes down again on the run home.</summary>
    public int Scroll { get; private set; }
    /// <summary>1 flying north (the map moves down the screen), -1 on the run home.</summary>
    public int Direction { get; set; } = 1;
    public int Tick => tick;

    public SectorStyle Style
    {
        get => style;
        set
        {
            if (style == value) return;
            style = value;
            cache.Clear();
        }
    }

    public void Update()
    {
        if (++tick % 2 == 0) Scroll += Direction;
    }

    /// <summary>Is the map under this screen pixel land (for bombs instead of torpedoes)?</summary>
    public bool IsLand(int x, int y)
    {
        var row = Row(y - Scroll);
        var i = Math.Clamp(x, 0, 63) * 3;
        return row[i + 1] > row[i + 2] + 0.02f || row[i] > 0.5f;
    }

    public void Draw(LitCanvas canvas)
    {
        var buf = canvas.Buf;
        for (int y = 0; y < 64; y++)
        {
            var row = Row(y - Scroll);
            Array.Copy(row, 0, buf, y * 192, 192);
        }
        if (style == SectorStyle.Ember)
        {
            // Lava rivers pulse.
            var pulse = 0.12f * MathF.Sin(tick / 6f);
            for (int i = 0; i < buf.Length; i += 3)
                if (buf[i] > 0.95f && buf[i + 2] < 0.2f) buf[i + 1] += pulse;
        }
    }

    private float[] Row(int worldRow)
    {
        if (style == SectorStyle.Midway) return MidwayRows[((worldRow % Period) + Period) % Period];
        if (cache.TryGetValue(worldRow, out var row)) return row;
        if (cache.Count > 600) cache.Clear();
        row = new float[192];
        for (int x = 0; x < 64; x++)
        {
            var (r, g, b) = Generate(x, worldRow);
            row[x * 3] = r / 255f;
            row[x * 3 + 1] = g / 255f;
            row[x * 3 + 2] = b / 255f;
        }
        cache[worldRow] = row;
        return row;
    }

    private (int, int, int) Generate(int x, int wy)
    {
        var h = Noise.Hash(x >> 1, wy);
        var fine = Noise.Hash(x, wy * 7 + 3);
        switch (style)
        {
            case SectorStyle.Coral:
            {
                var n = Noise.Fbm(x * 0.07f, wy * 0.07f);
                if (n > 0.8f) return (190, 180, 130);
                if (n > 0.64f) return fine > 0.993f ? (210, 110, 100) : ((int)(40 + n * 60), (int)(120 + n * 40), 130);
                if (n > 0.56f) return (22, 98, 118);
                return h > 0.93f ? (18, 80, 104) : (10, 64, 92);
            }
            case SectorStyle.Typhoon:
                if (fine > 0.985f) return (150, 170, 170);
                return h > 0.93f ? (34, 58, 66) : (20, 40, 50);
            case SectorStyle.Atoll:
            {
                var ring = MathF.Abs(Noise.Fbm(x * 0.03f + 9, wy * 0.03f) - 0.5f);
                if (ring < 0.03f) return fine > 0.85f ? (38, 85, 64) : (156, 145, 99);
                if (ring < 0.05f) return (44, 117, 117);
                return h > 0.93f ? (14, 56, 86) : (8, 40, 70);
            }
            case SectorStyle.Convoy:
                return h > 0.93f ? (18, 68, 98) : (10, 52, 84);
            case SectorStyle.Ember:
            {
                var e = Noise.Fbm(x * 0.05f + 3, wy * 0.05f);
                if (e > 0.42f)
                {
                    var river = MathF.Abs(Noise.Fbm(x * 0.09f, wy * 0.03f + 50) - 0.5f);
                    if (river < 0.013f) return (255, 110, 30);
                    if (e > 0.62f) return (45, 38, 36);
                    return fine > 0.7f ? (30, 70, 40) : (48, 92, 52);
                }
                if (e > 0.38f) return (150, 135, 95);
                return h > 0.93f ? (20, 58, 70) : (12, 44, 60);
            }
            default: // Iron Tide
            {
                var isl = Noise.Fbm(x * 0.055f + 40, wy * 0.045f);
                if (isl > 0.88f) return (68, 105, 70);
                if (isl > 0.84f) return (156, 145, 99);
                if (isl > 0.81f) return (44, 117, 117);
                return h > 0.93f ? (24, 52, 66) : (14, 38, 55);
            }
        }
    }

    private static float[][] BuildMidway()
    {
        var map = new Color[Period, 64];
        var random = new Random(1942);
        for (int y = 0; y < Period; y++)
        for (int x = 0; x < 64; x++)
            map[y, x] = Deep;
        for (int i = 0; i < 640; i++)
        {
            int x = random.Next(64), y = random.Next(Period);
            int end = Math.Min(64, x + random.Next(2, 8));
            for (int dx = x; dx < end; dx++) map[y, dx] = Swell;
            if (i % 4 == 0) map[y, x] = Ripple;
        }
        void Island(int cx, int cy, int rx, int ry)
        {
            for (int y = Math.Max(0, cy - ry - 4); y < Math.Min(Period, cy + ry + 5); y++)
            for (int x = Math.Max(0, cx - rx - 4); x < Math.Min(64, cx + rx + 5); x++)
            {
                double dx = (x - cx) / (double)rx, dy = (y - cy) / (double)ry;
                double d = dx * dx + dy * dy + 0.12 * Math.Sin(y * 0.65) + 0.10 * Math.Sin(x * 0.55 + y * 0.22);
                if (d < 1.4)
                    map[y, x] = d switch { > 1.12 => Reef, > 0.93 => Shoal, > 0.66 => Sand, _ => Grass };
            }
            for (int i = 0; i < rx; i++)
            {
                int x = cx + random.Next(-rx / 2, rx / 2 + 1), y = cy + random.Next(-ry / 2, ry / 2 + 1);
                if (x < 1 || x > 62 || map[y, x] != Grass) continue;
                map[y, x - 1] = map[y - 1, x] = map[y, x + 1] = map[y + 1, x] = Trees;
            }
        }
        Island(1, 27, 9, 15);
        Island(8, 45, 3, 5);
        Island(65, 104, 10, 19);
        Island(57, 124, 3, 7);
        Island(-3, 199, 14, 21);
        Island(8, 227, 3, 4);

        var rows = new float[Period][];
        for (int y = 0; y < Period; y++)
        {
            rows[y] = new float[192];
            for (int x = 0; x < 64; x++)
            {
                var c = map[y, x];
                rows[y][x * 3] = c.R / 255f;
                rows[y][x * 3 + 1] = c.G / 255f;
                rows[y][x * 3 + 2] = c.B / 255f;
            }
        }
        return rows;
    }
}

/// <summary>Cheap value noise for terrain and clouds.</summary>
internal static class Noise
{
    public static float Hash(int x, int y)
    {
        var n = x * 374761393 + y * 668265263;
        n = (n ^ (int)((uint)n >> 13)) * 1274126177;
        return (uint)(n ^ (int)((uint)n >> 16)) / 4294967296f;
    }

    public static float Value(float x, float y)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        float fx = x - xi, fy = y - yi, u = fx * fx * (3 - 2 * fx), v = fy * fy * (3 - 2 * fy);
        float a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
        return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
    }

    public static float Fbm(float x, float y) =>
        Value(x, y) * 0.62f + Value(x * 2.1f + 7, y * 2.1f) * 0.27f + Value(x * 4.3f, y * 4.3f + 3) * 0.11f;
}
