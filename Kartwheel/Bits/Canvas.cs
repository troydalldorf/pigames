using System.Drawing;
using Core.Display;

namespace Kartwheel.Bits;

/// <summary>
/// A 64-wide pixel buffer that is also an <see cref="IDisplay"/>, so the floor view can write ints
/// fast and the HUD can use TinyFont. Each player's view is drawn into one, then copied to the
/// panel: player 2's turned round to face their seat.
/// </summary>
public sealed class Canvas : IDisplay
{
    public readonly int[] Px;

    public Canvas(int height)
    {
        Height = height;
        Px = new int[64 * height];
    }

    public int Width => 64;
    public int Height { get; }

    public void Clear() => Array.Clear(Px);
    public void Update(int? frameIntervalMs) { }

    public void Set(int x, int y, int rgb)
    {
        if ((uint)x < 64 && (uint)y < (uint)Height) Px[y * 64 + x] = rgb & Pal.RgbMask;
    }

    public int Get(int x, int y) => (uint)x < 64 && (uint)y < (uint)Height ? Px[y * 64 + x] : 0;

    public void SetPixel(int x, int y, Color color) => Set(x, y, color.R << 16 | color.G << 8 | color.B);

    public void Fill(int x, int y, int w, int h, int rgb)
    {
        for (var j = Math.Max(0, y); j < Math.Min(Height, y + h); j++)
        for (var i = Math.Max(0, x); i < Math.Min(64, x + w); i++)
            Px[j * 64 + i] = rgb;
    }

    /// <summary>Darkens a band so text over the scene stays readable.</summary>
    public void Shade(int x, int y, int w, int h, float k)
    {
        for (var j = Math.Max(0, y); j < Math.Min(Height, y + h); j++)
        for (var i = Math.Max(0, x); i < Math.Min(64, x + w); i++)
            Px[j * 64 + i] = Pal.Scale(Px[j * 64 + i], k);
    }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        var c = color.R << 16 | color.G << 8 | color.B;
        if (fillColor is { } f) Fill(x, y, width, height, f.R << 16 | f.G << 8 | f.B);
        for (var i = 0; i < width; i++)
        {
            Set(x + i, y, c);
            Set(x + i, y + height - 1, c);
        }
        for (var j = 0; j < height; j++)
        {
            Set(x, y + j, c);
            Set(x + width - 1, y + j, c);
        }
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            SetPixel(x0, y0, color);
            if (x0 == x1 && y0 == y1) return;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var j = -radius; j <= radius; j++)
        for (var i = -radius; i <= radius; i++)
        {
            var d = i * i + j * j;
            if (d > radius * radius + radius) continue;
            if (fillColor is { } f && d < radius * radius - radius) SetPixel(x + i, y + j, f);
            else if (d >= radius * radius - radius) SetPixel(x + i, y + j, color);
        }
    }

    /// <summary>Copies this buffer onto the panel at row <paramref name="top"/>; turned 180° for the far seat.</summary>
    public void CopyTo(IDisplay display, int top, bool turned)
    {
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < 64; x++)
        {
            var c = Px[y * 64 + x];
            var color = Color.FromArgb(c >> 16 & 255, c >> 8 & 255, c & 255);
            if (turned) display.SetPixel(63 - x, top + Height - 1 - y, color);
            else display.SetPixel(x, top + y, color);
        }
    }
}
