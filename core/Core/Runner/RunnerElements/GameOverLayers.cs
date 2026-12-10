using System.Drawing;
using Core.Display;

namespace Core.Runner.RunnerElements;

/// <summary>
/// Passes a finished game's drawing through to the panel, dimmed (and, for a loss, drained to a
/// dull red), so its last moment stays frozen behind the result. Text the game draws with the BDF
/// fonts goes straight to the LED canvas and can't be dimmed; canvas access is passed through so
/// those games still draw.
/// </summary>
internal sealed class DimDisplay : IDisplay, IDirectCanvasAccess
{
    private readonly IDisplay inner;

    public DimDisplay(IDisplay inner) => this.inner = inner;

    /// <summary>Brightness, 0 (off) to 1 (unchanged).</summary>
    public float Factor { get; set; } = 1f;

    /// <summary>Drain the colour to a dull red: the frame of a loss.</summary>
    public bool Bleed { get; set; }

    public int Width => inner.Width;
    public int Height => inner.Height;

    public void Clear() => inner.Clear();

    // The runner shows the frame; a game drawing its result shouldn't.
    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color) => inner.SetPixel(x, y, Shade(color));

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) =>
        inner.DrawCircle(x, y, radius, Shade(color), fillColor.HasValue ? Shade(fillColor.Value) : null);

    public void DrawLine(int x0, int y0, int x1, int y1, Color color) => inner.DrawLine(x0, y0, x1, y1, Shade(color));

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) =>
        inner.DrawRectangle(x, y, width, height, Shade(color), fillColor.HasValue ? Shade(fillColor.Value) : null);

    public object GetCanvas() => ((IDirectCanvasAccess)inner).GetCanvas();

    private Color Shade(Color c)
    {
        if (Bleed)
        {
            var grey = (c.R * 0.3f + c.G * 0.59f + c.B * 0.11f) * Factor;
            return Color.FromArgb(Clamp(grey * 1.1f), Clamp(grey * 0.22f), Clamp(grey * 0.25f));
        }
        return Color.FromArgb(Clamp(c.R * Factor), Clamp(c.G * Factor), Clamp(c.B * Factor));
    }

    private static int Clamp(float v) => Math.Clamp((int)v, 0, 255);
}

/// <summary>
/// Records which pixels get drawn and ignores their colour, so text can be drawn once and then
/// painted pixel by pixel: shaded, outlined, glinting.
/// </summary>
internal sealed class MaskDisplay : IDisplay
{
    private readonly bool[,] on;

    public MaskDisplay(int width, int height)
    {
        Width = width;
        Height = height;
        on = new bool[width, height];
    }

    public int Width { get; }
    public int Height { get; }

    public bool this[int x, int y] => x >= 0 && y >= 0 && x < Width && y < Height && on[x, y];

    public void Clear() => Array.Clear(on);

    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color)
    {
        if (x >= 0 && y >= 0 && x < Width && y < Height) on[x, y] = true;
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var j = -radius; j <= radius; j++)
        for (var i = -radius; i <= radius; i++)
            if (i * i + j * j <= radius * radius) SetPixel(x + i, y + j, color);
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (var s = 0; s <= steps; s++)
        {
            var t = steps == 0 ? 0f : s / (float)steps;
            SetPixel((int)MathF.Round(x0 + t * (x1 - x0)), (int)MathF.Round(y0 + t * (y1 - y0)), color);
        }
    }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            if (fillColor.HasValue || i == 0 || j == 0 || i == width - 1 || j == height - 1)
                SetPixel(x + i, y + j, color);
    }
}
