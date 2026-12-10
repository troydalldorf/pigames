using System.Drawing;
using Core.Display;

namespace Lanternfall.Bits;

/// <summary>
/// Draws onto the panel through the screen effects: a shake offset, a light map (the dark: each pixel is
/// dimmed by how lit its spot is) and a flash tint. The panel has no transparency, so this is how
/// everything gets darkened or washed with colour. Clips to the 64x64 screen.
/// </summary>
public class FxView : IDisplay
{
    private readonly IDisplay inner;

    public FxView(IDisplay inner)
    {
        this.inner = inner;
    }

    public int Width => 64;
    public int Height => 64;
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }
    /// <summary>64x64 brightness, 0 to 1, by screen position; null when the lights are on.</summary>
    public float[]? Light { get; set; }
    /// <summary>Rows above this are left alone: the HUD strip.</summary>
    public int MinY { get; set; }
    public Color Tint { get; set; }
    public float TintAmount { get; set; }

    public void Clear() { }
    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color)
    {
        x += OffsetX;
        y += OffsetY;
        if (x < 0 || x > 63 || y < MinY || y > 63) return;
        if (Light != null) color = Scale(color, Light[y * 64 + x]);
        if (TintAmount > 0) color = Mix(color, Tint, TintAmount);
        inner.SetPixel(x, y, color);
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

    public void Fill(int x, int y, int width, int height, Color color)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            SetPixel(x + i, y + j, color);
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

    public static Color Scale(Color c, float f)
    {
        f = Math.Clamp(f, 0, 1);
        return Color.FromArgb((int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
    }

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
}
