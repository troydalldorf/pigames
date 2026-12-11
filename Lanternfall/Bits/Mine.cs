using System.Drawing;

namespace Lanternfall.Bits;

/// <summary>One room of the mine as built: its name, stone colours and 16x14 tile map.</summary>
/// <remarks>
/// Tiles: # rock, % cracked rock (the pick breaks it), H ladder, | rope, &gt; &lt; conveyor belts, ~ crumbling
/// floor, ^ spikes, R B Y doors (need the red, blue or yellow key), L brazier, = an overhead cable. Things
/// placed in a room: S start (where the lift sets you down), c beetle, e ember, f eel (swims at the water's
/// surface and leaps), o oil can, g gem, r b y keys, p the pick, k cork boots, l a sluice lever (or a pull
/// chain, hung from the roof), u an ore bucket on its cable, v the lift down (the end of the depth), * the Heartstone. Rooms meet edge to edge: an opening on one side lines up with the
/// neighbour's, and a ladder through a floor carries on down from the top of the room below.
/// </remarks>
/// <remarks>Depth is which level of the mine the room is on (1 the Old Works, 2 the Drowned Galleries).
/// WaterLow and WaterHigh are the row the water's surface sits at in the room while the depth's sluices are shut
/// (low) or open (high); 14 is dry.</remarks>
public record RoomDef(string Name, int Col, int Row, Color Stone, Color High, Color Dark, Color Back, string[] Map, int Depth = 1, int WaterLow = 14, int WaterHigh = 14)
{
    public string Key => $"{Depth}:{Col},{Row}";
    public bool Wet => WaterLow < Mine.Rows || WaterHigh < Mine.Rows;
}

/// <summary>A level of the mine: twelve rooms, entered by the lift from the one above.</summary>
public record DepthDef(int Number, string Name);

public static class Mine
{
    public const int Tile = 4, Cols = 16, Rows = 14, Top = 8, Width = Cols * Tile, Height = Rows * Tile;

    private static Color Rgb(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

    public static readonly RoomDef[] Rooms =
    {
        new("GATEHOUSE", 0, 0, Rgb(0x5b4a6e), Rgb(0x9a86b6), Rgb(0x2c2238), Rgb(0x1d1628), new[]
        {
            "################",
            "#..............#",
            "#..............#",
            "#.........g....#",
            "#..............#",
            "#..............#",
            "#.L.o..........#",
            "######~~~##H####",
            "#..........H...#",
            "#..........H....",
            "#..........H....",
            "#..........H....",
            "#...S......H....",
            "##H#############",
        }),
        new("ROPE HALL", 1, 0, Rgb(0x3f6470), Rgb(0x7fb2bf), Rgb(0x1c3038), Rgb(0x12202a), new[]
        {
            "################",
            "#..............#",
            "#...g......g...#",
            "#..####..####..#",
            "#.|..........|.#",
            "#.|..........|.#",
            "#.|..........|.#",
            "#.|..........|.#",
            "#.|..........|.#",
            "..|..........|..",
            "..|..........|..",
            "..|.....e....|..",
            "..|.L..c.....|..",
            "########H#######",
        }),
        new("STRONGROOM", 2, 0, Rgb(0x7a3b4a), Rgb(0xc27286), Rgb(0x3a1922), Rgb(0x24101a), new[]
        {
            "################",
            "#.......B.....%.",
            "#.p.....B.....%.",
            "#########H######",
            "#........H.....#",
            "#........H.....#",
            "#........H.....#",
            "#........H...o.#",
            "#........H.#####",
            ".........H.....#",
            ".........H.....#",
            ".........H.....#",
            "....L.c..H.....#",
            "#############H##",
        }),
        new("TIMBER LOFT", 3, 0, Rgb(0x6e5236), Rgb(0xb08a5c), Rgb(0x35261a), Rgb(0x1e1610), new[]
        {
            "################",
            "...............#",
            "..........o....#",
            "####..######H###",
            "#...........H..#",
            "#...........H..#",
            "#.g.........H..#",
            "######~~####H..#",
            "#...........H..#",
            "#...........H..#",
            "#...........H..#",
            "#...........H..#",
            "#..L..c...e.H..#",
            "######%%########",
        }),
        new("BELT WORKS", 0, 1, Rgb(0x6b5a3c), Rgb(0xb39a68), Rgb(0x33291a), Rgb(0x1f1912), new[]
        {
            "##H#############",
            "#.H............#",
            "#.H............#",
            "#.H............#",
            "#.H............#",
            "#.H....o.......#",
            "#.H..>>>>>>....#",
            "#.H............#",
            "#.H.........r..#",
            "#.H.......######",
            "#.H.............",
            "#.H.............",
            "#.H.L.^^....c...",
            "################",
        }),
        new("SPIKE BRIDGE", 1, 1, Rgb(0x47587c), Rgb(0x8a9ccc), Rgb(0x1f2840), Rgb(0x141a2a), new[]
        {
            "########H#######",
            "#.......H......#",
            "#.......H......#",
            "#.......H......#",
            "#.......H......#",
            "#.......H......#",
            "#..L....H....g.#",
            "######..H..#####",
            "#.......H......#",
            "#.......H......R",
            "........H......R",
            "........H......R",
            ".....c..H......R",
            "##H#~~~###^^^###",
        }),
        new("EMBER SHAFT", 2, 1, Rgb(0x7a4a2a), Rgb(0xc98a5a), Rgb(0x3a2214), Rgb(0x22140c), new[]
        {
            "#############H##",
            "#............H.#",
            "#............H.#",
            "#..o.b.......H.#",
            "#.######|....H.#",
            "#.......|....H.#",
            "#.......|.e..H.#",
            "#.......|....H.#",
            "#.......|....H.#",
            "........|....H.#",
            "........|....H%.",
            "........|....H%.",
            ".g.L.c..|....H%.",
            "################",
        }),
        new("BUCKET RUN", 3, 1, Rgb(0x55606a), Rgb(0x95a4b0), Rgb(0x262c32), Rgb(0x15191d), new[]
        {
            "######..########",
            "#..............#",
            "#..............#",
            "#..............#",
            "#.....o......L.#",
            "#...##########H#",
            "#.............H#",
            "#.............H#",
            "#.............H#",
            "#..u========..H#",
            "...............#",
            "...............#",
            "..y............#",
            "####^^^^^^^#H###",
        }),
        new("LIFT HEAD", 0, 2, Rgb(0x4d5a3a), Rgb(0x8fa06a), Rgb(0x232a1a), Rgb(0x141810), new[]
        {
            "################",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#......g..e....#",
            "#...........Y...",
            "#...........Y...",
            "#.v.L.......Y...",
            "#######^^#######",
        }),
        new("SUMP", 1, 2, Rgb(0x2f5a5a), Rgb(0x6aa6a0), Rgb(0x163030), Rgb(0x0e1c1c), new[]
        {
            "##H#...#########",
            "#.H............#",
            "#.H............#",
            "#.H..g.........#",
            "#.H.######H....#",
            "#.H.......H....#",
            "#.H.......H....#",
            "#.H.......H....#",
            "#.H.......H....#",
            "#.H.......H....#",
            "..H.......H.....",
            "..H.......H.....",
            "..H..L..c.H..o..",
            "################",
        }),
        new("COLLAPSED DRIFT", 2, 2, Rgb(0x5e4a52), Rgb(0xa08690), Rgb(0x2c2026), Rgb(0x1a1216), new[]
        {
            "################",
            "#..............#",
            "#..............#",
            "#...g..........#",
            "#..###...###.|.#",
            "#............|.#",
            "#......e.....|.#",
            "#............|.#",
            "#............|.#",
            "#............|.#",
            ".%...........|..",
            ".%...........|..",
            ".%.c.......#.|L.",
            "###~~~~~~~~#####",
        }),
        new("PUMP ROOM", 3, 2, Rgb(0x3a4a6a), Rgb(0x7a8cb0), Rgb(0x1a2234), Rgb(0x10141e), new[]
        {
            "############H###",
            "#...........H..#",
            "#...........H..#",
            "#...........H..#",
            "#...........H..#",
            "#.o...c.....H.g#",
            "####<<<<<<<#H###",
            "#...........H###",
            "#...........H###",
            "#...........H###",
            "............H###",
            "............H%.#",
            ".........L..H%g#",
            "#####^^#########",
        }),

        // ---------- Depth 2: the Drowned Galleries ----------
        new("LIFT FOOT", 0, 0, Rgb(0x34506a), Rgb(0x6f94b8), Rgb(0x182636), Rgb(0x0e1622), new[]
        {
            "################",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#....|.g.......#",
            "#....|###......#",
            "#....|.........#",
            "#....|.........#",
            "#....|..........",
            "#....|..........",
            "#....|..........",
            "#.S..|.L..o.....",
            "##########H#####",
        }, Depth: 2, WaterLow: 14, WaterHigh: 14),
        new("SLUICE HOUSE", 1, 0, Rgb(0x3c5660), Rgb(0x7aa0ac), Rgb(0x1c2a30), Rgb(0x10181c), new[]
        {
            "################",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#......g.......#",
            "...............#",
            "................",
            "................",
            "...l..L....c....",
            "####H###########",
        }, Depth: 2, WaterLow: 14, WaterHigh: 14),
        new("FLOODED STOPE", 2, 0, Rgb(0x2e4a62), Rgb(0x6a8eb0), Rgb(0x142232), Rgb(0x0c141e), new[]
        {
            "################",
            "#..........R....",
            "#..........R....",
            "#..........R..L.",
            "#...........####",
            "#..............#",
            "#..............#",
            "#......g.......#",
            "#..............#",
            "#..............#",
            "...............#",
            "...............#",
            ".......f.......#",
            "################",
        }, Depth: 2, WaterLow: 12, WaterHigh: 4),
        new("GROTTO", 3, 0, Rgb(0x3a5a58), Rgb(0x76a8a2), Rgb(0x1a2c2a), Rgb(0x0e1a18), new[]
        {
            "################",
            "...............#",
            "...............#",
            "..............L#",
            "#############H##",
            "#............H.#",
            "#............H.#",
            "#...g...e....H.#",
            "#...###......H.#",
            "#............H.#",
            "#............H.#",
            "#............H.#",
            "#..o....c....H.#",
            "#############H##",
        }, Depth: 2, WaterLow: 14, WaterHigh: 14),
        new("DRIP HALL", 0, 1, Rgb(0x3a4c66), Rgb(0x7488aa), Rgb(0x1a2232), Rgb(0x10141e), new[]
        {
            "##########H#####",
            "#.........H....#",
            "#.r.......H....#",
            "####......H....#",
            "#.........H....#",
            "#.........H....#",
            "#.........H....#",
            "#.........H....#",
            "#.........H....#",
            "#.........H....#",
            "#.........H....#",
            "#.........H....#",
            "#.k..L..c.H..o.#",
            "################",
        }, Depth: 2, WaterLow: 14, WaterHigh: 5),
        new("EEL POOL", 1, 1, Rgb(0x2c5260), Rgb(0x62a0b4), Rgb(0x14262e), Rgb(0x0a161c), new[]
        {
            "####H###########",
            "#...H..........#",
            "#...H..........#",
            "#...H..........#",
            "#...H..........#",
            "#...H..........#",
            "#...H..........#",
            "#.L.H..g...g.o.#",
            "####H.......####",
            "#...H..........#",
            "#...H..........#",
            "#...H.f....f...#",
            "#...H..........#",
            "################",
        }, Depth: 2, WaterLow: 9, WaterHigh: 4),
        new("WEIR", 2, 1, Rgb(0x44506a), Rgb(0x8290b0), Rgb(0x202634), Rgb(0x12161e), new[]
        {
            "################",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#......e.......#",
            "#..............#",
            "#.%.............",
            "#.%.............",
            "#g%..L...c......",
            "###H############",
        }, Depth: 2, WaterLow: 14, WaterHigh: 4),
        new("CISTERN", 3, 1, Rgb(0x2a4c5c), Rgb(0x5e92a8), Rgb(0x12242c), Rgb(0x0a141a), new[]
        {
            "#############H##",
            "#............H.#",
            "#.....l......H.#",
            "#............H.#",
            "#............H.#",
            "#............H.#",
            "#............H.#",
            "#............H.#",
            "#............H.#",
            "#............H.#",
            ".............H.#",
            ".............H.#",
            "...L.....c.o.H.#",
            "################",
        }, Depth: 2, WaterLow: 14, WaterHigh: 3),
        new("LOWER LIFT", 0, 2, Rgb(0x3e4a5e), Rgb(0x7c8aa6), Rgb(0x1c222e), Rgb(0x10141c), new[]
        {
            "################",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#.....g........#",
            "#..............#",
            "#.......e..B....",
            "#..........B....",
            "#.v.L......B....",
            "#####^^#########",
        }, Depth: 2, WaterLow: 14, WaterHigh: 14),
        new("SILT BEDS", 1, 2, Rgb(0x544c3e), Rgb(0x9a8c70), Rgb(0x28241c), Rgb(0x181410), new[]
        {
            "################",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#.......e......#",
            "#..............#",
            "#.......o......#",
            "................",
            "................",
            "..L.c...........",
            "####~~~##^^#~~##",
        }, Depth: 2, WaterLow: 14, WaterHigh: 14),
        new("UNDERCROFT", 2, 2, Rgb(0x384a58), Rgb(0x7088a0), Rgb(0x1a222a), Rgb(0x0e1418), new[]
        {
            "###H############",
            "#..H...........#",
            "#..H...........#",
            "#..H...........#",
            "#..H...|.......#",
            "#..H...|.......#",
            "#..H...|.b.....#",
            "#..H...|###....#",
            "#..H...|.......#",
            "#..H...|.......#",
            "...H...|........",
            "...H...|........",
            "...H.L.|..c...o.",
            "################",
        }, Depth: 2, WaterLow: 14, WaterHigh: 1),
        new("SPILLWAY", 3, 2, Rgb(0x30546a), Rgb(0x6898b4), Rgb(0x162834), Rgb(0x0c161e), new[]
        {
            "################",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#........g.....#",
            "#.|.....###....#",
            "#.|..g.........#",
            "#.|.###........#",
            "#.|............#",
            "..|........%...#",
            "..|........%...#",
            "..|L...f...%.g.#",
            "################",
        }, Depth: 2, WaterLow: 12, WaterHigh: 2),
    };

    /// <summary>The depths, top down. The lift at the foot of the last one ends the game until the next is dug.</summary>
    public static readonly DepthDef[] Depths = { new(1, "OLD WORKS"), new(2, "GALLERIES") };

    public static DepthDef Depth(int number) => Depths[number - 1];
    public static IEnumerable<RoomDef> RoomsOf(int depth) => Rooms.Where(r => r.Depth == depth);

    /// <summary>The size of a depth in rooms, for the map.</summary>
    public static int GridCols(int depth) => RoomsOf(depth).Max(r => r.Col) + 1;
    public static int GridRows(int depth) => RoomsOf(depth).Max(r => r.Row) + 1;

    /// <summary>The room each depth starts in: the one with S, where the lift sets you down.</summary>
    public static RoomDef StartOf(int depth) => RoomsOf(depth).First(r => r.Map.Any(l => l.Contains('S')));
    public static RoomDef Start => StartOf(1);

    public static RoomDef? At(int depth, int col, int row) => Rooms.FirstOrDefault(r => r.Depth == depth && r.Col == col && r.Row == row);

    public static int TotalGems => Rooms.Sum(r => r.Map.Sum(line => line.Count(c => c == 'g')));
    public static int GemsOf(int depth) => RoomsOf(depth).Sum(r => r.Map.Sum(line => line.Count(c => c == 'g')));

    /// <summary>Where S is in a depth's starting room, as the caver's top-left corner.</summary>
    public static (float X, float Y) StartSpot(int depth = 1)
    {
        var start = StartOf(depth);
        for (var ty = 0; ty < Rows; ty++)
        {
            var tx = start.Map[ty].IndexOf('S');
            if (tx >= 0) return (tx * Tile + 0.5f, (ty + 1) * Tile - Caver.Tall);
        }
        throw new InvalidOperationException("The start room has no start.");
    }
}
