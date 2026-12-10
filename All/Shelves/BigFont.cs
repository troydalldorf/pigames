using System.Drawing;
using Core.Display;

namespace All.Shelves;

/// <summary>
/// The menu's 5×7 capitals for game names, drawn pixel by pixel so it works on any display
/// (the BDF fonts need the real LED canvas). Characters are 5 wide with a 1-pixel gap.
/// </summary>
public static class BigFont
{
    public const int Height = 7;
    public const int Advance = 6;

    private static readonly Dictionary<char, int[]> Glyphs = new()
    {
        ['A'] = new[] { 14, 17, 17, 31, 17, 17, 17 }, ['B'] = new[] { 30, 17, 17, 30, 17, 17, 30 },
        ['C'] = new[] { 14, 17, 16, 16, 16, 17, 14 }, ['D'] = new[] { 30, 17, 17, 17, 17, 17, 30 },
        ['E'] = new[] { 31, 16, 16, 30, 16, 16, 31 }, ['F'] = new[] { 31, 16, 16, 30, 16, 16, 16 },
        ['G'] = new[] { 14, 17, 16, 23, 17, 17, 15 }, ['H'] = new[] { 17, 17, 17, 31, 17, 17, 17 },
        ['I'] = new[] { 14, 4, 4, 4, 4, 4, 14 }, ['J'] = new[] { 7, 2, 2, 2, 2, 18, 12 },
        ['K'] = new[] { 17, 18, 20, 24, 20, 18, 17 }, ['L'] = new[] { 16, 16, 16, 16, 16, 16, 31 },
        ['M'] = new[] { 17, 27, 21, 21, 17, 17, 17 }, ['N'] = new[] { 17, 17, 25, 21, 19, 17, 17 },
        ['O'] = new[] { 14, 17, 17, 17, 17, 17, 14 }, ['P'] = new[] { 30, 17, 17, 30, 16, 16, 16 },
        ['Q'] = new[] { 14, 17, 17, 17, 21, 18, 13 }, ['R'] = new[] { 30, 17, 17, 30, 20, 18, 17 },
        ['S'] = new[] { 15, 16, 16, 14, 1, 1, 30 }, ['T'] = new[] { 31, 4, 4, 4, 4, 4, 4 },
        ['U'] = new[] { 17, 17, 17, 17, 17, 17, 14 }, ['V'] = new[] { 17, 17, 17, 17, 17, 10, 4 },
        ['W'] = new[] { 17, 17, 17, 21, 21, 21, 10 }, ['X'] = new[] { 17, 17, 10, 4, 10, 17, 17 },
        ['Y'] = new[] { 17, 17, 10, 4, 4, 4, 4 }, ['Z'] = new[] { 31, 1, 2, 4, 8, 16, 31 },
        ['0'] = new[] { 14, 17, 19, 21, 25, 17, 14 }, ['1'] = new[] { 4, 12, 4, 4, 4, 4, 14 },
        ['2'] = new[] { 14, 17, 1, 2, 4, 8, 31 }, ['3'] = new[] { 31, 2, 4, 2, 1, 17, 14 },
        ['4'] = new[] { 2, 6, 10, 18, 31, 2, 2 }, ['5'] = new[] { 31, 16, 30, 1, 1, 17, 14 },
        ['6'] = new[] { 6, 8, 16, 30, 17, 17, 14 }, ['7'] = new[] { 31, 1, 2, 4, 8, 8, 8 },
        ['8'] = new[] { 14, 17, 17, 14, 17, 17, 14 }, ['9'] = new[] { 14, 17, 17, 15, 1, 2, 12 },
        ['-'] = new[] { 0, 0, 0, 31, 0, 0, 0 }, ['!'] = new[] { 4, 4, 4, 4, 4, 0, 4 },
    };

    public static int Width(string text) => text.Length == 0 ? 0 : text.Length * Advance - 1;

    /// <summary>Draws upper-cased <paramref name="text"/> with its top-left at (x, y).</summary>
    public static void Draw(IDisplay display, int x, int y, Color color, string text)
    {
        foreach (var ch in text.ToUpperInvariant())
        {
            if (Glyphs.TryGetValue(ch, out var rows))
                for (var j = 0; j < Height; j++)
                for (var i = 0; i < 5; i++)
                    if ((rows[j] >> (4 - i) & 1) != 0)
                        display.SetPixel(x + i, y + j, color);
            x += Advance;
        }
    }
}
