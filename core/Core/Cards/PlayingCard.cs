namespace Core.Cards;

public enum Suit { Spades, Hearts, Diamonds, Clubs }

/// <summary>A playing card. Rank runs 1 (ace) to 13 (king).</summary>
public readonly record struct PlayingCard(int Rank, Suit Suit)
{
    public bool IsRed => Suit is Suit.Hearts or Suit.Diamonds;
    public bool IsCourt => Rank >= 11;

    /// <summary>"A", "2" ... "10", "J", "Q", "K".</summary>
    public string Label => Rank switch { 1 => "A", 11 => "J", 12 => "Q", 13 => "K", _ => Rank.ToString() };

    public override string ToString() => Label + "SHDC"[(int)Suit];

    /// <summary>Parses "AS", "10H", "KD", "7C" (for tests).</summary>
    public static PlayingCard Parse(string text)
    {
        text = text.Trim().ToUpperInvariant();
        var suit = text[^1] switch { 'S' => Suit.Spades, 'H' => Suit.Hearts, 'D' => Suit.Diamonds, 'C' => Suit.Clubs, _ => throw new FormatException(text) };
        var rank = text[..^1] switch { "A" => 1, "J" => 11, "Q" => 12, "K" => 13, "T" => 10, var n => int.Parse(n) };
        return new PlayingCard(rank, suit);
    }

    public static IEnumerable<PlayingCard> Deck()
    {
        foreach (var suit in Enum.GetValues<Suit>())
            for (var rank = 1; rank <= 13; rank++)
                yield return new PlayingCard(rank, suit);
    }
}

/// <summary>
/// A shuffled shoe of one or more decks, dealt from the top. A cut card sits <c>cutRemaining</c>
/// cards from the bottom: once it's been reached, <see cref="CutReached"/> is true (the shoe is
/// finished at the end of that hand). Tests can stack the top of the shoe.
/// </summary>
public sealed class Shoe
{
    private readonly List<PlayingCard> cards;
    private int next;

    public Shoe(int decks, Random random, int cutRemaining = 0)
    {
        cards = Enumerable.Range(0, decks).SelectMany(_ => PlayingCard.Deck()).ToList();
        for (var i = cards.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
        CutRemaining = cutRemaining;
    }

    public int Total => cards.Count;
    public int Remaining => cards.Count - next;
    public int CutRemaining { get; }
    public bool CutReached => Remaining <= CutRemaining;

    /// <summary>Puts these cards on top, in this order (the first is dealt next).</summary>
    public void Stack(params PlayingCard[] top) => cards.InsertRange(next, top);

    public PlayingCard Draw()
    {
        if (next >= cards.Count) throw new InvalidOperationException("The shoe is empty.");
        return cards[next++];
    }
}
