using System.Diagnostics;

namespace TicTacToe;

/// <summary>
/// The computer player: alpha-beta search, deepening until its time is up. Classic is searched to
/// the end, so it never loses unless it blunders on purpose. Now and then (<see cref="Blunder"/>)
/// it plays a casual move instead, one that doesn't hand over an immediate win, so it can be beaten.
/// It always takes a win that's on offer and always blocks a line it can see.
/// </summary>
public sealed class TttAi
{
    private const int Win = 100000;

    private readonly Random random;
    private Stopwatch clock = new();
    private long deadlineMs;
    private int nodes;

    public TttAi(Random? random = null, double blunder = 0)
    {
        this.random = random ?? new Random();
        Blunder = blunder;
    }

    /// <summary>Chance, per move, of a casual move rather than the best one.</summary>
    public double Blunder { get; set; }

    /// <summary>Thinking time per move. The Pi is slower than a Mac, so it searches less deep in this time.</summary>
    public int TimeBudgetMs { get; set; } = 450;

    private sealed class OutOfTime : Exception
    {
    }

    public int Choose(TttBoard board)
    {
        var moves = board.LegalMoves().OrderBy(_ => random.Next()).ToList();
        if (moves.Count == 0) throw new InvalidOperationException("No legal move.");
        if (moves.Count == 1) return moves[0];
        var me = board.Turn;

        foreach (var m in moves)
            if (After(board, m).Winner == me) return m;

        // A casual move: still blocks an obvious threat, never walks into an immediate loss.
        if (random.NextDouble() < Blunder)
        {
            var safe = moves.Where(m => !RivalWinsNext(After(board, m))).ToList();
            if (safe.Count > 0) return safe[random.Next(safe.Count)];
        }

        clock = Stopwatch.StartNew();
        deadlineMs = TimeBudgetMs;
        var best = moves[0];
        var maxDepth = board.Rules == TttRules.Ultimate ? 14 : 12;
        for (var depth = 1; depth <= maxDepth; depth++)
        {
            try
            {
                var (move, score) = Root(board, moves, depth);
                best = move;
                if (Math.Abs(score) >= Win - 100) break;   // A forced result: no need to look further.
                // Search the best move first next time: alpha-beta cuts more.
                moves.Remove(best);
                moves.Insert(0, best);
                if (board.Rules == TttRules.Classic && depth >= moves.Count) break;
            }
            catch (OutOfTime)
            {
                break;
            }
        }
        return best;
    }

    private (int Move, int Score) Root(TttBoard board, List<int> moves, int depth)
    {
        var alpha = -Win * 2;
        var best = moves[0];
        foreach (var m in moves)
        {
            var score = -Negamax(After(board, m), depth - 1, -Win * 2, -alpha, 1);
            if (score > alpha)
            {
                alpha = score;
                best = m;
            }
        }
        return (best, alpha);
    }

    private int Negamax(TttBoard board, int depth, int alpha, int beta, int ply)
    {
        if (++nodes % 512 == 0 && clock.ElapsedMilliseconds > deadlineMs) throw new OutOfTime();
        if (board.IsOver)
        {
            if (board.Winner == 0) return 0;
            // Quicker wins score higher, slower losses less badly.
            return board.Winner == board.Turn ? Win - ply : -(Win - ply);
        }
        if (depth <= 0) return Evaluate(board, board.Turn);

        var moves = board.LegalMoves();
        var best = -Win * 2;
        foreach (var m in moves)
        {
            var score = -Negamax(After(board, m), depth - 1, -beta, -alpha, ply + 1);
            if (score > best) best = score;
            if (best > alpha) alpha = best;
            if (alpha >= beta) break;
        }
        return best;
    }

    private static TttBoard After(TttBoard board, int move)
    {
        var next = board.Copy();
        next.Play(move);
        return next;
    }

    private static bool RivalWinsNext(TttBoard board)
    {
        if (board.IsOver) return false;
        var rival = board.Turn;
        return board.LegalMoves().Any(m => After(board, m).Winner == rival);
    }

    /// <summary>How good the position is for <paramref name="me"/>, roughly.</summary>
    public static int Evaluate(TttBoard board, int me)
    {
        var them = TttBoard.Rival(me);
        if (board.Rules != TttRules.Ultimate)
        {
            var score = 0;
            foreach (var line in TttBoard.Lines)
                score += LineScore(line.Select(i => board[i]), me, them, 10);
            if (board[4] == me) score += 3;
            else if (board[4] == them) score -= 3;
            return score;
        }

        var total = 0;
        var smallOwners = new int[9];
        for (var b = 0; b < 9; b++)
        {
            var owner = board.SmallOwner(b);
            smallOwners[b] = owner;
            var weight = b == 4 ? 4 : b % 2 == 0 ? 3 : 2;    // Centre, then corners, then edges.
            if (owner == me) total += 60 * weight;
            else if (owner == them) total -= 60 * weight;
            else if (owner == 0)
            {
                foreach (var line in TttBoard.Lines)
                    total += LineScore(line.Select(s => board[TttBoard.CellAt(b, s)]), me, them, 6);
                var centre = board[TttBoard.CellAt(b, 4)];
                if (centre == me) total += 2;
                else if (centre == them) total -= 2;
            }
        }
        foreach (var line in TttBoard.Lines)
        {
            var owners = line.Select(b => smallOwners[b] == TttBoard.Filled ? -1 : smallOwners[b]).ToArray();
            if (owners.Contains(-1)) continue;   // A full board blocks the line for both.
            total += LineScore(owners, me, them, 150);
        }
        // Free choice of board is worth a lot to whoever has it.
        if (board.Forced < 0) total += board.Turn == me ? 25 : -25;
        return total;
    }

    // Two of mine and an empty third is a threat; one of mine and two empties a start.
    private static int LineScore(IEnumerable<int> values, int me, int them, int unit)
    {
        int mine = 0, theirs = 0;
        foreach (var v in values)
        {
            if (v == me) mine++;
            else if (v == them) theirs++;
        }
        if (theirs == 0) return mine == 2 ? unit : mine == 1 ? unit / 5 : 0;
        if (mine == 0) return theirs == 2 ? -unit : theirs == 1 ? -unit / 5 : 0;
        return 0;
    }
}
