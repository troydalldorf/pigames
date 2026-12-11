namespace Tidecoil.Bits;

/// <summary>What the computer bell wants: a column to stand under, whether to swap first, and whether to fire.</summary>
public readonly record struct BotPlan(float TargetX, bool Swap, bool Fire);

/// <summary>
/// A computer player for one bell. Every few ticks it tries every column with both pearls it holds
/// and scores the pearl each shot would meet: a match is worth a lot, more near the Maw; a wrong
/// colour costs, less near the tail. In the duel a wrong colour dropped into the rival's chain is a
/// small win. With <c>blunderRate</c> it sometimes picks a column at random, like a hurried person.
/// </summary>
public sealed class Bot
{
    private readonly Random random;
    private readonly float blunderRate;
    private int thinkIn, waited;
    private float targetX = 31.5f, best;
    private bool swap;

    public Bot(Random random, float blunderRate = 0)
    {
        this.random = random;
        this.blunderRate = blunderRate;
    }

    public BotPlan Decide(Board board, int id)
    {
        var bell = board.Bells[id];
        if (--thinkIn <= 0)
        {
            Think(board, bell);
            thinkIn = 6;
            if (swap)
            {
                swap = false;
                return new BotPlan(targetX, true, false);
            }
        }
        var there = Math.Abs(targetX - bell.X) < 0.6f;
        var fire = there && bell.Cool == 0 && (best > 0 || ++waited > 45);
        if (fire) waited = 0;
        return new BotPlan(targetX, false, fire);
    }

    private void Think(Board board, Bell bell)
    {
        best = float.MinValue;
        var bx = bell.X;
        var sw = false;
        for (var x = 2; x <= 61; x++)
        {
            var hit = board.FirstHit(x + 0.5f, bell.MuzzleY, bell.Dir);
            if (hit == null) continue;
            for (var s = 0; s < 2; s++)
            {
                var v = Value(board, bell, hit.Value.Chain, hit.Value.Index, s == 1 ? bell.Next : bell.Current) - Math.Abs(x + 0.5f - bell.X) * 0.5f - s * 4;
                if (v <= best) continue;
                best = v;
                bx = x + 0.5f;
                sw = s == 1;
            }
        }
        if (blunderRate > 0 && random.NextDouble() < blunderRate)
        {
            bx = random.Next(3, 61) + 0.5f;
            sw = false;
            best = 1;
        }
        targetX = bx;
        swap = sw && bell.Next != bell.Current;
    }

    private static float Value(Board board, Bell bell, Chain chain, int index, int color)
    {
        var own = !board.Duel || chain == board.Chains[bell.Id];
        var danger = Math.Max(0, chain.Pearls[index].S) / chain.Track.Length;
        if (bell.Prism) return 150 + danger * 80;
        if (chain.Pearls[index].Color == color)
        {
            var n = Board.RunLength(chain, index, color);
            return (n >= 2 ? 110 + n * 12 : 24) * (own ? 1 : 0.7f) + (own ? danger * 70 : 0);
        }
        return own ? -20 - danger * 40 : 3;
    }
}
