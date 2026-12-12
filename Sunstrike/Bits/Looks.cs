using System.Numerics;

namespace Sunstrike.Bits;

/// <summary>A stage's sun (or moon): where it sits on the sky in camera pixels, its size, and its colours (over 1 blooms).</summary>
public sealed record Sun(float Px, float Py, float R, Vector3 Top, Vector3 Low, Vector3 Glow, float GlowR, bool Bands = false);

/// <summary>
/// How a stage looks: its sky, sun, sea, the key light and ambient that shade everything, the fog, and
/// what's special about it (stars, aurora, storm, the curve of the Earth). Colours are in light units,
/// where 1 is a full LED; the sun and lamps go past 1 and bloom.
/// </summary>
public sealed class Look
{
    public (float T, Vector3 C)[] Sky = Array.Empty<(float, Vector3)>();
    public Sun? Sun;
    public Vector3 SeaNear = V(0.05f, 0.08f, 0.2f), SeaFar = V(0.03f, 0.045f, 0.13f), Haze, Key, Amb;
    public Vector3? Ridge, Glint;
    public Vector3 Rock = V(0.6f, 0.26f, 0.13f), Rock2 = V(0.75f, 0.45f, 0.25f), Sand = V(0.52f, 0.32f, 0.18f);
    public float KeyX, KeyY, FogFar = 420, Exposure = 1;
    public bool Stars, Aurora, Storm, Curve, Night;

    public static Vector3 V(float r, float g, float b) => new(r, g, b);

    public static readonly Look[] All =
    {
        // Sunset Strait.
        new()
        {
            Sky = new[] { (0f, V(0.78f, 0.34f, 0.2f)), (0.1f, V(0.55f, 0.19f, 0.23f)), (0.35f, V(0.23f, 0.085f, 0.23f)), (0.7f, V(0.09f, 0.04f, 0.16f)), (1f, V(0.03f, 0.02f, 0.08f)) },
            Sun = new Sun(-15, -4.5f, 5, V(2.4f, 1.7f, 0.8f), V(2.2f, 0.85f, 0.35f), V(0.95f, 0.42f, 0.22f), 20, true),
            SeaNear = V(0.05f, 0.08f, 0.2f), SeaFar = V(0.03f, 0.045f, 0.13f), Haze = V(0.42f, 0.2f, 0.26f), FogFar = 420,
            Key = V(1.05f, 0.62f, 0.42f), Amb = V(0.22f, 0.16f, 0.3f), KeyX = -0.8f, KeyY = 0.35f, Ridge = V(0.19f, 0.085f, 0.19f),
            Glint = V(1.6f, 0.85f, 0.4f), Exposure = 1.0f,
        },
        // Stormwall.
        new()
        {
            Sky = new[] { (0f, V(0.12f, 0.13f, 0.19f)), (0.25f, V(0.07f, 0.075f, 0.12f)), (1f, V(0.02f, 0.02f, 0.05f)) },
            SeaNear = V(0.04f, 0.06f, 0.1f), SeaFar = V(0.025f, 0.03f, 0.05f), Haze = V(0.1f, 0.11f, 0.16f), FogFar = 300,
            Key = V(0.3f, 0.34f, 0.48f), Amb = V(0.1f, 0.1f, 0.16f), KeyX = 0, KeyY = 1, Storm = true, Night = true, Exposure = 1.45f,
        },
        // Red Canyon.
        new()
        {
            Sky = new[] { (0f, V(0.95f, 0.55f, 0.32f)), (0.2f, V(0.62f, 0.38f, 0.38f)), (0.6f, V(0.25f, 0.25f, 0.46f)), (1f, V(0.09f, 0.12f, 0.3f)) },
            Sun = new Sun(22, -26, 3.5f, V(2.6f, 2.2f, 1.5f), V(2.6f, 2.0f, 1.2f), V(0.7f, 0.45f, 0.25f), 14),
            SeaNear = V(0.06f, 0.14f, 0.2f), SeaFar = V(0.05f, 0.1f, 0.16f), Haze = V(0.62f, 0.38f, 0.3f), FogFar = 380,
            Key = V(1.1f, 0.82f, 0.58f), Amb = V(0.2f, 0.15f, 0.2f), KeyX = 0.8f, KeyY = 0.6f, Glint = V(1.2f, 0.9f, 0.6f), Exposure = 0.85f,
        },
        // Night Harbour.
        new()
        {
            Sky = new[] { (0f, V(0.22f, 0.1f, 0.15f)), (0.25f, V(0.07f, 0.04f, 0.1f)), (1f, V(0.01f, 0.01f, 0.035f)) },
            Sun = new Sun(20, -24, 3, V(1.1f, 1.1f, 1.2f), V(0.9f, 0.9f, 1.0f), V(0.15f, 0.15f, 0.25f), 10),
            SeaNear = V(0.02f, 0.03f, 0.07f), SeaFar = V(0.02f, 0.025f, 0.05f), Haze = V(0.2f, 0.1f, 0.13f), FogFar = 340,
            Key = V(0.28f, 0.3f, 0.45f), Amb = V(0.08f, 0.08f, 0.14f), KeyX = 0.6f, KeyY = 0.8f, Stars = true, Glint = V(0.5f, 0.5f, 0.6f), Exposure = 1.1f,
        },
        // Aurora Reach.
        new()
        {
            Sky = new[] { (0f, V(0.5f, 0.3f, 0.38f)), (0.1f, V(0.2f, 0.15f, 0.28f)), (0.4f, V(0.04f, 0.05f, 0.12f)), (1f, V(0.01f, 0.015f, 0.04f)) },
            Sun = new Sun(-24, -1.2f, 4, V(2.0f, 1.4f, 1.1f), V(1.9f, 1.0f, 0.8f), V(0.75f, 0.45f, 0.45f), 22),
            SeaNear = V(0.03f, 0.06f, 0.12f), SeaFar = V(0.03f, 0.05f, 0.1f), Haze = V(0.45f, 0.32f, 0.4f), FogFar = 420,
            Key = V(0.95f, 0.72f, 0.72f), Amb = V(0.2f, 0.24f, 0.34f), KeyX = -0.9f, KeyY = 0.2f, Stars = true, Aurora = true,
            Glint = V(1.2f, 0.8f, 0.7f), Exposure = 0.95f,
        },
        // Thin Air.
        new()
        {
            Sky = new[] { (0f, V(0.38f, 0.6f, 1.0f)), (0.07f, V(0.12f, 0.24f, 0.6f)), (0.3f, V(0.02f, 0.045f, 0.16f)), (1f, V(0f, 0f, 0.02f)) },
            Sun = new Sun(22, -14, 2.5f, V(4f, 3.9f, 3.6f), V(4f, 3.8f, 3.4f), V(0.6f, 0.6f, 0.75f), 16),
            Haze = V(0.35f, 0.5f, 0.85f), FogFar = 900, Key = V(1.2f, 1.15f, 1.05f), Amb = V(0.14f, 0.2f, 0.36f), KeyX = 0.8f, KeyY = 0.5f,
            Stars = true, Curve = true, Exposure = 0.8f,
        },
    };
}
