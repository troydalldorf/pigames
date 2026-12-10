using Core.Cards;

namespace Poker;

/// <summary>What the computer knows when it decides: its cards, the board and the betting.</summary>
public sealed record HoldemSituation(
    PlayingCard[] Hole, PlayingCard[] Board, int ToCall, int Pot, int CurrentBet, int Stack,
    int MinRaiseTo, int MaxRaiseTo, int BigBlind, bool CanRaise);

/// <summary>
/// The computer player. It estimates how often its hand beats a random one by dealing out the
/// rest of the board a few hundred times, then weighs that against the price: it bets strong hands
/// (sometimes slow-playing them), calls when the pot odds are right, folds when they aren't, and
/// bluffs now and then so a bet doesn't always mean strength.
/// </summary>
public sealed class HoldemAi
{
    private readonly Random random;

    public HoldemAi(Random random)
    {
        this.random = random;
    }

    public int Trials { get; set; } = 400;
    /// <summary>The last decision's estimated chance of winning, for tests and tools.</summary>
    public double LastEquity { get; private set; }

    public (HoldemMove Move, int RaiseTo) Decide(HoldemSituation s)
    {
        var e = PokerHand.Equity(s.Hole, s.Board, Trials, random);
        LastEquity = e;
        var r = random.NextDouble();
        var pot = s.Pot;

        int Size(double fraction)
        {
            var to = s.CurrentBet + (int)Math.Round(Math.Max(s.BigBlind, (pot + s.ToCall) * fraction) / s.BigBlind) * s.BigBlind;
            to = Math.Clamp(to, s.MinRaiseTo, s.MaxRaiseTo);
            // Most of the stack is as good as all of it.
            return to >= s.MaxRaiseTo * 0.75 ? s.MaxRaiseTo : to;
        }

        if (s.ToCall == 0)
        {
            if (!s.CanRaise) return (HoldemMove.Check, 0);
            if (e > 0.85 && r < 0.3) return (HoldemMove.Raise, Size(1.0));
            if (e > 0.72) return r < 0.8 ? (HoldemMove.Raise, Size(0.7)) : (HoldemMove.Check, 0);   // Sometimes slow-plays.
            if (e > 0.58) return r < 0.5 ? (HoldemMove.Raise, Size(0.5)) : (HoldemMove.Check, 0);
            if (r < 0.1) return (HoldemMove.Raise, Size(0.6));                                       // A bluff.
            return (HoldemMove.Check, 0);
        }

        var odds = s.ToCall / (double)(pot + s.ToCall);
        if (e > 0.82 && s.CanRaise) return r < 0.65 ? (HoldemMove.Raise, Size(1.0)) : (HoldemMove.Call, 0);
        if (e > 0.66 && s.CanRaise && r < 0.3) return (HoldemMove.Raise, Size(0.6));
        if (e >= odds + 0.04) return (HoldemMove.Call, 0);
        if (s.CanRaise && r < 0.04 && s.ToCall < s.Stack / 4) return (HoldemMove.Raise, Size(0.8));   // A re-bluff.
        // A cheap look at the next card now and then.
        if (s.ToCall <= s.BigBlind && r < 0.5) return (HoldemMove.Call, 0);
        return (HoldemMove.Fold, 0);
    }
}
