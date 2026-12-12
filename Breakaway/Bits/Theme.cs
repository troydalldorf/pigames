using static Breakaway.Bits.K;

namespace Breakaway.Bits;

/// <summary>Per-track palette and exposure. Exposure keeps the mean panel brightness at or under ~22%.</summary>
public sealed class Theme
{
    public required string Key;
    public required double[] Sky0, Sky1, Abyss0, Abyss1, Fog, EdgeA, EdgeB;
    public bool Storm, Island;
    public double FogNear, FogFar, Exp;

    public static readonly Theme Neon = new()
    {
        Key = "neon", Sky0 = new double[] { 5, 3, 18 }, Sky1 = new double[] { 70, 22, 72 }, Abyss0 = new double[] { 46, 15, 52 }, Abyss1 = new double[] { 4, 3, 10 },
        Fog = new double[] { 64, 22, 70 }, EdgeA = new double[] { 255, 40, 140 }, EdgeB = new double[] { 40, 200, 255 }, FogNear = 24, FogFar = DRAW * SEG, Exp = 0.9,
    };

    public static readonly Theme StormTheme = new()
    {
        Key = "storm", Sky0 = new double[] { 3, 5, 10 }, Sky1 = new double[] { 30, 36, 54 }, Abyss0 = new double[] { 26, 30, 44 }, Abyss1 = new double[] { 3, 4, 8 },
        Fog = new double[] { 30, 34, 50 }, EdgeA = new double[] { 255, 175, 40 }, EdgeB = new double[] { 215, 220, 235 }, Storm = true, FogNear = 14, FogFar = DRAW * SEG * 0.8, Exp = 0.71,
    };

    /// <summary>Island Run: golden hour over a tropical sea. Abyss0/1 are the sea far (violet) and near (deep teal).</summary>
    public static readonly Theme IslandTheme = new()
    {
        Key = "island", Sky0 = new double[] { 18, 6, 44 }, Sky1 = new double[] { 210, 86, 80 }, Abyss0 = new double[] { 66, 34, 96 }, Abyss1 = new double[] { 4, 60, 74 },
        Fog = new double[] { 104, 50, 88 }, EdgeA = new double[] { 255, 96, 78 }, EdgeB = new double[] { 40, 226, 200 }, Island = true, FogNear = 22, FogFar = DRAW * SEG * 0.9, Exp = 0.66,
    };

    public static Theme Of(string key) => key switch
    {
        "storm" => StormTheme,
        "island" => IslandTheme,
        _ => Neon,
    };
}
