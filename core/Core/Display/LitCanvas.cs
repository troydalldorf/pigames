using System.Drawing;

namespace Core.Display;

/// <summary>
/// The "lit" look of Metro Rush, Breakaway and Sunstrike, for a flat (2D) 64×64 game. Draw the
/// scene into a float buffer where 1.0 is full brightness and lights may go past it, then
/// <see cref="Present"/> it: an optional light map darkens what no light reaches, bright pixels
/// bloom into their neighbours, a soft knee keeps over-bright light from clipping into flat blocks,
/// and a 4×4 ordered dither hides banding at the panel's low levels.
/// <para>
/// Night scenes: call <see cref="BeginLight"/> with an ambient level, add lights with
/// <see cref="Light"/>, then <see cref="ApplyLight"/>. Anything drawn after that (nav lights,
/// tracers) is emissive: it glows whatever the light map says.
/// </para>
/// </summary>
public sealed class LitCanvas
{
    public const int W = 64, H = 64;
    private static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    private static readonly float[] Weights = { 0.07f, 0.13f, 0.19f, 0.22f, 0.19f, 0.13f, 0.07f };

    /// <summary>Red, green, blue per pixel, row by row; 1.0 is full brightness.</summary>
    public readonly float[] Buf = new float[W * H * 3];
    private readonly float[] light = new float[W * H * 3];
    private readonly float[] bloom = new float[W * H * 3];
    private readonly float[] tmp = new float[W * H * 3];
    private readonly Color[] last = new Color[W * H];

    /// <summary>Pixels brighter than this bloom into their neighbours.</summary>
    public float BloomThreshold { get; set; } = 0.62f;

    /// <summary>How much of the bloom is added back; 0 turns it off.</summary>
    public float BloomStrength { get; set; } = 0.9f;

    /// <summary>Scales the whole frame before the knee.</summary>
    public float Exposure { get; set; } = 1f;

    private static int Index(int x, int y) => (uint)x >= W || (uint)y >= H ? -1 : (y * W + x) * 3;

    public void Clear(float r = 0, float g = 0, float b = 0)
    {
        for (var i = 0; i < Buf.Length; i += 3)
        {
            Buf[i] = r;
            Buf[i + 1] = g;
            Buf[i + 2] = b;
        }
    }

    public void Set(int x, int y, float r, float g, float b)
    {
        var i = Index(x, y);
        if (i < 0) return;
        Buf[i] = r;
        Buf[i + 1] = g;
        Buf[i + 2] = b;
    }

    public void Set(int x, int y, Color c) => Set(x, y, c.R / 255f, c.G / 255f, c.B / 255f);

    /// <summary>Blends towards a colour: <paramref name="a"/> 0 keeps the pixel, 1 replaces it.</summary>
    public void Mix(int x, int y, float r, float g, float b, float a)
    {
        var i = Index(x, y);
        if (i < 0 || a <= 0) return;
        if (a > 1) a = 1;
        Buf[i] += (r - Buf[i]) * a;
        Buf[i + 1] += (g - Buf[i + 1]) * a;
        Buf[i + 2] += (b - Buf[i + 2]) * a;
    }

    public void Mix(int x, int y, Color c, float a) => Mix(x, y, c.R / 255f, c.G / 255f, c.B / 255f, a);

    /// <summary>Multiplies a pixel: a shadow below 1, a highlight above.</summary>
    public void Shade(int x, int y, float k)
    {
        var i = Index(x, y);
        if (i < 0) return;
        Buf[i] *= k;
        Buf[i + 1] *= k;
        Buf[i + 2] *= k;
    }

    /// <summary>Adds light to one pixel; it may go past 1 and bloom.</summary>
    public void Add(int x, int y, float r, float g, float b)
    {
        var i = Index(x, y);
        if (i < 0) return;
        Buf[i] += r;
        Buf[i + 1] += g;
        Buf[i + 2] += b;
    }

    /// <summary>A soft round glow added on top of the scene, falling off to nothing at <paramref name="radius"/>.</summary>
    public void Glow(float cx, float cy, float radius, float r, float g, float b, float k = 1)
    {
        var rr = (int)MathF.Ceiling(radius);
        for (var dy = -rr; dy <= rr; dy++)
        for (var dx = -rr; dx <= rr; dx++)
        {
            var d = MathF.Sqrt(dx * dx + dy * dy) / radius;
            if (d >= 1) continue;
            var f = (1 - d) * (1 - d) * k;
            Add((int)MathF.Round(cx) + dx, (int)MathF.Round(cy) + dy, r * f, g * f, b * f);
        }
    }

    /// <summary>Starts a light map: every pixel gets <paramref name="ambient"/> (a tint is allowed).</summary>
    public void BeginLight(float r, float g, float b)
    {
        for (var i = 0; i < light.Length; i += 3)
        {
            light[i] = r;
            light[i + 1] = g;
            light[i + 2] = b;
        }
    }

    /// <summary>A point light on the light map, falling off to nothing at <paramref name="radius"/>.</summary>
    public void Light(float cx, float cy, float radius, float r, float g, float b)
    {
        var rr = (int)MathF.Ceiling(radius);
        int x0 = (int)MathF.Round(cx), y0 = (int)MathF.Round(cy);
        for (var dy = -rr; dy <= rr; dy++)
        {
            var y = y0 + dy;
            if ((uint)y >= H) continue;
            for (var dx = -rr; dx <= rr; dx++)
            {
                var x = x0 + dx;
                if ((uint)x >= W) continue;
                var d = MathF.Sqrt(dx * dx + dy * dy) / radius;
                if (d >= 1) continue;
                var f = (1 - d) * (1 - d);
                var i = (y * W + x) * 3;
                light[i] += r * f;
                light[i + 1] += g * f;
                light[i + 2] += b * f;
            }
        }
    }

    /// <summary>Raises one pixel of the light map to at least this level (beams, moon paths).</summary>
    public void LightAtLeast(int x, int y, float level)
    {
        var i = Index(x, y);
        if (i < 0) return;
        light[i] = MathF.Max(light[i], level);
        light[i + 1] = MathF.Max(light[i + 1], level);
        light[i + 2] = MathF.Max(light[i + 2], level * 1.05f);
    }

    /// <summary>Multiplies the scene by the light map built since <see cref="BeginLight"/>.</summary>
    public void ApplyLight(float max = 1.8f)
    {
        for (var i = 0; i < Buf.Length; i++) Buf[i] *= MathF.Min(max, light[i]);
    }

    /// <summary>Blooms, tone-maps and dithers the frame onto <paramref name="display"/>.</summary>
    public void Present(IDisplay display)
    {
        if (BloomStrength > 0)
        {
            for (var i = 0; i < Buf.Length; i += 3)
            {
                var l = MathF.Max(Buf[i], MathF.Max(Buf[i + 1], Buf[i + 2]));
                var f = l > BloomThreshold ? (l - BloomThreshold) / l : 0;
                tmp[i] = Buf[i] * f;
                tmp[i + 1] = Buf[i + 1] * f;
                tmp[i + 2] = Buf[i + 2] * f;
            }
            Blur(tmp, bloom, 3, W * 3);
            Blur(bloom, tmp, W * 3, 3);
        }
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            var p = y * W + x;
            var i = p * 3;
            var dither = (Bayer[(y & 3) * 4 + (x & 3)] - 7.5f) / 16f * 2.2f;
            int r = Tone(Buf[i] + (BloomStrength > 0 ? tmp[i] * BloomStrength : 0), dither);
            int g = Tone(Buf[i + 1] + (BloomStrength > 0 ? tmp[i + 1] * BloomStrength : 0), dither);
            int b = Tone(Buf[i + 2] + (BloomStrength > 0 ? tmp[i + 2] * BloomStrength : 0), dither);
            var c = Color.FromArgb(r, g, b);
            last[p] = c;
            display.SetPixel(x, y, c);
        }
    }

    private int Tone(float v, float dither)
    {
        v *= Exposure;
        if (v > 0.78f) v = 0.78f + 0.22f * (1 - MathF.Exp(-(v - 0.78f) * 2.8f));
        var o = v * 255 + dither;
        return o <= 0 ? 0 : o >= 255 ? 255 : (int)MathF.Round(o);
    }

    private static void Blur(float[] src, float[] dst, int step, int line)
    {
        for (var a = 0; a < 64; a++)
        for (var c = 0; c < 3; c++)
        {
            var b = a * line + c;
            for (var i = 0; i < 64; i++)
            {
                float acc = 0;
                for (var q = -3; q <= 3; q++) acc += src[b + Math.Clamp(i + q, 0, 63) * step] * Weights[q + 3];
                dst[b + i * step] = acc;
            }
        }
    }

    /// <summary>The last presented frame's mean level, 0..1, for brightness budgets in sims.</summary>
    public double MeanLevel()
    {
        double sum = 0;
        foreach (var c in last) sum += c.R + c.G + c.B;
        return sum / (last.Length * 3 * 255.0);
    }
}
