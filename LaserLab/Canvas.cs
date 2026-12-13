using System.Drawing;
using Core.Display;

namespace LaserLab;

/// <summary>
/// The 64x64 picture, built off screen and copied to the panel. Besides plain drawing it can add light
/// (<see cref="Add"/>), keep the brighter colour (<see cref="Lighten"/>), scale what's there
/// (<see cref="Dim"/>) and shift the whole picture for a screen shake.
/// </summary>
internal sealed class Canvas : IDisplay
{
    public const int Size = 64;
    private readonly int[] r = new int[Size * Size], g = new int[Size * Size], b = new int[Size * Size];

    public int Width => Size;
    public int Height => Size;

    public void Clear()
    {
        Array.Clear(r);
        Array.Clear(g);
        Array.Clear(b);
    }

    public void Update(int? frameIntervalMs) { }

    public Color Get(int x, int y)
    {
        if (x is < 0 or >= Size || y is < 0 or >= Size) return Color.Black;
        var i = y * Size + x;
        return Color.FromArgb(Math.Min(255, r[i]), Math.Min(255, g[i]), Math.Min(255, b[i]));
    }

    public void SetPixel(int x, int y, Color color)
    {
        if (x is < 0 or >= Size || y is < 0 or >= Size) return;
        var i = y * Size + x;
        r[i] = color.R;
        g[i] = color.G;
        b[i] = color.B;
    }

    /// <summary>Adds light: <paramref name="color"/> times <paramref name="k"/> on top of what's there.</summary>
    public void Add(int x, int y, Color color, float k = 1)
    {
        if (x is < 0 or >= Size || y is < 0 or >= Size || k <= 0) return;
        var i = y * Size + x;
        r[i] += (int)(color.R * k);
        g[i] += (int)(color.G * k);
        b[i] += (int)(color.B * k);
    }

    /// <summary>Keeps whichever is brighter, channel by channel.</summary>
    public void Lighten(int x, int y, Color color, float k = 1)
    {
        if (x is < 0 or >= Size || y is < 0 or >= Size || k <= 0) return;
        var i = y * Size + x;
        r[i] = Math.Max(r[i], (int)(color.R * k));
        g[i] = Math.Max(g[i], (int)(color.G * k));
        b[i] = Math.Max(b[i], (int)(color.B * k));
    }

    public void Set(int x, int y, Color color, float k)
    {
        if (x is < 0 or >= Size || y is < 0 or >= Size) return;
        var i = y * Size + x;
        r[i] = (int)(color.R * k);
        g[i] = (int)(color.G * k);
        b[i] = (int)(color.B * k);
    }

    public void Fill(int x, int y, int w, int h, Color color, float k = 1)
    {
        for (var j = y; j < y + h; j++)
        for (var i = x; i < x + w; i++)
            Set(i, j, color, k);
    }

    public void AddRect(int x, int y, int w, int h, Color color, float k = 1)
    {
        for (var j = y; j < y + h; j++)
        for (var i = x; i < x + w; i++)
            Add(i, j, color, k);
    }

    public void Frame(int x, int y, int w, int h, Color color, float k = 1)
    {
        for (var i = x; i < x + w; i++)
        {
            Set(i, y, color, k);
            Set(i, y + h - 1, color, k);
        }
        for (var j = y; j < y + h; j++)
        {
            Set(x, j, color, k);
            Set(x + w - 1, j, color, k);
        }
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        var err = dx + dy;
        while (true)
        {
            SetPixel(x0, y0, color);
            if (x0 == x1 && y0 == y1) return;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
        {
            var edge = i == 0 || j == 0 || i == width - 1 || j == height - 1;
            if (edge) SetPixel(x + i, y + j, color);
            else if (fillColor != null) SetPixel(x + i, y + j, fillColor.Value);
        }
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var j = -radius; j <= radius; j++)
        for (var i = -radius; i <= radius; i++)
        {
            var d = i * i + j * j;
            if (d > radius * radius + radius) continue;
            var edge = d > (radius - 1) * (radius - 1) + radius - 1;
            if (edge) SetPixel(x + i, y + j, color);
            else if (fillColor != null) SetPixel(x + i, y + j, fillColor.Value);
        }
    }

    /// <summary>Darkens everything drawn so far, in the rectangle given (all of it by default).</summary>
    public void Dim(float factor, int x = 0, int y = 0, int w = Size, int h = Size)
    {
        for (var j = Math.Max(0, y); j < Math.Min(Size, y + h); j++)
        for (var i = Math.Max(0, x); i < Math.Min(Size, x + w); i++)
        {
            var k = j * Size + i;
            r[k] = (int)(r[k] * factor);
            g[k] = (int)(g[k] * factor);
            b[k] = (int)(b[k] * factor);
        }
    }

    /// <summary>Average brightness of the last picture copied out, 0 to 255.</summary>
    public double LastBrightness { get; private set; }

    /// <summary>Copies the picture to the panel, shifted by (dx, dy) for a shake.</summary>
    public void Blit(IDisplay target, int dx = 0, int dy = 0)
    {
        // The cabinet uses one supply for the panel and Pi. Dense, multi-beam boards and
        // celebration cards can otherwise exceed the same mean brightness budget as Shunt.
        // Scale only unusually bright frames, preserving all colors and relative contrast.
        var energy = 0L;
        for (var i = 0; i < r.Length; i++)
            energy += Math.Min(255, Math.Max(r[i], Math.Max(g[i], b[i])));
        var scale = Math.Min(1.0, 44.0 * Size * Size / Math.Max(1, energy));
        long sum = 0;
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var i = y * Size + x;
            int cr = (int)(Math.Min(255, r[i]) * scale), cg = (int)(Math.Min(255, g[i]) * scale),
                cb = (int)(Math.Min(255, b[i]) * scale);
            if (cr + cg + cb == 0) continue;
            sum += Math.Max(cr, Math.Max(cg, cb));
            int tx = x + dx, ty = y + dy;
            if (tx is < 0 or >= Size || ty is < 0 or >= Size) continue;
            target.SetPixel(tx, ty, Color.FromArgb(cr, cg, cb));
        }
        LastBrightness = sum / (double)(Size * Size);
    }
}
