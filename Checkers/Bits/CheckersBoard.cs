using System.Drawing;

namespace Checkers.Bits;

internal readonly record struct Move(Point From, Point To)
{
    public bool IsJump => Math.Abs(To.X - From.X) == 2;
    public Point Middle => new((From.X + To.X) / 2, (From.Y + To.Y) / 2);
}

// Each position owns its squares and legal moves. Search and both controllers use the same list.
internal sealed class CheckersBoard
{
    public const int Size = 8;
    private readonly CheckerPiece[,] squares;
    public CheckerPiece this[Point p] => squares[p.X, p.Y];
    public int Turn { get; }
    public Point? MustContinue { get; }
    public IReadOnlyList<Move> Moves { get; }
    public int QuietTurns { get; }

    public CheckersBoard() : this(Opening(), 1) { }

    internal CheckersBoard(CheckerPiece[,] squares, int turn, Point? jumpedTo = null, int quietTurns = 0)
    {
        this.squares = squares;
        QuietTurns = quietTurns;
        if (jumpedTo is Point landing)
        {
            var jumps = new List<Move>();
            AddMoves(landing, jumps, steps: null);
            if (jumps.Count > 0)
            {
                Turn = turn;
                MustContinue = landing;
                Moves = jumps;
                return;
            }
            turn = 3 - turn;
        }

        Turn = turn;
        var captures = new List<Move>();
        var steps = new List<Move>();
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
            if (squares[x, y].Player == turn)
                AddMoves(new Point(x, y), captures, steps);
        Moves = captures.Count > 0 ? captures : steps;
    }

    private static CheckerPiece[,] Opening()
    {
        var pieces = new CheckerPiece[Size, Size];
        for (var y = 0; y < Size; y++)
        for (var x = 1 - y % 2; x < Size; x += 2)
        {
            if (y < 3) pieces[x, y] = new(2);
            if (y > 4) pieces[x, y] = new(1);
        }
        return pieces;
    }

    private void AddMoves(Point from, List<Move> jumps, List<Move>? steps)
    {
        var piece = this[from];
        for (var dy = -1; dy <= 1; dy += 2)
        {
            if (!piece.IsKing && dy != (piece.Player == 1 ? -1 : 1)) continue;
            for (var dx = -1; dx <= 1; dx += 2)
            {
                var next = new Point(from.X + dx, from.Y + dy);
                if (!OnBoard(next)) continue;
                if (this[next].Player == 0)
                    steps?.Add(new(from, next));
                else if (this[next].Player != piece.Player)
                {
                    var landing = new Point(next.X + dx, next.Y + dy);
                    if (OnBoard(landing) && this[landing].Player == 0)
                        jumps.Add(new(from, landing));
                }
            }
        }
    }

    private static bool OnBoard(Point p) => p.X >= 0 && p.X < Size && p.Y >= 0 && p.Y < Size;

    // The caller chooses a move from Moves. In American checkers, crowning ends a jump sequence.
    public CheckersBoard After(Move move)
    {
        var next = (CheckerPiece[,])squares.Clone();
        var piece = this[move.From];
        var crowned = !piece.IsKing && move.To.Y == (Turn == 1 ? 0 : Size - 1);
        next[move.From.X, move.From.Y] = default;
        next[move.To.X, move.To.Y] = crowned ? new(Turn, true) : piece;
        if (move.IsJump) next[move.Middle.X, move.Middle.Y] = default;
        if (move.IsJump && !crowned) return new(next, Turn, move.To);
        return new(next, 3 - Turn, quietTurns: piece.IsKing && !move.IsJump ? QuietTurns + 1 : 0);
    }

    public string RepetitionKey()
    {
        var cells = new char[33];
        var i = 0;
        for (var y = 0; y < Size; y++)
        for (var x = 1 - y % 2; x < Size; x += 2)
        {
            var piece = squares[x, y];
            cells[i++] = (char)(piece.Player + (piece.IsKing ? 2 : 0));
        }
        cells[i] = (char)Turn;
        return new string(cells);
    }
}
