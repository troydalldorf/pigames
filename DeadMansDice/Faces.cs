using System.Drawing;

namespace DeadMansDice;

/// <summary>The three characters, 18×18. Each row gives the left half; the right half mirrors it.</summary>
public static class Faces
{
    public const int Size = 18;

    private static readonly string[][] Rows =
    {
        Array.Empty<string>(),
        new[]
        {
            "...HHHHHH", "...HHHHHH", "...HHHHHH", "...RRRRRR", ".HHHHHHHH", "...SSSSSS", "..SSSSSSS", "..SGGGGSS", "..SGYYGGG",
            "..SGYYGSS", "..SGGGGSS", "...SSSSSs", "...SSSSSS", "....kSkSk", "....SSSSS", "...WWWWTT", "..CCWWWTT", ".CCCCWWWT",
        },
        new[]
        {
            "....RRRRR", "..RRRRRRR", "..RRWRRRW", ".RRRRRRRR", ".RRRRRRRR", "..SSSSSSS", "..SBBBBSS", "..SSWESSS", "..SSSSSSN",
            ".BSSSSSNN", ".BBSSBBBB", ".BBBBBBBB", ".BBBBBMMM", ".BBBBBBBB", "..BBBBBBB", "..CBBBBBB", ".CCCBBBBB", "CCCCCBBBB",
        },
        new[]
        {
            ".....VVVV", "...VVVVVV", "..VVVVHHH", "..VVHHHHH", ".VVHHHSSS", ".VVHHSSSS", ".VVHSSSSS", ".VVHSkkSS", ".VVHSWESS",
            ".VVHSSSSS", ".VVHSSSSn", ".VVHSSSSS", ".VVHHSSLL", ".VVVHSSSS", ".VVVHHSSS", ".VVVVHHSS", "VVVVVVDDD", "VVVVVDDDJ",
        },
    };

    private static readonly Dictionary<char, Color>[] Palettes =
    {
        new(),
        Palette("H27414e Rc03a3a Sa9d8b8 s7fb094 Ge0b84a Y2c6a5c k1c2a26 We8e8dc Tb02a2a C1e3440"),
        Palette("Rd0303a Wfff3e0 Se0a070 Be0662a E20140c Nf08a6a M501410 C2a5a8a"),
        Palette("V6a3a9a H241436 Sdcd0ea k4a2a5a Wffffff Ee02a50 nb09ac8 Le02a50 D3a1c58 Jff5a7a"),
    };

    private static Dictionary<char, Color> Palette(string spec) =>
        spec.Split(' ').ToDictionary(p => p[0], p => ColorTranslator.FromHtml("#" + p[1..]));

    /// <summary>A pixel of a face, or null outside it. <paramref name="tell"/> flashes the glasses or shuts the Widow's eyes.</summary>
    public static Color? Pixel(int seat, int x, int y, bool tell = false, bool blink = false)
    {
        var key = Rows[seat][y][x < Size / 2 ? x : Size - 1 - x];
        if (key == '.') return null;
        var colors = Palettes[seat];
        if (seat == 1 && key == 'Y' && tell) return Color.White;
        // The Sailor's eyepatch and its strap.
        if (seat == 2 && (y is >= 6 and <= 8 && x is >= 11 and <= 14 || y == 5 && x is 10 or 15)) return Color.FromArgb(16, 10, 12);
        var shut = seat == 3 && (tell || blink) || seat == 2 && blink;
        if (shut && y > 6 && key is 'W' or 'E' && shut) return seat == 3 ? colors['k'] : colors['S'];
        return colors[key];
    }
}
