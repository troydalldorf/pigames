namespace Othello;

/// <summary>
/// The rules, with no drawing: an 8x8 board of discs for players 1 and 2. A move must outflank
/// at least one line of the rival's discs, which then flip. A player with no move passes; when
/// neither can move, the game is over and the most discs wins. Player 1 moves first.
/// </summary>
public sealed class OthelloBoard
{
    public const int Size = 8;

    private static readonly (int X, int Y)[] Directions =
        { (-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1) };

    private readonly int[,] cells = new int[Size, Size];

    public OthelloBoard()
    {
        cells[3, 3] = 2;
        cells[4, 4] = 2;
        cells[4, 3] = 1;
        cells[3, 4] = 1;
    }

    private OthelloBoard(OthelloBoard other)
    {
        Array.Copy(other.cells, cells, cells.Length);
    }

    public OthelloBoard Copy() => new(this);

    /// <summary>0 empty, 1 or 2 a player's disc. Indexed [x, y].</summary>
    public int this[int x, int y] => cells[x, y];

    /// <summary>Puts a disc down without any rules; for tests and setting up positions.</summary>
    public void Set(int x, int y, int player) => cells[x, y] = player;

    public static int Rival(int player) => 3 - player;

    public static bool IsCorner(int x, int y) => (x == 0 || x == Size - 1) && (y == 0 || y == Size - 1);

    public int Count(int player)
    {
        var n = 0;
        foreach (var c in cells) if (c == player) n++;
        return n;
    }

    public int Empty => Count(0);

    /// <summary>
    /// The discs <paramref name="player"/> would flip by playing at (x, y), each with its distance
    /// from (x, y), or an empty list if the move isn't legal.
    /// </summary>
    public List<(int X, int Y, int Distance)> FlipsFor(int x, int y, int player)
    {
        var flips = new List<(int, int, int)>();
        if (cells[x, y] != 0) return flips;
        var rival = Rival(player);
        foreach (var (dx, dy) in Directions)
        {
            var cx = x + dx;
            var cy = y + dy;
            var run = 0;
            while (cx is >= 0 and < Size && cy is >= 0 and < Size && cells[cx, cy] == rival)
            {
                cx += dx;
                cy += dy;
                run++;
            }
            if (run == 0 || cx is < 0 or >= Size || cy is < 0 or >= Size || cells[cx, cy] != player) continue;
            for (var i = 1; i <= run; i++) flips.Add((x + dx * i, y + dy * i, i));
        }
        return flips;
    }

    public bool IsLegal(int x, int y, int player) => cells[x, y] == 0 && FlipsFor(x, y, player).Count > 0;

    public List<(int X, int Y)> LegalMoves(int player)
    {
        var moves = new List<(int, int)>();
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                if (IsLegal(x, y, player)) moves.Add((x, y));
        return moves;
    }

    public bool HasMove(int player)
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                if (IsLegal(x, y, player)) return true;
        return false;
    }

    public bool IsOver => !HasMove(1) && !HasMove(2);

    /// <summary>Plays a legal move and returns the flipped discs; returns an empty list (and changes nothing) if it isn't legal.</summary>
    public List<(int X, int Y, int Distance)> Play(int x, int y, int player)
    {
        var flips = FlipsFor(x, y, player);
        if (flips.Count == 0) return flips;
        cells[x, y] = player;
        foreach (var (fx, fy, _) in flips) cells[fx, fy] = player;
        return flips;
    }
}
