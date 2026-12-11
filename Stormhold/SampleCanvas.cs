namespace Stormhold;

internal readonly record struct Rgb(float R, float G, float B)
{
    public static Rgb Hex(string hex)
    {
        var v = Convert.ToInt32(hex.TrimStart('#'), 16);
        return new Rgb(v >> 16 & 255, v >> 8 & 255, v & 255);
    }
    public static Rgb operator *(Rgb c, float k) => new(c.R * k, c.G * k, c.B * k);
    public static Rgb operator +(Rgb a, Rgb b) => new(a.R + b.R, a.G + b.G, a.B + b.B);
    public Rgb Mix(Rgb to, float t) => new(R + (to.R - R) * t, G + (to.G - G) * t, B + (to.B - B) * t);
}

/// <summary>
/// A picture of part of the table at <see cref="Ss"/> × <see cref="Ss"/> samples per LED, drawn in
/// table millimetres. Shapes are stamped sample by sample, then averaged down to LED pixels, so
/// edges come out anti-aliased and anything moving a fraction of a pixel still changes the picture.
/// Optional alpha makes it an overlay (the ramp) to lay over another canvas.
/// </summary>
internal sealed class SampleCanvas
{
    public const int Ss = 4;
    public readonly int Width, Height; // in samples
    public readonly float[] R, G, B;
    public readonly float[]? A;
    /// <summary>Table y (mm) of the top sample row.</summary>
    public float OriginY;
    private const float Scale = Table.PxPerMm * Ss; // samples per mm

    public SampleCanvas(int pixelsWide, int pixelsHigh, bool alpha = false)
    {
        Width = pixelsWide * Ss;
        Height = pixelsHigh * Ss;
        R = new float[Width * Height];
        G = new float[Width * Height];
        B = new float[Width * Height];
        if (alpha) A = new float[Width * Height];
    }

    /// <summary>Light comes from the top left, a little above the table.</summary>
    private static readonly (float X, float Y, float Z) Light = Norm(-0.5f, -0.6f, 0.63f);
    private static (float, float, float) Norm(float x, float y, float z) { var l = MathF.Sqrt(x * x + y * y + z * z); return (x / l, y / l, z / l); }

    public float SampleX(int i) => (i + 0.5f) / Scale;
    public float SampleY(int j) => OriginY + (j + 0.5f) / Scale;

    private (int I0, int I1, int J0, int J1) Box(float x0, float y0, float x1, float y1) =>
        (Math.Max(0, (int)MathF.Floor(x0 * Scale)), Math.Min(Width - 1, (int)MathF.Ceiling(x1 * Scale)),
         Math.Max(0, (int)MathF.Floor((y0 - OriginY) * Scale)), Math.Min(Height - 1, (int)MathF.Ceiling((y1 - OriginY) * Scale)));

    public void Put(int k, Rgb c, float a)
    {
        if (a >= 1)
        {
            R[k] = c.R; G[k] = c.G; B[k] = c.B;
            if (A != null) A[k] = 1;
            return;
        }
        R[k] += (c.R - R[k]) * a;
        G[k] += (c.G - G[k]) * a;
        B[k] += (c.B - B[k]) * a;
        if (A != null) A[k] += (1 - A[k]) * a;
    }

    /// <summary>Visits every sample within <paramref name="reach"/> mm of the box, with its table position.</summary>
    public void Each(float x0, float y0, float x1, float y1, Action<int, float, float> visit)
    {
        var (i0, i1, j0, j1) = Box(x0, y0, x1, y1);
        for (var j = j0; j <= j1; j++)
        {
            var y = SampleY(j);
            for (var i = i0; i <= i1; i++) visit(j * Width + i, SampleX(i), y);
        }
    }

    /// <summary>Lit dome shading for a raised round shape: (ox, oy) is the offset from its spine, r its radius.</summary>
    public static float Dome(float ox, float oy, float r)
    {
        var nx = ox / r;
        var ny = oy / r;
        var nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - ny * ny));
        var lambert = MathF.Max(0, nx * Light.X + ny * Light.Y + nz * Light.Z);
        return 0.45f + 0.75f * lambert;
    }

    public void Capsule(float x0, float y0, float x1, float y1, float r, Rgb color, float alpha = 1, bool dome = false)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var l2 = MathF.Max(1e-6f, dx * dx + dy * dy);
        var (i0, i1, j0, j1) = Box(MathF.Min(x0, x1) - r, MathF.Min(y0, y1) - r, MathF.Max(x0, x1) + r, MathF.Max(y0, y1) + r);
        for (var j = j0; j <= j1; j++)
        {
            var y = SampleY(j);
            for (var i = i0; i <= i1; i++)
            {
                var x = SampleX(i);
                var t = Math.Clamp(((x - x0) * dx + (y - y0) * dy) / l2, 0, 1);
                var ox = x - (x0 + t * dx);
                var oy = y - (y0 + t * dy);
                if (ox * ox + oy * oy > r * r) continue;
                Put(j * Width + i, dome ? color * Dome(ox, oy, r) : color, alpha);
            }
        }
    }

    public void Disc(float cx, float cy, float r, Rgb color, float alpha = 1, bool dome = false) => Capsule(cx, cy, cx, cy, r, color, alpha, dome);

    public void Ring(float cx, float cy, float r, float width, Rgb color, float alpha = 1)
    {
        var (i0, i1, j0, j1) = Box(cx - r - width, cy - r - width, cx + r + width, cy + r + width);
        for (var j = j0; j <= j1; j++)
        {
            var y = SampleY(j);
            for (var i = i0; i <= i1; i++)
            {
                var x = SampleX(i);
                var d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (MathF.Abs(d - r) <= width / 2) Put(j * Width + i, color, alpha);
            }
        }
    }

    public void Triangle((float X, float Y) a, (float X, float Y) b, (float X, float Y) c, Rgb color, float alpha = 1)
    {
        var (i0, i1, j0, j1) = Box(MathF.Min(a.X, MathF.Min(b.X, c.X)), MathF.Min(a.Y, MathF.Min(b.Y, c.Y)),
            MathF.Max(a.X, MathF.Max(b.X, c.X)), MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
        static float Edge((float X, float Y) p, (float X, float Y) q, float x, float y) => (q.X - p.X) * (y - p.Y) - (q.Y - p.Y) * (x - p.X);
        for (var j = j0; j <= j1; j++)
        {
            var y = SampleY(j);
            for (var i = i0; i <= i1; i++)
            {
                var x = SampleX(i);
                var e0 = Edge(a, b, x, y);
                var e1 = Edge(b, c, x, y);
                var e2 = Edge(c, a, x, y);
                if ((e0 >= 0 && e1 >= 0 && e2 >= 0) || (e0 <= 0 && e1 <= 0 && e2 <= 0)) Put(j * Width + i, color, alpha);
            }
        }
    }

    /// <summary>Copies rows of <paramref name="from"/>, starting at its table y <see cref="OriginY"/> lines up with ours.</summary>
    public void CopyFrom(SampleCanvas from)
    {
        var row0 = (int)MathF.Round((OriginY - from.OriginY) * Scale);
        for (var j = 0; j < Height; j++)
        {
            var src = Math.Clamp(row0 + j, 0, from.Height - 1) * from.Width;
            Array.Copy(from.R, src, R, j * Width, Width);
            Array.Copy(from.G, src, G, j * Width, Width);
            Array.Copy(from.B, src, B, j * Width, Width);
        }
    }

    /// <summary>Lays an overlay with alpha over this canvas, matching rows by table y.</summary>
    public void Over(SampleCanvas overlay)
    {
        var row0 = (int)MathF.Round((OriginY - overlay.OriginY) * Scale);
        for (var j = 0; j < Height; j++)
        {
            var sj = row0 + j;
            if (sj < 0 || sj >= overlay.Height) continue;
            for (var i = 0; i < Width; i++)
            {
                var s = sj * overlay.Width + i;
                var a = overlay.A![s];
                if (a <= 0) continue;
                var k = j * Width + i;
                R[k] += (overlay.R[s] - R[k]) * a;
                G[k] += (overlay.G[s] - G[k]) * a;
                B[k] += (overlay.B[s] - B[k]) * a;
            }
        }
    }

    /// <summary>Averages each LED's samples. <paramref name="lift"/> adds a flash of colour.</summary>
    public Rgb Pixel(int px, int py)
    {
        float r = 0, g = 0, b = 0;
        for (var j = 0; j < Ss; j++)
        {
            var k = (py * Ss + j) * Width + px * Ss;
            for (var i = 0; i < Ss; i++, k++)
            {
                r += R[k]; g += G[k]; b += B[k];
            }
        }
        const float n = Ss * Ss;
        return new Rgb(r / n, g / n, b / n);
    }
}
