using System.Drawing;
using Checkers.Bits;

namespace Checkers;

internal static class CheckersAi
{
    // Depth counts complete turns, including every forced continuation.
    public static Move Choose(CheckersBoard board)
    {
        if (board.Moves.Count == 1) return board.Moves[0];
        var best = int.MinValue;
        var choices = new List<Move>();
        foreach (var move in board.Moves)
        {
            var score = SearchChild(board, move, 4, -10000, 10000);
            if (score < best) continue;
            if (score > best) choices.Clear();
            choices.Add(move);
            best = score;
        }
        return choices[Random.Shared.Next(choices.Count)];
    }

    private static int SearchChild(CheckersBoard board, Move move, int depth, int alpha, int beta)
    {
        var next = board.After(move);
        return next.Turn == board.Turn
            ? Search(next, depth, alpha, beta)
            : -Search(next, depth - 1, -beta, -alpha);
    }

    private static int Search(CheckersBoard board, int depth, int alpha, int beta)
    {
        if (board.Moves.Count == 0) return -9000 - depth;
        if (board.QuietTurns >= 80) return 0;
        if (depth == 0) return Evaluate(board);
        foreach (var move in board.Moves)
        {
            alpha = Math.Max(alpha, SearchChild(board, move, depth, alpha, beta));
            if (alpha >= beta) break;
        }
        return alpha;
    }

    private static int Evaluate(CheckersBoard board)
    {
        var score = 0;
        for (var y = 0; y < CheckersBoard.Size; y++)
        for (var x = 1 - y % 2; x < CheckersBoard.Size; x += 2)
        {
            var piece = board[new Point(x, y)];
            if (piece.Player == 0) continue;
            var advance = piece.Player == 1 ? 7 - y : y;
            var value = piece.IsKing ? 175 : 100 + advance * 4;
            if (x is >= 2 and <= 5 && y is >= 2 and <= 5) value += 6;
            score += piece.Player == board.Turn ? value : -value;
        }
        return score;
    }
}
