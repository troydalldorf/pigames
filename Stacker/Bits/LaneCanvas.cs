using System.Drawing;
using Core.Display;

namespace Stacker.Bits;

/// <summary>
/// One player's lane, drawn into its own buffer so things can blend (clouds, trails, the sweep), then
/// copied to the panel. Alone the lane is the whole 64×64 panel; in a duel it's 32 wide, player 1 on
/// the left and player 2 on the right, turned round to face the far seat. Offsets shake what's drawn
/// while they're set.
/// </summary>
public class LaneCanvas : IDisplay
{
    private readonly Color[] pixels;

    public LaneCanvas(int width)
    {
        Width = width;
        pixels = new Color[width * 64];
    }

    public int Width { get; }
    public int Height => 64;
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }

    public void Clear() => Array.Fill(pixels, Color.Black);
    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color)
    {
        x += OffsetX;
        y += OffsetY;
        if (x < 0 || x >= Width || y < 0 || y > 63) return;
        pixels[y * Width + x] = color;
    }

    /// <summary>Mixes <paramref name="color"/> over what's there, <paramref name="alpha"/> of the way.</summary>
    public void Blend(int x, int y, Color color, float alpha)
    {
        x += OffsetX;
        y += OffsetY;
        if (x < 0 || x >= Width || y < 0 || y > 63 || alpha <= 0) return;
        alpha = Math.Min(1, alpha);
        var c = pixels[y * Width + x];
        pixels[y * Width + x] = Color.FromArgb(
            (int)(c.R + (color.R - c.R) * alpha),
            (int)(c.G + (color.G - c.G) * alpha),
            (int)(c.B + (color.B - c.B) * alpha));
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

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (var i = 0; i <= steps; i++)
        {
            var t = steps == 0 ? 0 : i / (float)steps;
            SetPixel((int)MathF.Round(x0 + (x1 - x0) * t), (int)MathF.Round(y0 + (y1 - y0) * t), color);
        }
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var a = 0; a < 24; a++)
        {
            var angle = a * MathF.Tau / 24;
            SetPixel((int)MathF.Round(x + MathF.Cos(angle) * radius), (int)MathF.Round(y + MathF.Sin(angle) * radius), color);
        }
    }

    /// <summary>Copies the lane to the panel at column <paramref name="left"/>, turned round if <paramref name="flip"/>.</summary>
    public void CopyTo(IDisplay panel, int left, bool flip)
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < Width; x++)
        {
            var c = pixels[y * Width + x];
            if (c.R + c.G + c.B == 0) continue;
            if (flip) panel.SetPixel(left + Width - 1 - x, 63 - y, c);
            else panel.SetPixel(left + x, y, c);
        }
    }
}
