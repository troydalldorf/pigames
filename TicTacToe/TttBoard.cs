namespace TicTacToe;

public enum TttRules
{
    /// <summary>Three in a row on a 3x3 board.</summary>
    Classic,
    /// <summary>Each player keeps only three marks: placing a fourth wipes out their oldest. No draws by filling up.</summary>
    Fade,
    /// <summary>Nine small boards in a 3x3. Where you play in a small board sends your rival to that board.</summary>
    Ultimate,
}

/// <summary>What one move did.</summary>
/// <param name="Vanished">Fade: the cell whose old mark was wiped out, or -1.</param>
/// <param name="SmallWon">Ultimate: the small board this move won, or -1.</param>
/// <param name="SmallFilled">Ultimate: the small board this move filled with no winner, or -1.</param>
public readonly record struct TttMove(int Cell, int Player, int Vanished, int SmallWon, int SmallFilled);

/// <summary>
/// The rules of all three games. Cells are numbered across then down: 0-8 on a 3x3 board, 0-80
/// on Ultimate's 9x9. Ultimate's small boards and the slots inside them are numbered the same way.
/// </summary>
public sealed class TttBoard
{
    public static readonly int[][] Lines =
    {
        new[] { 0, 1, 2 }, new[] { 3, 4, 5 }, new[] { 6, 7, 8 },
        new[] { 0, 3, 6 }, new[] { 1, 4, 7 }, new[] { 2, 5, 8 },
        new[] { 0, 4, 8 }, new[] { 2, 4, 6 },
    };

    /// <summary>Fade: marks each player keeps.</summary>
    public const int FadeKeep = 3;
    /// <summary>Fade: a game this long is called a draw (two careful players could go round for ever).</summary>
    public const int FadeMoveLimit = 60;

    /// <summary>Small-board state meaning "full, nobody won it".</summary>
    public const int Filled = 3;

    private readonly int[] cells;
    private readonly int[] small = new int[9];
    private readonly List<int>[] history = { new(), new(), new() };

    public TttBoard(TttRules rules, int firstPlayer = 1)
    {
        Rules = rules;
        Size = rules == TttRules.Ultimate ? 9 : 3;
        cells = new int[Size * Size];
        Turn = firstPlayer;
    }

    private TttBoard(TttBoard other)
    {
        Rules = other.Rules;
        Size = other.Size;
        cells = (int[])other.cells.Clone();
        small = (int[])other.small.Clone();
        for (var p = 1; p <= 2; p++) history[p] = new List<int>(other.history[p]);
        Turn = other.Turn;
        Forced = other.Forced;
        Winner = other.Winner;
        IsOver = other.IsOver;
        WinLine = other.WinLine;
        MoveCount = other.MoveCount;
        LastCell = other.LastCell;
    }

    public TttRules Rules { get; }
    /// <summary>Cells across: 3, or 9 for Ultimate.</summary>
    public int Size { get; }
    public int CellCount => cells.Length;
    public int Turn { get; private set; }
    /// <summary>Ultimate: the small board the player to move must play in, or -1 for any open board.</summary>
    public int Forced { get; private set; } = -1;
    /// <summary>1 or 2 once someone has won; 0 while playing and for a draw.</summary>
    public int Winner { get; private set; }
    public bool IsOver { get; private set; }
    /// <summary>The winning three: cells, or for Ultimate small boards. Null if the game wasn't won by a line.</summary>
    public int[]? WinLine { get; private set; }
    public int MoveCount { get; private set; }
    public int LastCell { get; private set; } = -1;

    public int this[int cell] => cells[cell];
    public int this[int x, int y] => cells[y * Size + x];

    /// <summary>Ultimate: 0 while open, 1 or 2 once won, <see cref="Filled"/> if full with no winner.</summary>
    public int SmallOwner(int board) => small[board];

    public int SmallBoardsWon(int player) => small.Count(s => s == player);

    public static int Rival(int player) => 3 - player;

    // Ultimate numbering.
    public static int BoardOf(int cell) => cell / 9 / 3 * 3 + cell % 9 / 3;
    public static int SlotOf(int cell) => cell / 9 % 3 * 3 + cell % 9 % 3;
    public static int CellAt(int board, int slot) => (board / 3 * 3 + slot / 3) * 9 + board % 3 * 3 + slot % 3;

    /// <summary>Fade: the player's oldest mark, which goes when they next place one; -1 if none will.</summary>
    public int Oldest(int player) =>
        Rules == TttRules.Fade && history[player].Count >= FadeKeep ? history[player][0] : -1;

    public IReadOnlyList<int> History(int player) => history[player];

    public bool IsLegal(int cell)
    {
        if (IsOver || cell < 0 || cell >= cells.Length || cells[cell] != 0) return false;
        if (Rules != TttRules.Ultimate) return true;
        var board = BoardOf(cell);
        return small[board] == 0 && (Forced < 0 || Forced == board);
    }

    public List<int> LegalMoves()
    {
        var moves = new List<int>();
        if (IsOver) return moves;
        if (Rules == TttRules.Ultimate && Forced >= 0)
        {
            for (var slot = 0; slot < 9; slot++)
                if (cells[CellAt(Forced, slot)] == 0) moves.Add(CellAt(Forced, slot));
            return moves;
        }
        for (var i = 0; i < cells.Length; i++)
            if (IsLegal(i)) moves.Add(i);
        return moves;
    }

    public TttBoard Copy() => new(this);

    /// <summary>Plays for the player to move. Throws if the move isn't legal.</summary>
    public TttMove Play(int cell)
    {
        if (!IsLegal(cell)) throw new InvalidOperationException($"Cell {cell} is not a legal move.");
        var player = Turn;
        cells[cell] = player;
        MoveCount++;
        LastCell = cell;
        int vanished = -1, smallWon = -1, smallFilled = -1;

        if (Rules == TttRules.Ultimate)
        {
            var board = BoardOf(cell);
            if (SmallLine(board, player))
            {
                small[board] = player;
                smallWon = board;
            }
            else if (Enumerable.Range(0, 9).All(s => cells[CellAt(board, s)] != 0))
            {
                small[board] = Filled;
                smallFilled = board;
            }

            WinLine = FindLine(small, player);
            if (WinLine != null) Finish(player);
            else if (small.All(s => s != 0))
            {
                // Every board decided with no line: the most boards wins.
                var diff = SmallBoardsWon(1) - SmallBoardsWon(2);
                Finish(diff > 0 ? 1 : diff < 0 ? 2 : 0);
            }
            var next = SlotOf(cell);
            Forced = small[next] == 0 ? next : -1;
        }
        else
        {
            if (Rules == TttRules.Fade)
            {
                history[player].Add(cell);
                if (history[player].Count > FadeKeep)
                {
                    vanished = history[player][0];
                    history[player].RemoveAt(0);
                    cells[vanished] = 0;
                }
            }
            WinLine = FindLine(cells, player);
            if (WinLine != null) Finish(player);
            else if (Rules == TttRules.Classic && cells.All(c => c != 0)) Finish(0);
            else if (Rules == TttRules.Fade && MoveCount >= FadeMoveLimit) Finish(0);
        }

        Turn = Rival(player);
        return new TttMove(cell, player, vanished, smallWon, smallFilled);
    }

    private void Finish(int winner)
    {
        Winner = winner;
        IsOver = true;
    }

    private bool SmallLine(int board, int player) =>
        Lines.Any(l => l.All(s => cells[CellAt(board, s)] == player));

    private static int[]? FindLine(int[] grid, int player) =>
        Lines.FirstOrDefault(l => l.All(i => grid[i] == player));

    /// <summary>
    /// Classic and Fade: the cells where <paramref name="player"/> would win at once if it were their
    /// move. With the other player's turn, these are the threats they must block.
    /// </summary>
    public List<int> WinningCells(int player)
    {
        var result = new List<int>();
        if (IsOver || Rules == TttRules.Ultimate) return result;
        var asPlayer = Copy();
        asPlayer.Turn = player;
        foreach (var cell in asPlayer.LegalMoves())
        {
            var trial = asPlayer.Copy();
            trial.Play(cell);
            if (trial.Winner == player) result.Add(cell);
        }
        return result;
    }
}
