namespace Othello;

/// <summary>
/// A computer opponent: looks a few moves ahead (minimax with alpha-beta pruning) and judges
/// positions by square value (corners good, the squares next to them bad), mobility and, near
/// the end, the disc count. A little randomness among near-equal moves keeps games varied.
/// </summary>
public sealed class OthelloAi
{
    // How much holding each square is worth, mid-game.
    private static readonly int[,] Weights =
    {
        { 100, -20, 10,  5,  5, 10, -20, 100 },
        { -20, -50, -2, -2, -2, -2, -50, -20 },
        {  10,  -2,  1,  1,  1,  1,  -2,  10 },
        {   5,  -2,  1,  0,  0,  1,  -2,   5 },
        {   5,  -2,  1,  0,  0,  1,  -2,   5 },
        {  10,  -2,  1,  1,  1,  1,  -2,  10 },
        { -20, -50, -2, -2, -2, -2, -50, -20 },
        { 100, -20, 10,  5,  5, 10, -20, 100 },
    };

    private readonly Random random;
    private readonly int depth;

    /// <param name="depth">Moves to look ahead; 4 is a solid club player, 2 an easy one.</param>
    public OthelloAi(int depth = 4, Random? random = null)
    {
        this.depth = depth;
        this.random = random ?? new Random();
    }

    /// <summary>The move to play, or null if <paramref name="player"/> has none.</summary>
    public (int X, int Y)? Choose(OthelloBoard board, int player)
    {
        var moves = board.LegalMoves(player);
        if (moves.Count == 0) return null;
        var searchDepth = board.Empty <= 8 ? 8 : depth; // Play the last few moves perfectly.

        var scored = new List<(int X, int Y, int Score)>();
        foreach (var (x, y) in moves)
        {
            var next = board.Copy();
            next.Play(x, y, player);
            scored.Add((x, y, -Search(next, OthelloBoard.Rival(player), searchDepth - 1, -int.MaxValue, int.MaxValue)));
        }
        var best = scored.Max(m => m.Score);
        var close = scored.Where(m => m.Score >= best - 3).ToList();
        var pick = close[random.Next(close.Count)];
        return (pick.X, pick.Y);
    }

    // Negamax: the score from the point of view of the player about to move.
    private int Search(OthelloBoard board, int player, int remaining, int alpha, int beta)
    {
        var rival = OthelloBoard.Rival(player);
        var moves = board.LegalMoves(player);
        if (moves.Count == 0)
        {
            if (!board.HasMove(rival)) return Final(board, player);
            return -Search(board, rival, remaining, -beta, -alpha); // Pass.
        }
        if (remaining <= 0) return Evaluate(board, player, moves.Count);

        // Corners first: better moves early means more pruning.
        moves.Sort((a, b) => Weights[b.Y, b.X].CompareTo(Weights[a.Y, a.X]));
        foreach (var (x, y) in moves)
        {
            var next = board.Copy();
            next.Play(x, y, player);
            var score = -Search(next, rival, remaining - 1, -beta, -alpha);
            if (score > alpha) alpha = score;
            if (alpha >= beta) break;
        }
        return alpha;
    }

    private static int Final(OthelloBoard board, int player)
    {
        var diff = board.Count(player) - board.Count(OthelloBoard.Rival(player));
        return diff * 1000;
    }

    private static int Evaluate(OthelloBoard board, int player, int myMoves)
    {
        var rival = OthelloBoard.Rival(player);
        var position = 0;
        for (var y = 0; y < OthelloBoard.Size; y++)
        for (var x = 0; x < OthelloBoard.Size; x++)
        {
            var c = board[x, y];
            if (c == 0) continue;
            var w = Weights[y, x];
            // Once a corner is taken, the squares next to it stop being dangerous.
            if (w < 0 && CornerNextTo(x, y) is var (cx, cy) && board[cx, cy] != 0) w = 2;
            position += c == player ? w : -w;
        }
        var theirMoves = board.LegalMoves(rival).Count;
        var mobility = 8 * (myMoves - theirMoves);
        var discs = board.Empty < 16 ? 3 * (board.Count(player) - board.Count(rival)) : 0;
        return position + mobility + discs;
    }

    private static (int, int)? CornerNextTo(int x, int y)
    {
        var cx = x <= 1 ? 0 : x >= 6 ? 7 : -1;
        var cy = y <= 1 ? 0 : y >= 6 ? 7 : -1;
        return cx < 0 || cy < 0 ? null : (cx, cy);
    }
}
