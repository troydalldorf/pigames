using System.Drawing;
using Core.Display;

namespace Breakaway.Bits;

/// <summary>
/// A finished 64-wide frame (one seat's view): bytes clamped like the prototype's canvas, plus the
/// prototype's 3×5 font. Copied to the panel at a row, turned 180° for player 2's seat.
/// </summary>
public sealed class Frame
{
    public const int W = 64;
    public readonly int H;
    public readonly byte[] Px;

    public Frame(int h)
    {
        H = h;
        Px = new byte[W * h * 3];
    }

    private static byte B(double v) => v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)Math.Round(v);

    public void Put(int x, int y, double r, double g, double b)
    {
        if ((uint)x >= W || (uint)y >= (uint)H) return;
        var i = (y * W + x) * 3;
        Px[i] = B(r);
        Px[i + 1] = B(g);
        Px[i + 2] = B(b);
    }

    public void Put(int x, int y, double[] c, double a = 1) => Put(x, y, c[0] * a, c[1] * a, c[2] * a);

    public void Add(int x, int y, double r, double g, double b)
    {
        if ((uint)x >= W || (uint)y >= (uint)H) return;
        var i = (y * W + x) * 3;
        Px[i] = B(Px[i] + r);
        Px[i + 1] = B(Px[i + 1] + g);
        Px[i + 2] = B(Px[i + 2] + b);
    }

    public void Shade(double k)
    {
        for (var i = 0; i < Px.Length; i++) Px[i] = B(Px[i] * k);
    }

    public void ShadeRows(int y0, int y1, double k)
    {
        for (var y = Math.Max(0, y0); y < Math.Min(H, y1); y++)
        for (var i = y * W * 3; i < (y + 1) * W * 3; i++) Px[i] = B(Px[i] * k);
    }

    /// <summary>Mean brightness, 0..1, as the prototype's brightness() measured it.</summary>
    public double Brightness()
    {
        long s = 0;
        foreach (var v in Px) s += v;
        return s / (double)(Px.Length * 255);
    }

    public void CopyTo(IDisplay display, int top, bool turned)
    {
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            var i = (y * W + x) * 3;
            var color = Color.FromArgb(Px[i], Px[i + 1], Px[i + 2]);
            if (turned) display.SetPixel(W - 1 - x, top + H - 1 - y, color);
            else display.SetPixel(x, top + y, color);
        }
    }

    // ---------------------------------------------------------------- text

    public static readonly Dictionary<char, string> Font = new()
    {
        ['0'] = "111101101101111", ['1'] = "010110010010111", ['2'] = "111001111100111", ['3'] = "111001111001111", ['4'] = "101101111001001",
        ['5'] = "111100111001111", ['6'] = "111100111101111", ['7'] = "111001010010010", ['8'] = "111101111101111", ['9'] = "111101111001111",
        ['A'] = "010101111101101", ['B'] = "110101110101110", ['C'] = "011100100100011", ['D'] = "110101101101110", ['E'] = "111100110100111",
        ['F'] = "111100110100100", ['G'] = "011100101101011", ['H'] = "101101111101101", ['I'] = "111010010010111", ['J'] = "001001001101010",
        ['K'] = "101101110101101", ['L'] = "100100100100111", ['M'] = "101111111101101", ['N'] = "110101101101101", ['O'] = "010101101101010",
        ['P'] = "110101110100100", ['Q'] = "010101101110011", ['R'] = "110101110101101", ['S'] = "011100010001110", ['T'] = "111010010010010",
        ['U'] = "101101101101111", ['V'] = "101101101101010", ['W'] = "101101111111101", ['X'] = "101101010101101", ['Y'] = "101101010010010",
        ['Z'] = "111001010100111", ['!'] = "010010010000010", ['/'] = "001001010100100", ['-'] = "000000111000000", [':'] = "000010000010000",
        ['.'] = "000000000000010", [' '] = "000000000000000", ['<'] = "001010100010001", ['>'] = "100010001010100", ['+'] = "000010111010000",
    };

    public static string Glyph(char ch) => Font.TryGetValue(ch, out var g) ? g : Font[' '];

    public static int TextW(string s, int sc = 1) => s.Length * 4 * sc - sc;

    /// <summary>The prototype's text(): a dark drop shadow below-right, then the letters.</summary>
    public void Text(string str, int x, int y, double[] col, int sc = 1, bool shadow = true)
    {
        for (var pass = shadow ? 0 : 1; pass < 2; pass++)
        {
            var cx = x;
            foreach (var ch in str)
            {
                var g = Glyph(ch);
                for (var i = 0; i < 15; i++)
                {
                    if (g[i] != '1') continue;
                    for (var a = 0; a < sc; a++)
                    for (var b = 0; b < sc; b++)
                    {
                        int px = cx + i % 3 * sc + a, py = y + i / 3 * sc + b;
                        if (pass == 0)
                        {
                            Put(px + 1, py + 1, 0, 0, 0);
                            Put(px + 1, py, 0, 0, 0);
                        }
                        else Put(px, py, col);
                    }
                }
                cx += 4 * sc;
            }
        }
    }

    public void Centered(string s, int y, double[] col, int sc = 1) => Text(s, K.Rnd(W / 2.0 - TextW(s, sc) / 2.0), y, col, sc);
}
