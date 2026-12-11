namespace Crossdeck.Bits;

/// <summary>What a monster does on its turn.</summary>
public enum Act { Attack, Block, Buff, Weaken, Summon, Heal, Melt }

/// <summary>One step of a monster's pattern. Both: it hits (or weakens) both heroes.</summary>
public sealed record Move(Act Act, int V, int Hits = 1, bool Both = false);

/// <summary>How a monster picks which hero a single-target move goes at.</summary>
public enum Aiming { Random, LeastBlock }

/// <summary>
/// A monster. Its sprite is 10 wide (16 for a boss) and at most 10 tall, drawn from the palette's
/// letters. It works through <paramref name="Pattern"/> in order, starting at a random step unless
/// it's a boss; a boss with <paramref name="Phase2"/> switches to it at half health.
/// </summary>
public sealed record MonsterDef(string Id, string Name, int Hp, Move[] Pattern, string[] Sprite, Dictionary<char, string> Pal,
    bool Boss = false, Aiming Aim = Aiming.Random, Move[]? Phase2 = null, string? Summons = null)
{
    public int W => Sprite[0].Length;
}

/// <summary>A floor: its name, the fights it can roll (easy ones first), its elites and its boss.</summary>
public sealed record FloorDef(string Name, string[][] Easy, string[][] Hard, string[][] Elites, string Boss);

public static class Monsters
{
    /// <summary>Tuning: every monster's health and attack damage are scaled by these (set by the sim's balance runs).</summary>
    public static float HpScale = 1.15f, DmgScale = 1f;

    private static Move A(int v, int hits = 1) => new(Act.Attack, v, hits);
    private static Move AB(int v) => new(Act.Attack, v, 1, true);
    private static Move B(int v) => new(Act.Block, v);
    private static Move Up(int v) => new(Act.Buff, v);
    private static Move Wk(int v, bool both = false) => new(Act.Weaken, v, 1, both);

    private static readonly Dictionary<string, MonsterDef> All = new();
    private static void Add(MonsterDef m) => All[m.Id] = m;
    private static Dictionary<char, string> P(params string[] kv) => kv.ToDictionary(s => s[0], s => s[2..]);

    static Monsters()
    {
        // ---- Floor 1: the Thicket
        Add(new("bramblet", "BRAMBLET", 22, new[] { A(6), B(6), AB(4) },
            new[] { "..g.g..g..", ".gGgGGgGg.", "gGGGGGGGGg", ".GGwkGwkG.", "gGGwkGwkGg", ".GGGGGGGG.", "gGGrrrrGGg", ".GGGGGGGG.", "..b.bb.b..", ".b..bb..b." },
            P("g:#1f6a1a", "G:#46b83a", "w:#e8ffe0", "k:#0a1a08", "r:#d83030", "b:#7a4a22")));
        Add(new("thornhog", "THORNHOG", 32, new[] { A(5), A(5), A(12) },
            new[] { "...t.t.t..", "..tbtbtbt.", ".bbbbbbbbb", "bbbbbbbbwk", "bbbbbbbbbb", "Wbbbbbbppp", ".bbbbbbbp.", ".bb.bb.bb.", ".b..b..b..", ".........." },
            P("t:#e0c080", "b:#8a4a2a", "w:#ffffff", "k:#100000", "W:#fff0d0", "p:#ff8aa0")));
        Add(new("mothling", "MOTHLING", 16, new[] { Wk(2), A(7), AB(3) },
            new[] { ".c......c.", "..c....c..", "pp..mm..pp", "pPp.mm.pPp", "PyPpmmpPyP", "pPPpmmpPPp", ".pPPmmPPp.", "..pp.mpp..", "...p.m.p..", ".....m...." },
            P("c:#9ae0ff", "p:#5a2a8a", "P:#a060e0", "y:#ffe040", "m:#d8c090")));
        Add(new("briar", "BRIAR KNIGHT", 84, new[] { A(11), B(12), AB(7), Up(3) },
            new[] { "..t.tt.t..", ".tSSSSSSt.", ".SyySSyyS.", ".SSSSSSSS.", "tGGSSSSGGt", "GGGGSSGGGG", "G.GGGGGG.G", "s.GGGGGG.s", "..GG..GG..", "..SS..SS.." },
            P("t:#9be05a", "S:#8a98a8", "y:#ff4040", "G:#2f8a3a", "s:#d0e0ff")));
        Add(new("thornmother", "THORNMOTHER", 170, new[] { AB(8), new(Act.Summon, 1), A(16), B(14), AB(9), new(Act.Summon, 1), A(18) },
            new[] { "t..t..tGGt..t..t", ".tGGtGGGGGGtGGt.", "..GGGGGGGGGGGG..", ".GGGrrGGGGrrGGG.", "GGGGryGGGGyrGGGG", "GGGGGGGGGGGGGGGG", ".GGGGkkkkkkGGGG.", "..GGGkwkwkkGGG..", "..bb.GGGGGG.bb..", ".b..b.bbbb.b..b." },
            P("t:#c0ff70", "G:#2f8a2a", "r:#ff3060", "y:#ffff80", "k:#100808", "w:#fff8e0", "b:#7a4a22"), Boss: true, Summons: "bramblet"));

        // ---- Floor 2: the Drowned halls
        Add(new("eelmaw", "EELMAW", 34, new[] { A(5, 2), A(12) },
            new[] { "..........", "...eeeee..", "..eEEEEEe.", ".eEyEEEEEe", ".eEEEwwwww", ".eEEE.....", ".eEEEwwwww", "..eEEEEEe.", "...ee.eee.", "..ee...ee." },
            P("e:#106a6a", "E:#30c0b0", "y:#ffff60", "w:#ffffff")));
        Add(new("crab", "LANTERN CRAB", 40, new[] { B(10), A(9), A(9) },
            new[] { "....l.....", "....L.....", "...LLL....", "cC..L...Cc", "cC.rrrr.Cc", ".CrRRRRrC.", "..rRkRkRr.", "..rRRRRRr.", ".r.r..r.r.", "r..r..r..r" },
            P("l:#fff0a0", "L:#ffd040", "c:#ff8060", "C:#e04030", "r:#b02818", "R:#ff5030", "k:#200000")));
        Add(new("wraith", "SILT WRAITH", 26, new[] { Wk(2, true), AB(6), A(8) },
            new[] { "...wwww...", "..wWWWWw..", ".wWkWWkWw.", ".wWWWWWWw.", ".wWWkkWWw.", "..wWWWWw..", "..wWWWWw..", "...wWWw.w.", "..w.ww.w..", ".w..w..w.." },
            P("w:#406080", "W:#90b8d0", "k:#000814")));
        Add(new("diver", "BELL DIVER", 124, new[] { A(15), A(5, 3), B(16), Up(3) },
            new[] { "...bbbb...", "..bBBBBb..", ".bBgGGgBb.", ".bBGkkGBb.", ".bBgGGgBb.", "..bBBBBb..", "..ssssss..", ".ss.ss.ss.", ".s..ss..s.", "....ss...." },
            P("b:#6a4a20", "B:#c09040", "g:#305070", "G:#70c0ff", "k:#101820", "s:#5a6a7a")));
        Add(new("tideclock", "TIDE CLOCK", 260, new[] { A(11), B(14), AB(14), A(7, 2), Up(2), AB(15) },
            new[] { ".....BBBBBB.....", "...BBccccccBB...", "..BccccWcccccB..", ".BcccccWccccccB.", ".BcccccWWWWcccB.", ".BccccccccccccB.", "..BccccccccccB..", "...BBccccccBB...", "~~~~~BBBBBB~~~~~", "~.~~.~~~~~~.~~.~" },
            P("B:#c09040", "c:#103a5a", "W:#e0f0ff", "~:#2080c0"), Boss: true));

        // ---- Floor 3: the Furnace
        Add(new("imp", "SLAG IMP", 30, new[] { A(8), A(3, 3) },
            new[] { "..h....h..", "..hh..hh..", "...oOOo...", "..oOyOyo..", "..oOOOOo..", "...oRRo...", "..oOOOOo..", ".o.oOOo.o.", "...o..o...", "..oo..oo.." },
            P("h:#ffe0a0", "o:#802010", "O:#ff6020", "y:#ffff80", "R:#ffd040")));
        Add(new("golem", "BELLOWS GOLEM", 62, new[] { B(12), A(17), Up(2) },
            new[] { ".GGGGGGGG.", "GgggggggGG", "GgyggggygG", "GggggggggG", "GgFFFFFFgG", "GgFffffFgG", "GgFFFFFFgG", "GggggggggG", ".Gg.GG.gG.", ".GG.GG.GG." },
            P("G:#50505a", "g:#8a8a90", "y:#ffa020", "F:#ff6010", "f:#ffe060")));
        Add(new("priest", "CINDER PRIEST", 40, new[] { Wk(2), AB(6), new(Act.Heal, 9) },
            new[] { "....cc....", "...cCCc...", "..cCkkCc..", "..cCyyCc..", "...rRRr...", "..rRRRRr..", ".rRRrrRRr.", ".rRRrrRRr.", "..rRRRRr..", ".rr....rr." },
            P("c:#401818", "C:#7a2a2a", "k:#000000", "y:#ffb030", "r:#6a1010", "R:#c03020")));
        Add(new("anvil", "ANVIL TWIN", 72, new[] { A(13), B(11), AB(8) },
            new[] { "..........", ".AAAAAAAA.", "AAAAAAAAAA", ".aAAAAAAa.", "...aAAa...", "...ykky...", "...aAAa...", "..aAAAAa..", ".aAAAAAAa.", ".AAAAAAAA." },
            P("A:#a0a8b8", "a:#505868", "y:#ff3030", "k:#200000")));
        Add(new("forgeking", "FORGEKING", 360, new[] { A(18), AB(9), B(20), Up(3) },
            new[] { "...y.y.yy.y.y...", "...yyyyyyyyyy...", "...KKKKKKKKKK...", "..KKffKKKKffKK..", "..KKKKKKKKKKKK..", ".KKKKmmmmmmKKKK.", "KKKKKKKKKKKKKKKK", "KoKKKKKKKKKKKKoK", "Ko.KKKK..KKKK.oK", "oo.KKK....KKK.oo" },
            P("y:#ffd040", "K:#3a3a44", "f:#ff8020", "m:#ff3010", "o:#ff6010"), Boss: true, Aim: Aiming.LeastBlock,
            Phase2: new[] { new Move(Act.Melt, 0), AB(13), A(24), B(16) }));
    }

    public static MonsterDef Get(string id) => All[id];
    public static IEnumerable<MonsterDef> Every => All.Values;

    public static readonly FloorDef[] Floors =
    {
        new("THICKET",
            new[] { new[] { "bramblet", "mothling" }, new[] { "thornhog", "mothling" }, new[] { "bramblet", "bramblet" } },
            new[] { new[] { "thornhog", "bramblet", "mothling" }, new[] { "thornhog", "thornhog" }, new[] { "bramblet", "mothling", "mothling" } },
            new[] { new[] { "briar" } }, "thornmother"),
        new("DROWNED HALLS",
            new[] { new[] { "eelmaw", "wraith" }, new[] { "crab", "wraith" }, new[] { "eelmaw", "eelmaw" } },
            new[] { new[] { "crab", "eelmaw", "wraith" }, new[] { "crab", "crab" }, new[] { "eelmaw", "wraith", "wraith" } },
            new[] { new[] { "diver" }, new[] { "diver", "wraith" } }, "tideclock"),
        new("FURNACE",
            new[] { new[] { "imp", "imp" }, new[] { "golem", "imp" }, new[] { "priest", "imp" } },
            new[] { new[] { "golem", "priest", "imp" }, new[] { "golem", "golem" }, new[] { "imp", "imp", "priest" } },
            new[] { new[] { "anvil", "anvil" } }, "forgeking"),
    };
}
