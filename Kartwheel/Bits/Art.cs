namespace Kartwheel.Bits;

/// <summary>A small picture in characters; '.' is see-through and each other character is looked up in a palette.</summary>
public sealed class Art
{
    public readonly int W, H;
    public readonly string[] Rows;

    public Art(params string[] rows)
    {
        Rows = rows;
        W = rows[0].Length;
        H = rows.Length;
    }

    // Karts from behind, from the side (nose to the right) and from the front.
    public static readonly Art Back = new("...hhhh...", "...hvvh...", ".bbbbbbbb.", "ddbbwwbbdd", "ddbbbbbbdd", "dd.eeee.dd");
    public static readonly Art Side = new("....hhv...", "....hhh...", ".bbbbbbbbw", "ebbbbbbbbb", ".dd....dd.", ".dd....dd.");
    public static readonly Art Front = new("...hhhh...", "...hffh...", ".bbbbbbbb.", "ddbwbbwbdd", "ddbbbbbbdd", "dd......dd");

    public static readonly Art Tree = new(".ggg.", "ggGgg", "gGggg", "ggggG", ".gGg.", "..t..", "..t..");
    public static readonly Art Pine = new("..G..", ".gGg.", ".gwg.", "gggGg", "gwggg", "ggggg", "..t..");
    public static readonly Art Palm = new("gg.gg", ".gGg.", "..t..", "..t..", "..t..");
    public static readonly Art Post = new("w", "t", "t", "t", "t");
    public static readonly Art RockArt = new(".rrr.", "rRrrr", "rrrrr");
    public static readonly Art Lamp = new("LLL", ".t.", ".t.", ".t.", ".t.", ".t.");
    public static readonly Art Spire = new("..w..", "..r..", ".rrr.", ".rRr.", "rrrrr", "rrRrr", "rrrrr");
    public static readonly Art Pylon = new(".o.", "ooo", ".o.", ".o.", ".o.");
    public static readonly Art Pillar = new("ooooo", "OoooO", "oOooo", "ooOoo", "oooOo", "ooooo");

    public static readonly Art Crate = new(".xxx.", "xwwwx", "xw.wx", "xwwwx", ".xxx.");
    public static readonly Art ShotArt = new(".c.", "cwc", ".c.");
    public static readonly Art WaspArt = new("w.w", "yky", ".y.");
    public static readonly Art SlickArt = new(".oooo.", "oooOoo");
    public static readonly Art Shade = new(".sss.", "sssss", ".sss.");
    public static readonly Art Falling = new(".rrr.", "rRrrr", "rrrrr", ".rr..");

    // Item icons, 5×5, for the HUD box.
    public static readonly Dictionary<ItemKind, Art> Icons = new()
    {
        [ItemKind.Turbo] = new(".www.", "rrrrr", "ryyyr", "rrrrr", ".rrr."),
        [ItemKind.Fizz] = new(".ccc.", "ccwcc", "cwwwc", "ccwcc", ".ccc."),
        [ItemKind.Slick] = new("..p..", ".ppp.", "ppppp", "pPppp", ".ppp."),
        [ItemKind.Wasp] = new("w...w", ".yky.", "kyyyk", ".yky.", "..y.."),
        [ItemKind.Blackout] = new(".kkk.", "kkkkk", "kkwkk", "kkkkk", ".kkk."),
        [ItemKind.Shield] = new(".ccc.", "c...c", "c.w.c", "c...c", ".ccc."),
        [ItemKind.Magnet] = new("r...b", "r...b", "r...b", "rr.bb", ".rrb."),
    };

    public static readonly Dictionary<char, int> IconPal = new()
    {
        ['w'] = Pal.Rgb(230, 230, 230), ['r'] = Pal.Rgb(230, 40, 40), ['y'] = Pal.Rgb(255, 210, 40), ['c'] = Pal.Rgb(40, 220, 255),
        ['p'] = Pal.Rgb(110, 50, 160), ['P'] = Pal.Rgb(200, 140, 255), ['k'] = Pal.Rgb(60, 50, 70), ['b'] = Pal.Rgb(60, 120, 255),
    };

    public static Dictionary<char, int> KartPal(int body) => new()
    {
        ['b'] = body, ['h'] = Pal.Mix(body, Pal.Rgb(255, 255, 255), .55f), ['v'] = Pal.Rgb(24, 24, 34), ['f'] = Pal.Rgb(255, 214, 170),
        ['d'] = Pal.Rgb(52, 52, 66), ['e'] = Pal.Rgb(255, 60, 40), ['w'] = Pal.Rgb(250, 250, 220),
    };
}
