using System.Drawing;
using Core.Display;

namespace Core.Fonts;

/// <summary>
/// A 3×5 pixel font drawn with <see cref="IDisplay.SetPixel"/>, so it works through any display
/// wrapper (screen shake, for example). Upper-case letters, digits and a few symbols (apostrophe and comma included); anything
/// else draws as a space. Characters are 3 pixels wide with a 1-pixel gap.
/// </summary>
public static class TinyFont
{
    public const int CharHeight = 5;
    public const int Advance = 4;

    private static readonly Dictionary<char, string> Glyphs = new()
    {
        ['0'] = "111101101101111", ['1'] = "010110010010111", ['2'] = "111001111100111", ['3'] = "111001111001111",
        ['4'] = "101101111001001", ['5'] = "111100111001111", ['6'] = "111100111101111", ['7'] = "111001001010010",
        ['8'] = "111101111101111", ['9'] = "111101111001111",
        ['A'] = "010101111101101", ['B'] = "110101110101110", ['C'] = "111100100100111", ['D'] = "110101101101110",
        ['E'] = "111100110100111", ['F'] = "111100110100100", ['G'] = "111100101101111", ['H'] = "101101111101101",
        ['I'] = "111010010010111", ['J'] = "001001001101111", ['K'] = "101101110101101", ['L'] = "100100100100111",
        ['M'] = "101111111101101", ['N'] = "110101101101101", ['O'] = "111101101101111", ['P'] = "111101111100100",
        ['Q'] = "111101101110011", ['R'] = "110101110101101", ['S'] = "111100111001111", ['T'] = "111010010010010",
        ['U'] = "101101101101111", ['V'] = "101101101101010", ['W'] = "101101111111101", ['X'] = "101101010101101",
        ['Y'] = "101101010010010", ['Z'] = "111001010100111",
        ['+'] = "000010111010000", ['-'] = "000000111000000", ['!'] = "010010010000010", ['.'] = "000000000000010",
        [':'] = "000010000010000", ['?'] = "111001010000010", ['/'] = "001001010100100", ['^'] = "010101000000000",
        ['<'] = "001010100010001", ['>'] = "100010001010100", [' '] = "000000000000000",
        ['&'] = "010101010101011", ['$'] = "011110010011110", ['%'] = "101001010100101",
        ['\''] = "010010000000000", [','] = "000000000010100",
    };

    /// <summary>Width in pixels of <paramref name="text"/> at the given scale.</summary>
    public static int Width(string text, int scale = 1) => text.Length == 0 ? 0 : (text.Length * Advance - 1) * scale;

    /// <summary>Draws <paramref name="text"/> with its top-left corner at (x, y), each pixel scale×scale.</summary>
    public static void Draw(IDisplay display, int x, int y, Color color, string text, int scale = 1)
    {
        if (scale > 1)
        {
            DrawScaled(display, x, y, color, text, scale);
            return;
        }
        for (var k = 0; k < text.Length; k++)
        {
            if (!Glyphs.TryGetValue(char.ToUpperInvariant(text[k]), out var glyph)) continue;
            for (var i = 0; i < 15; i++)
            {
                if (glyph[i] != '1') continue;
                var px = x + k * Advance + i % 3;
                var py = y + i / 3;
                if (px >= 0 && px < display.Width && py >= 0 && py < display.Height)
                    display.SetPixel(px, py, color);
            }
        }
    }

    /// <summary>Draws <paramref name="text"/> centred horizontally on <paramref name="centerX"/>.</summary>
    public static void DrawCentered(IDisplay display, int centerX, int y, Color color, string text, int scale = 1) =>
        Draw(display, centerX - Width(text, scale) / 2, y, color, text, scale);

    private static void DrawScaled(IDisplay display, int x, int y, Color color, string text, int scale)
    {
        for (var k = 0; k < text.Length; k++)
        {
            if (!Glyphs.TryGetValue(char.ToUpperInvariant(text[k]), out var glyph)) continue;
            for (var i = 0; i < 15; i++)
            {
                if (glyph[i] != '1') continue;
                display.DrawRectangle(x + (k * Advance + i % 3) * scale, y + i / 3 * scale, scale, scale, color, color);
            }
        }
    }
}
