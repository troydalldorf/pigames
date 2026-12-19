namespace DeadMansDice;

public enum DiceLevel { Easy, Hard }

/// <summary>How a seat plays: how often it plans a bluff, and how much it enjoys raising over calling.</summary>
public sealed record Character(string Name, string Short, double Bluff, double Bold);

/// <summary>What a seat decided. <see cref="Call"/> or a bid; <see cref="Tell"/> is whether its face gives something away first.</summary>
public sealed record Choice(bool Call, int Count = 0, int Face = 0, bool Bluffing = false, bool Tell = false);

/// <summary>
/// The computer's play for one seat. It looks only at that seat's own dice, the bids everyone heard,
/// and how many dice each seat has. Each possible raise is scored by the chance it costs a die:
/// being called and wrong, or surviving and having the bidding come round again. Calling costs a
/// die when the standing bid is true. The cheapest choice wins.
///   Easy: rough arithmetic, ignores what others' bids say about their dice, and its tells are honest.
///   Hard: good arithmetic, believes bids a little (the Widow believes a known liar less), hides
///         half its tells and fakes some.
/// A bluff is planned: the seat pretends to hold two more of some face, and bids on that.
/// </summary>
public sealed class DiceAi
{
    public static readonly Character[] Characters =
    {
        new("YOU", "YOU", 0.12, 0.02),   // Only used when a test plays the player's seat.
        new("ACCOUNTANT", "ACCT", 0.12, 0),
        new("SAILOR", "SAILOR", 0.20, 0.02),
        new("WIDOW", "WIDOW", 0.14, 0.01),
    };

    public const int Widow = 3;
    private const double Match = 1 / 3.0;   // A die shows a given face, or a skull.

    private readonly Random random;

    public DiceAi(Random random) => this.random = random;

    /// <summary>The chance that at least <paramref name="need"/> of these dice match, each with its own odds.</summary>
    public static double AtLeast(IReadOnlyList<double> odds, int need) => At(Tail(odds), need);

    // Entry n is the chance that at least n of the dice match.
    private static double[] Tail(IReadOnlyList<double> odds)
    {
        var p = new double[odds.Count + 1];
        p[0] = 1;
        for (var n = 0; n < odds.Count; n++)
            for (var i = n + 1; i >= 0; i--)
                p[i] = p[i] * (1 - odds[n]) + (i > 0 ? p[i - 1] * odds[n] : 0);
        for (var i = odds.Count - 1; i >= 0; i--) p[i] += p[i + 1];
        return p;
    }

    private static double At(double[] tail, int need) => need <= 0 ? 1 : need >= tail.Length ? 0 : tail[need];

    /// <summary>
    /// The chance a bid holds, as seen from a seat that knows its own dice. With
    /// <paramref name="readBids"/> each rival's last bid also counts as evidence about their dice.
    /// </summary>
    public static double Chance(DiceTable table, int seat, int count, int face, bool readBids = false, int liesKnown = 0) =>
        At(Others(table, seat, face, readBids, liesKnown), count - table.Matching(seat, face));

    // The same tail for every die the seat can't see.
    private static double[] Others(DiceTable table, int seat, int face, bool readBids, int liesKnown)
    {
        var odds = new List<double>();
        for (var s = 0; s < DiceTable.Seats; s++)
        {
            if (s == seat) continue;
            var p = Match;
            if (readBids && table.History.LastOrDefault(b => b.Seat == s) is { } last)
            {
                var trust = s == 0 ? 0.22 / (1 + liesKnown * 0.35) : 0.22 * (1 - Characters[s].Bluff);
                p = last.Face == face ? p + trust : p - trust * 0.18;
            }
            for (var i = 0; i < table.Left(s); i++) odds.Add(p);
        }
        return Tail(odds);
    }

    /// <param name="liesKnown">How many of the player's lies the Widow remembers.</param>
    public Choice Decide(DiceTable table, int seat, DiceLevel level, int liesKnown = 0)
    {
        var hard = level == DiceLevel.Hard;
        var who = Characters[seat];
        var known = seat == Widow ? liesKnown : 0;
        var inPlay = table.InPlay;
        var pretend = random.NextDouble() < who.Bluff * (hard ? 1 : 1.2) ? random.Next(2, 7) : 0;
        var noise = hard ? 0.03 : 0.16;
        double Jitter() => (random.NextDouble() * 2 - 1) * noise;
        var stranger = Tail(Enumerable.Repeat(Match, inPlay).ToArray());

        var bestCost = double.MaxValue;
        var (bestCount, bestFace) = (0, 0);
        for (var face = 2; face <= 6; face++)
        {
            var others = Others(table, seat, face, hard, known);
            var own = table.Matching(seat, face) + (face == pretend ? 2 : 0);
            var min = table.MinCount(face);
            var max = Math.Min(inPlay, table.Standing == null ? inPlay : min + 2);
            for (var count = min; count <= max; count++)
            {
                var holds = At(others, count - own);
                var looks = At(stranger, count);              // How believable it is to everyone else.
                var called = Math.Clamp(1.02 - 1.35 * looks, 0.03, 0.95);
                var cost = called * (1 - holds) + (1 - called) * (0.05 + 0.28 * looks) - who.Bold + Jitter();
                if (cost < bestCost) (bestCost, bestCount, bestFace) = (cost, count, face);
            }
        }

        if (table.Standing is { } bid)
        {
            var callCost = Chance(table, seat, bid.Count, bid.Face, hard, known) + Jitter();
            if (bestCount == 0 || callCost < bestCost) return new Choice(true);
        }

        var truth = Chance(table, seat, bestCount, bestFace);
        var bluffing = bestFace == pretend && truth < 0.6 || truth < 0.33;
        var tell = random.NextDouble() < (bluffing ? hard ? 0.5 : 0.9 : hard ? 0.14 : 0.05);
        return new Choice(false, bestCount, bestFace, bluffing, tell);
    }
}
