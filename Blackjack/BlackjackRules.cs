using Core.Cards;

namespace Blackjack;

public enum HandResult { None, Win, Blackjack, Lose, Bust, Push }

/// <summary>One player hand: its cards, its stake, and how it ended.</summary>
public sealed class Hand
{
    public readonly List<PlayingCard> Cards = new();
    public int Bet;
    public bool Doubled;
    /// <summary>Made by splitting a pair: two cards to 21 here isn't a blackjack.</summary>
    public bool FromSplit;
    public bool SplitAces;
    public bool Done;
    public HandResult Result;

    public int Total => BlackjackRules.Total(Cards);
    public bool IsSoft => BlackjackRules.IsSoft(Cards);
    public bool IsBust => Total > 21;
    public bool IsBlackjack => !FromSplit && Cards.Count == 2 && Total == 21;

    /// <summary>"17", "7/17" when soft, "BJ", "BUST".</summary>
    public string Describe(bool dealer = false)
    {
        if (Cards.Count == 0) return "";
        if (IsBlackjack) return "BJ";
        if (IsBust) return "BUST";
        var t = Total;
        if (IsSoft && t < 21 && !(dealer && Done)) return $"{t - 10}/{t}";
        return t.ToString();
    }
}

/// <summary>
/// Blackjack rules as played here: dealer stands on all 17s, blackjack pays 3 to 2, double on any
/// two cards (after a split too), one split per round; split aces take one card each. No insurance.
/// </summary>
public static class BlackjackRules
{
    public const int MaxHands = 2;

    public static int Value(PlayingCard c) => c.Rank == 1 ? 1 : Math.Min(10, c.Rank);

    public static int Total(IEnumerable<PlayingCard> cards)
    {
        var sum = 0;
        var ace = false;
        foreach (var c in cards)
        {
            sum += Value(c);
            ace |= c.Rank == 1;
        }
        return ace && sum + 10 <= 21 ? sum + 10 : sum;
    }

    /// <summary>An ace is counting as 11.</summary>
    public static bool IsSoft(IEnumerable<PlayingCard> cards)
    {
        var list = cards as IReadOnlyCollection<PlayingCard> ?? cards.ToList();
        var hard = list.Sum(Value);
        return list.Any(c => c.Rank == 1) && hard + 10 <= 21;
    }

    /// <summary>The dealer draws to 16 and stands on every 17, soft or hard.</summary>
    public static bool DealerDraws(IEnumerable<PlayingCard> cards) => Total(cards) < 17;

    /// <summary>The dealer checks the hole card for blackjack when showing an ace or a ten.</summary>
    public static bool DealerPeeks(PlayingCard up) => up.Rank == 1 || Value(up) == 10;

    public static bool CanHit(Hand h) => !h.Done && !h.SplitAces && !h.Doubled && h.Total < 21;

    public static bool CanDouble(Hand h, int chips) => !h.Done && !h.SplitAces && h.Cards.Count == 2 && h.Total < 21 && chips >= h.Bet;

    public static bool CanSplit(Hand h, int handCount, int chips) =>
        !h.Done && handCount < MaxHands && h.Cards.Count == 2 && Value(h.Cards[0]) == Value(h.Cards[1]) && chips >= h.Bet;

    /// <summary>How a finished hand fares against the dealer's finished hand.</summary>
    public static HandResult Settle(Hand player, Hand dealer)
    {
        var dealerBj = dealer.Cards.Count == 2 && dealer.Total == 21;
        if (player.IsBust) return HandResult.Bust;
        if (player.IsBlackjack) return dealerBj ? HandResult.Push : HandResult.Blackjack;
        if (dealerBj) return HandResult.Lose;
        if (dealer.IsBust) return HandResult.Win;
        return player.Total > dealer.Total ? HandResult.Win : player.Total < dealer.Total ? HandResult.Lose : HandResult.Push;
    }

    /// <summary>What comes back to the player for a result, stake included.</summary>
    public static int Payout(HandResult result, int bet) => result switch
    {
        HandResult.Blackjack => bet + bet * 3 / 2,
        HandResult.Win => bet * 2,
        HandResult.Push => bet,
        _ => 0,
    };
}
