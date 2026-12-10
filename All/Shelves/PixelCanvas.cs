using System.Drawing;
using Core.Display;

namespace All.Shelves;

/// <summary>
/// An off-screen picture the menu draws into before copying it to the panel. It is an
/// <see cref="IDisplay"/>, so TinyFont and anything else that draws on a display can draw here.
/// While drawing, <see cref="OffsetX"/>/<see cref="OffsetY"/> shift everything, <see cref="Dim"/>
/// darkens it, and <see cref="Clip"/> drops anything outside a rectangle. Short helpers (S, R, B, C,
/// O, L) take hex colours and fractional positions so icons read like the prototype they came from.
/// </summary>
public sealed class PixelCanvas : IDisplay
{
    private static readonly Dictionary<string, Color> Hex = new();
    private readonly Color[] pixels;
    private readonly bool[] lit;

    public PixelCanvas(int width, int height)
    {
        Width = width;
        Height = height;
        pixels = new Color[width * height];
        lit = new bool[width * height];
        Clip = new Rectangle(0, 0, width, height);
    }

    public int Width { get; }
    public int Height { get; }
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }
    public float Dim { get; set; } = 1f;
    public Rectangle Clip { get; set; }

    public static Color H(string hex)
    {
        if (Hex.TryGetValue(hex, out var c)) return c;
        c = Color.FromArgb(Convert.ToInt32(hex[1..3], 16), Convert.ToInt32(hex[3..5], 16), Convert.ToInt32(hex[5..7], 16));
        Hex[hex] = c;
        return c;
    }

    public static Color Scale(Color c, float f) =>
        Color.FromArgb(Math.Clamp((int)(c.R * f), 0, 255), Math.Clamp((int)(c.G * f), 0, 255), Math.Clamp((int)(c.B * f), 0, 255));

    /// <summary>Resets the drawing state (offset, dim, clip) to plain.</summary>
    public void ResetState()
    {
        OffsetX = OffsetY = 0;
        Dim = 1f;
        Clip = new Rectangle(0, 0, Width, Height);
    }

    public void Clear()
    {
        Array.Clear(pixels);
        Array.Clear(lit);
    }

    public void Update(int? frameIntervalMs) { }

    public bool IsLit(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && lit[y * Width + x];
    public Color Get(int x, int y) => pixels[y * Width + x];

    public void SetPixel(int x, int y, Color color)
    {
        x += OffsetX;
        y += OffsetY;
        if (x < 0 || y < 0 || x >= Width || y >= Height || !Clip.Contains(x, y)) return;
        var i = y * Width + x;
        pixels[i] = Dim >= 0.999f ? color : Scale(color, Dim);
        lit[i] = true;
    }

    public void S(double x, double y, Color c) => SetPixel((int)Math.Round(x), (int)Math.Round(y), c);
    public void S(double x, double y, string c) => S(x, y, H(c));

    public void R(double x, double y, int w, int h, Color c)
    {
        int x0 = (int)Math.Round(x), y0 = (int)Math.Round(y);
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++)
            SetPixel(x0 + i, y0 + j, c);
    }

    public void R(double x, double y, int w, int h, string c) => R(x, y, w, h, H(c));

    /// <summary>Outline of a box.</summary>
    public void B(double x, double y, int w, int h, Color c)
    {
        int x0 = (int)Math.Round(x), y0 = (int)Math.Round(y);
        for (var i = 0; i < w; i++)
        {
            SetPixel(x0 + i, y0, c);
            SetPixel(x0 + i, y0 + h - 1, c);
        }
        for (var j = 1; j < h - 1; j++)
        {
            SetPixel(x0, y0 + j, c);
            SetPixel(x0 + w - 1, y0 + j, c);
        }
    }

    public void B(double x, double y, int w, int h, string c) => B(x, y, w, h, H(c));

    /// <summary>Filled disc.</summary>
    public void C(double cx, double cy, double r, Color c)
    {
        var n = (int)Math.Ceiling(r);
        for (var y = -n; y <= r; y++)
        for (var x = -n; x <= r; x++)
            if (x * x + y * y <= r * r + r * 0.8)
                S(cx + x, cy + y, c);
    }

    public void C(double cx, double cy, double r, string c) => C(cx, cy, r, H(c));

    /// <summary>Ring of radius r.</summary>
    public void O(double cx, double cy, int r, Color c)
    {
        for (var y = -r - 1; y <= r + 1; y++)
        for (var x = -r - 1; x <= r + 1; x++)
            if (Math.Abs(Math.Sqrt(x * x + y * y) - r) < 0.55)
                S(cx + x, cy + y, c);
    }

    public void O(double cx, double cy, int r, string c) => O(cx, cy, r, H(c));

    public void L(double ax, double ay, double bx, double by, Color c)
    {
        int x0 = (int)Math.Round(ax), y0 = (int)Math.Round(ay), x1 = (int)Math.Round(bx), y1 = (int)Math.Round(by);
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, e = dx + dy;
        while (true)
        {
            SetPixel(x0, y0, c);
            if (x0 == x1 && y0 == y1) break;
            var e2 = 2 * e;
            if (e2 >= dy) { e += dy; x0 += sx; }
            if (e2 <= dx) { e += dx; y0 += sy; }
        }
    }

    public void L(double ax, double ay, double bx, double by, string c) => L(ax, ay, bx, by, H(c));

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        if (fillColor != null) C(x, y, radius, fillColor.Value);
        O(x, y, radius, color);
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color) => L(x0, y0, x1, y1, color);

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        if (fillColor != null) R(x, y, width, height, fillColor.Value);
        B(x, y, width, height, color);
    }

    /// <summary>
    /// Draws <paramref name="src"/> with its top-left at (x, y), each source pixel scaled up by
    /// <paramref name="scale"/> (nearest neighbour) and darkened by <paramref name="dim"/>.
    /// Unlit source pixels are left alone.
    /// </summary>
    public void Blit(PixelCanvas src, int x, int y, double scale, float dim)
    {
        var n = (int)Math.Round(src.Width * scale);
        for (var j = 0; j < n; j++)
        for (var i = 0; i < n; i++)
        {
            int sx = Math.Min(src.Width - 1, (int)(i / scale)), sy = Math.Min(src.Height - 1, (int)(j / scale));
            if (!src.lit[sy * src.Width + sx]) continue;
            var c = src.pixels[sy * src.Width + sx];
            SetPixel(x + i, y + j, dim >= 0.999f ? c : Scale(c, dim));
        }
    }

    /// <summary>Copies every lit pixel that isn't black to the panel.</summary>
    public void CopyTo(IDisplay display)
    {
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var i = y * Width + x;
            if (!lit[i]) continue;
            var c = pixels[i];
            if (c.R == 0 && c.G == 0 && c.B == 0) continue;
            display.SetPixel(x, y, c);
        }
    }

    /// <summary>Average brightness of the whole picture, 0 (dark) to 1 (all white).</summary>
    public double Brightness()
    {
        double sum = 0;
        for (var i = 0; i < pixels.Length; i++)
            if (lit[i]) sum += (pixels[i].R + pixels[i].G + pixels[i].B) / 765.0;
        return sum / pixels.Length;
    }
}
