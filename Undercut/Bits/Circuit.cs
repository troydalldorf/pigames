using System.Drawing;

namespace Undercut.Bits;

public enum Skyline { Hills, Mesas, City, Peaks }

/// <summary>
/// One circuit: a loop of straights and bends, plus the colours it's drawn in. Each bend eases in
/// and out (its curve follows half a sine), so the road and the outward pull build up smoothly.
/// Positive curve turns right. Every circuit starts on a straight of at least <see cref="PitOut"/>
/// and ends on one of at least 110, because the pit lane runs alongside both.
/// </summary>
public sealed class Circuit
{
    /// <summary>Where the pit lane rejoins the track, measured from the start line.</summary>
    public const float PitOut = 70;

    private readonly float[] starts, lengths, peaks;
    private float[]? far, near;

    public Circuit(string name, string key, int seed, params (float Length, float Curve)[] segments)
    {
        Name = name;
        Key = key;
        Seed = seed;
        starts = new float[segments.Length];
        lengths = segments.Select(s => s.Length).ToArray();
        peaks = segments.Select(s => s.Curve).ToArray();
        var at = 0f;
        for (var i = 0; i < segments.Length; i++)
        {
            starts[i] = at;
            at += lengths[i];
        }
        Length = at;
    }

    public string Name { get; }
    public string Key { get; }
    public int Seed { get; }
    public float Length { get; }

    /// <summary>Where a car that has called the stop turns into the pit lane.</summary>
    public float PitIn => Length - 110;
    /// <summary>The team's pit box, on the last straight.</summary>
    public float Box => Length - 20;

    /// <summary>Chance (0–1) that rain arrives during a race here.</summary>
    public float RainChance { get; init; }
    /// <summary>Scales the rivals' pace, so each circuit is about as hard to win as the others.</summary>
    public float RivalPace { get; init; } = 1;
    public Skyline Skyline { get; init; }
    public bool Night { get; init; }
    public Color SkyTop { get; init; }
    public Color SkyBottom { get; init; }
    public Color Haze { get; init; }
    public Color Far { get; init; }
    public Color Near { get; init; }
    public Color Grass1 { get; init; }
    public Color Grass2 { get; init; }
    public Color Road1 { get; init; } = Color.FromArgb(90, 91, 98);
    public Color Road2 { get; init; } = Color.FromArgb(83, 84, 91);
    public Color KerbA { get; init; } = Color.FromArgb(216, 35, 42);
    public Color KerbB { get; init; } = Color.FromArgb(225, 225, 225);
    public Color Accent { get; init; } = Color.FromArgb(255, 210, 120); // Sun, moon or windows.

    public float Mod(float distance) => ((distance % Length) + Length) % Length;

    public float CurveAt(float distance)
    {
        var s = Mod(distance);
        for (var i = 0; i < starts.Length; i++)
            if (s < starts[i] + lengths[i])
                return peaks[i] * MathF.Sin(MathF.PI * (s - starts[i]) / lengths[i]);
        return 0;
    }

    /// <summary>True along the stretch where the pit lane runs beside the track.</summary>
    public bool InPitZone(float distance)
    {
        var s = Mod(distance);
        return s >= PitIn || s < PitOut;
    }

    /// <summary>Heights of the far skyline, 128 columns that wrap round as the view turns.</summary>
    public float[] FarLine => far ??= BuildFar();
    /// <summary>Heights of the near skyline (trees, scrub, walls), which moves twice as fast.</summary>
    public float[] NearLine => near ??= BuildNear();

    private float[] BuildFar()
    {
        var r = new Random(Seed);
        var h = new float[128];
        switch (Skyline)
        {
            case Skyline.Hills:
                for (var i = 0; i < 128; i++)
                    h[i] = 6 + 3 * MathF.Sin(i / 128f * MathF.PI * 6) + 2 * MathF.Sin(i / 128f * MathF.PI * 14 + 1);
                break;
            case Skyline.Mesas:
                for (var i = 0; i < 128;)
                {
                    var width = r.Next(10, 24);
                    var top = r.Next(3) == 0 ? 2 : r.Next(7, 11);
                    for (var j = 0; j < width && i + j < 128; j++)
                        h[i + j] = Math.Min(top, 2 + Math.Min(j, width - 1 - j) * 3);
                    i += width;
                }
                break;
            case Skyline.City:
                for (var i = 0; i < 128;)
                {
                    var width = r.Next(3, 8);
                    var top = r.Next(5, 15);
                    for (var j = 0; j < width && i + j < 128; j++) h[i + j] = top;
                    i += width;
                }
                break;
            case Skyline.Peaks:
                for (var i = 0; i < 128; i++)
                {
                    var a = 13 - Math.Abs(i % 32 - 16) * .8f;
                    var b = 10 - Math.Abs((i + 13) % 22 - 11) * .9f;
                    h[i] = Math.Max(3, Math.Max(a, b));
                }
                break;
        }
        return h;
    }

    private float[] BuildNear()
    {
        var r = new Random(Seed + 1);
        var h = new float[128];
        for (var i = 0; i < 128; i++)
            h[i] = Skyline switch
            {
                Skyline.Hills => 2 + 1.4f * MathF.Sin(i / 128f * MathF.PI * 18) + (float)r.NextDouble() * 1.6f,
                Skyline.Mesas => (float)r.NextDouble() * 1.8f,
                Skyline.City => 1,
                _ => 2 + 4 - Math.Abs(i % 5 - 2) * 2 + (float)r.NextDouble(), // Pines.
            };
        return h;
    }

    public static readonly Circuit[] All =
    {
        // Sunset by the water, flowing bends. The prototype's circuit.
        new("HARBOURSIDE", "harbourside", 11,
            (120, 0), (60, .022f), (80, 0), (50, -.03f), (40, .03f), (90, 0), (70, -.018f),
            (60, 0), (50, .035f), (40, 0), (70, -.024f), (60, .016f), (110, 0))
        {
            RainChance = .25f, Skyline = Skyline.Hills, RivalPace = 1.01f,
            SkyTop = Color.FromArgb(31, 58, 140), SkyBottom = Color.FromArgb(240, 144, 90), Haze = Color.FromArgb(217, 144, 110),
            Far = Color.FromArgb(90, 55, 104), Near = Color.FromArgb(42, 44, 74),
            Grass1 = Color.FromArgb(47, 143, 62), Grass2 = Color.FromArgb(40, 122, 53),
        },
        // Desert, long fast sweepers: hard on softs.
        new("MESA RING", "mesa", 23,
            (130, 0), (110, .016f), (60, 0), (120, -.014f), (80, 0), (100, .02f), (60, 0),
            (90, -.012f), (40, 0), (30, .03f), (110, 0))
        {
            RainChance = 0, Skyline = Skyline.Mesas,
            SkyTop = Color.FromArgb(52, 104, 186), SkyBottom = Color.FromArgb(236, 196, 136), Haze = Color.FromArgb(226, 186, 136),
            Far = Color.FromArgb(168, 88, 50), Near = Color.FromArgb(120, 72, 42),
            Grass1 = Color.FromArgb(196, 146, 88), Grass2 = Color.FromArgb(180, 132, 78),
            Road1 = Color.FromArgb(104, 96, 92), Road2 = Color.FromArgb(96, 88, 85), Accent = Color.FromArgb(255, 240, 190),
        },
        // Night street circuit, tight and walled.
        new("NEON QUARTER", "neon", 37,
            (100, 0), (30, .04f), (40, 0), (30, -.04f), (60, 0), (35, .045f), (25, 0), (35, .045f),
            (70, 0), (30, -.042f), (40, 0), (40, -.03f), (50, 0), (30, .04f), (30, 0), (25, -.035f), (110, 0))
        {
            RainChance = .35f, Skyline = Skyline.City, Night = true, RivalPace = .965f,
            SkyTop = Color.FromArgb(6, 8, 26), SkyBottom = Color.FromArgb(56, 28, 96), Haze = Color.FromArgb(40, 26, 70),
            Far = Color.FromArgb(24, 20, 48), Near = Color.FromArgb(14, 12, 32),
            Grass1 = Color.FromArgb(36, 36, 50), Grass2 = Color.FromArgb(30, 30, 44),
            Road1 = Color.FromArgb(58, 58, 70), Road2 = Color.FromArgb(52, 52, 64),
            KerbA = Color.FromArgb(255, 60, 170), KerbB = Color.FromArgb(40, 220, 240), Accent = Color.FromArgb(255, 214, 90),
        },
        // Mountains, pines and the most rain.
        new("ALPINE LOOP", "alpine", 41,
            (110, 0), (70, -.02f), (40, 0), (60, .028f), (60, -.028f), (80, 0), (90, .018f),
            (50, 0), (60, -.032f), (50, .024f), (60, 0), (50, -.02f), (110, 0))
        {
            RainChance = .9f, Skyline = Skyline.Peaks,
            SkyTop = Color.FromArgb(74, 98, 124), SkyBottom = Color.FromArgb(178, 190, 198), Haze = Color.FromArgb(160, 172, 180),
            Far = Color.FromArgb(104, 120, 138), Near = Color.FromArgb(26, 66, 46),
            Grass1 = Color.FromArgb(40, 112, 60), Grass2 = Color.FromArgb(34, 98, 52), Accent = Color.FromArgb(235, 240, 245),
        },
    };
}
