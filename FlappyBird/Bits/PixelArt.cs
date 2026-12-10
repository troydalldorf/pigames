using System.Drawing;
using Core.Display;

namespace FlappyBird.Bits;

internal static class PixelArt
{
    public static void Fill(IDisplay display, int x, int y, int width, int height, Color color)
    {
        int right = Math.Min(display.Width, x + width);
        int bottom = Math.Min(display.Height, y + height);
        x = Math.Max(0, x);
        y = Math.Max(0, y);
        if (right <= x || bottom <= y) return;
        if (bottom == y + 1 || right == x + 1)
            display.DrawLine(x, y, right - 1, bottom - 1, color);
        else
            display.DrawRectangle(x, y, right - x, bottom - y, color, color);
    }
}
