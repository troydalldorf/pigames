using System.Drawing;

namespace ConnectFour;

internal enum Disc { Empty, Red, Blue }

internal sealed class Board
{
    public const int Columns = 7, Rows = 6;
    private readonly Disc[,] cells = new Disc[Columns, Rows];
    private readonly int[] heights = new int[Columns];

    // The same four-cell windows drive win detection, threat calls and the computer's evaluation.
    internal static readonly Point[][] Windows = BuildWindows().ToArray();
    private static readonly Point[][][] ThroughCell = Enumerable.Range(0, Columns * Rows)
        .Select(i => Windows.Where(w => w.Contains(new Point(i % Columns, i / Columns))).ToArray()).ToArray();

    public Disc this[Point p] => cells[p.X, p.Y];
    public int LandingRow(int column) => Rows - 1 - heights[column];
    public int Moves { get; private set; }
    public static Disc Rival(Disc disc) => disc == Disc.Red ? Disc.Blue : Disc.Red;

    public Point Drop(int column, Disc disc)
    {
        var p = new Point(column, LandingRow(column));
        cells[p.X, p.Y] = disc;
        heights[column]++;
        Moves++;
        return p;
    }

    public void Undo(int column)
    {
        heights[column]--;
        cells[column, LandingRow(column)] = Disc.Empty;
        Moves--;
    }

    // Treat p as the proposed disc, so a preview never needs to mutate the board.
    public bool CompletesFour(Point p, Disc disc, List<Point[]>? winningLines = null)
    {
        var found = false;
        foreach (var window in ThroughCell[p.Y * Columns + p.X])
        {
            bool complete = true;
            foreach (var cell in window)
            {
                if (cell == p || this[cell] == disc) continue;
                complete = false;
                break;
            }
            if (!complete) continue;
            if (winningLines == null) return true;
            winningLines.Add(window);
            found = true;
        }
        return found;
    }

    public int WinningDrops(Disc disc)
    {
        int count = 0;
        for (int x = 0; x < Columns; x++)
        {
            int y = LandingRow(x);
            if (y >= 0 && CompletesFour(new Point(x, y), disc)) count++;
        }
        return count;
    }

    private static IEnumerable<Point[]> BuildWindows()
    {
        foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (1, 1), (1, -1) })
        for (int x = 0; x < Columns; x++)
        for (int y = 0; y < Rows; y++)
        {
            int endX = x + 3 * dx, endY = y + 3 * dy;
            if (endX < 0 || endX >= Columns || endY < 0 || endY >= Rows) continue;
            yield return Enumerable.Range(0, 4).Select(i => new Point(x + i * dx, y + i * dy)).ToArray();
        }
    }
}
