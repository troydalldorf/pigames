using System.Drawing;
using Core.Display;

namespace Mastermind;

/// <summary>
/// Passes drawing straight through, except lines that reach past the panel's edge, which it draws
/// pixel by pixel and clips. Sits under the screen shake, whose offset can push edge lines off.
/// </summary>
internal sealed class ClipDisplay : IDisplay
{
    private readonly IDisplay inner;

    public ClipDisplay(IDisplay inner)
    {
        this.inner = inner;
    }

    public int Width => inner.Width;
    public int Height => inner.Height;
    public void Clear() => inner.Clear();
    public void Update(int? frameIntervalMs) => inner.Update(frameIntervalMs);

    public void SetPixel(int x, int y, Color color)
    {
        if (x >= 0 && y >= 0 && x < Width && y < Height) inner.SetPixel(x, y, color);
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) =>
        inner.DrawCircle(x, y, radius, color, fillColor);

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        if (Inside(x0, y0) && Inside(x1, y1))
        {
            inner.DrawLine(x0, y0, x1, y1, color);
            return;
        }
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (var i = 0; i <= steps; i++)
        {
            var x = steps == 0 ? x0 : x0 + (int)Math.Round((x1 - x0) * i / (double)steps);
            var y = steps == 0 ? y0 : y0 + (int)Math.Round((y1 - y0) * i / (double)steps);
            SetPixel(x, y, color);
        }
    }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) =>
        inner.DrawRectangle(x, y, width, height, color, fillColor);

    private bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
}
