namespace LunarLander.Bits;

public enum MoonKind
{
    /// <summary>Gentle grey plains, wide pads: learn to fly.</summary>
    Basin,
    /// <summary>Jagged peaks and narrow pads.</summary>
    Ridge,
    /// <summary>An icy moon where the wind pushes you sideways.</summary>
    Frost,
    /// <summary>Basalt and lava: vents throw molten rock into the sky.</summary>
    Ember,
    /// <summary>Red mesas cut by a slot canyon with a x5 pad at the bottom.</summary>
    Canyon,
}

/// <summary>A flat landing pad. Both feet must come down inside it.</summary>
public sealed class Pad
{
    public float X;
    public int W;
    public float Y;
    public int Mult;
    public float Center => Moon.Wrap(X + W / 2f);
}

/// <summary>A lava vent on the Ember moon: it glows for a second, then throws molten rock.</summary>
public sealed class Vent
{
    public float X, Y;
    public int Timer;
    public bool Warning => Timer <= LunarRules.VentWarnTicks;
}

/// <summary>
/// One moon: a wrapping heightmap 384 units round, its pads and its hazards, built from a seed so
/// that a retry, and the other player in a 2P game, get exactly the same ground. World y grows
/// downwards, like the screen; the sky's ceiling is at y = 12.
/// </summary>
public sealed class Moon
{
    public const int Width = 384;
    public const float Ceiling = 12;
    public const int Kinds = 5;

    private static readonly string[] Names = { "TRANQUIL BASIN", "JAGGED RIDGE", "FROST MOON", "EMBER MOON", "DEEP CANYON" };

    private readonly float[] h = new float[Width];

    public Moon(int index, int seed)
    {
        Index = index;
        Kind = (MoonKind)(index % Kinds);
        Round = index / Kinds;
        Name = Names[(int)Kind];
        Seed = seed;
        var r = new Random(seed);

        Gravity = Kind switch
        {
            MoonKind.Basin => 2.5f,
            MoonKind.Ridge => 2.8f,
            MoonKind.Frost => 2.4f,
            MoonKind.Ember => 3.1f,
            _ => 2.7f,
        } * (1 + 0.1f * Round);
        FuelMax = Math.Max(60, 100 - 10 * Round);

        (int Wave, float Amp)[] octaves = Kind switch
        {
            MoonKind.Basin => new[] { (192, 16f), (96, 11f), (48, 6f), (24, 3f), (8, 1f) },
            MoonKind.Ridge => new[] { (192, 26f), (96, 20f), (48, 14f), (24, 8f), (12, 5f), (6, 2.5f) },
            MoonKind.Frost => new[] { (192, 20f), (96, 13f), (48, 8f), (16, 3f), (6, 1f) },
            MoonKind.Ember => new[] { (192, 20f), (96, 15f), (48, 9f), (24, 5f), (8, 2f) },
            _ => new[] { (192, 14f), (96, 9f), (48, 5f), (16, 2.5f), (6, 1.2f) },
        };
        foreach (var (wave, amp) in octaves)
        {
            var nodes = new float[Width / wave];
            for (var i = 0; i < nodes.Length; i++) nodes[i] = (float)r.NextDouble() * 2 - 1;
            for (var x = 0; x < Width; x++)
            {
                var p = (float)x / wave;
                var i0 = (int)p;
                var t = (1 - MathF.Cos((p - i0) * MathF.PI)) / 2;
                h[x] += (nodes[i0 % nodes.Length] * (1 - t) + nodes[(i0 + 1) % nodes.Length] * t) * amp;
            }
        }
        for (var x = 0; x < Width; x++) h[x] += 228;
        if (Kind == MoonKind.Canyon)
            for (var x = 0; x < Width; x++) h[x] = MathF.Round(h[x] / 7) * 7 * 0.6f + h[x] * 0.4f; // terraced mesas

        // Craters: bowls with a raised rim.
        var craters = Kind switch { MoonKind.Basin => 6, MoonKind.Ember => 5, MoonKind.Ridge => 2, _ => 3 };
        for (var i = 0; i < craters; i++)
        {
            var cx = r.Next(Width);
            var radius = 6 + r.Next(11);
            var depth = radius * (0.3f + (float)r.NextDouble() * 0.15f);
            for (var dx = -(int)(radius * 1.5f); dx <= radius * 1.5f; dx++)
            {
                var d = MathF.Abs(dx) / radius;
                var change = d < 1 ? depth * (1 - d * d) - depth * 0.25f : -depth * 0.25f * MathF.Max(0, 1 - (d - 1) * 2);
                h[Wrapi(cx + dx)] += change;
            }
        }

        // Pads, spread round the moon; the start is on the far side from the easiest one.
        var mults = Kind switch
        {
            MoonKind.Basin => new[] { 1, 2, 3, 2 },
            MoonKind.Ridge => new[] { 2, 3, 5 },
            MoonKind.Frost => new[] { 1, 3, 5 },
            MoonKind.Ember => new[] { 2, 3, 5 },
            _ => new[] { 2, 3 },
        };
        mults = mults.OrderBy(_ => r.Next()).ToArray();
        var slots = mults.Length + (Kind == MoonKind.Canyon ? 1 : 0);
        var slotW = Width / slots;
        var offset = r.Next(Width);
        for (var i = 0; i < slots; i++)
        {
            var slotStart = offset + i * slotW;
            if (Kind == MoonKind.Canyon && i == slots - 1)
            {
                CarveCanyon(Wrapi(slotStart + slotW / 2));
                continue;
            }
            var w = PadWidth(mults[i]) - (Round > 0 && mults[i] < 5 ? 2 : 0);
            var x = Wrapi(slotStart + 12 + r.Next(Math.Max(1, slotW - w - 24)));
            AddPad(x, w, mults[i]);
        }
        StartX = Wrap(Pads.OrderBy(p => p.Mult).First().Center + Width / 2f + r.Next(-40, 41));
        StartVx = (r.Next(2) == 0 ? -1 : 1) * (5 + (float)r.NextDouble() * 6);
        StartY = MathF.Max(Ceiling + 20, h.Min() - 96);

        if (Kind == MoonKind.Ember)
        {
            for (var tries = 0; tries < 200 && Vents.Count < 4 + Round; tries++)
            {
                var x = r.Next(Width);
                if (Pads.Any(p => MathF.Abs(Delta(x, p.Center)) < p.W / 2f + 26)) continue;
                if (Vents.Any(v => MathF.Abs(Delta(x, v.X)) < 40)) continue;
                if (MathF.Abs(Delta(x, StartX)) < 30) continue;
                Vents.Add(new Vent { X = x, Y = h[x], Timer = 90 + r.Next(240) });
            }
        }
        if (Kind == MoonKind.Frost)
        {
            windPhase = (float)r.NextDouble() * 10;
            windStrength = 1.3f + Round * 0.3f;
        }
    }

    private readonly float windPhase, windStrength;

    public int Index { get; }
    public int Seed { get; }
    public MoonKind Kind { get; }
    public int Round { get; }
    public string Name { get; }
    public float Gravity { get; }
    public float FuelMax { get; }
    public float StartX { get; }
    public float StartY { get; }
    public float StartVx { get; }
    public List<Pad> Pads { get; } = new();
    public List<Vent> Vents { get; } = new();

    public static int PadWidth(int mult) => mult switch { 1 => 24, 2 => 18, 3 => 14, _ => 11 };

    /// <summary>Sideways push from the wind, in units/s², at a given tick. Zero except on the Frost moon.</summary>
    public float WindAt(int tick)
    {
        if (Kind != MoonKind.Frost) return 0;
        var t = tick / 60f;
        return windStrength * (MathF.Sin(t * 0.23f + windPhase) * 0.8f + MathF.Sin(t * 0.71f + windPhase * 2) * 0.35f);
    }

    /// <summary>The wind where the lander is: it dies away near the ground, so the last few metres are sheltered.</summary>
    public float WindAt(int tick, float x, float footY) =>
        WindAt(tick) * Math.Clamp((GroundAt(x) - footY) / 30, 0.2f, 1);

    public float GroundAt(float x)
    {
        x = Wrap(x);
        var i = (int)x;
        var t = x - i;
        return h[i] * (1 - t) + h[(i + 1) % Width] * t;
    }

    /// <summary>The highest ground (smallest y) between two points, going the short way round.</summary>
    public float HighestBetween(float x0, float x1)
    {
        var d = Delta(x0, x1);
        var steps = (int)MathF.Ceiling(MathF.Abs(d)) + 1;
        var best = float.MaxValue;
        for (var i = 0; i <= steps; i++) best = MathF.Min(best, GroundAt(x0 + d * i / steps));
        return best;
    }

    /// <summary>The pad both feet are over, if any.</summary>
    public Pad? PadUnder(float footA, float footB) =>
        Pads.FirstOrDefault(p => Inside(p, footA) && Inside(p, footB));

    private static bool Inside(Pad p, float x)
    {
        var d = Delta(p.X, x);
        return d >= -0.6f && d <= p.W + 0.6f;
    }

    public static float Wrap(float x) => ((x % Width) + Width) % Width;
    private static int Wrapi(int x) => ((x % Width) + Width) % Width;

    /// <summary>The signed shortest distance from a to b round the moon.</summary>
    public static float Delta(float a, float b)
    {
        var d = Wrap(b - a);
        return d > Width / 2f ? d - Width : d;
    }

    private void AddPad(int x, int w, int mult)
    {
        var sum = 0f;
        for (var i = 0; i < w; i++) sum += h[Wrapi(x + i)];
        var y = MathF.Round(sum / w);
        const int blend = 8;
        for (var i = -blend; i < w + blend; i++)
        {
            var xi = Wrapi(x + i);
            if (i >= -1 && i <= w) h[xi] = y;
            else
            {
                var d = i < 0 ? -1 - i : i - w;
                var t = (float)d / blend;
                t = t * t * (3 - 2 * t);
                h[xi] = y * (1 - t) + h[xi] * t;
            }
        }
        Pads.Add(new Pad { X = x, W = w, Y = y, Mult = mult });
    }

    /// <summary>A slot canyon: steep walls 50 units down to a narrow x5 pad.</summary>
    private void CarveCanyon(int cx)
    {
        // A flat-topped mesa first, so the rim is level.
        float rim = 0;
        for (var i = -22; i <= 22; i++) rim += h[Wrapi(cx + i)];
        rim = MathF.Round(rim / 45) - 6;
        for (var i = -30; i <= 30; i++)
        {
            var xi = Wrapi(cx + i);
            var a = MathF.Abs(i);
            if (a <= 22) h[xi] = rim;
            else h[xi] = rim + (h[xi] - rim) * (a - 22) / 8;
        }
        const int floorHalf = 8, topHalf = 14;
        var floor = rim + 52;
        for (var i = -topHalf; i <= topHalf; i++)
        {
            var a = MathF.Abs(i);
            h[Wrapi(cx + i)] = a <= floorHalf ? floor : floor + (rim - floor) * (a - floorHalf) / (topHalf - floorHalf);
        }
        var w = PadWidth(5);
        var x = cx - w / 2;
        for (var i = -1; i <= w; i++) h[Wrapi(x + i)] = floor;
        Pads.Add(new Pad { X = Wrapi(x), W = w, Y = floor, Mult = 5 });
    }
}

/// <summary>Shared tuning numbers.</summary>
public static class LunarRules
{
    public const int TicksPerSecond = 60;
    public const int VentWarnTicks = 70;
}
