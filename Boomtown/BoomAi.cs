namespace Boomtown;

/// <summary>
/// How the computer values lots. Net worth counts a lot at its value, so anything bought below value
/// is a gain; the computer pays more for lots that build or block a district, less when cash is
/// tight, and keeps a reserve so one rent bill can't sink it.
/// </summary>
public sealed class BoomAi
{
    private readonly Random random;

    public BoomAi(Random random) => this.random = random;

    /// <summary>The cash it keeps in hand, more as rents grow.</summary>
    public int Reserve(BoomBoard board) => 120 + 60 * board.Tide;

    /// <summary>The most it would pay for the lot at <paramref name="index"/> in an auction.</summary>
    public int Valuation(BoomBoard board, int player, int index)
    {
        var s = board[index];
        var rival = BoomBoard.Rival(player);
        var mine = board.OwnedIn(s.District, player);
        var theirs = board.OwnedIn(s.District, rival);
        var m = 0.95;
        if (mine == 2) m = 1.75;                       // Completes my district.
        else if (theirs == 2) m = 1.5;                 // Stops theirs.
        else if (mine == 1 && theirs == 0) m = 1.3;
        else if (theirs == 1 && mine == 0) m = 0.85;   // Can't be a set for anyone soon.
        var spare = board.Cash(player) - Reserve(board);
        var cap = Math.Max(0, spare);
        return Math.Min(cap, (int)(s.Value * m));
    }

    /// <summary>Steps it waits after a price drops below its valuation before pressing: its reaction time.</summary>
    public int ReactionSteps() => 5 + random.Next(9);

    /// <summary>Whether it takes the rival's lot it stands on.</summary>
    public bool WantsBuyout(BoomBoard board, int player, int index)
    {
        var s = board[index];
        var price = board.BuyoutPrice(index);
        if (board.Cash(player) - price < Reserve(board) + 100) return false;
        var rival = BoomBoard.Rival(player);
        var mine = board.OwnedIn(s.District, player);
        var theirSet = board.SetOwner(s.District) == rival;
        return mine == 2 || theirSet && s.Level >= 1;
    }
}
