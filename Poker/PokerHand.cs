using Core.Cards;

namespace Poker;

public enum PokerCategory { HighCard, Pair, TwoPair, Trips, Straight, Flush, FullHouse, Quads, StraightFlush, RoyalFlush }

/// <summary>
/// A five-card poker hand's value. <see cref="Score"/> orders hands: the category in the top bits,
/// then up to five tie-break ranks (aces high, 14) four bits each. <see cref="Cards"/> are the five
/// cards that make it.
/// </summary>
public readonly record struct PokerValue(PokerCategory Category, int Score, PlayingCard[] Cards)
{
    public string Name => PokerHand.Names[(int)Category];
}

public static class PokerHand
{
    public static readonly string[] Names =
    {
        "HIGH CARD", "PAIR", "TWO PAIR", "THREE OF A KIND", "STRAIGHT", "FLUSH", "FULL HOUSE", "FOUR OF A KIND",
        "STRAIGHT FLUSH", "ROYAL FLUSH",
    };

    public static int High(PlayingCard c) => c.Rank == 1 ? 14 : c.Rank;

    /// <summary>Values exactly five cards.</summary>
    public static PokerValue Evaluate5(IReadOnlyList<PlayingCard> cards)
    {
        var five = cards.Take(5).ToArray();
        var score = Score5(five);
        return new PokerValue((PokerCategory)(score >> 20), score, five);
    }

    /// <summary>The best five-card hand from five to seven cards.</summary>
    public static PokerValue Best(IReadOnlyList<PlayingCard> cards)
    {
        if (cards.Count < 5) throw new ArgumentException("At least five cards.");
        if (cards.Count == 5) return Evaluate5(cards);
        PokerValue best = default;
        var pick = new PlayingCard[5];
        var n = cards.Count;
        for (var a = 0; a < n; a++)
        for (var b = a + 1; b < n; b++)
        for (var c = b + 1; c < n; c++)
        for (var d = c + 1; d < n; d++)
        for (var e = d + 1; e < n; e++)
        {
            pick[0] = cards[a]; pick[1] = cards[b]; pick[2] = cards[c]; pick[3] = cards[d]; pick[4] = cards[e];
            var v = Evaluate5(pick);
            if (best.Cards == null || v.Score > best.Score) best = v;
        }
        return best;
    }

    /// <summary>Just the score of the best hand (no allocation of the winning five), for simulations.</summary>
    public static int BestScore(PlayingCard[] cards, int count)
    {
        var best = 0;
        var pick = new PlayingCard[5];
        for (var a = 0; a < count; a++)
        for (var b = a + 1; b < count; b++)
        for (var c = b + 1; c < count; c++)
        for (var d = c + 1; d < count; d++)
        for (var e = d + 1; e < count; e++)
        {
            pick[0] = cards[a]; pick[1] = cards[b]; pick[2] = cards[c]; pick[3] = cards[d]; pick[4] = cards[e];
            best = Math.Max(best, Score5(pick));
        }
        return best;
    }

    /// <summary>
    /// Scores exactly five cards: the category in bits 20 and up, then tie-break ranks four bits each
    /// (a straight's high card alone; the wheel counts five high).
    /// </summary>
    public static int Score5(PlayingCard[] cards)
    {
        Span<int> counts = stackalloc int[15];
        var flush = true;
        var mask = 0;
        for (var i = 0; i < 5; i++)
        {
            var r = High(cards[i]);
            counts[r]++;
            mask |= 1 << r;
            if (cards[i].Suit != cards[0].Suit) flush = false;
        }
        var straightHigh = 0;
        if (System.Numerics.BitOperations.PopCount((uint)mask) == 5)
        {
            for (var top = 14; top >= 6; top--)
                if ((mask >> (top - 4) & 0x1F) == 0x1F) { straightHigh = top; break; }
            if (straightHigh == 0 && mask == (1 << 14 | 0b111100)) straightHigh = 5;
        }
        Span<int> order = stackalloc int[5];
        var n = 0;
        for (var want = 4; want >= 1; want--)
            for (var r = 14; r >= 2; r--)
                if (counts[r] == want) order[n++] = r;
        int category;
        if (straightHigh > 0 && flush) category = straightHigh == 14 ? 9 : 8;
        else if (counts[order[0]] == 4) category = 7;
        else if (counts[order[0]] == 3 && counts[order[1]] == 2) category = 6;
        else if (flush) category = 5;
        else if (straightHigh > 0) category = 4;
        else if (counts[order[0]] == 3) category = 3;
        else if (counts[order[0]] == 2 && counts[order[1]] == 2) category = 2;
        else if (counts[order[0]] == 2) category = 1;
        else category = 0;
        var score = category << 20;
        if (straightHigh > 0) score |= straightHigh << 16;
        else
            for (var i = 0; i < n; i++)
                score |= order[i] << (16 - 4 * i);
        return score;
    }

    /// <summary>
    /// How often these hole cards win against one random hand, given the board so far, by dealing
    /// out the rest at random <paramref name="trials"/> times. Ties count half.
    /// </summary>
    public static double Equity(IReadOnlyList<PlayingCard> hole, IReadOnlyList<PlayingCard> board, int trials, Random random)
    {
        var known = new HashSet<PlayingCard>(hole.Concat(board));
        var deck = PlayingCard.Deck().Where(c => !known.Contains(c)).ToArray();
        var mine = new PlayingCard[7];
        var theirs = new PlayingCard[7];
        var need = 5 - board.Count;
        double won = 0;
        for (var t = 0; t < trials; t++)
        {
            // Partial shuffle: the first need + 2 cards are this trial's.
            for (var i = 0; i < need + 2; i++)
            {
                var j = random.Next(i, deck.Length);
                (deck[i], deck[j]) = (deck[j], deck[i]);
            }
            var k = 0;
            foreach (var c in board) { mine[k] = c; theirs[k] = c; k++; }
            for (var i = 0; i < need; i++) { mine[k] = deck[i]; theirs[k] = deck[i]; k++; }
            mine[5] = hole[0]; mine[6] = hole[1];
            theirs[5] = deck[need]; theirs[6] = deck[need + 1];
            var a = BestScore(mine, 7);
            var b = BestScore(theirs, 7);
            won += a > b ? 1 : a == b ? 0.5 : 0;
        }
        return won / trials;
    }
}
