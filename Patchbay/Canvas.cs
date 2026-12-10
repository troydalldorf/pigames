using System.Drawing;
using Core.Display;

namespace Patchbay;

/// <summary>
/// A 64x64 picture drawn off screen, then copied to the panel, so the game can dim everything
/// behind a result card. Anything drawn outside it is dropped.
/// </summary>
internal sealed class Canvas : IDisplay
{
    public const int Size = 64;
    private readonly Color[] pixels = new Color[Size * Size];

    public int Width => Size;
    public int Height => Size;

    public void Clear() => Array.Fill(pixels, Color.Black);

    public void Update(int? frameIntervalMs) { }

    public Color Get(int x, int y) => x is >= 0 and < Size && y is >= 0 and < Size ? pixels[y * Size + x] : Color.Black;

    public void SetPixel(int x, int y, Color color)
    {
        if (x is >= 0 and < Size && y is >= 0 and < Size) pixels[y * Size + x] = color;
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

    /// <summary>Darkens everything drawn so far (behind a card).</summary>
    public void Dim(float factor)
    {
        for (var i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i];
            pixels[i] = Color.FromArgb((int)(c.R * factor), (int)(c.G * factor), (int)(c.B * factor));
        }
    }

    /// <summary>Average brightness of the last picture copied out, 0 to 255.</summary>
    public double LastBrightness { get; private set; }

    /// <summary>Copies the picture to the panel.</summary>
    public void Blit(IDisplay target)
    {
        long sum = 0;
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var c = pixels[y * Size + x];
            if (c.R + c.G + c.B == 0) continue;
            sum += Math.Max(c.R, Math.Max(c.G, c.B));
            target.SetPixel(x, y, c);
        }
        LastBrightness = sum / (double)(Size * Size);
    }
}
