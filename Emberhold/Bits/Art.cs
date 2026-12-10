namespace Emberhold.Bits;

/// <summary>Colours are packed 0xRRGGBB ints. Sprites face right; '.' is empty.</summary>
public static class Art
{
    public static int C(int r, int g, int b) => (Math.Clamp(r, 0, 255) << 16) | (Math.Clamp(g, 0, 255) << 8) | Math.Clamp(b, 0, 255);
    public static int R(int c) => (c >> 16) & 255;
    public static int G(int c) => (c >> 8) & 255;
    public static int B(int c) => c & 255;
    public static int Scale(int c, float k) => C((int)(R(c) * k), (int)(G(c) * k), (int)(B(c) * k));
    public const int White = 0xffffff, Black = 0;

    // ---------- humanoids (8 wide, 12 tall, feet on the bottom row, anchor column 4)
    public static readonly string[] Stand = { "...hhh..", "..hhhhh.", "..hhffe.", "...fff..", "..abba..", "..abbba.", "..abbba.", "..fcccf.", "...lll..", "...l.l..", "...l.l..", "..dd.dd." };
    public static readonly string[] Walk = { "...hhh..", "..hhhhh.", "..hhffe.", "...fff..", "..abba..", "..abbba.", "..abbba.", "..fcccf.", "...lll..", "..l...l.", "..l...l.", ".dd...dd" };
    public static readonly string[] Wind = { "f..hhh..", ".a.hhhh.", "..ahffe.", "...fff..", "..bbbb..", "..bbbba.", "..bbbba.", "..cccf..", "...lll..", "...l.l..", "...l.l..", "..dd.dd." };
    public static readonly string[] Strike = { "...hhh...", "..hhhhh..", "..hhffe..", "...fff...", "..abbb...", "..abbbaaf", "..abbb...", "..fccc...", "...lll...", "..l...l..", "..l...l..", ".dd...dd." };
    public static readonly string[] Jump = { "...hhh..", "..hhhhh.", "..hhffe.", "...fff..", "..abba..", "..abbba.", "..fcccf.", "..llll..", "..dd.dd." };
    public static readonly string[] Hurt = { "..hhh...", ".hhhhh..", ".hhffe..", "..fff...", "...abba.", "...abbba", "...abbba", "...fcccf", "....lll.", "....l.l.", "....l.l.", "...dd.dd" };
    public static readonly string[] Down = { ".hh.........", "hhhfbbbbclld", "hhffbbbbclld", "....aa......" };

    public enum Pose { Stand, Walk, Wind, Strike, Jump, Hurt, Down }
    public static string[] Rows(Pose p) => p switch
    {
        Pose.Walk => Walk, Pose.Wind => Wind, Pose.Strike => Strike, Pose.Jump => Jump, Pose.Hurt => Hurt, Pose.Down => Down, _ => Stand
    };
    /// <summary>Where the front hand is, in sprite cells, for each pose.</summary>
    public static (int X, int Y) Hand(Pose p) => p switch
    {
        Pose.Wind => (0, 0), Pose.Strike => (8, 5), Pose.Jump => (6, 6), Pose.Hurt => (7, 7), _ => (6, 7)
    };
    public enum Grip { Down, Up, Fwd }
    public static Grip GripOf(Pose p) => p switch { Pose.Wind => Grip.Up, Pose.Strike => Grip.Fwd, _ => Grip.Down };

    // ---------- weapons: (forward, down, colour key) from the hand
    public enum Weapon { None, Hammer, Blades, Club, Spear, Sling, Glaive }
    private static (int, int, char)[] Line(int a, int b, int at, char k, bool vertical)
    {
        var o = new List<(int, int, char)>();
        for (var i = a; i <= b; i++) o.Add(vertical ? (at, i, k) : (i, at, k));
        return o.ToArray();
    }
    private static (int, int, char)[] Cat(params (int, int, char)[][] parts) => parts.SelectMany(p => p).ToArray();

    public static (int Dx, int Dy, char K)[] WeaponPixels(Weapon w, Grip g) => (w, g) switch
    {
        (Weapon.Hammer, Grip.Down) => new[] { (0, 1, 'w'), (0, 2, 'w'), (-1, 3, 's'), (0, 3, 's'), (1, 3, 's'), (-1, 4, 's'), (0, 4, 's'), (1, 4, 's') },
        (Weapon.Hammer, Grip.Up) => new[] { (0, -1, 'w'), (0, -2, 'w'), (-1, -3, 's'), (0, -3, 's'), (1, -3, 's'), (-1, -4, 's'), (0, -4, 's'), (1, -4, 's') },
        (Weapon.Hammer, Grip.Fwd) => new[] { (1, 0, 'w'), (2, 0, 'w'), (3, -1, 's'), (3, 0, 's'), (3, 1, 's'), (4, -1, 's'), (4, 0, 's'), (4, 1, 's') },
        (Weapon.Blades, Grip.Down) => new[] { (1, 1, 'b'), (1, 2, 'b'), (2, 3, 'b') },
        (Weapon.Blades, Grip.Up) => new[] { (0, -1, 'b'), (0, -2, 'b'), (1, -3, 'b') },
        (Weapon.Blades, Grip.Fwd) => new[] { (1, 0, 'b'), (2, 0, 'b'), (3, 0, 'b'), (4, -1, 'b'), (-5, 1, 'b'), (-6, 1, 'b') },
        (Weapon.Club, Grip.Down) => new[] { (1, 1, 'w'), (1, 2, 'w'), (2, 3, 'k'), (2, 4, 'k') },
        (Weapon.Club, Grip.Up) => new[] { (0, -1, 'w'), (-1, -2, 'k'), (-1, -3, 'k') },
        (Weapon.Club, Grip.Fwd) => new[] { (1, 0, 'w'), (2, 0, 'w'), (3, 0, 'k'), (4, 0, 'k'), (4, -1, 'k') },
        (Weapon.Spear, Grip.Down) => Cat(Line(-8, 2, 0, 'w', true), new[] { (0, -9, 's'), (0, -10, 's') }),
        (Weapon.Spear, Grip.Up) => Cat(Line(-6, 2, 0, 'w', false), new[] { (3, 0, 's'), (4, 0, 's') }),
        (Weapon.Spear, Grip.Fwd) => Cat(Line(-2, 8, 0, 'w', false), new[] { (9, 0, 's'), (10, 0, 's'), (11, 0, 's') }),
        (Weapon.Glaive, Grip.Down) => Cat(Line(-7, 2, 0, 'w', true), new[] { (0, -8, 'b'), (1, -9, 'b'), (1, -10, 'b') }),
        (Weapon.Glaive, Grip.Up) => Cat(Line(-5, 2, 0, 'w', false), new[] { (3, -1, 'b'), (4, -1, 'b'), (3, 0, 'b') }),
        (Weapon.Glaive, Grip.Fwd) => Cat(Line(-2, 7, 0, 'w', false), new[] { (8, 0, 'b'), (9, -1, 'b'), (10, -1, 'b'), (8, -1, 'b') }),
        (Weapon.Sling, Grip.Up) => new[] { (0, -1, 'w'), (0, -2, 'w'), (-1, -3, 'k') },
        (Weapon.Sling, Grip.Fwd) => new[] { (1, 0, 'w'), (2, 0, 'w') },
        (Weapon.Sling, _) => new[] { (0, 1, 'w'), (0, 2, 'w'), (0, 3, 'k') },
        _ => Array.Empty<(int, int, char)>()
    };
    public static int WeaponColor(char k) => k switch { 'w' => C(110, 70, 35), 's' => C(165, 175, 190), 'b' => C(200, 210, 225), _ => C(90, 55, 30) };

    // ---------- other bodies
    public static readonly string[] TuskA = { "...nnnnn......", ".nnmmmmmmmm...", "nmmmmmmmmmmme.", ".mmmmmmmmmmmmt", "..mmmmmmmmmm..", "..k.k...k.k...", "..k.k...k.k..." };
    public static readonly string[] TuskB = { "...nnnnn......", ".nnmmmmmmmm...", "nmmmmmmmmmmme.", ".mmmmmmmmmmmmt", "..mmmmmmmmmm..", ".k...k.k...k..", "k.....k.....k." };
    public static readonly string[] ScorA = { "..........ggg...", ".........gggge..", "...ggggggggggggr", "gggggggggggggg..", "..gyyyyyyyyy....", "...k.k...k.k....", "..kk.kk.kk.kk..." };
    public static readonly string[] ScorB = { "..........ggg...", ".........gggge..", "...ggggggggggggr", "gggggggggggggg..", "..gyyyyyyyyy....", "..k...k.k...k...", ".kk..kk..kk..kk." };
    public static readonly string[] Imp = { ".k...k.", ".kkkkk.", ".kekek.", "ss.kkk.", "ssskk.k", "sss.kk.", "...k.k.", "..kk.kk" };
    public static readonly string[] ImpRun = { ".k...k.", ".kkkkk.", ".kekek.", "ss.kkk.", "ssskkk.", "sss.k..", "..k...k", ".kk...kk" };
    public static readonly string[] Leech = { "..kkkk.", ".kkkkke", "kkkkkkm" };
    public static readonly string[] LeechB = { ".kkkk..", "kkkkkke", ".kkkkkm" };
    public static readonly string[] Kiln =
    {
        ".....hhhh.....", "....hhhhhh....", "....hheehh....", ".....hhhh.....", "..pppbbbbppp..", ".ppbbbbbbbbpp.", ".pabbbbbbbbap.",
        ".aabbbbobbbaa.", ".aabbbbbbbbaa.", ".aa.bbbbbb.aa.", ".ff.cccccc.ff.", "....cccccc....", "....lll.lll...", "....lll.lll...",
        "....ll...ll...", "....ll...ll...", "...ddd...ddd..", "...ddd...ddd.."
    };
    public static readonly string[] Mire =
    {
        "......mmmmmm......", "....mmmmmmmmmm....", "...mmeemmmmmeemm..", "..mmmmmmmmmmmmmmm.", ".mmmmmmmmmmmmmmmmm", "mmmmmmoooooommmmmm",
        "mmmmmottttttoommmm", "mmmmmmoooooommmmmm", "mmgmmmmmmmmmmmgmmm", ".gmmmgmmmmmgmmmgm.", "..mm..mm..mm..mm.."
    };

    public static readonly Dictionary<char, int> PalTusker = P(('n', C(90, 50, 30)), ('m', C(165, 100, 55)), ('e', C(255, 90, 30)), ('t', C(240, 235, 210)), ('k', C(100, 60, 35)));
    public static readonly Dictionary<char, int> PalScorch = P(('g', C(60, 160, 115)), ('e', C(255, 200, 40)), ('r', C(255, 110, 30)), ('y', C(190, 170, 80)), ('k', C(35, 90, 70)));
    public static readonly Dictionary<char, int> PalImp = P(('k', C(90, 140, 60)), ('e', C(255, 230, 80)), ('s', C(150, 120, 70)));
    public static readonly Dictionary<char, int> PalImpRun = P(('k', C(90, 140, 60)), ('e', C(255, 230, 80)));
    public static readonly Dictionary<char, int> PalLeech = P(('k', C(70, 40, 70)), ('e', C(255, 220, 90)), ('m', C(200, 60, 70)));
    public static readonly Dictionary<char, int> PalKiln = P(('h', C(80, 70, 75)), ('e', C(255, 120, 20)), ('p', C(110, 90, 80)), ('b', C(70, 58, 58)), ('a', C(130, 90, 70)),
        ('f', C(100, 70, 55)), ('c', C(60, 40, 35)), ('l', C(55, 45, 45)), ('d', C(35, 30, 30)), ('o', C(255, 140, 30)));
    public static readonly Dictionary<char, int> PalMire = P(('m', C(55, 75, 45)), ('e', C(230, 255, 90)), ('o', C(90, 20, 25)), ('t', C(220, 215, 180)), ('g', C(90, 130, 60)));

    public static Dictionary<char, int> Human(int helm, int skin, int eye, int body, int arm, int belt, int legs, int boots) =>
        P(('h', helm), ('f', skin), ('e', eye), ('b', body), ('a', arm), ('c', belt), ('l', legs), ('d', boots));

    public static readonly Dictionary<char, int> PalHild = Human(C(140, 150, 165), C(220, 160, 120), C(30, 20, 20), C(40, 120, 75), C(200, 140, 100), C(120, 80, 40), C(90, 60, 40), C(55, 38, 28));
    public static readonly Dictionary<char, int> PalCorwen = Human(C(120, 55, 140), C(210, 150, 110), C(30, 20, 20), C(45, 95, 170), C(35, 75, 135), C(200, 170, 60), C(60, 50, 70), C(40, 32, 40));
    public static readonly Dictionary<char, int> PalGrunt = Human(C(120, 60, 40), C(120, 140, 90), C(255, 80, 20), C(110, 70, 50), C(100, 120, 80), C(60, 40, 30), C(70, 50, 40), C(40, 30, 25));
    public static readonly Dictionary<char, int> PalSpear = Human(C(80, 80, 95), C(120, 140, 90), C(255, 80, 20), C(150, 110, 50), C(100, 120, 80), C(70, 45, 30), C(60, 50, 50), C(35, 30, 30));
    public static readonly Dictionary<char, int> PalRider = Human(C(150, 40, 30), C(120, 140, 90), C(255, 80, 20), C(90, 60, 90), C(100, 120, 80), C(60, 40, 30), C(70, 50, 40), C(40, 30, 25));
    public static readonly Dictionary<char, int> PalSlinger = Human(C(60, 90, 70), C(120, 140, 90), C(255, 80, 20), C(70, 100, 80), C(100, 120, 80), C(130, 100, 60), C(60, 60, 50), C(40, 35, 30));
    public static readonly Dictionary<char, int> PalGale = Human(C(220, 225, 240), C(200, 190, 210), C(80, 220, 255), C(110, 130, 170), C(170, 175, 200), C(60, 70, 110), C(90, 100, 140), C(50, 55, 80));

    private static Dictionary<char, int> P(params (char, int)[] kv) => kv.ToDictionary(p => p.Item1, p => p.Item2);

    // ---------- 3x5 font
    private static readonly Dictionary<char, string> Font = new()
    {
        ['A'] = "010101111101101", ['B'] = "110101110101110", ['C'] = "011100100100011", ['D'] = "110101101101110", ['E'] = "111100110100111",
        ['F'] = "111100110100100", ['G'] = "011100101101011", ['H'] = "101101111101101", ['I'] = "111010010010111", ['J'] = "001001001101010",
        ['K'] = "101101110101101", ['L'] = "100100100100111", ['M'] = "101111111101101", ['N'] = "110101101101101", ['O'] = "010101101101010",
        ['P'] = "110101110100100", ['Q'] = "010101101110011", ['R'] = "110101110101101", ['S'] = "011100010001110", ['T'] = "111010010010010",
        ['U'] = "101101101101111", ['V'] = "101101101101010", ['W'] = "101101111111101", ['X'] = "101101010101101", ['Y'] = "101101010010010",
        ['Z'] = "111001010100111", ['0'] = "111101101101111", ['1'] = "010110010010111", ['2'] = "110001010100111", ['3'] = "111001011001111",
        ['4'] = "101101111001001", ['5'] = "111100110001110", ['6'] = "011100111101111", ['7'] = "111001010010010", ['8'] = "111101111101111",
        ['9'] = "111101111001110", ['!'] = "010010010000010", ['>'] = "100010001010100", ['<'] = "001010100010001", ['-'] = "000000111000000"
    };
    public static string? Glyph(char c) => Font.TryGetValue(c, out var s) ? s : null;
    public static int TextWidth(string s) => s.Length * 4 - 1;
}
