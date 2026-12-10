using System.Drawing;
using Core.Display;

namespace Blitz.Bits;

/// <summary>
/// Blitz's pixel art, drawn from strings so it needs no image files. Each letter is a colour from
/// the sprite's palette; '.' is see-through.
/// </summary>
public static class Art
{
    private static string[] R(params string[] rows) => rows;

    // The plane faces right: tail fin, cockpit canopy (c) with the pilot's head (h), body, wing.
    public static readonly string[] Plane = R(
        "bb...........",
        "bbb....hc....",
        "bbbbbbbbbbbb.",
        ".sssswwwssss.");
    public static readonly string[] PlaneEmpty = R(
        "bb...........",
        "bbb....cc....",
        "bbbbbbbbbbbb.",
        ".sssswwwssss.");
    public static readonly string Gear = "...o....o....";
    public const int PlaneWidth = 13;
    public const int PlaneHeight = 4;

    // The pilot: 3x4. Head, flight jacket, legs.
    public static readonly string[] PilotStand = R(".h.", "jjj", ".j.", "l.l");
    public static readonly string[] PilotWalk = R(".h.", "jjj", ".j.", ".l.");
    public static readonly string[] PilotCheer = R("jhj", ".j.", ".j.", "l.l");
    public static readonly string[] PilotWave = R(".hj", "jj.", ".j.", "l.l");
    public static readonly string[] PilotHang = R("jhj", ".j.", ".j.", ".l.");

    public static readonly string[] Chute = R(".rwrwr.", "rwrwrwr", "r.....r");

    public static readonly string[] Blimp = R(
        ".ggggggg.",
        "gggrrrggg",
        ".ggggggg.",
        "...kk....");

    public static readonly string[] Bomb = R("k.k", "kkk", "ggg", ".g.");
    public static readonly string[] Mega = R("r.r", "rrr", "yyy", "yyy", ".y.");

    public static readonly Dictionary<char, Color> Palette = new()
    {
        ['b'] = Color.FromArgb(215, 215, 225),
        ['s'] = Color.FromArgb(40, 90, 230),
        ['w'] = Color.FromArgb(20, 50, 160),
        ['c'] = Color.FromArgb(100, 220, 255),
        ['h'] = Color.FromArgb(255, 190, 140),
        ['o'] = Color.FromArgb(110, 110, 110),
        ['j'] = Color.FromArgb(230, 120, 30),
        ['l'] = Color.FromArgb(60, 80, 210),
        ['r'] = Color.FromArgb(230, 40, 40),
        ['W'] = Color.FromArgb(230, 230, 230),
        ['g'] = Color.FromArgb(150, 150, 160),
        ['k'] = Color.FromArgb(80, 80, 90),
        ['y'] = Color.FromArgb(255, 200, 40),
    };

    static Art()
    {
        // The chute's stripes use 'w' for white, which the plane uses for its wing: give the chute its own map.
        ChutePalette = new Dictionary<char, Color>(Palette) { ['w'] = Color.FromArgb(230, 230, 230) };
        BlimpPalette = new Dictionary<char, Color>(Palette) { ['g'] = Color.FromArgb(140, 130, 170) };
    }

    public static readonly Dictionary<char, Color> ChutePalette;
    public static readonly Dictionary<char, Color> BlimpPalette;

    /// <summary>Draws a sprite with its top-left at (x, y). <paramref name="tint"/> replaces every colour.</summary>
    public static void Draw(IDisplay d, string[] rows, int x, int y, Dictionary<char, Color>? palette = null, Color? tint = null, bool flip = false)
    {
        palette ??= Palette;
        for (var j = 0; j < rows.Length; j++)
        {
            var row = rows[j];
            for (var i = 0; i < row.Length; i++)
            {
                var ch = row[flip ? row.Length - 1 - i : i];
                if (ch == '.') continue;
                var color = tint ?? (palette.TryGetValue(ch, out var c) ? c : Color.Magenta);
                d.SetPixel(x + i, y + j, color);
            }
        }
    }

    public static void Draw(IDisplay d, string row, int x, int y, Dictionary<char, Color>? palette = null) =>
        Draw(d, new[] { row }, x, y, palette);
}
