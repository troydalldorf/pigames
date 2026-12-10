using System.Drawing;

namespace Core.Display;

/// <summary>
/// Turns everything drawn through it 180°, so a player sitting at the far end of the box sees it
/// the right way up: draw player 2's half in its own coordinates, as if it were player 1's.
/// </summary>
public class RotatedDisplay : IDisplay
{
    private readonly IDisplay inner;

    public RotatedDisplay(IDisplay inner)
    {
        this.inner = inner;
    }

    public int Width => inner.Width;
    public int Height => inner.Height;

    /// <summary>Where a point drawn at (x, y) lands on the real screen.</summary>
    public (int X, int Y) ToScreen(int x, int y) => (inner.Width - 1 - x, inner.Height - 1 - y);

    public void Clear() => inner.Clear();

    public void Update(int? frameIntervalMs) => inner.Update(frameIntervalMs);

    public void SetPixel(int x, int y, Color color)
    {
        var (sx, sy) = ToScreen(x, y);
        inner.SetPixel(sx, sy, color);
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        var (sx, sy) = ToScreen(x, y);
        inner.DrawCircle(sx, sy, radius, color, fillColor);
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        var (sx0, sy0) = ToScreen(x0, y0);
        var (sx1, sy1) = ToScreen(x1, y1);
        inner.DrawLine(sx0, sy0, sx1, sy1, color);
    }

    // The rectangle's far corner becomes its near one.
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) =>
        inner.DrawRectangle(inner.Width - x - width, inner.Height - y - height, width, height, color, fillColor);
}
