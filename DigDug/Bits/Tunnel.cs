using System.Drawing;

namespace DigDug.Bits;

// Eight-pixel cells keep corners lined up on the small panel. The pixel mask
// also tracks partially excavated cells for the hose, fire and rock supports.
internal sealed class Tunnel
{
    public const int Columns = 8, Rows = 7, Tile = 8, Top = 8;
    public static readonly Size[] Directions = { new(1, 0), new(0, 1), new(-1, 0), new(0, -1) };
    private readonly bool[,] air = new bool[64, 64];
    private readonly bool[] passages = new bool[Columns * Rows];

    public static Point Center(int cell) => new(cell % Columns * Tile + 3, Top + cell / Columns * Tile + 3);
    public static int Cell(Point p) => (p.Y - Top) / Tile * Columns + p.X / Tile;
    public static bool IsCenter(Point p) => p == Center(Cell(p));
    public bool IsAir(Point p) => p.X >= 0 && p.X < 64 && p.Y >= Top && p.Y < 64 && air[p.X, p.Y];
    public bool IsPassage(int cell) => passages[cell];

    public void Carve(Point p)
    {
        for (int y = p.Y - 3; y <= p.Y + 4; y++)
            for (int x = p.X - 3; x <= p.X + 4; x++)
                air[x, y] = true;
        if (IsCenter(p)) passages[Cell(p)] = true;
    }

    public static int Neighbor(int cell, Size direction)
    {
        int x = cell % Columns + direction.Width, y = cell / Columns + direction.Height;
        return x >= 0 && x < Columns && y >= 0 && y < Rows ? y * Columns + x : -1;
    }

    // Return the first cell on a shortest route. A ghost can cross soil,
    // but still goes around boulders. The whole frontier fits on the stack.
    public int NextStep(int start, int goal, bool ghost, IReadOnlyList<Rock> rocks)
    {
        if (start == goal) return start;
        Span<int> queue = stackalloc int[Columns * Rows];
        Span<int> first = stackalloc int[Columns * Rows];
        first.Fill(-1);
        first[start] = queue[0] = start;
        int count = 1;
        for (int head = 0; head < count; head++)
        {
            foreach (var dir in Directions)
            {
                int next = Neighbor(queue[head], dir);
                if (next < 0 || first[next] >= 0 || (!ghost && !IsPassage(next))) continue;
                if (Rock.Blocks(rocks, Center(next))) continue;
                first[next] = queue[head] == start ? next : first[queue[head]];
                if (next == goal) return first[next];
                queue[count++] = next;
            }
        }
        return -1;
    }
}

internal sealed class Rock
{
    public Point Position;
    public int Wobble, Crushed;
    public bool Falling;
    public Rock(Point position) => Position = position;
    public bool Covers(Point p) => p.X >= Position.X - 3 && p.X <= Position.X + 4 &&
                                   p.Y >= Position.Y - 3 && p.Y <= Position.Y + 4;

    public static bool Blocks(IReadOnlyList<Rock> rocks, Point p)
    {
        for (int i = 0; i < rocks.Count; i++)
            if (rocks[i].Covers(p)) return true;
        return false;
    }
}
