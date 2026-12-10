namespace Boomtown;

public enum SquareKind { Lot, Payday, Audit, BoomBust, Toll }

/// <summary>One square of the ring. Corners have no district (-1) and no value.</summary>
public sealed class Square
{
    public int Index;
    public SquareKind Kind;
    public int District = -1;
    public string Name = "";
    public int Value;
    public int Owner;       // 0 = the bank, 1 or 2 = a player.
    public int Level;       // 0..3; only a lot in a complete district gains levels.
    public bool IsLot => Kind == SquareKind.Lot;
}

/// <summary>A Boom/Bust card: its text and what it did, for the game to show.</summary>
public sealed record CardResult(string Title, string Detail, int CashChange, int Moved = -1, int LotTouched = -1);

/// <summary>
/// The rules of Boomtown, with no drawing and no timing: a ring of 28 squares (4 corners, 8 districts
/// of 3 lots), cash, rent, district sets, levels, buyouts, Boom/Bust cards, the rising tide and net
/// worth. Player numbers are 1 and 2.
///
/// The ring runs from Payday (0) at the bottom-right corner along the bottom to Audit (7), up the left
/// side to Boom/Bust (14), along the top to Toll Bridge (21) and down the right side home.
/// </summary>
public sealed class BoomBoard
{
    public const int Squares = 28;
    public const int Districts = 8;
    public const int StartCash = 1500;
    public const int PaydayCash = 200;
    public const int TollCash = 100;
    public const int MaxLevel = 3;
    public const double BuyoutMultiple = 2.5;
    public const double AuctionHigh = 2.0;     // An auction opens at twice the lot's value...
    public const double AuctionLow = 0.3;      // ...and closes, unsold, at 30%.

    private static readonly string[][] LotNames =
    {
        new[] { "PIER", "CRANE YARD", "WHARF" },
        new[] { "MILL ROW", "FOUNDRY", "GASWORKS" },
        new[] { "FLEA MARKET", "BAZAAR", "FISH HALL" },
        new[] { "CANAL ST", "LOCK GATE", "BOATHOUSE" },
        new[] { "OLD TOWN", "CLOCK SQ", "CHAPEL LN" },
        new[] { "THEATRE", "ARCADE", "OPERA HOUSE" },
        new[] { "PARKSIDE", "ROSE GARDEN", "LAKE VIEW" },
        new[] { "HILLTOP", "OBSERVATORY", "SKY TOWER" },
    };

    public static readonly string[] DistrictNames = { "DOCKS", "MILLS", "MARKET", "CANAL", "OLD TOWN", "THEATRES", "PARKS", "HEIGHTS" };

    // Rent multiple by level for a lot in a complete district; a lone lot pays 1x.
    private static readonly int[] SetMultiple = { 2, 5, 8, 12 };

    private readonly Square[] squares = new Square[Squares];
    private readonly int[] cash = { 0, StartCash, StartCash };
    private readonly int[] position = { 0, 0, 0 };
    private readonly int[] laps = new int[3];
    private readonly Random random;
    private readonly List<int> deck = new();

    public BoomBoard(Random? random = null)
    {
        this.random = random ?? new Random();
        for (var i = 0; i < Squares; i++)
        {
            var s = new Square { Index = i };
            if (i % 7 == 0)
            {
                s.Kind = (SquareKind)(1 + i / 7);
                s.Name = s.Kind switch { SquareKind.Payday => "PAYDAY", SquareKind.Audit => "AUDIT", SquareKind.BoomBust => "BOOM/BUST", _ => "TOLL BRIDGE" };
            }
            else
            {
                var side = i / 7;
                var k = i % 7 - 1;                     // 0..5 along the side
                s.District = side * 2 + k / 3;
                var n = k % 3;
                s.Name = LotNames[s.District][n];
                s.Value = 60 + s.District * 20 + n * 10;
            }
            squares[i] = s;
        }
    }

    public Square this[int index] => squares[Mod(index)];
    public IReadOnlyList<Square> All => squares;
    public IEnumerable<Square> Lots => squares.Where(s => s.IsLot);
    public int Cash(int player) => cash[player];
    public int Position(int player) => position[player];
    public int Laps(int player) => laps[player];

    /// <summary>The rising tide: rents grow by 25% each time it rises (every two minutes in play).</summary>
    public int Tide { get; set; }

    public static int Rival(int player) => 3 - player;
    public static int Mod(int i) => (i % Squares + Squares) % Squares;

    public IEnumerable<Square> DistrictLots(int district) => squares.Where(s => s.District == district);

    /// <summary>The player who owns all three lots of the district, or 0.</summary>
    public int SetOwner(int district)
    {
        var owners = DistrictLots(district).Select(s => s.Owner).Distinct().ToList();
        return owners.Count == 1 ? owners[0] : 0;
    }

    public int OwnedIn(int district, int player) => DistrictLots(district).Count(s => s.Owner == player);

    public int Rent(int index)
    {
        var s = this[index];
        if (!s.IsLot || s.Owner == 0) return 0;
        var multiple = SetOwner(s.District) == s.Owner ? SetMultiple[s.Level] : 1;
        var rent = s.Value / 4.0 * multiple * (1 + 0.25 * Tide);
        return RoundTo5(rent);
    }

    public int AuctionPrice(int index, double progress) =>
        Math.Max(5, RoundTo5(this[index].Value * (AuctionHigh + (AuctionLow - AuctionHigh) * Math.Clamp(progress, 0, 1))));

    public int BuyoutPrice(int index)
    {
        var s = this[index];
        return RoundTo5(BuyoutMultiple * (s.Value + s.Level * s.Value / 2.0));
    }

    public int WorthOf(Square s) => s.Value + s.Level * s.Value / 2;

    public int NetWorth(int player) => cash[player] + squares.Where(s => s.Owner == player).Sum(WorthOf);

    public int LotsOwned(int player) => squares.Count(s => s.Owner == player);

    /// <summary>Moves a player forward; returns true if they passed or landed on Payday (and were paid).</summary>
    public bool Move(int player, int steps)
    {
        var from = position[player];
        position[player] = Mod(from + steps);
        if (from + steps < Squares) return false;
        Payday(player);
        return true;
    }

    /// <summary>Moves one square; true if this step reached Payday.</summary>
    public bool Hop(int player)
    {
        position[player] = Mod(position[player] + 1);
        if (position[player] != 0) return false;
        Payday(player);
        return true;
    }

    /// <summary>Paid on passing Payday: cash, a lap, and one level on every lot of each district you hold whole.</summary>
    public List<int> Payday(int player)
    {
        cash[player] += PaydayCash;
        laps[player]++;
        return GrowSets(player);
    }

    /// <summary>Raises every lot of each complete district of <paramref name="player"/> by one level; returns the lots raised.</summary>
    public List<int> GrowSets(int player)
    {
        var raised = new List<int>();
        for (var d = 0; d < Districts; d++)
        {
            if (SetOwner(d) != player) continue;
            foreach (var s in DistrictLots(d))
                if (s.Level < MaxLevel) { s.Level++; raised.Add(s.Index); }
        }
        return raised;
    }

    public bool CanBuy(int player, int price) => cash[player] >= price;

    /// <summary>Buys an unowned lot from the bank. Returns true if it completed a district.</summary>
    public bool Buy(int player, int index, int price)
    {
        var s = this[index];
        if (!s.IsLot || s.Owner != 0) throw new InvalidOperationException($"{s.Name} is not for sale");
        cash[player] -= price;
        s.Owner = player;
        return SetOwner(s.District) == player;
    }

    /// <summary>Takes a rival's lot at the buyout price, levels and all. Returns true if it completed a district.</summary>
    public bool Buyout(int player, int index)
    {
        var s = this[index];
        if (s.Owner != Rival(player)) throw new InvalidOperationException($"{s.Name} is not the rival's");
        var price = BuyoutPrice(index);
        cash[player] -= price;
        cash[s.Owner] += price;
        s.Owner = player;
        return SetOwner(s.District) == player;
    }

    /// <summary>Pays the rent on the square the player stands on. Returns the rent paid.</summary>
    public int PayRent(int player, int index)
    {
        var rent = Rent(index);
        if (rent == 0 || this[index].Owner == player) return 0;
        cash[player] -= rent;
        cash[this[index].Owner] += rent;
        return rent;
    }

    public int Audit(int player)
    {
        var fine = RoundTo5(Math.Max(0, cash[player]) * 0.1);
        cash[player] -= fine;
        return fine;
    }

    public int Toll(int player)
    {
        cash[player] += TollCash;
        cash[Rival(player)] -= TollCash;
        return TollCash;
    }

    public void AddCash(int player, int amount) => cash[player] += amount;

    /// <summary>
    /// If a player is in debt, sells their lots back to the bank at half their worth, cheapest and
    /// unbuilt first, until they're out of it. Returns the lots sold. They're bankrupt if still in debt.
    /// </summary>
    public List<int> Liquidate(int player)
    {
        var sold = new List<int>();
        while (cash[player] < 0)
        {
            var lot = squares.Where(s => s.Owner == player).OrderBy(s => s.Level).ThenBy(s => s.Value).FirstOrDefault();
            if (lot == null) break;
            cash[player] += WorthOf(lot) / 2;
            lot.Owner = 0;
            lot.Level = 0;
            sold.Add(lot.Index);
        }
        // A district that's no longer whole loses its levels.
        foreach (var s in squares.Where(s => s.IsLot && s.Level > 0 && SetOwner(s.District) == 0)) s.Level = 0;
        return sold;
    }

    public bool IsBankrupt(int player) => cash[player] < 0;

    /// <summary>Draws and applies a Boom/Bust card for <paramref name="player"/>.</summary>
    public CardResult DrawCard(int player)
    {
        if (deck.Count == 0)
        {
            deck.AddRange(Enumerable.Range(0, 10));
            for (var i = deck.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (deck[i], deck[j]) = (deck[j], deck[i]);
            }
        }
        var card = deck[^1];
        deck.RemoveAt(deck.Count - 1);
        var rival = Rival(player);
        switch (card)
        {
            case 0:
                cash[player] += 200;
                return new CardResult("WINDFALL", "+$200", 200);
            case 1:
                cash[player] -= 150;
                return new CardResult("TAX BILL", "-$150", -150);
            case 2:
                cash[player] += 100; cash[rival] -= 100;
                return new CardResult("GALA NIGHT", "+$100 RIVAL", 100);
            case 3:
            {
                var levels = squares.Where(s => s.Owner == player).Sum(s => s.Level);
                var bill = 40 * levels;
                cash[player] -= bill;
                return new CardResult("REPAIRS", bill == 0 ? "NONE" : $"-${bill}", -bill);
            }
            case 4:
            {
                var lot = squares.Where(s => s.Owner == player && s.Level < MaxLevel).OrderByDescending(s => s.Value).FirstOrDefault();
                if (lot == null) { cash[player] += 100; return new CardResult("GRANT", "+$100", 100); }
                lot.Level++;
                return new CardResult("GRANT", "FREE LEVEL", 0, LotTouched: lot.Index);
            }
            case 5:
            {
                var lot = squares.Where(s => s.Owner == rival && s.Level > 0).OrderByDescending(s => s.Level * 1000 + s.Value).FirstOrDefault();
                if (lot == null) { cash[player] += 50; return new CardResult("STORM", "MISS +$50", 50); }
                lot.Level--;
                return new CardResult("STORM", "RIVAL LVL -1", 0, LotTouched: lot.Index);
            }
            case 6:
                return new CardResult("FAST LANE", "TO PAYDAY", 0, Moved: 0);
            case 7:
            {
                var lots = LotsOwned(player);
                var amount = 20 * lots;
                cash[player] += amount;
                return new CardResult("DIVIDEND", $"+${amount}", amount);
            }
            case 8:
            {
                var lot = squares.Where(s => s.IsLot && s.Owner == 0).OrderBy(s => s.Value).FirstOrDefault();
                if (lot == null) { cash[player] += 100; return new CardResult("LAND GRAB", "+$100", 100); }
                lot.Owner = player;
                return new CardResult("LAND GRAB", "FREE LOT", 0, LotTouched: lot.Index);
            }
            default:
                cash[1] -= 100; cash[2] -= 100;
                return new CardResult("CRASH", "ALL -$100", -100);
        }
    }

    /// <summary>For tests: put a lot in someone's hands directly.</summary>
    public void Give(int index, int player, int level = 0)
    {
        this[index].Owner = player;
        this[index].Level = level;
    }

    /// <summary>For tests and tools: set cash directly.</summary>
    public void SetCash(int player, int amount) => cash[player] = amount;

    public void SetPosition(int player, int index) => position[player] = Mod(index);

    public static int RoundTo5(double v) => (int)Math.Round(v / 5.0) * 5;
}
