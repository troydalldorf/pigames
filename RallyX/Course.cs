using System.Drawing;

namespace RallyX;

internal sealed class Course
{
    // Each road tile is one car wide. Rocks are hazards for the player and
    // impassable for rivals. Every flag has a route around them.
    private static readonly string[] Plan =
    {
        "#################",
        "#f.....e...f...e#",
        "#.###.###.###.#.#",
        "#...#...#...#.#f#",
        "#.#.#.#.#.#.#.#.#",
        "#.#.f.#...#...#.#",
        "#.###.#####.###.#",
        "#...#...s...#...#",
        "###.#.##.##.#.#.#",
        "#f....o....f..#.#",
        "#.###.###.###.#.#",
        "#...#...#...#..e#",
        "#.#.#.#.###.###.#",
        "#f#...#...o....f#",
        "#.#####.###.###.#",
        "#e..f...p.......#",
        "#################"
    };

    public const int Size = 17;
    public const int Tile = 8;
    private readonly char[,] terrain = new char[Size, Size];
    public HashSet<Point> Flags { get; } = new();
    public List<Point> RivalStarts { get; } = new();
    public Point Special { get; }
    public Point Start { get; }
    public int StartHeading { get; }

    public Course(int round)
    {
        var rotation = (round - 1) % 4;
        StartHeading = (1 + rotation) % 4;
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var cell = new Point(x, y);
            for (var turn = 0; turn < rotation; turn++)
                cell = new Point(Size - 1 - cell.Y, cell.X);
            var mark = Plan[y][x];
            terrain[cell.X, cell.Y] = mark;
            if (mark is 'f' or 's') Flags.Add(cell);
            if (mark == 's') Special = cell;
            if (mark == 'p') Start = cell;
            if (mark == 'e') RivalStarts.Add(cell);
        }
    }

    public char At(Point cell) => terrain[cell.X, cell.Y];
    public bool SafeRoad(Point cell) => At(cell) is not ('#' or 'o');
}
