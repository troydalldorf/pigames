using System.Drawing;

namespace Breakout.Bits;

/// <summary>One level: brick rows (9 columns, up to 8 rows), an optional boss and optional portal pairs.</summary>
public sealed record LevelDef(string[] Rows, BossKind Boss = BossKind.None, (int X, int Y)[]? Portals = null, int BossHp = 0)
{
    public (int X, int Y)[] PortalList => Portals ?? Array.Empty<(int, int)>();
}

/// <summary>A world: eight levels with a name, a colour and a background.</summary>
public sealed record WorldInfo(string Name, Color Color);

/// <summary>
/// The 32 levels in four worlds, then Endless. Brick letters: n normal, t tough, s steel, x explosive,
/// g gem, m slider (rows glide side to side), r regrowth (comes back after 6 s), h shield (breaks only
/// from below), . empty.
///
/// Rules every level after World 1 keeps (World 1 is today's game, unchanged), and the sim checks:
/// - never put a breakable brick directly between steel and another brick (above and below); with
///   only a 1-pixel gap either side the ball can barely reach it and the level can stall;
/// - every breakable brick can be reached through cells that aren't steel;
/// - a shield never sits on steel (it must be hit from below);
/// - a slider row holds only sliders and gaps, never two sliders side by side;
/// - a portal sits in clear space, a pixel away from every brick; each pair is (way in, way out),
///   and the way in sits lower than the way out, below every brick (portals are one way, rising only).
/// </summary>
public static class Levels
{
    public const int PerWorld = 8;
    public const int Defined = 32;
    public const int MaxRows = 8;

    public static readonly WorldInfo[] Worlds =
    {
        new("NEON", Color.FromArgb(40, 215, 255)),
        new("FOUNDRY", Color.FromArgb(255, 138, 31)),
        new("ORBIT", Color.FromArgb(155, 92, 255)),
        new("CORE", Color.FromArgb(255, 59, 48)),
    };

    private static readonly LevelDef[] All =
    {
        // World 1, Neon: today's eight levels, unchanged.
        // 1 Rainbow: learn the controls.
        new(new[] { "nnnnnnnnn", "nnnnnnnnn", "nnnnnnnnn", "nnnnnnnnn", "nnnnnnnnn", "nnnnnnnnn" }),
        // 2 Fortress: steel walls guard a gem and two explosives.
        new(new[] { "sttttttts", "snnnnnnns", "snnxgxnns", "snnnnnnns", "snn...nns", "s.......s" }),
        // 3 Diamond: an explosive core that chains outward.
        new(new[] { "....g....", "...nnn...", "..nnxnn..", ".nnxxxnn.", "..nnxnn..", "...nnn...", "....t...." }),
        // 4 Pegs: a row of steel pegs under the wall makes the ball ricochet.
        new(new[] { "nnnnnnnnn", "tnnnnnnnt", "ngnnnnngn", "nnnnnnnnn", ".........", "s.s.s.s.s" }),
        // 5 Vault: tough bricks everywhere, gems behind them.
        new(new[] { "ttttttttt", "tgtttttgt", "ttttttttt", "tnnngnnnt", "ttttttttt" }),
        // 6 Zigzag: offset rows leave channels.
        new(new[] { "nnn...nnn", "..nnnnn..", "nnn...nnn", "..nnxnn..", "nnn...nnn", "..nnnnn.." }),
        // 7 Fuse: one hit sets off the lot.
        new(new[] { "nnnnnnnnn", "xxxxxxxxx", "nnnnnnnnn", "ngnnnnngn", "sssnnnsss" }),
        // 8 Finale: everything at once.
        new(new[] { "gsxtntxsg", "ttttttttt", "nx.nnn.xn", "nnsnnnsnn", "tntntntnt", "nnnnnnnnn" }),

        // World 2, Foundry: sliders and regrowth. NET and SLOW join the drops.
        // 9 Conveyor: two slider rows glide opposite ways under the wall.
        new(new[] { "nnnnnnnnn", "ngnnnnngn", "nnnnnnnnn", ".........", "m.m.m.m.m", ".........", ".m.m.m.m." }),
        // 10 Sprouts: green bricks grow back while the rest stands.
        new(new[] { "ttttttttt", "nnnrnrnnn", "nnnnnnnnn", "rnnnxnnnr", "nnnnnnnnn" }),
        // 11 Checker: a chessboard over a slider belt.
        new(new[] { "tntntntnt", "ntntgtntn", "tntntntnt", ".........", "m.m.m.m.m" }),
        // 12 Gates: a wall over steel gateposts.
        new(new[] { "nnnnnnnnn", "ngnnxnngn", "rnnnnnnnr", "tttt.tttt", ".........", "ss..s..ss" }),
        // 13 Hourglass: wide at both ends, a gem in the waist.
        new(new[] { "nnnnnnnnn", ".nnnrnnn.", "..nxgxn..", "...nnn...", "..ttttt..", ".ttttttt.", "r.r...r.r" }),
        // 14 Bunker: a steel roof shelters a gem; dig in from below.
        new(new[] { "nn.....nn", "nnsssssnn", "nn.gxg.nn", "nn.....nn", "ttttttttt", ".........", "m.m.m.m.m" }),
        // 15 Chainworks: explosives spaced to chain across the wall.
        new(new[] { "ttttttttt", "nxnnxnnxn", "rnnnnnnnr", "xnnxgxnnx", "nnnnnnnnn", ".........", ".m.m.m.m." }),
        // 16 Boss: the Furnace.
        new(Array.Empty<string>(), BossKind.Furnace),

        // World 3, Orbit: portals and shields. MAGNET, TWIN and a rare 1UP join the drops.
        // 17 Wormhole: the low portal leads into a pocket inside the wall.
        new(new[] { "nnnnnnnnn", "nn...nnnn", "nn...nnnn", "nnnnnnnnn", "nnnnnnnnn" }, Portals: new[] { (8, 44), (23, 14) }),
        // 18 Shieldwall: shields only break from below.
        new(new[] { "nnnnnnnnn", "ngnnnnngn", "nnnnnnnnn", "hhh...hhh", ".........", "..hhhhh.." }),
        // 19 Hollow: a shielded hollow, with a portal into it.
        new(new[] { "nnnnnnnnn", "nhhhhhhhn", "n.......n", "n.......n", "nnnnnnnnn" }, Portals: new[] { (29, 44), (29, 17) }),
        // 20 Arrow: points at the paddle, shields in its heart.
        new(new[] { "x...n...x", "nn.nnn.nn", "nnnngnnnn", ".nhhhhhn.", "..tnnnt..", "...ttt...", "s.......s" }),
        // 21 Cathedral: a spire, with a portal to its roof.
        new(new[] { "....g....", "...ttt...", "..tnnnt..", ".tnnxnnt.", "tnngngnnt", "nnnnnnnnn", "x.x.x.x.x" }, Portals: new[] { (55, 46), (8, 9) }),
        // 22 Gauntlet: tough armour, shields and explosives inside.
        new(new[] { "ttttttttt", "txgtttgxt", "ttttttttt", "hhxhhhxhh", "nnnnnnnnn", ".........", ".s.s.s.s." }),
        // 23 Pillars: shield pillars down both sides.
        new(new[] { "nnnnnnnnn", "hnnnxnnnh", "hnnnnnnnh", "hnngnngnh", ".........", "nn.....nn" }),
        // 24 Boss: the Warden.
        new(Array.Empty<string>(), BossKind.Warden),

        // World 4, Core: everything at once, two bosses.
        // 25 Mixer
        new(new[] { "ttttttttt", "hgh...hgh", "nnnnnnnnn", "m.m.m.m.m", "rnnxnxnnr", ".........", ".s.....s." }),
        // 26 Shortcut: a portal pocket over a slider belt.
        new(new[] { "nnnnnnnnn", "nn.....nn", "nn.....nn", "nnnnnnnnn", ".m.m.m.m.", ".........", "r.r.r.r.r" }, Portals: new[] { (6, 46), (30, 15) }),
        // 27 Fuse box
        new(new[] { "xhxhxhxhx", "nnnnnnnnn", "tttgtgttt", "nnnnnnnnn", "m.m.m.m.m", ".........", "h.h.h.h.h" }),
        // 28 Boss: the Core.
        new(Array.Empty<string>(), BossKind.Core, BossHp: 30),
        // 29 Greenhouse
        new(new[] { "ttttttttt", "trrrgrrrt", "ttttttttt", "hhhhhhhhh", "m.m.m.m.m" }),
        // 30 Lattice
        new(new[] { "n.n.n.n.n", ".x.x.x.x.", "n.n.n.n.n", ".g.....g.", "hhhhhhhhh", ".........", ".m.m.m.m." }),
        // 31 Last wall
        new(new[] { "tgtttttgt", "txtttttxt", "ttttttttt", "rrrrrrrrr", "hhhhhhhhh", "m.m.m.m.m", ".........", "s..s.s..s" }),
        // 32 Boss: the Core, stronger.
        new(Array.Empty<string>(), BossKind.Core, BossHp: 40),
    };

    /// <summary>The world a level belongs to: 0-3, and Endless counts as world 4's rules (3).</summary>
    public static int WorldOf(int index) => Math.Min(3, index / PerWorld);

    public static bool IsEndless(int index) => index >= Defined;

    /// <summary>A level by index: the 32 defined ones, then Endless levels generated from the index.</summary>
    public static LevelDef Get(int index) => index < Defined ? All[index] : Endless(index);

    /// <summary>The first level that uses a feature ('m', 'r', 'h', 'p' for portals), or -1.</summary>
    public static int FirstUse(char feature)
    {
        for (var i = 0; i < Defined; i++)
        {
            if (feature == 'p' ? All[i].PortalList.Length > 0 : All[i].Rows.Any(r => r.Contains(feature))) return i;
        }
        return -1;
    }

    public static BrickType? TypeOf(char c) => c switch
    {
        'n' => BrickType.Normal,
        't' => BrickType.Tough,
        's' => BrickType.Steel,
        'x' => BrickType.Explosive,
        'g' => BrickType.Gem,
        'm' => BrickType.Slider,
        'r' => BrickType.Regrow,
        'h' => BrickType.Shield,
        _ => null,
    };

    /// <summary>
    /// An Endless level: every eighth is a Core boss that gets tougher each time; the rest are random
    /// walls built from every brick type, kept only if <see cref="Validate"/> passes them.
    /// </summary>
    public static LevelDef Endless(int index)
    {
        var e = index - Defined;
        if (e % PerWorld == PerWorld - 1) return new LevelDef(Array.Empty<string>(), BossKind.Core, BossHp: 40 + 8 * (e / PerWorld));
        var random = new Random(index * 7919 + 17);
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var level = new LevelDef(RandomRows(random));
            if (Validate(level, strict: true) == null) return level;
        }
        return All[8 + e % 7]; // Never expected: fall back to a Foundry wall.
    }

    private static string[] RandomRows(Random random)
    {
        const string cells = "nnnnnnnnnnttttxxgrrhh...";
        var rows = new List<string>();
        var count = random.Next(5, 8);
        for (var r = 0; r < count; r++)
        {
            var roll = random.NextDouble();
            if (r > 1 && roll < 0.15) rows.Add(random.Next(2) == 0 ? "m.m.m.m.m" : ".m.m.m.m.");
            else if (r > 1 && roll < 0.25) rows.Add(".........");
            else
            {
                var chars = new char[9];
                for (var c = 0; c < 5; c++) chars[c] = chars[8 - c] = cells[random.Next(cells.Length)]; // Mirrored.
                rows.Add(new string(chars));
            }
        }
        if (rows.Count < MaxRows - 1 && random.NextDouble() < 0.3)
        {
            rows.Add(".........");
            rows.Add(random.Next(2) == 0 ? "s.s...s.s" : ".s.s.s.s.");
        }
        return rows.ToArray();
    }

    /// <summary>
    /// Checks a level against the rules in the class summary. Returns why it fails, or null if it's fine.
    /// World 1's levels predate the steel rule (level 8 breaks it), so they're checked with strict false.
    /// </summary>
    public static string? Validate(LevelDef level, bool strict)
    {
        var rows = level.Rows;
        if (rows.Length > MaxRows) return $"{rows.Length} rows (at most {MaxRows})";
        char At(int r, int c) => r >= 0 && r < rows.Length && c >= 0 && c < rows[r].Length ? rows[r][c] : '.';

        for (var r = 0; r < rows.Length; r++)
        {
            if (rows[r].Length > 9) return $"row {r + 1} is {rows[r].Length} wide";
            foreach (var ch in rows[r]) if (ch != '.' && TypeOf(ch) == null) return $"unknown brick '{ch}'";
            if (rows[r].Contains('m'))
            {
                if (rows[r].Any(ch => ch != 'm' && ch != '.')) return $"row {r + 1} mixes sliders with other bricks";
                if (rows[r].Contains("mm")) return $"row {r + 1} has sliders side by side";
            }
            for (var c = 0; c < 9; c++)
            {
                var ch = At(r, c);
                if (ch == '.' || ch == 's') continue;
                if (ch == 'h' && At(r + 1, c) == 's') return $"shield on steel at row {r + 1} col {c + 1}";
                if (!strict) continue;
                var above = At(r - 1, c);
                var below = At(r + 1, c);
                if ((above == 's' && below != '.') || (below == 's' && above != '.'))
                    return $"brick wedged against steel at row {r + 1} col {c + 1}";
            }
        }

        // Reachability: flood from the open space below the wall through anything that isn't steel.
        // Row 0's cells also connect through the 2-pixel lane above the wall.
        var reached = new bool[rows.Length + 1, 9];
        var queue = new Queue<(int R, int C)>();
        for (var c = 0; c < 9; c++) { reached[rows.Length, c] = true; queue.Enqueue((rows.Length, c)); }
        var laneReached = false;
        while (queue.Count > 0)
        {
            var (r, c) = queue.Dequeue();
            var next = new List<(int, int)> { (r - 1, c), (r + 1, c), (r, c - 1), (r, c + 1) };
            if (r == 0 && !laneReached)
            {
                laneReached = true;
                for (var cc = 0; cc < 9; cc++) next.Add((0, cc));
            }
            foreach (var (nr, nc) in next)
            {
                if (nr < 0 || nr > rows.Length || nc < 0 || nc > 8 || reached[nr, nc] || At(nr, nc) == 's') continue;
                reached[nr, nc] = true;
                queue.Enqueue((nr, nc));
            }
        }
        for (var r = 0; r < rows.Length; r++)
        for (var c = 0; c < 9; c++)
        {
            var ch = At(r, c);
            if (ch != '.' && ch != 's' && !reached[r, c]) return $"brick at row {r + 1} col {c + 1} can't be reached";
        }

        var portals = level.PortalList;
        if (portals.Length % 2 != 0) return "portals must come in pairs";
        var lowestBrick = rows.Length == 0 ? 0 : 8 + rows.Length * 4;
        for (var i = 0; i < portals.Length; i += 2)
        {
            if (portals[i].Y <= portals[i + 1].Y) return "a portal's way in must sit below its way out";
            if (portals[i].Y < lowestBrick) return "a portal's way in must sit below every brick";
        }
        foreach (var (px, py) in portals)
        {
            if (px < 0 || px > 60 || py < 7 || py > 50) return $"portal at {px},{py} is off the playfield";
            for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < 9; c++)
            {
                if (At(r, c) == '.') continue;
                int bx = 1 + c * 7, by = 8 + r * 4;
                if (px - 1 < bx + Brick.Width && px + 5 > bx && py - 1 < by + Brick.Height && py + 5 > by)
                    return $"portal at {px},{py} touches the brick at row {r + 1} col {c + 1}";
            }
        }
        return null;
    }
}
