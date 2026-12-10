using System.Drawing;
using Core.Display;
using static FlappyBird.Bits.PixelArt;

namespace FlappyBird.Bits;

internal static class Pipe
{
    private static readonly Color Outline = Color.FromArgb(15, 33, 44);
    private static readonly Color Teal = Color.FromArgb(34, 141, 123);
    private static readonly Color Mint = Color.FromArgb(120, 218, 164);
    private static readonly Color Shadow = Color.FromArgb(25, 83, 89);
    private static readonly Color Brass = Color.FromArgb(213, 143, 63);
    private static readonly Color Glint = Color.FromArgb(255, 216, 124);

    public static void Draw(IDisplay display, int x, int y, int height, bool upper, bool golden)
    {
        int lip = upper ? y + height - 3 : y;
        Fill(display, x + 1, y, 7, height, Outline);
        Fill(display, x + 2, y, 5, height, Teal);
        Fill(display, x + 2, y, 1, height, Mint);
        Fill(display, x + 6, y, 1, height, Shadow);
        Fill(display, x, lip, 9, 3, Outline);
        Fill(display, x + 1, lip, 7, 1, golden ? Glint : Mint);
        Fill(display, x + 1, lip + 1, 7, 1, golden ? Brass : Teal);
    }
}
