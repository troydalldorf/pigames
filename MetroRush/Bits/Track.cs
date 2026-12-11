namespace MetroRush.Bits;

/// <summary>
/// The line itself: which kind of section each metre is (tunnel, elevated, station, repeating every
/// 1320 m), how it bends and climbs, and a hash for texture detail. Pure functions of distance, so the
/// rules and the renderer agree without sharing state.
/// </summary>
public static class Track
{
    public const int Tunnel = 0, Elevated = 1, Station = 2;
    public const float Cycle = 1320;
    private static readonly float[] Bounds = { 0, 420, 780, 1080, 1320 };
    public static readonly string[] Names = { "TUNNEL", "OVERGROUND", "STATION" };

    public static int TypeAt(float s)
    {
        var m = s % Cycle;
        if (m < 0) m += Cycle;
        return m < 420 ? Tunnel : m < 780 ? Elevated : m < 1080 ? Tunnel : Station;
    }

    /// <summary>Where the next section boundary after s is.</summary>
    public static float NextBoundary(float s)
    {
        var c = MathF.Floor(s / Cycle) * Cycle;
        var m = s - c;
        for (var i = 1; i < Bounds.Length; i++)
            if (Bounds[i] > m) return c + Bounds[i];
        return c + Cycle;
    }

    /// <summary>Sideways curvature (1/m), vertical curvature, and the heading that curvature adds up to.</summary>
    public static float Curve(float s) => 0.0034f * MathF.Sin(s / 83) + 0.0017f * MathF.Sin(s / 31 + 1);
    public static float Hill(float s) => 0.0011f * MathF.Sin(s / 117 + 2);
    public static float Heading(float s) => -0.28f * MathF.Cos(s / 83) - 0.053f * MathF.Cos(s / 31 + 1);

    public static float Hash(int a, int b)
    {
        unchecked
        {
            var n = a * 374761393 + b * 668265263;
            n = (n ^ (int)((uint)n >> 13)) * 1274126177;
            return (uint)(n ^ (int)((uint)n >> 16)) / 4294967296f;
        }
    }

    public static float Fr(float v) => v - MathF.Floor(v);
}
