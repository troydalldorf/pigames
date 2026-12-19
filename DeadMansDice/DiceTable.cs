namespace DeadMansDice;

/// <summary>A claim that at least <see cref="Count"/> dice under all the cups show <see cref="Face"/> (2 to 6; skulls count too).</summary>
public sealed record Bid(int Seat, int Count, int Face);

/// <summary>What the cups showed when someone called liar.</summary>
public sealed record Verdict(int Found, bool Holds, int Caller, int Loser);

/// <summary>
/// The rules of the table. Four seats (0 is the player) with five dice each. A one is a skull and
/// counts as every face. A bid must raise: more dice, or the same number of a higher face. Calling
/// liar counts the dice: if the bid holds the caller loses a die, otherwise the bidder does. The
/// loser opens the next round; last seat with dice wins.
/// </summary>
public sealed class DiceTable
{
    public const int Seats = 4;
    public const int StartDice = 5;
    public const int Skull = 1;

    private readonly Random random;
    private readonly int[][] dice = new int[Seats][];
    private readonly int[] left = new int[Seats];
    private readonly List<Bid> history = new();

    public DiceTable(Random random)
    {
        this.random = random;
        Array.Fill(left, StartDice);
        NewRound(random.Next(Seats));
    }

    public int Round { get; private set; }
    public int Turn { get; private set; }
    public Bid? Standing => history.Count == 0 ? null : history[^1];
    public IReadOnlyList<Bid> History => history;

    /// <summary>The dice under a seat's cup this round, lowest first.</summary>
    public IReadOnlyList<int> Dice(int seat) => dice[seat];

    /// <summary>Dice a seat still owns. It drops as soon as a call is settled; the cups keep showing the round's dice.</summary>
    public int Left(int seat) => left[seat];

    public int InPlay => left.Sum();
    public int Alive => left.Count(n => n > 0);

    public static bool Matches(int die, int face) => die == face || die == Skull;
    public int Matching(int seat, int face) => dice[seat].Count(d => Matches(d, face));

    /// <summary>The fewest dice a bid on this face may claim now.</summary>
    public int MinCount(int face) => Standing is not { } s ? 1 : face > s.Face ? s.Count : s.Count + 1;

    public bool IsLegal(int count, int face) => face is >= 2 and <= 6 && count >= MinCount(face) && count <= InPlay;

    /// <summary>False when the standing bid is as high as bids go: the only move left is to call.</summary>
    public bool CanRaise => MinCount(6) <= InPlay;

    public void NewRound(int opener)
    {
        while (left[opener] == 0) opener = (opener + 1) % Seats;
        Round++;
        Turn = opener;
        history.Clear();
        for (var s = 0; s < Seats; s++)
            dice[s] = Enumerable.Range(0, left[s]).Select(_ => random.Next(1, 7)).OrderBy(d => d).ToArray();
    }

    public void Place(int count, int face)
    {
        if (!IsLegal(count, face)) throw new InvalidOperationException($"{count} x {face} doesn't raise {Standing}.");
        history.Add(new Bid(Turn, count, face));
        do Turn = (Turn + 1) % Seats;
        while (left[Turn] == 0);
    }

    /// <summary>The seat whose turn it is calls the standing bid a lie.</summary>
    public Verdict Call()
    {
        var bid = Standing ?? throw new InvalidOperationException("Nothing to call.");
        var found = Enumerable.Range(0, Seats).Sum(s => Matching(s, bid.Face));
        var holds = found >= bid.Count;
        return new Verdict(found, holds, Turn, holds ? Turn : bid.Seat);
    }

    public void Settle(Verdict verdict) => left[verdict.Loser]--;
}
