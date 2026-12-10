using System.Drawing;

namespace Core.Display;

/// <summary>
/// Wraps a display and shifts everything drawn through it by (OffsetX, OffsetY), clipping at the
/// edges. Used for screen shake: draw the frame through this instead of the real display.
/// Text drawn with the BDF fonts goes straight to the LED canvas and isn't shifted; use
/// <see cref="Fonts.TinyFont"/> for text that should shake.
/// </summary>
public class OffsetDisplay : IDisplay
{
    private readonly IDisplay inner;

    public OffsetDisplay(IDisplay inner, int offsetX = 0, int offsetY = 0)
    {
        this.inner = inner;
        OffsetX = offsetX;
        OffsetY = offsetY;
    }

    public int OffsetX { get; set; }
    public int OffsetY { get; set; }

    public int Width => inner.Width;
    public int Height => inner.Height;

    public void Clear() => inner.Clear();

    public void Update(int? frameIntervalMs) => inner.Update(frameIntervalMs);

    public void SetPixel(int x, int y, Color color)
    {
        x += OffsetX;
        y += OffsetY;
        if (x < 0 || y < 0 || x >= inner.Width || y >= inner.Height) return;
        inner.SetPixel(x, y, color);
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) =>
        inner.DrawCircle(x + OffsetX, y + OffsetY, radius, color, fillColor);

    public void DrawLine(int x0, int y0, int x1, int y1, Color color) =>
        inner.DrawLine(x0 + OffsetX, y0 + OffsetY, x1 + OffsetX, y1 + OffsetY, color);

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        // Clip to the screen so shifted shapes never draw off the edge.
        x += OffsetX;
        y += OffsetY;
        var x2 = Math.Min(inner.Width, x + width);
        var y2 = Math.Min(inner.Height, y + height);
        x = Math.Max(0, x);
        y = Math.Max(0, y);
        if (x2 <= x || y2 <= y) return;
        inner.DrawRectangle(x, y, x2 - x, y2 - y, color, fillColor);
    }
}
