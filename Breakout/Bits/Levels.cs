namespace Breakout.Bits;

/// <summary>
/// Level layouts: 9 columns by up to 7 rows. n normal, t tough, s steel, x explosive, g gem,
/// . empty. Add a level by adding a block of strings.
///
/// Rule: never put a breakable brick directly between steel and another brick (above and below).
/// With only a 1-pixel gap either side, the ball can barely reach it and a level can stall.
/// </summary>
public static class Levels
{
    public static readonly string[][] Layouts =
    {
        // 1 Rainbow: learn the controls.
        new[] { "nnnnnnnnn", "nnnnnnnnn", "nnnnnnnnn", "nnnnnnnnn", "nnnnnnnnn", "nnnnnnnnn" },
        // 2 Fortress: steel walls guard a gem and two explosives.
        new[] { "sttttttts", "snnnnnnns", "snnxgxnns", "snnnnnnns", "snn...nns", "s.......s" },
        // 3 Diamond: an explosive core that chains outward.
        new[] { "....g....", "...nnn...", "..nnxnn..", ".nnxxxnn.", "..nnxnn..", "...nnn...", "....t...." },
        // 4 Pegs: a row of steel pegs under the wall makes the ball ricochet.
        new[] { "nnnnnnnnn", "tnnnnnnnt", "ngnnnnngn", "nnnnnnnnn", ".........", "s.s.s.s.s" },
        // 5 Vault: tough bricks everywhere, gems behind them.
        new[] { "ttttttttt", "tgtttttgt", "ttttttttt", "tnnngnnnt", "ttttttttt" },
        // 6 Zigzag: offset rows leave channels.
        new[] { "nnn...nnn", "..nnnnn..", "nnn...nnn", "..nnxnn..", "nnn...nnn", "..nnnnn.." },
        // 7 Fuse: one hit sets off the lot.
        new[] { "nnnnnnnnn", "xxxxxxxxx", "nnnnnnnnn", "ngnnnnngn", "sssnnnsss" },
        // 8 Finale: everything at once.
        new[] { "gsxtntxsg", "ttttttttt", "nx.nnn.xn", "nnsnnnsnn", "tntntntnt", "nnnnnnnnn" },
    };

    public static BrickType? TypeOf(char c) => c switch
    {
        'n' => BrickType.Normal,
        't' => BrickType.Tough,
        's' => BrickType.Steel,
        'x' => BrickType.Explosive,
        'g' => BrickType.Gem,
        _ => null,
    };
}
