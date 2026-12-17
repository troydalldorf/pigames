using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Hearthstead.Bits;

/// <summary>One seat's view, 64 wide and 64 or 32 high, copied to the panel (turned round for player 2).</summary>
public sealed class Canvas : IDisplay
{
    public readonly int H;
    private readonly float[] px;

    public Canvas(int h)
    {
        H = h;
        px = new float[64 * h * 3];
    }

    public int Width => 64;
    public int Height => H;
    public void Clear() => Array.Clear(px);
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color c) => Put(x, y, new Rgb(c.R, c.G, c.B));
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) => throw new NotSupportedException();
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++) SetPixel(x + i, y + j, color);
    }

    public void Put(int x, int y, Rgb c)
    {
        if ((uint)x >= 64 || (uint)y >= (uint)H) return;
        var i = (y * 64 + x) * 3;
        (px[i], px[i + 1], px[i + 2]) = (c.R, c.G, c.B);
    }

    public Rgb Get(int x, int y)
    {
        var i = (y * 64 + x) * 3;
        return new Rgb(px[i], px[i + 1], px[i + 2]);
    }

    public void Dim(int x, int y, int w, int h, float k)
    {
        for (var j = Math.Max(0, y); j < Math.Min(H, y + h); j++)
        for (var i = Math.Max(0, x); i < Math.Min(64, x + w); i++)
        {
            var n = (j * 64 + i) * 3;
            px[n] *= k; px[n + 1] *= k; px[n + 2] *= k;
        }
    }

    public void Shade(float k) => Dim(0, 0, 64, H, k);

    public void Tint(Rgb c, double a)
    {
        for (var i = 0; i < px.Length; i += 3)
        {
            px[i] += (float)((c.R - px[i]) * a);
            px[i + 1] += (float)((c.G - px[i + 1]) * a);
            px[i + 2] += (float)((c.B - px[i + 2]) * a);
        }
    }

    /// <summary>Mean brightness, 0..1.</summary>
    public double Brightness()
    {
        double s = 0;
        foreach (var v in px) s += Math.Clamp(v, 0, 255);
        return s / (px.Length * 255.0);
    }

    /// <summary>Turns a finished view down if it's brighter than the cabinet's supply likes.</summary>
    public void Cap(double most)
    {
        var mean = Brightness();
        if (mean > most) Shade((float)(most / mean));
    }

    /// <summary>Text on a darkened strip, so it reads over any scene. x below 0 counts from the right edge.</summary>
    public void Text(string s, int x, int y, Rgb c, float strip = .22f)
    {
        var w = TinyFont.Width(s);
        if (x < 0) x = 64 + x - w;
        if (strip < 1) Dim(x - 1, y - 1, w + 2, 7, strip);
        TinyFont.Draw(this, x, y, ToColor(c), s);
    }

    public void Centered(string s, int y, Rgb c, float strip = .22f) => Text(s, (64 - TinyFont.Width(s)) / 2, y, c, strip);

    /// <summary>Lines of text in the middle of the view.</summary>
    public void Card(params (string Text, Rgb Color)[] lines)
    {
        var y = (H - lines.Length * 8) / 2 + 1;
        foreach (var (text, color) in lines)
        {
            Centered(text, y, color, .5f);
            y += 8;
        }
    }

    private static Color ToColor(Rgb c) => Color.FromArgb((int)Math.Clamp(c.R, 0, 255), (int)Math.Clamp(c.G, 0, 255), (int)Math.Clamp(c.B, 0, 255));

    public void CopyTo(IDisplay display, int top, bool turned)
    {
        for (var y = 0; y < H; y++)
        for (var x = 0; x < 64; x++)
        {
            var c = ToColor(Get(x, y));
            if (turned) display.SetPixel(63 - x, top + H - 1 - y, c);
            else display.SetPixel(x, top + y, c);
        }
    }
}
