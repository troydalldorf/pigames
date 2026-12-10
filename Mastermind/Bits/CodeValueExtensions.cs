using System.Drawing;

namespace MastermindGame.Bits;

public static class CodeValueExtensions
{
    public static Color ToColor(this CodeValue? codeValue)
    {
        return codeValue == null ? Color.Black : Colors[(int)codeValue];
    }

    private static readonly Color[] Colors = new[]
    {
        Color.White,
        Color.Yellow,
        Color.FromArgb(255, 115, 18),
        Color.Red,
        Color.FromArgb(50, 228, 105),
        Color.FromArgb(184, 94, 255)
    };
}