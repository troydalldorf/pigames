using System.Drawing;
using Core.Display;

namespace Recall;

/// <summary>
/// The pictures on the Pairs cards: twelve 7x7 shapes, each with a main colour and a second
/// colour for its "near pair" (the same shape in another colour, which doesn't match).
/// 'x' is the card's colour, 'o' a white highlight.
/// </summary>
public static class PairsArt
{
    public const int Shapes = 12;

    private static readonly string[][] Art =
    {
        new[] { ".xx.xx.", "xoxxxxx", "xxxxxxx", "xxxxxxx", ".xxxxx.", "..xxx..", "...x..." },   // heart
        new[] { "...x...", "...x...", "xxxoxxx", ".xxxxx.", "..xxx..", ".xx.xx.", "x.....x" },   // star
        new[] { "..xxx..", ".xxx...", "xxx....", "xxx....", "xxx....", ".xxx...", "..xxx.." },   // moon
        new[] { ".......", "..xxx.x", ".xxxxxx", "xoxxxx.", ".xxxxxx", "..xxx.x", "......." },   // fish
        new[] { "...o...", "..xxx..", ".xxxxx.", ".xxxxx.", ".xxxxx.", "xxxxxxx", "...o..." },   // bell
        new[] { "...x...", "..xxx..", ".xxxxx.", "xxxxxxx", ".xoxxx.", ".xoxox.", ".xxxox." },   // house
        new[] { "...x...", "..xxx..", ".xxxxx.", "xxxxxxx", "xoxxxxx", ".xoxxx.", "..xxx.." },   // drop
        new[] { "..xxx..", ".x...x.", "x.....x", "x.....x", "x.....x", ".x...x.", "..xxx.." },   // ring
        new[] { "...xxx.", "..xxx..", ".xxx...", "xxxxxxx", "...xxx.", "..xxx..", ".xx...." },   // bolt
        new[] { "...o...", "..xxx..", ".xxxxx.", "..xxx..", ".xxxxx.", "xxxxxxx", "...o..." },   // tree
        new[] { ".xxxxx.", "xxoxxox", "xxxxxxx", "..ooo..", "..ooo..", "..ooo..", "......." },   // mushroom
        new[] { "..xxx..", ".xxxxx.", "xx.x.xx", "xxxxxxx", "xx...xx", ".xxxxx.", "..xxx.." },   // face
    };

    private static readonly Color[] Main =
    {
        Color.FromArgb(255, 40, 60), Color.FromArgb(255, 210, 30), Color.FromArgb(200, 210, 255), Color.FromArgb(255, 140, 30),
        Color.FromArgb(170, 255, 40), Color.FromArgb(190, 110, 255), Color.FromArgb(50, 130, 255), Color.FromArgb(40, 225, 225),
        Color.FromArgb(255, 110, 190), Color.FromArgb(40, 220, 90), Color.FromArgb(255, 70, 30), Color.FromArgb(255, 175, 0),
    };

    private static readonly Color[] Near =
    {
        Color.FromArgb(50, 130, 255), Color.FromArgb(40, 225, 225), Color.FromArgb(255, 140, 30), Color.FromArgb(190, 110, 255),
        Color.FromArgb(255, 110, 190), Color.FromArgb(255, 210, 30), Color.FromArgb(255, 40, 60), Color.FromArgb(170, 255, 40),
        Color.FromArgb(40, 220, 90), Color.FromArgb(255, 70, 30), Color.FromArgb(50, 130, 255), Color.FromArgb(200, 210, 255),
    };

    private static readonly Color Highlight = Color.FromArgb(235, 235, 235);

    /// <summary>A picture id: shapes 0-11 in their main colour, 12-23 the same shapes in the near-pair colour.</summary>
    public static int ShapeOf(int picture) => picture % Shapes;

    public static Color ColorOf(int picture) => picture < Shapes ? Main[picture] : Near[picture - Shapes];

    public static void DrawPicture(IDisplay d, int x, int y, int picture, float brightness = 1f)
    {
        var art = Art[ShapeOf(picture)];
        var main = RecallColors.Dim(ColorOf(picture), brightness);
        var hi = RecallColors.Dim(Highlight, brightness);
        for (var j = 0; j < 7; j++)
        for (var i = 0; i < 7; i++)
        {
            var ch = art[j][i];
            if (ch == 'x') d.SetPixel(x + i, y + j, main);
            else if (ch == 'o') d.SetPixel(x + i, y + j, hi);
        }
    }
}
