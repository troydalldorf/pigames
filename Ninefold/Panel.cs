using System.Drawing;
using Core.Display;

namespace Ninefold;

/// <summary>A colour with float channels (0-255) so light can be added up and mixed.</summary>
internal readonly record struct Rgb(float R, float G, float B)
{
    public static readonly Rgb Black = new(0, 0, 0);
    public static readonly Rgb White = new(255, 255, 255);

    public static Rgb operator *(Rgb c, float k) => new(c.R * k, c.G * k, c.B * k);

    public static Rgb Mix(Rgb a, Rgb b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);

    /// <summary>Hue in degrees (any value), saturation and value 0 to 1.</summary>
    public static Rgb Hsv(float h, float s, float v)
    {
        h = (h % 360 + 360) % 360 / 60;
        var i = (int)h;
        var f = h - i;
        float p = v * (1 - s), q = v * (1 - s * f), u = v * (1 - s * (1 - f));
        var (r, g, b) = i switch { 0 => (v, u, p), 1 => (q, v, p), 2 => (p, v, u), 3 => (p, q, v), 4 => (u, p, v), _ => (v, p, q) };
        return new(r * 255, g * 255, b * 255);
    }
}

/// <summary>
/// The 64x64 picture, drawn off screen with light that adds up, then copied to the panel.
/// Also holds the little 3x5 font, which can be drawn upside down for the player across the box.
/// </summary>
internal sealed class Panel
{
    public const int Size = 64;
    private readonly float[] px = new float[Size * Size * 3];

    private static readonly Dictionary<char, string> Font = new()
    {
        ['0'] = "111101101101111", ['1'] = "010110010010111", ['2'] = "111001111100111", ['3'] = "111001111001111",
        ['4'] = "101101111001001", ['5'] = "111100111001111", ['6'] = "111100111101111", ['7'] = "111001010010010",
        ['8'] = "111101111101111", ['9'] = "111101111001111",
        ['A'] = "010101111101101", ['B'] = "110101110101110", ['C'] = "011100100100011", ['D'] = "110101101101110",
        ['E'] = "111100110100111", ['F'] = "111100110100100", ['G'] = "011100101101011", ['H'] = "101101111101101",
        ['I'] = "111010010010111", ['K'] = "101101110101101", ['L'] = "100100100100111", ['M'] = "101111111101101",
        ['N'] = "110101101101101", ['O'] = "010101101101010", ['P'] = "110101110100100", ['R'] = "110101110101101",
        ['S'] = "011100010001110", ['T'] = "111010010010010", ['U'] = "101101101101111", ['V'] = "101101101101010",
        ['W'] = "101101111111101", ['X'] = "101101010101101", ['Y'] = "101101010010010",
        ['+'] = "000010111010000", ['-'] = "000000111000000", [':'] = "000010000010000",
    };

    public void Clear() => Array.Clear(px);

    public void Set(int x, int y, Rgb c)
    {
        if ((uint)x >= Size || (uint)y >= Size) return;
        var i = (y * Size + x) * 3;
        px[i] = c.R;
        px[i + 1] = c.G;
        px[i + 2] = c.B;
    }

    public void Add(int x, int y, Rgb c, float a)
    {
        if ((uint)x >= Size || (uint)y >= Size || a <= 0) return;
        var i = (y * Size + x) * 3;
        px[i] = Math.Min(255, px[i] + c.R * a);
        px[i + 1] = Math.Min(255, px[i + 1] + c.G * a);
        px[i + 2] = Math.Min(255, px[i + 2] + c.B * a);
    }

    public void Fill(int x, int y, int w, int h, Rgb c)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++) Set(x + i, y + j, c);
    }

    public void AddRect(int x, int y, int w, int h, Rgb c, float a)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++) Add(x + i, y + j, c, a);
    }

    /// <summary>A 3x5 character with its top left at x, y; flipped turns it half round in its box.</summary>
    public void Glyph(char ch, int x, int y, Rgb c, bool flipped = false)
    {
        if (!Font.TryGetValue(ch, out var g)) return;
        for (var k = 0; k < 15; k++)
        {
            if (g[k] != '1') continue;
            int gx = k % 3, gy = k / 3;
            if (flipped) (gx, gy) = (2 - gx, 4 - gy);
            Set(x + gx, y + gy, c);
        }
    }

    public static int TextWidth(string s) => s.Length * 4 - 1;

    public void Text(string s, int x, int y, Rgb c)
    {
        foreach (var ch in s)
        {
            Glyph(ch, x, y, c);
            x += 4;
        }
    }

    public void CentredText(string s, int y, Rgb c) => Text(s, (Size - TextWidth(s)) / 2, y, c);

    public void Dim(float k)
    {
        for (var i = 0; i < px.Length; i++) px[i] *= k;
    }

    /// <summary>Average brightness of the last picture copied out (0 to 255, the brightest channel of each LED).</summary>
    public double LastBrightness { get; private set; }

    public Color Get(int x, int y)
    {
        var i = (y * Size + x) * 3;
        return Color.FromArgb((int)px[i], (int)px[i + 1], (int)px[i + 2]);
    }

    /// <summary>Copies the picture to the panel, moved by (dx, dy) for a shake.</summary>
    public void Blit(IDisplay target, int dx = 0, int dy = 0)
    {
        double sum = 0;
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var i = (y * Size + x) * 3;
            int r = (int)px[i], g = (int)px[i + 1], b = (int)px[i + 2];
            if (r + g + b == 0) continue;
            sum += Math.Max(r, Math.Max(g, b));
            int tx = x + dx, ty = y + dy;
            if ((uint)tx < Size && (uint)ty < Size) target.SetPixel(tx, ty, Color.FromArgb(r, g, b));
        }
        LastBrightness = sum / (Size * Size);
    }
}
