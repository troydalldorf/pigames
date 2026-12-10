using System.Drawing;
using Core.Display;

namespace Minesweeper;

/// <summary>
/// A 64x64 picture drawn off screen, then copied to the panel. Drawing to it first lets the game
/// dim the whole picture behind a card, turn it round for player 2 and fold it as the turn passes.
/// Anything drawn outside it is dropped.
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

    /// <summary>
    /// Copies the picture to the panel: turned round if <paramref name="rotate"/>, squashed towards
    /// the middle row by <paramref name="fold"/> (1 is flat, 0 is a line), shifted by a shake.
    /// </summary>
    public void Blit(IDisplay target, bool rotate, float fold = 1, int shakeX = 0, int shakeY = 0)
    {
        for (var y = 0; y < Size; y++)
        {
            int srcY;
            if (fold >= 0.999f) srcY = y;
            else
            {
                if (fold <= 0.02f) continue;
                srcY = (int)MathF.Floor((y + 0.5f - Size / 2f) / fold + Size / 2f);
                if (srcY is < 0 or >= Size) continue;
            }
            srcY -= shakeY;
            for (var x = 0; x < Size; x++)
            {
                var c = Get(x - shakeX, srcY);
                if (c.R + c.G + c.B == 0) continue;
                if (rotate) target.SetPixel(Size - 1 - x, Size - 1 - y, c);
                else target.SetPixel(x, y, c);
            }
        }
    }
}
