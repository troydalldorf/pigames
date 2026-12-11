namespace Delvebound.Bits;

/// <summary>
/// Sprites as rows of letters; each sprite's own palette says what a letter is. A '.' is
/// see-through. Heroes face down, up or right (left is right flipped); foes face right.
/// </summary>
public static class Art
{
    public static readonly string[] HeroDown = { ".HHH.", "HhhhH", ".ses.", "cCcCc", ".ccc." };
    public static readonly string[] HeroUp = { ".HHH.", "HhhhH", ".hhh.", "cCcCc", ".ccc." };
    public static readonly string[] HeroSide = { ".HHH.", "HhhhH", ".hhse", ".cCcc", ".ccc." };
    public static readonly string[] Legs = { ".b.b.", ".b...", ".b.b.", "...b." };

    public static readonly string[] Gnawer = { "..pp.", ".pppE", "Ppppp", ".p.p." };
    public static readonly string[] GnawerLeap = { "..ppp.", "PppppE", "...p.p" };

    public static readonly string[] Husk =
    {
        "..ggg..",
        ".gEgEg.",
        ".ggggg.",
        "ggMggMg",
        "g.ggg.g",
        "g.gMg.g",
        "..g.g..",
        "..d.d..",
    };

    public static readonly string[] HuskWind =
    {
        "g.ggg.g",
        "g.EgE.g",
        "ggggggg",
        "..MggM.",
        "..ggg..",
        "..gMg..",
        "..g.g..",
        "..d.d..",
    };

    public static readonly string[] Bone = { ".www.", "wEwEw", ".www.", "..w..", "wwwww", "..w..", ".w.w." };

    public static readonly string[] Spore = { "..mmm..", ".mMmMm.", "mmmmmmm", "..sEs..", "..sss..", "..s.s.." };

    public static readonly string[] Nest =
    {
        "...ddd...",
        "..dDDDd..",
        ".dDoooDd.",
        "ddDoOoDdd",
        "dddDDDddd",
        ".ddddddd.",
    };

    public static readonly string[] Bell =
    {
        "......bbb......",
        ".....bBBBb.....",
        "....bBBBBBb....",
        "....bBBBBBb....",
        "...bBBEBEBBb...",
        "...bBBBBBBBb...",
        "..bBBBBBBBBBb..",
        "..bBBBBBBBBBb..",
        ".bBBBBBBBBBBBb.",
        "bBBBBBBBBBBBBBb",
        "rrrrrrrrrrrrrrr",
        ".kkkkkkkkkkkkk.",
    };

    public static readonly string[] Barrel = { "bwwb", "wWWw", "bbbb", "wWWw", "bwwb" };
    public static readonly string[] Crate = { "KkkK", "kKKk", "kKKk", "KkkK" };
    public static readonly string[] Chest = { "ywwwy", "wwYww", "wwwww", "yyyyy" };
    public static readonly string[] ChestOpen = { "yyyyy", "w...w", "wwYww", "yyyyy" };

    /// <summary>7×7 item icons for the camp, one per item type, in the same order as <see cref="ItemType"/>.</summary>
    public static readonly string[][] Icons =
    {
        // Sword
        new[] { "......w", ".....w.", "....w..", ".g.w...", "..g....", ".h.g...", "h......" },
        // Axe
        new[] { "...ww..", "..wWw..", "...whh.", "...h...", "..h....", ".h.....", "h......" },
        // Dirks
        new[] { "w.....w", ".w...w.", "..w.w..", "...g...", "..h.h..", ".h...h.", "......." },
        // Maul
        new[] { "...www.", "...wWw.", "...www.", "..h....", ".h.....", "h......", "......." },
        // Bow
        new[] { "..hh...", ".h..s..", "h...s..", "h...s..", "h...s..", ".h..s..", "..hh..." },
        // Crossbow
        new[] { "...w...", "hhhwhhh", "..sws..", "...h...", "...h...", "...h...", "...g..." },
        // Sling
        new[] { "s.....s", ".s...s.", "..s.s..", "...h...", "...h...", "...h...", "...h..." },
        // Leather
        new[] { ".h...h.", "hhhhhhh", ".hhhhh.", ".hgggh.", ".hhhhh.", ".hhhhh.", "......." },
        // Mail
        new[] { ".w...w.", "wWwWwWw", ".WwWwW.", ".wWwWw.", ".WwWwW.", ".wWwWw.", "......." },
        // Plate
        new[] { ".W...W.", "WWWWWWW", ".WwwwW.", ".WWWWW.", ".WwwwW.", ".WWWWW.", "......." },
        // Cloak
        new[] { "..ggg..", ".ccccc.", ".ccccc.", "ccccccc", "ccccccc", "cc.c.cc", "......." },
        // Flare
        new[] { "...y...", ".y.y.y.", "..yYy..", "yyYYYyy", "..yYy..", ".y.y.y.", "...y..." },
        // Mender
        new[] { "..rrr..", "..rRr..", "rrrRrrr", "rRRRRRr", "rrrRrrr", "..rRr..", "..rrr.." },
        // Wisp
        new[] { "...c...", "..cCc..", ".cCWCc.", "..cCc..", "...c.c.", ".c....c", "....c.." },
        // Quake
        new[] { "...h...", "..hhh..", "...h...", "...h...", "y..h..y", ".y.h.y.", "yyyyyyy" },
    };
}
