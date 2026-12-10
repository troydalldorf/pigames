namespace Cinderdeep.Bits;

/// <summary>What one grain of the cave is made of. One byte per grain.</summary>
public enum Mat : byte
{
    Empty, Rock, Dirt, Sand, Water, Oil, Lava, Acid, Wood, Moss, Powder, Gold, Fire, Smoke, Steam, Stone, Ice,
}

/// <summary>How a material moves.</summary>
public enum Kind : byte
{
    Empty,
    /// <summary>Stays put: rock, dirt, wood, moss, stone, ice.</summary>
    Solid,
    /// <summary>Falls and piles: sand, gunpowder, gold.</summary>
    Powder,
    /// <summary>Falls and spreads sideways: water, oil, lava, acid.</summary>
    Liquid,
    /// <summary>Rises and fades: fire, smoke, steam.</summary>
    Gas,
}

/// <summary>Per-material tables, indexed by the material's byte.</summary>
public static class Materials
{
    public const int Count = 17;

    public static readonly Kind[] KindOf =
    {
        Kind.Empty, Kind.Solid, Kind.Solid, Kind.Powder, Kind.Liquid, Kind.Liquid, Kind.Liquid, Kind.Liquid,
        Kind.Solid, Kind.Solid, Kind.Powder, Kind.Powder, Kind.Gas, Kind.Gas, Kind.Gas, Kind.Solid, Kind.Solid,
    };

    /// <summary>Heavier sinks through lighter: sand through water, water under oil.</summary>
    public static readonly byte[] Density = { 0, 9, 9, 6, 3, 2, 5, 3, 9, 9, 6, 7, 0, 0, 0, 9, 9 };

    /// <summary>Chance per tick that a touching flame lights it.</summary>
    public static readonly float[] Flammability = { 0, 0, 0, 0, 0, .22f, 0, 0, .08f, .18f, 1, 0, 0, 0, 0, 0, 0 };

    /// <summary>Chance per tick that touching acid eats it.</summary>
    public static readonly float[] AcidEats = { 0, .012f, .1f, .05f, 0, 0, 0, 0, .1f, .25f, .06f, 0, 0, 0, 0, .05f, .15f };

    /// <summary>Base colour, before shading and light.</summary>
    public static readonly (byte R, byte G, byte B)[] Colour =
    {
        (10, 7, 13), (78, 70, 96), (112, 76, 48), (222, 186, 110), (46, 112, 220), (128, 84, 28), (255, 90, 20),
        (125, 255, 58), (146, 96, 46), (70, 164, 60), (112, 110, 120), (255, 206, 60), (255, 150, 30), (82, 74, 88),
        (205, 218, 236), (58, 48, 74), (170, 232, 255),
    };

    /// <summary>How much each grain's own shade varies, so walls never look flat.</summary>
    public static readonly float[] Variation = { 0, .16f, .16f, .1f, .05f, .08f, 0, .08f, .14f, .2f, .22f, .12f, 0, 0, 0, .12f, .08f };

    /// <summary>Light given off, lighting the walls around it.</summary>
    public static readonly float[] Glow = { 0, 0, 0, 0, 0, 0, 1, .45f, 0, 0, 0, 0, 1, 0, 0, 0, 0 };

    public static Kind KindOfMat(Mat m) => KindOf[(int)m];

    /// <summary>Solid for bodies: the tinker and mites stand on powders too.</summary>
    public static bool Blocks(Mat m) => KindOf[(int)m] is Kind.Solid or Kind.Powder;

    /// <summary>Can be scooped into the flask.</summary>
    public static bool Pourable(Mat m) => KindOf[(int)m] is Kind.Liquid or Kind.Powder;
}

/// <summary>A small fast random source; one per world, so the 2P race can share seeds.</summary>
public sealed class Rng
{
    private uint s;

    public Rng(int seed) => Reseed(seed);

    public void Reseed(int seed) => s = (uint)seed * 2654435761u ^ 0x9E3779B9u | 1u;

    public uint Next()
    {
        s ^= s << 13;
        s ^= s >> 17;
        s ^= s << 5;
        return s;
    }

    /// <summary>In [0, 1).</summary>
    public float F() => (Next() >> 8) * (1f / 16777216f);

    public float Range(float min, float max) => min + F() * (max - min);

    public int Int(int maxExclusive) => (int)(F() * maxExclusive);

    public int Sign() => (Next() & 1) == 0 ? 1 : -1;
}
