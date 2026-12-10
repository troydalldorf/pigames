using System.Drawing;

namespace ConnectFour;

internal static class Computer
{
    private static readonly int[] ColumnOrder = { 3, 2, 4, 1, 5, 0, 6 };
    private static readonly int[] WindowScore = { 0, 1, 7, 45 };
    private const int Win = 10000;

    public static int ChooseColumn(Board board)
    {
        int choice = -1, best = int.MinValue, ties = 0;
        foreach (int column in ColumnOrder)
        {
            if (board.LandingRow(column) < 0) continue;
            int score = ScoreDrop(board, column, Disc.Blue, 4, -Win * 2, Win * 2);
            if (score > best)
            {
                best = score;
                choice = column;
                ties = 1;
            }
            else if (score == best && Random.Shared.Next(++ties) == 0)
                choice = column;
        }
        return choice;
    }

    // Negamax: a reply worth points to the opponent costs us the same points.
    private static int ScoreDrop(Board board, int column, Disc disc, int depth, int alpha, int beta)
    {
        var move = board.Drop(column, disc);
        int score;
        if (board.CompletesFour(move, disc)) score = Win + depth;
        else if (board.Moves == Board.Rows * Board.Columns) score = 0;
        else if (depth == 1) score = Evaluate(board, disc);
        else
        {
            score = int.MaxValue;
            foreach (int reply in ColumnOrder)
            {
                if (board.LandingRow(reply) < 0) continue;
                score = Math.Min(score, -ScoreDrop(board, reply, Board.Rival(disc), depth - 1, -beta, -alpha));
                beta = Math.Min(beta, score);
                if (beta <= alpha) break;
            }
        }
        board.Undo(column);
        return score;
    }

    private static int Evaluate(Board board, Disc disc)
    {
        int score = 0;
        foreach (var window in Board.Windows)
        {
            int ours = 0, theirs = 0;
            foreach (Point cell in window)
            {
                var piece = board[cell];
                if (piece == disc) ours++;
                else if (piece != Disc.Empty) theirs++;
            }
            if (theirs == 0) score += WindowScore[ours];
            if (ours == 0) score -= WindowScore[theirs];
        }
        return score;
    }
}
