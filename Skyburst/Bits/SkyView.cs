using System.Drawing;
using Core.Display;

namespace Skyburst.Bits;

/// <summary>
/// Draws one sky in its own screen coordinates (its width wide, 64 tall), clipped to it. In a duel
/// seat 0 is the left half of the screen and seat 1 the right half, turned round to face the far seat.
/// The offsets shake everything drawn while they're set.
/// </summary>
public class SkyView : IDisplay
{
    private readonly IDisplay inner;
    private readonly int tower;
    private readonly bool duel;

    public SkyView(IDisplay inner, int seat, bool duel)
    {
        this.inner = inner;
        this.tower = seat;
        this.duel = duel;
        Width = duel ? 32 : 64;
    }

    public int Width { get; }
    public int Height => 64;
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }

    public void Clear() { }
    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color)
    {
        x += OffsetX;
        y += OffsetY;
        if (x < 0 || x >= Width || y < 0 || y > 63) return;
        if (tower == 0) inner.SetPixel(x, y, color);
        else inner.SetPixel(63 - x, 63 - y, color);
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
}
