using System.Drawing;
using Chess.Rules;
using Core.Display;

namespace Chess.Bits;

/// <summary>The pieces, 5 pixels wide and 6 tall, drawn in code so they need no sprite sheet.</summary>
public static class Glyphs
{
    private static readonly string[][] Shapes =
    {
        Array.Empty<string>(),
        new[] { ".....", "..#..", ".###.", "..#..", ".###.", "#####" }, // pawn
        new[] { "..##.", ".####", "##.##", "...##", "..###", ".####" }, // knight
        new[] { "..#..", ".##..", ".#.#.", ".###.", "..#..", "#####" }, // bishop
        new[] { "#.#.#", "#####", ".###.", ".###.", ".###.", "#####" }, // rook
        new[] { "#.#.#", "#####", ".###.", "..#..", ".###.", "#####" }, // queen
        new[] { "..#..", ".###.", "..#..", "#####", ".###.", "#####" }, // king
    };

    /// <summary>Draws a piece with its top-left at (x, y). Player 2's pieces face them, upside down.</summary>
    public static void Draw(IDisplay d, int type, int x, int y, Color color, bool flip = false)
    {
        var shape = Shapes[type];
        for (var j = 0; j < 6; j++)
        for (var i = 0; i < 5; i++)
        {
            var row = flip ? shape[5 - j] : shape[j];
            var col = flip ? 4 - i : i;
            if (row[col] == '#') d.SetPixel(x + i, y + j, color);
        }
    }

    /// <summary>Draws a piece lying on its side (a toppled king), 6 wide and 5 tall.</summary>
    public static void DrawFallen(IDisplay d, int type, int x, int y, Color color)
    {
        var shape = Shapes[type];
        for (var j = 0; j < 6; j++)
        for (var i = 0; i < 5; i++)
            if (shape[j][i] == '#') d.SetPixel(x + 5 - j, y + i, color);
    }

    /// <summary>Every lit pixel of a piece, for shattering it.</summary>
    public static IEnumerable<(int X, int Y)> Pixels(int type)
    {
        var shape = Shapes[type];
        for (var j = 0; j < 6; j++)
        for (var i = 0; i < 5; i++)
            if (shape[j][i] == '#') yield return (i, j);
    }

    public static int Value(int type) => type switch { P.Pawn => 1, P.Knight or P.Bishop => 3, P.Rook => 5, P.Queen => 9, _ => 0 };
}
