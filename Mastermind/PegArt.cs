using System.Drawing;
using Core.Display;
using Core.Effects;

namespace Mastermind;

/// <summary>
/// The eight peg colours, each with its own silhouette so they read apart even in the 3-pixel
/// history, and for anyone who mixes up red and green. Ordered so the smaller codes use the
/// most distinct colours first.
/// </summary>
internal static class PegArt
{
    public static readonly Color[] Colors =
    {
        Color.FromArgb(255, 44, 44),    // red
        Color.FromArgb(255, 214, 0),    // yellow
        Color.FromArgb(40, 224, 84),    // green
        Color.FromArgb(48, 112, 255),   // blue
        Color.FromArgb(236, 236, 236),  // white
        Color.FromArgb(184, 90, 255),   // purple
        Color.FromArgb(255, 122, 16),   // orange
        Color.FromArgb(0, 214, 226),    // cyan
    };

    private static readonly string[] Shapes =
    {
        "111111111", // red block
        "010111010", // yellow cross
        "101010101", // green X
        "010101010", // blue diamond
        "111101111", // white ring
        "111010111", // purple hourglass
        "010111111", // orange house
        "111000111", // cyan bars
    };

    public static readonly Color Socket = Color.FromArgb(52, 64, 82);

    /// <summary>Draws a peg <paramref name="size"/> pixels square (3 or 5), or an empty socket if <paramref name="value"/> is null.</summary>
    public static void Draw(IDisplay d, int x, int y, int? value, int size, float brightness = 1f)
    {
        if (value == null)
        {
            var mid = size / 2;
            if (size <= 3) d.SetPixel(x + 1, y + 1, Socket);
            else d.DrawLine(x + 1, y + mid, x + size - 2, y + mid, Socket);
            return;
        }
        var mask = Shapes[value.Value];
        var color = brightness >= 1f ? Colors[value.Value] : ColorFx.Dim(Colors[value.Value], brightness);
        for (var py = 0; py < size; py++)
        for (var px = 0; px < size; px++)
        {
            // A 5-pixel peg doubles the outer cells of the 3x3 mask and keeps the middle one narrow.
            var my = (py * 2 + 1) * 3 / (size * 2);
            var mx = (px * 2 + 1) * 3 / (size * 2);
            if (mask[my * 3 + mx] == '1') d.SetPixel(x + px, y + py, color);
        }
    }

    /// <summary>A peg drawn as a blank, hidden tile: for codes being set in secret.</summary>
    public static void DrawHidden(IDisplay d, int x, int y, int size, Color color)
    {
        d.DrawRectangle(x, y, size, size, color);
        d.SetPixel(x + size / 2, y + size / 2, color);
    }
}
