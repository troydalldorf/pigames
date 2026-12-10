namespace Runback;

/// <summary>
/// The computer: looks at every position a roll can reach and keeps the one that scores best on the
/// race (pip count), checkers sent to the bar, points made (more in its home board, and in a row),
/// blots it leaves within the rival's reach, and stacks. One ply, no lookahead: decent, beatable.
/// </summary>
public sealed class BgAi
{
    private readonly Random random;

    public BgAi(Random random) => this.random = random;

    /// <summary>Random spread added to each score, so it doesn't always play the same; 0 for its best.</summary>
    public double Noise { get; set; } = 1.0;

    public List<BgMove> BestTurn(BgBoard board, int player, IReadOnlyList<int> dice)
    {
        var turns = board.Turns(player, dice);
        if (turns.Count == 0) return new List<BgMove>();
        var best = turns[0].Moves;
        var bestScore = double.NegativeInfinity;
        foreach (var (moves, final) in turns)
        {
            var s = Evaluate(final, player) + (Noise > 0 ? (random.NextDouble() - 0.5) * 2 * Noise : 0);
            if (s > bestScore)
            {
                bestScore = s;
                best = moves;
            }
        }
        return best;
    }

    /// <summary>The best score reachable with these dice.</summary>
    public double BestScore(BgBoard board, int player, IReadOnlyList<int> dice)
    {
        var turns = board.Turns(player, dice);
        return turns.Count == 0 ? Evaluate(board, player) : turns.Max(t => Evaluate(t.Final, player));
    }

    /// <summary>Whether re-rolling the lower die is worth more, on average, than playing this roll.</summary>
    public bool WantsReroll(BgBoard board, int player, int[] dice)
    {
        var now = BestScore(board, player, dice);
        var keep = Math.Max(dice[0], dice[1]);
        var sum = 0.0;
        for (var d = 1; d <= 6; d++) sum += BestScore(board, player, new[] { keep, d });
        return sum / 6 > now + 1.5;
    }

    public static double Evaluate(BgBoard b, int me)
    {
        var you = BgBoard.Rival(me);
        if (b.BorneOff(me) == BgBoard.Checkers) return 10000;
        var score = (b.Pips(you) - b.Pips(me)) * 1.0 + b.BorneOff(me) * 2.0;

        // Where the two armies still meet: my rearmost checker behind their rearmost.
        var myRear = b.Rearmost(me);
        var yourRearInMine = 25 - b.Rearmost(you);
        var contact = myRear > yourRearInMine;
        if (!contact) return score;

        score += b.OnBar(you) * 8;
        score -= b.OnBar(me) * 6;

        var run = 0;
        var bestRun = 0;
        for (var p = 1; p <= 24; p++)
        {
            var n = b[me, p];
            if (n >= 2)
            {
                score += p <= 6 ? 4 : p == 7 ? 3 : p >= 18 ? 2 : 1;
                run++;
                bestRun = Math.Max(bestRun, run);
                if (n > 3) score -= (n - 3) * 0.6;
            }
            else run = 0;

            if (n == 1)
            {
                // How easily the rival can hit it: their checkers (and bar) behind it, by distance.
                var shots = 0.0;
                for (var q = 0; q < p; q++)
                {
                    var theirs = q == 0 ? b.OnBar(you) : b[you, 25 - q];
                    if (theirs == 0) continue;
                    var d = p - q;
                    shots += d <= 6 ? 11 : d <= 12 ? 3 : 0;
                }
                if (shots > 0)
                {
                    var chance = Math.Min(0.9, shots / 36.0);
                    score -= chance * (25 - p + 8) * 0.7;
                }
            }
        }
        score += bestRun * bestRun * 1.2;
        return score;
    }
}
