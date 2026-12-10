using System.Drawing;

namespace Lanternfall.Bits;

/// <summary>One room of the mine as built: its name, stone colours and 16x14 tile map.</summary>
/// <remarks>
/// Tiles: # rock, H ladder, | rope, &gt; &lt; conveyor belts, ~ crumbling floor, ^ spikes, R B doors (need the
/// red or blue key), L brazier. Things placed in a room: S start, c beetle, e ember, o oil can, g gem,
/// r b keys, * the Heartstone. Rooms meet edge to edge: an opening on one side lines up with the
/// neighbour's, and a ladder through a floor carries on down from the top of the room below.
/// </remarks>
public record RoomDef(string Name, int Col, int Row, Color Stone, Color High, Color Dark, Color Back, string[] Map)
{
    public string Key => $"{Col},{Row}";
}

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
        new("HEART VAULT", 2, 0, Rgb(0x7a3b4a), Rgb(0xc27286), Rgb(0x3a1922), Rgb(0x24101a), new[]
        {
            "################",
            "#.......B......#",
            "#.*.....B......#",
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
            "####~~~###^^^###",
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
            "........|....H.#",
            "........|....H.#",
            ".g.L.c..|....H.#",
            "################",
        }),
    };

    public static RoomDef Start => Rooms[0];

    public static RoomDef? At(int col, int row) => Rooms.FirstOrDefault(r => r.Col == col && r.Row == row);

    public static int TotalGems => Rooms.Sum(r => r.Map.Sum(line => line.Count(c => c == 'g')));

    /// <summary>Where S is in the starting room, as the caver's top-left corner.</summary>
    public static (float X, float Y) StartSpot()
    {
        for (var ty = 0; ty < Rows; ty++)
        {
            var tx = Start.Map[ty].IndexOf('S');
            if (tx >= 0) return (tx * Tile + 0.5f, (ty + 1) * Tile - Caver.Tall);
        }
        throw new InvalidOperationException("The first room has no start.");
    }
}
