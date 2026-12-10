using Core.Cards;

namespace Poker;

public enum Street { Preflop, Flop, Turn, River, Showdown }

public enum HoldemMove { Fold, Check, Call, Bet, Raise, AllIn }

/// <summary>One thing a player did, for the game to show.</summary>
public readonly record struct HoldemAction(int Seat, HoldemMove Move, int Amount);

/// <summary>
/// Heads-up no-limit Texas Hold'em rules. Seat 0 is the player, seat 1 the computer. The button
/// posts the small blind and acts first before the flop, last after it. A raise must be at least the
/// last bet or raise (unless it's all in). A bet nobody could match is handed back when the round
/// ends. When either player is all in and the bets are level, the rest of the board is dealt with
/// no more betting.
/// </summary>
public sealed class HoldemTable
{
    public readonly int[] Stack = new int[2];
    public readonly int[] Bet = new int[2];          // In front of each player this street.
    public readonly int[] Invested = new int[2];     // Put in this hand, all streets.
    public readonly List<PlayingCard>[] Hole = { new(), new() };
    public readonly List<PlayingCard> Board = new();
    private readonly bool[] acted = new bool[2];
    private Shoe shoe = null!;

    public HoldemTable(int startingStack)
    {
        Stack[0] = Stack[1] = startingStack;
    }

    public int Button { get; private set; } = 1;
    public int SmallBlind { get; private set; }
    public int BigBlind { get; private set; }
    public Street Street { get; private set; }
    public int ToAct { get; private set; } = -1;
    /// <summary>Chips gathered from finished streets.</summary>
    public int Pot { get; private set; }
    public int LastRaise { get; private set; }
    public int Folded { get; private set; } = -1;
    public bool HandOver { get; private set; } = true;
    /// <summary>Set once the hand is over: the seat that won (or -1 for a split pot) and how much each took.</summary>
    public int Winner { get; private set; } = -1;
    public readonly int[] Won = new int[2];

    public int TotalPot => Pot + Bet[0] + Bet[1];
    public int CurrentBet => Math.Max(Bet[0], Bet[1]);
    public int ToCall(int seat) => Math.Min(CurrentBet - Bet[seat], Stack[seat]);
    public bool IsAllIn(int seat) => Stack[seat] == 0 && Invested[seat] > 0;
    public static int Rival(int seat) => 1 - seat;

    /// <summary>The smallest total bet a raise (or opening bet) can make this street.</summary>
    public int MinRaiseTo(int seat) => Math.Min(CurrentBet + Math.Max(LastRaise, BigBlind), Stack[seat] + Bet[seat]);

    /// <summary>The most this seat can have in front of it: everything.</summary>
    public int MaxRaiseTo(int seat) => Stack[seat] + Bet[seat];

    public bool CanCheck(int seat) => ToCall(seat) == 0;

    /// <summary>A raise is possible when you have chips beyond the call and the rival can still respond.</summary>
    public bool CanRaise(int seat) => Stack[seat] > ToCall(seat) && Stack[Rival(seat)] > 0;

    /// <summary>Starts a hand: moves the button, posts the blinds, deals two cards each.</summary>
    public void StartHand(Shoe newShoe, int smallBlind, int bigBlind)
    {
        shoe = newShoe;
        SmallBlind = smallBlind;
        BigBlind = bigBlind;
        Button = Rival(Button);
        Board.Clear();
        Hole[0].Clear();
        Hole[1].Clear();
        Pot = 0;
        Bet[0] = Bet[1] = 0;
        Invested[0] = Invested[1] = 0;
        Won[0] = Won[1] = 0;
        Folded = -1;
        Winner = -1;
        HandOver = false;
        Street = Street.Preflop;
        Post(Button, smallBlind);
        Post(Rival(Button), bigBlind);
        LastRaise = bigBlind;
        // Dealt one at a time, starting left of the button (heads-up: the big blind).
        for (var round = 0; round < 2; round++)
        {
            Hole[Rival(Button)].Add(shoe.Draw());
            Hole[Button].Add(shoe.Draw());
        }
        acted[0] = acted[1] = false;
        ToAct = Button;
        if (BettingDone()) ToAct = -1;
    }

    private void Post(int seat, int amount)
    {
        amount = Math.Min(amount, Stack[seat]);
        Stack[seat] -= amount;
        Bet[seat] += amount;
        Invested[seat] += amount;
    }

    /// <summary>
    /// The seat to act does something. For Bet and Raise, <paramref name="raiseTo"/> is the total in
    /// front of them afterwards (clamped to what's allowed). Returns what actually happened.
    /// </summary>
    public HoldemAction Act(HoldemMove move, int raiseTo = 0)
    {
        var seat = ToAct;
        if (seat < 0 || HandOver) throw new InvalidOperationException("Nobody is to act.");
        HoldemAction done;
        switch (move)
        {
            case HoldemMove.Fold when ToCall(seat) > 0:
                Folded = seat;
                done = new HoldemAction(seat, HoldemMove.Fold, 0);
                break;
            case HoldemMove.Fold:
            case HoldemMove.Check:
            case HoldemMove.Call:
                var call = ToCall(seat);
                Post(seat, call);
                done = new HoldemAction(seat, call == 0 ? HoldemMove.Check : Stack[seat] == 0 ? HoldemMove.AllIn : HoldemMove.Call, call);
                break;
            default:
                if (!CanRaise(seat)) goto case HoldemMove.Call;
                var to = move == HoldemMove.AllIn ? MaxRaiseTo(seat) : Math.Clamp(raiseTo, MinRaiseTo(seat), MaxRaiseTo(seat));
                var before = CurrentBet;
                Post(seat, to - Bet[seat]);
                if (Bet[seat] - before >= LastRaise) LastRaise = Bet[seat] - before;
                acted[Rival(seat)] = false;
                var kind = Stack[seat] == 0 ? HoldemMove.AllIn : before == 0 ? HoldemMove.Bet : HoldemMove.Raise;
                done = new HoldemAction(seat, kind, Bet[seat]);
                break;
        }
        acted[seat] = true;

        if (Folded >= 0)
        {
            EndHand(Rival(Folded));
            return done;
        }
        if (BettingDone())
        {
            ToAct = -1;
            return done;
        }
        ToAct = Rival(seat);
        return done;
    }

    private bool BettingDone()
    {
        if (Bet[0] == Bet[1] && acted[0] && acted[1]) return true;
        // Someone all in: once the other has put in at least as much, there's nothing left to decide.
        for (var s = 0; s < 2; s++)
            if (Stack[s] == 0 && Bet[Rival(s)] >= Bet[s]) return true;
        return false;
    }

    /// <summary>True when the street's betting is over and the game should move on (<see cref="NextStreet"/>).</summary>
    public bool StreetDone => !HandOver && ToAct < 0;

    /// <summary>No more betting this hand: someone is all in.</summary>
    public bool RunningOut => Stack[0] == 0 || Stack[1] == 0;

    /// <summary>
    /// Ends the street: hands back any bet nobody could match, gathers the bets into the pot, and
    /// deals the next street (or settles the showdown). Returns the cards dealt.
    /// </summary>
    public List<PlayingCard> NextStreet()
    {
        // An uncalled bet goes back.
        var hi = Bet[0] > Bet[1] ? 0 : 1;
        var extra = Bet[hi] - Bet[Rival(hi)];
        if (extra > 0)
        {
            Bet[hi] -= extra;
            Invested[hi] -= extra;
            Stack[hi] += extra;
        }
        Pot += Bet[0] + Bet[1];
        Bet[0] = Bet[1] = 0;
        LastRaise = BigBlind;
        acted[0] = acted[1] = false;

        var dealt = new List<PlayingCard>();
        if (Street == Street.River)
        {
            Street = Street.Showdown;
            Showdown();
            return dealt;
        }
        Street++;
        var count = Street == Street.Flop ? 3 : 1;
        shoe.Draw();    // Burn one.
        for (var i = 0; i < count; i++) dealt.Add(shoe.Draw());
        Board.AddRange(dealt);
        // After the flop the big blind acts first; nobody acts if anyone is all in.
        ToAct = RunningOut ? -1 : Rival(Button);
        return dealt;
    }

    public PokerValue Value(int seat) => PokerHand.Best(Hole[seat].Concat(Board).ToList());

    private void Showdown()
    {
        var a = Value(0).Score;
        var b = Value(1).Score;
        EndHand(a > b ? 0 : b > a ? 1 : -1);
    }

    private void EndHand(int winner)
    {
        Pot += Bet[0] + Bet[1];
        Bet[0] = Bet[1] = 0;
        Winner = winner;
        if (winner >= 0)
        {
            Won[winner] = Pot;
            Stack[winner] += Pot;
        }
        else
        {
            // Split: the odd chip goes to the player out of position (the big blind).
            var half = Pot / 2;
            Won[Button] = half;
            Won[Rival(Button)] = Pot - half;
            Stack[Button] += half;
            Stack[Rival(Button)] += Pot - half;
        }
        Pot = 0;
        ToAct = -1;
        HandOver = true;
    }
}
