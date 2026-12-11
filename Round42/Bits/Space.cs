using System.Drawing;
using Core.Display;

namespace Round42.Bits;

/// <summary>
/// The space behind the action, in depth: a faint nebula, a planet that rises slowly at one edge
/// and blocks the stars behind it, then three star layers that move at different speeds. In the
/// warp tunnel the stars stream out of the vanishing point; at hyperspace speed they stretch into
/// lines. Each of the seven sectors has its own nebula and planet colours. Purely for looks.
/// </summary>
public sealed class Space
{
    public const int VanishX = 32, VanishY = 14;
    private const int Top = 7, Bottom = 56;
    private static readonly float[] LayerSpeed = { 0.22f, 0.5f, 1f };
    private static readonly Color[] LayerColor = { Color.FromArgb(26, 26, 40), Color.FromArgb(52, 52, 78), Color.FromArgb(105, 105, 140) };

    private static readonly (Color Nebula, Color Planet, Color Limb)[] Sectors =
    {
        (Color.FromArgb(30, 70, 200), Color.FromArgb(10, 16, 34), Color.FromArgb(70, 140, 255)),
        (Color.FromArgb(150, 40, 200), Color.FromArgb(22, 10, 30), Color.FromArgb(210, 110, 255)),
        (Color.FromArgb(210, 70, 40), Color.FromArgb(30, 12, 8), Color.FromArgb(255, 140, 70)),
        (Color.FromArgb(30, 160, 140), Color.FromArgb(6, 24, 22), Color.FromArgb(80, 240, 210)),
        (Color.FromArgb(200, 140, 30), Color.FromArgb(28, 20, 6), Color.FromArgb(255, 200, 80)),
        (Color.FromArgb(60, 190, 80), Color.FromArgb(8, 24, 10), Color.FromArgb(120, 255, 140)),
        (Color.FromArgb(210, 40, 110), Color.FromArgb(30, 8, 18), Color.FromArgb(255, 110, 170)),
    };

    private readonly (float X, float Y, int Layer, float Twinkle)[] stars;
    private readonly (float Angle, float Distance)[] streams;
    private readonly float[] nebula = new float[64 * 64];
    private readonly Random random = new(42);
    private float drift;
    private int clock;

    public Space()
    {
        stars = Enumerable.Range(0, 48)
            .Select(i => ((float)random.NextDouble() * 64, (float)random.NextDouble() * 64, i % 3, (float)random.NextDouble() * 200))
            .ToArray();
        streams = Enumerable.Range(0, 30)
            .Select(_ => ((float)random.NextDouble() * MathF.Tau, 2 + (float)random.NextDouble() * 40))
            .ToArray();
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            float u = x / 64f * MathF.Tau, v = y / 64f * MathF.Tau;
            nebula[y * 64 + x] = MathF.Max(0, MathF.Sin(u * 1.3f + MathF.Sin(v * 2) * 1.4f) * 0.5f
                                             + MathF.Sin(v + u * 0.5f) * 0.5f + MathF.Sin(v * 3 + u * 2) * 0.2f - 0.15f);
        }
    }

    /// <summary>Pixels per step for the nearest layer. About 0.35 cruising; 3+ reads as hyperspace.</summary>
    public float Speed { get; set; } = 0.35f;

    /// <summary>Stars stream out of the warp tunnel's vanishing point instead of falling.</summary>
    public bool Radial { get; set; }

    /// <summary>0 to 6: picks the nebula and planet colours.</summary>
    public int Sector { get; set; }

    public void Update()
    {
        clock++;
        drift += Speed * 0.06f;
        for (var i = 0; i < stars.Length; i++)
        {
            var s = stars[i];
            s.Y += Speed * LayerSpeed[s.Layer];
            if (s.Y >= 64)
            {
                s.Y -= 64;
                s.X = (float)random.NextDouble() * 64;
            }
            stars[i] = s;
        }
        for (var i = 0; i < streams.Length; i++)
        {
            var (a, d) = streams[i];
            d = d * 1.07f + 0.2f;
            if (d > 56) (a, d) = ((float)random.NextDouble() * MathF.Tau, 1 + (float)random.NextDouble() * 5);
            streams[i] = (a, d);
        }
    }

    public void Draw(IDisplay d)
    {
        var (neb, body, limb) = Sectors[Math.Clamp(Sector, 0, Sectors.Length - 1)];
        var offset = (int)drift;
        for (var y = Top; y <= Bottom; y++)
        for (var x = 0; x < 64; x++)
        {
            var v = nebula[((y + offset) & 63) * 64 + x];
            if (v < 0.08f) continue;
            var k = v * (Radial ? 0.05f : 0.07f);
            d.SetPixel(x, y, Color.FromArgb((int)(neb.R * k), (int)(neb.G * k), (int)(neb.B * k)));
        }

        if (Radial) DrawStreams(d);
        else DrawStars(d);
        DrawPlanet(d, body, limb);
    }

    private void DrawStars(IDisplay d)
    {
        var stretch = Speed > 1.2f;
        foreach (var (x, y, layer, twinkle) in stars)
        {
            if (y < Top || y > Bottom) continue;
            var c = LayerColor[layer];
            if (layer == 2 && (clock + (int)twinkle) % 150 < 3) c = Color.FromArgb(200, 200, 230);
            if (stretch)
            {
                var length = (int)(Speed * LayerSpeed[layer] * 2.5f);
                for (var t = 1; t <= length; t++)
                {
                    var ty = (int)y - t;
                    if (ty >= Top) d.SetPixel((int)x, ty, Dim(c, 0.6f * (1 - t / (float)(length + 1))));
                }
            }
            d.SetPixel((int)x, (int)y, c);
        }
    }

    private void DrawStreams(IDisplay d)
    {
        foreach (var (a, dist) in streams)
        {
            float cx = MathF.Cos(a), cy = MathF.Sin(a) * 0.9f;
            var near = Math.Min(1, dist / 40);
            var head = Color.FromArgb((int)(40 + 120 * near), (int)(40 + 120 * near), (int)(60 + 150 * near));
            for (var t = 0; t < 4; t++)
            {
                var r = dist / (1 + t * 0.09f);
                int x = (int)(VanishX + cx * r), y = (int)(VanishY + cy * r);
                if (x is < 0 or > 63 || y < Top || y > Bottom) continue;
                d.SetPixel(x, y, t == 0 ? head : Dim(head, 0.5f / t));
            }
        }
    }

    // A slow planet low in one corner: a dark disc that hides the stars behind it, lit along one limb.
    private void DrawPlanet(IDisplay d, Color body, Color limb)
    {
        const float radius = 22;
        var left = Sector % 2 == 1;
        float cx = left ? 4 : 60, cy = 86 - (clock * 0.01f % 40);
        for (var y = (int)(cy - radius); y <= Bottom; y++)
        {
            if (y < Top) continue;
            for (var x = (int)(cx - radius); x <= cx + radius; x++)
            {
                if (x is < 0 or > 63) continue;
                var dist = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (dist > radius) continue;
                // Lit from the upper side facing the middle of the screen.
                float lx = (left ? 1 : -1) * 0.6f, ly = -0.8f;
                var facing = ((x - cx) * lx + (y - cy) * ly) / radius;
                var rim = dist > radius - 1.2f ? 0.35f + 0.4f * MathF.Max(0, facing) : 0;
                var shade = 1 + 0.8f * MathF.Max(0, facing);
                var c = rim > 0 ? Dim(limb, rim) : Color.FromArgb(Math.Min(255, (int)(body.R * shade)), Math.Min(255, (int)(body.G * shade)), Math.Min(255, (int)(body.B * shade)));
                d.SetPixel(x, y, c);
            }
        }
    }

    private static Color Dim(Color c, float k) =>
        Color.FromArgb((int)(c.R * Math.Clamp(k, 0, 1)), (int)(c.G * Math.Clamp(k, 0, 1)), (int)(c.B * Math.Clamp(k, 0, 1)));
}
