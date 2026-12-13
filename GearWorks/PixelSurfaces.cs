using System.Drawing;
using Core.Display;

namespace GearWorks;

/// <summary>Adapters for the existing LitCanvas pipeline and the native pixel font/effects APIs.
/// The framebuffer also limits unusually bright celebration frames on the shared Pi power supply.</summary>
internal abstract class PixelSurface : IDisplay
{
    public int Width => 64;
    public int Height => 64;
    public abstract void Clear();
    public abstract void SetPixel(int x, int y, Color color);
    public void Update(int? frameIntervalMs) { }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (int j = 0; j < height; j++)
        for (int i = 0; i < width; i++)
            if (i == 0 || j == 0 || i == width - 1 || j == height - 1) SetPixel(x + i, y + j, color);
            else if (fillColor is Color fill) SetPixel(x + i, y + j, fill);
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (int j = -radius; j <= radius; j++)
        for (int i = -radius; i <= radius; i++)
        {
            int d = i * i + j * j;
            if (d > radius * radius + radius) continue;
            if (d >= (radius - 1) * (radius - 1)) SetPixel(x + i, y + j, color);
            else if (fillColor is Color fill) SetPixel(x + i, y + j, fill);
        }
    }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;
        while (true)
        {
            SetPixel(x0, y0, color);
            if (x0 == x1 && y0 == y1) return;
            int twice = 2 * err;
            if (twice >= dy) { err += dy; x0 += sx; }
            if (twice <= dx) { err += dx; y0 += sy; }
        }
    }
}

internal sealed class LitSurface(LitCanvas lit) : PixelSurface
{
    public override void SetPixel(int x, int y, Color c) => lit.Set(x, y, c);
    public override void Clear() => lit.Clear();
}

internal sealed class PanelFrame : PixelSurface
{
    private readonly Color[] pixels = new Color[64 * 64];
    public override void Clear() => Array.Clear(pixels);
    public override void SetPixel(int x, int y, Color c) { if ((uint)x < 64 && (uint)y < 64) pixels[y * 64 + x] = c; }
    public void Fill(int x, int y, int w, int h, Color c) => DrawRectangle(x, y, w, h, c, c);
    public void Dim(float f)
    {
        for (int i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i]; pixels[i] = Color.FromArgb((int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
        }
    }
    public void Present(IDisplay display)
    {
        // Same conservative 44/255 mean max-channel budget as Laser Lab. Saturated sparks remain
        // bright in normal scenes; dense UI/cascade frames preserve their contrast as they scale.
        long total = 0;
        foreach (var c in pixels) total += Math.Max(c.R, Math.Max(c.G, c.B));
        float scale = (float)Math.Min(1, 44.0 * pixels.Length / Math.Max(1, total));
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            var c = pixels[y * 64 + x];
            display.SetPixel(x, y, Color.FromArgb((int)(c.R * scale), (int)(c.G * scale), (int)(c.B * scale)));
        }
    }
}
