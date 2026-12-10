namespace Morris;

/// <summary>
/// The computer: alpha-beta search, deepening a ply at a time until a node budget runs out, so a
/// move never takes long on the Pi. <see cref="Noise"/> blurs its judgement for a beatable opponent.
/// </summary>
public sealed class MorrisAi
{
    private const int Win = 100_000;
    private readonly Random random;
    private int nodes;
    private int budget;

    public MorrisAi(Random random) => this.random = random;

    /// <summary>Random points added to each first move's score; 0 plays its best.</summary>
    public double Noise { get; set; }

    /// <summary>Positions it may look at per move.</summary>
    public int Budget { get; set; } = 30_000;

    public int MaxDepth { get; set; } = 6;

    /// <summary>The depth the last search finished.</summary>
    public int LastDepth { get; private set; }

    public MMove Best(MorrisBoard board, int player)
    {
        var moves = board.Moves(player);
        if (moves.Count == 0) throw new InvalidOperationException("No moves.");
        if (moves.Count == 1) return moves[0];
        var jitter = moves.Select(_ => random.NextDouble() * Noise).ToArray();
        var best = moves[0];
        var scores = new double[moves.Count];
        nodes = 0;
        budget = Budget;
        LastDepth = 0;
        for (var depth = 1; depth <= MaxDepth; depth++)
        {
            var aborted = false;
            var alpha = -double.MaxValue;
            var order = Enumerable.Range(0, moves.Count).OrderByDescending(i => scores[i]).ToArray();
            var fresh = new double[moves.Count];
            foreach (var i in order)
            {
                var b = board.Clone();
                b.Apply(player, moves[i]);
                var s = -Search(b, MorrisBoard.Rival(player), depth - 1, -double.MaxValue, -alpha + 0.001, 1);
                if (nodes > budget) { aborted = true; break; }
                if (moves[i].Takes) s += 20;   // A man now beats the same man later: the rival may wriggle out.
                fresh[i] = s;
                alpha = Math.Max(alpha, s);
            }
            if (aborted) break;
            scores = fresh;
            LastDepth = depth;
            if (scores.Max() >= Win / 2) break;   // A forced win: no need to look further.
        }
        var bestScore = -double.MaxValue;
        for (var i = 0; i < moves.Count; i++)
        {
            var s = scores[i] + jitter[i];
            if (s > bestScore) { bestScore = s; best = moves[i]; }
        }
        return best;
    }

    /// <summary>Which rival man to take after <paramref name="player"/> has just closed a mill on <paramref name="board"/>.</summary>
    public int BestTake(MorrisBoard board, int player)
    {
        var options = board.Removable(player);
        var best = options[0];
        var bestScore = -double.MaxValue;
        foreach (var t in options)
        {
            var b = board.Clone();
            b.Take(t);
            nodes = 0;
            budget = Budget / Math.Max(1, options.Count);
            var s = -Search(b, MorrisBoard.Rival(player), 2, -double.MaxValue, double.MaxValue, 1) + random.NextDouble() * Noise;
            if (s > bestScore) { bestScore = s; best = t; }
        }
        return best;
    }

    private double Search(MorrisBoard b, int toMove, int depth, double alpha, double beta, int ply)
    {
        nodes++;
        if (b.Alive(toMove) < 3) return -Win + ply;
        var moves = b.Moves(toMove);
        if (moves.Count == 0) return -Win + ply;
        if (depth <= 0 || nodes > budget) return Evaluate(b, toMove);
        var best = -double.MaxValue;
        foreach (var m in moves)
        {
            var c = b.Clone();
            c.Apply(toMove, m);
            var s = -Search(c, MorrisBoard.Rival(toMove), depth - 1, -beta, -alpha, ply + 1);
            if (s > best) best = s;
            if (s > alpha) alpha = s;
            if (alpha >= beta) break;
        }
        return best;
    }

    /// <summary>How good <paramref name="b"/> looks for <paramref name="p"/>.</summary>
    public static double Evaluate(MorrisBoard b, int p)
    {
        var r = MorrisBoard.Rival(p);
        double s = 120 * (b.Alive(p) - b.Alive(r));
        for (var m = 0; m < MorrisBoard.Mills.Length; m++)
        {
            int mine = 0, theirs = 0;
            foreach (var q in MorrisBoard.Mills[m])
            {
                if (b[q] == p) mine++;
                else if (b[q] == r) theirs++;
            }
            if (mine == 3) s += 14;
            else if (theirs == 3) s -= 14;
            else if (mine == 2 && theirs == 0) s += 9;      // One away from a mill.
            else if (theirs == 2 && mine == 0) s -= 11;
        }
        if (!b.Placing(p) && !b.Flying(p)) s += 4 * Mobility(b, p);
        if (!b.Placing(r) && !b.Flying(r)) s -= 4 * Mobility(b, r);
        // Points joined to many lines are worth holding while placing.
        for (var q = 0; q < MorrisBoard.Points; q++)
        {
            if (b[q] == 0) continue;
            var w = MorrisBoard.Adjacent[q].Length - 2;
            s += b[q] == p ? w : -w;
        }
        return s;
    }

    private static int Mobility(MorrisBoard b, int p)
    {
        var n = 0;
        for (var q = 0; q < MorrisBoard.Points; q++)
        {
            if (b[q] != p) continue;
            foreach (var a in MorrisBoard.Adjacent[q]) if (b[a] == 0) n++;
        }
        return n;
    }
}
