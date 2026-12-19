using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Sounds;

namespace Boomtown;

public enum BoomtownMode
{
    /// <summary>Two players, facing each other across the box.</summary>
    Versus,
    /// <summary>Player 1 against the computer, whose half of the screen faces player 1.</summary>
    VsComputer,
}

public enum BoomPhase { Intro, Roll, Rolling, Moving, Auction, Buyout, Card, Pause, Tally, Over }

/// <summary>
/// Boomtown: a fast property-trading game for two, over in eight minutes.
///
/// The ring of 28 squares runs round the edge of the panel: 8 districts of 3 lots and 4 corners
/// (Payday, Audit, Boom/Bust, Toll Bridge). Each player's half of the middle faces them and shows
/// their cash, the clock and what's happening; the dice and the auction meter sit between.
///
/// The turn: Green rolls (it rolls itself after a few seconds), the token hops round, and the square
/// decides what happens:
///   - An empty lot is auctioned at once. The price starts at twice its value and falls; whoever hits
///     Red first buys it at that price. The player who landed gets a head start; the other can snipe.
///   - A rival's lot charges rent. Then, for a moment, Yellow takes it from them at 2.5x its worth.
///   - Owning all three lots of a district multiplies their rent, and each time you pass Payday every
///     lot of a district you hold gains a level, up to three.
///   - Audit takes 10% of your cash; Toll Bridge takes $100 from your rival; Boom/Bust draws a card.
/// Every two minutes the tide rises and all rents grow by a quarter. When the eight minutes are up the
/// turn finishes and the richest player, counting cash and lots, wins. Running out of money sells your
/// lots back to the bank at half; with nothing left to sell, you're bankrupt and lose.
///
/// Runs in fixed 30-per-second steps timed by a clock, like Tic Tac Toe and Othello.
/// </summary>
public partial class BoomtownGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed, IHoldYellowToPause
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    // Timing, in steps.
    private const int IntroSteps = 100;
    private const int AutoRollSteps = 6 * StepsPerSecond;
    private const int TumbleSteps = 16;
    private const int HopSteps = 4;
    public const int AuctionSteps = 120;
    public const int HeadStartSteps = 15;
    private const int BuyoutSteps = 75;
    private const int CardSteps = 60;
    private const int TideEverySteps = 2 * 60 * StepsPerSecond;
    private const int TallySteps = 120;
    private const int OverSteps = 150;

    private readonly BoomtownMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly BoomAi ai;
    private readonly int gameSteps;
    private readonly Seat[] seats = { null!, new(), new() };

    // Effects. Particles, rings, shake and flash are in screen coordinates; each player's pop-ups are
    // in that player's own coordinates.
    private readonly Particles particles = new(gravity: 0.04f);
    private readonly FloatingText[] pops = { null!, new(), new() };
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly List<Ring> rings = new();
    private readonly int[] lotFlashUntil = new int[BoomBoard.Squares];
    private readonly Color[] lotFlashColor = new Color[BoomBoard.Squares];
    private readonly int[] lotBuiltAt = Enumerable.Repeat(-100, BoomBoard.Squares).ToArray();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private int playedSteps;            // Steps of play so far, for the clock and the tide.
    private int nextTideAt = TideEverySteps;
    private int tideAt = -1000;
    private int pauseUntil;
    private Action? afterPause;
    private int winner;
    private string endReason = "";

    // The turn.
    private readonly int[] dice = { 1, 1 };
    private readonly int[] shownDice = { 1, 1 };
    private int hopsLeft;
    private int nextHopAt;
    private int auctionLot = -1;
    private int auctionPrice;
    private int aiBidAt = -1;
    private int buyoutLot = -1;
    private int aiDecideAt;
    private CardResult? card;
    private int computerRollAt;
    private readonly int[] hopFrom = new int[3];
    private readonly int[] hopAt = { 0, -100, -100 };

    private sealed class Seat
    {
        public bool GreenWas = true, RedWas = true, YellowWas = true;
        public bool Roll, Bid, Take;
        public string LineA = "", LineB = "";
        public Color ColorA = Color.White, ColorB = Color.White;
        public int LineAt;
        public double ShownCash = BoomBoard.StartCash;
        public int CashMoodUntil;
        public bool CashUp;
        public (bool R, bool G, bool Y)? LightShown;
        public int LightWrittenAt = int.MinValue;
    }

    /// <param name="gameSeconds">How long play lasts before the final tally (tests shorten it).</param>
    public BoomtownGame(BoomtownMode mode = BoomtownMode.Versus, Func<double>? clockMs = null, Random? random = null,
        int gameSeconds = 8 * 60)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        ai = new BoomAi(new Random(this.random.Next()));
        Board = new BoomBoard(new Random(this.random.Next()));
        gameSteps = gameSeconds * StepsPerSecond;
        Phase = BoomPhase.Intro;
        Active = 1;
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public BoomBoard Board { get; }
    public BoomPhase Phase { get; private set; }
    public int Active { get; private set; }
    public int Steps => step;
    public int Turns { get; private set; }
    public int AuctionLot => Phase == BoomPhase.Auction ? auctionLot : -1;
    public int AuctionPrice => auctionPrice;
    public int Winner => winner;
    public int Sales { get; private set; }
    public int Snipes { get; private set; }
    public int Buyouts { get; private set; }
    public int RentsPaid { get; private set; }
    public int TimeLeftSteps => Math.Max(0, gameSteps - playedSteps);
    public bool IsComputer(int player) => mode == BoomtownMode.VsComputer && player == 2;
    public bool CanRoll(int player) => Phase == BoomPhase.Roll && Active == player && !IsComputer(player);
    public bool CanBid(int player) => Phase == BoomPhase.Auction && !IsComputer(player) && Board.CanBuy(player, auctionPrice) &&
                                      (player == Active || step - phaseAt >= HeadStartSteps);
    public bool CanTake(int player) => Phase == BoomPhase.Buyout && Active == player && !IsComputer(player);

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    // Player 2 sits at the far end; Boomtown has no stick moves, so their console is used as it is.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (!IsComputer(2)) PlayerInput(2, console);
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        var bid = CanBid(player);
        var roll = CanRoll(player);
        var take = CanTake(player) && Board.Cash(player) >= Board.BuyoutPrice(buyoutLot);
        // Only read a controller when it can do something: each read is a slow I2C transfer.
        if (bid || roll || take || Phase == BoomPhase.Auction)
        {
            var buttons = console.ReadButtons();
            var green = buttons.IsGreenPushed();
            var red = buttons.IsRedPushed();
            var yellow = buttons.IsYellowPushed();
            if (green && !seat.GreenWas && roll) seat.Roll = true;
            if (red && !seat.RedWas && bid) seat.Bid = true;
            if (yellow && !seat.YellowWas && take) seat.Take = true;
            seat.GreenWas = green;
            seat.RedWas = red;
            seat.YellowWas = yellow;
        }

        // Lights say what a press would do; written when they change, or every half second.
        var blink = step / 6 % 2 == 0;
        var lights = (R: bid && (player == Active || blink || auctionPrice <= Board[auctionLot].Value), G: roll, Y: take);
        if (lights == seat.LightShown && step - seat.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: false, yellow: lights.Y);
        seat.LightShown = lights;
        seat.LightWrittenAt = step;
    }

    // ---------- Update ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - StepMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var steps = (int)Math.Round(accumulatedMs / StepMs);
        accumulatedMs -= steps * StepMs;
        for (var i = 0; i < Math.Min(steps, 3); i++) Step();
    }

    private void Step()
    {
        step++;
        if (hitStop.Consume()) return;
        flash.Update();
        particles.Update();
        pops[1].Update();
        pops[2].Update();
        shake.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        for (var p = 1; p <= 2; p++)
        {
            var seat = seats[p];
            var target = Board.Cash(p);
            var diff = target - seat.ShownCash;
            seat.ShownCash = Math.Abs(diff) < 3 ? target : seat.ShownCash + diff * 0.18;
        }

        if (Phase is not (BoomPhase.Intro or BoomPhase.Tally or BoomPhase.Over))
        {
            playedSteps++;
            if (playedSteps >= nextTideAt && playedSteps < gameSteps) RiseTide();
        }

        switch (Phase)
        {
            case BoomPhase.Intro:
                if (step - phaseAt >= IntroSteps) StartTurn(1);
                break;
            case BoomPhase.Roll:
                RollStep();
                break;
            case BoomPhase.Rolling:
                if ((step - phaseAt) % 2 == 0)
                {
                    shownDice[0] = 1 + random.Next(6);
                    shownDice[1] = 1 + random.Next(6);
                }
                if (step - phaseAt >= TumbleSteps) DiceLand();
                break;
            case BoomPhase.Moving:
                if (step >= nextHopAt) Hop();
                break;
            case BoomPhase.Auction:
                AuctionStep();
                break;
            case BoomPhase.Buyout:
                BuyoutStep();
                break;
            case BoomPhase.Card:
                if (step - phaseAt == CardSteps / 2) ApplyCard();
                if (step - phaseAt >= CardSteps) AfterCard();
                break;
            case BoomPhase.Pause:
                if (step >= pauseUntil && !particles.Flinging)
                {
                    var next = afterPause;
                    afterPause = null;
                    next?.Invoke();
                }
                break;
            case BoomPhase.Tally:
                if (step - phaseAt == TallySteps) Crown();
                if (step - phaseAt >= TallySteps + OverSteps) Finish();
                else if (step - phaseAt > TallySteps && step % 9 == 0 && winner != 0) Firework();
                break;
        }
        foreach (var s in seats.Skip(1)) s.Roll = s.Bid = s.Take = false;
    }

    private void SetPhase(BoomPhase phase)
    {
        Phase = phase;
        phaseAt = step;
    }

    private void Pause(int steps, Action then)
    {
        SetPhase(BoomPhase.Pause);
        pauseUntil = step + steps;
        afterPause = then;
    }

    // ---------- The turn ----------

    private void StartTurn(int player)
    {
        Active = player;
        Turns++;
        SetPhase(BoomPhase.Roll);
        computerRollAt = step + 14 + random.Next(12);
        Say(player, IsComputer(player) ? "MY TURN" : "ROLL!", Gold, IsComputer(player) ? "" : "PRESS GREEN", Dim(Gold, 0.6f));
        Say(BoomBoard.Rival(player), IsComputer(player) ? "CPU ROLLS" : "RIVAL ROLLS", Grey, "", Grey);
    }

    private void RollStep()
    {
        var seat = seats[Active];
        if (IsComputer(Active) ? step >= computerRollAt : seat.Roll || step - phaseAt >= AutoRollSteps) Roll();
    }

    private void Roll()
    {
        dice[0] = 1 + random.Next(6);
        dice[1] = 1 + random.Next(6);
        SetPhase(BoomPhase.Rolling);
        Sfx.Play(BoomtownSounds.Dice);
        Puff(32, 32, Color.White, 10, 0.9f);
    }

    private void DiceLand()
    {
        shownDice[0] = dice[0];
        shownDice[1] = dice[1];
        Sfx.Play(Sfx.Click);
        var total = dice[0] + dice[1];
        rings.Add(new Ring(32, 32, 1.4f, 12) { Color = PlayerColor(Active), AltColor = Dim(PlayerColor(Active), 0.4f) });
        Say(Active, $"ROLLED {total}", PlayerColor(Active), "", Gold);
        StartHops(total);
    }

    private void StartHops(int count)
    {
        hopsLeft = count;
        nextHopAt = step + HopSteps;
        SetPhase(BoomPhase.Moving);
    }

    private void Hop()
    {
        var p = Active;
        hopFrom[p] = Board.Position(p);
        hopAt[p] = step;
        var payday = Board.Hop(p);
        Sfx.Play(Sfx.Step, 1.2f);
        hopsLeft--;
        nextHopAt = step + HopSteps;
        var (x, y) = Centre(Board.Position(p));
        particles.Add(x, y, 0, -0.2f, Dim(PlayerColor(p), 0.5f), 8);
        if (payday) PaydayFx(p);
        if (hopsLeft <= 0) Land();
    }

    private void PaydayFx(int p)
    {
        Sfx.Play(Sfx.Coin);
        var (x, y) = Centre(0);
        particles.Burst(x - 3, y - 3, 6, 6, Gold, 14);
        Fling(x, y, CashPoint(p), Gold, 8);
        Pop(p, $"+{BoomBoard.PaydayCash}", Gold);
        rings.Add(new Ring(x, y, 1.2f, 10) { Color = Gold, AltColor = Dim(Gold, 0.4f) });
        // Payday also built up every district they hold whole (the board already did it).
        foreach (var s in Board.Lots.Where(s => s.Owner == p && Board.SetOwner(s.District) == p && s.Level > 0))
        {
            if (lotBuiltAt[s.Index] == step) continue;
            lotBuiltAt[s.Index] = step;
            var (lx, ly) = Centre(s.Index);
            particles.Burst(lx - 2, ly - 2, 4, 4, Color.White, 5);
        }
        if (Board.Lots.Any(s => s.Owner == p && Board.SetOwner(s.District) == p))
            Say(p, "PAYDAY", Gold, "BUILT UP!", Color.White);
    }

    private void Land()
    {
        var p = Active;
        var index = Board.Position(p);
        var s = Board[index];
        FlashLot(index, PlayerColor(p), 10);
        switch (s.Kind)
        {
            case SquareKind.Payday:
                Say(p, "PAYDAY", Gold, "+$200", Gold);
                Pause(30, EndTurn);
                break;
            case SquareKind.Audit:
            {
                var fine = Board.Audit(p);
                Sfx.Play(Sfx.PowerDown);
                Say(p, "AUDIT!", Red, $"-${fine}", Red);
                Say(BoomBoard.Rival(p), "AUDITED", Grey, $"-${fine}", Grey);
                Fling(CashPoint(p).X, CashPoint(p).Y, Centre(index), Red, 6);
                shake.Start(6, 1);
                Pause(40, EndTurn);
                break;
            }
            case SquareKind.Toll:
            {
                var r = BoomBoard.Rival(p);
                Board.Toll(p);
                Sfx.Play(Sfx.Coin);
                Say(p, "TOLL BRIDGE", Cyan, $"+${BoomBoard.TollCash}", Gold);
                Say(r, "TOLL BRIDGE", Grey, $"-${BoomBoard.TollCash}", Red);
                Fling(CashPoint(r).X, CashPoint(r).Y, CashPoint(p), Gold, 8);
                Pause(45, () => Settle(EndTurn));
                break;
            }
            case SquareKind.BoomBust:
                card = null;
                SetPhase(BoomPhase.Card);
                Sfx.Play(Sfx.Card);
                Say(p, "BOOM/BUST", Purple, "...", Purple);
                Say(BoomBoard.Rival(p), "BOOM/BUST", Purple, "...", Purple);
                break;
            default:
                if (s.Owner == 0) StartAuction(index);
                else if (s.Owner == p)
                {
                    Say(p, s.Name, DistrictColor(s.District), "YOURS", PlayerColor(p));
                    Pause(24, EndTurn);
                }
                else ChargeRent(index);
                break;
        }
    }

    private void EndTurn()
    {
        if (CheckBankrupt()) return;
        if (playedSteps >= gameSteps)
        {
            StartTally("TIME!");
            return;
        }
        StartTurn(BoomBoard.Rival(Active));
    }

    // ---------- Auctions ----------

    private void StartAuction(int index)
    {
        auctionLot = index;
        auctionPrice = Board.AuctionPrice(index, 0);
        aiBidAt = -1;
        SetPhase(BoomPhase.Auction);
        Sfx.Play(Sfx.Pickup, 0.7f);
        var s = Board[index];
        var c = DistrictColor(s.District);
        Say(1, s.Name, c, "", Color.White);
        Say(2, s.Name, c, "", Color.White);
        var (x, y) = Centre(index);
        rings.Add(new Ring(x, y, 1.0f, 9) { Color = c, AltColor = Dim(c, 0.4f) });
    }

    private void AuctionStep()
    {
        var t = step - phaseAt;
        auctionPrice = Board.AuctionPrice(auctionLot, t / (double)AuctionSteps);

        // Lander first: on a tie the player who landed there gets it.
        foreach (var p in new[] { Active, BoomBoard.Rival(Active) })
        {
            if (IsComputer(p))
            {
                if (p != Active && t < HeadStartSteps) continue;
                var want = ai.Valuation(Board, p, auctionLot);
                if (auctionPrice <= want && Board.CanBuy(p, auctionPrice))
                {
                    if (aiBidAt < 0) aiBidAt = step + ai.ReactionSteps();
                    if (step >= aiBidAt) { Sold(p); return; }
                }
            }
            else if (seats[p].Bid && CanBid(p))
            {
                Sold(p);
                return;
            }
        }

        if (t > 0 && t % 10 == 0)
        {
            var (x, y) = Centre(auctionLot);
            particles.Add(x, y, 0, -0.3f, Dim(DistrictColor(Board[auctionLot].District), 0.7f), 10);
        }
        if (t >= AuctionSteps)
        {
            Sfx.Play(Sfx.Miss, 0.7f);
            Say(1, "NO SALE", Grey, Board[auctionLot].Name, Grey);
            Say(2, "NO SALE", Grey, Board[auctionLot].Name, Grey);
            Pause(30, EndTurn);
        }
    }

    private void Sold(int buyer)
    {
        var index = auctionLot;
        var price = auctionPrice;
        var s = Board[index];
        var set = Board.Buy(buyer, index, price);
        Sales++;
        Sfx.Play(BoomtownSounds.Cash, pitch: IsComputer(buyer) ? 0.9f : 1);
        var rival = BoomBoard.Rival(buyer);
        var sniped = buyer != Active;
        if (sniped) Snipes++;
        var (x, y) = Centre(index);
        Fling(CashPoint(buyer).X, CashPoint(buyer).Y, (x, y), Gold, Math.Clamp(price / 25, 4, 14));
        rings.Add(new Ring(x, y, 1.3f, 14) { Color = PlayerColor(buyer), AltColor = Dim(PlayerColor(buyer), 0.4f) });
        particles.Burst(x - 3, y - 3, 6, 6, PlayerColor(buyer), 12);
        flash.Start(2, Dim(PlayerColor(buyer), 0.25f));
        hitStop.Trigger(3);
        FlashLot(index, Color.White, 12);
        if (sniped)
        {
            Say(buyer, "SNIPED IT!", PlayerColor(buyer), $"${price}", Gold);
            Say(rival, "SNIPED!", Red, $"{s.Name}", Grey);
            shake.Start(8, 1, sidewaysOnly: true);
        }
        else
        {
            Say(buyer, "SOLD!", PlayerColor(buyer), $"${price}", Gold);
            Say(rival, "SOLD", Grey, $"${price}", Grey);
        }
        Pause(set ? 30 : 36, () =>
        {
            if (set) DistrictComplete(buyer, s.District, EndTurn);
            else EndTurn();
        });
    }

    private void DistrictComplete(int player, int district, Action then)
    {
        var c = DistrictColor(district);
        Sfx.Play(Sfx.LevelUp, 0.8f);
        foreach (var s in Board.DistrictLots(district))
        {
            var (x, y) = Centre(s.Index);
            rings.Add(new Ring(x, y, 1.1f, 16) { Color = c, AltColor = PlayerColor(player) });
            particles.Burst(x - 3, y - 3, 6, 6, c, 10);
            FlashLot(s.Index, c, 40);
        }
        flash.Start(3, Dim(c, 0.3f));
        shake.Start(10, 1);
        hitStop.Trigger(5);
        Say(player, "DISTRICT!", c, BoomBoard.DistrictNames[district], PlayerColor(player));
        Say(BoomBoard.Rival(player), "RIVAL SET!", Red, BoomBoard.DistrictNames[district], c);
        Pause(55, then);
    }

    // ---------- Rent and buyouts ----------

    private void ChargeRent(int index)
    {
        var p = Active;
        var s = Board[index];
        var owner = s.Owner;
        var rent = Board.PayRent(p, index);
        RentsPaid++;
        Sfx.Play(BoomtownSounds.Rent);
        var c = DistrictColor(s.District);
        Say(p, $"RENT ${rent}", Red, s.Name, c);
        Say(owner, $"RENT +${rent}", PlayerColor(owner), s.Name, c);
        Fling(CashPoint(p).X, CashPoint(p).Y, CashPoint(owner), Gold, Math.Clamp(rent / 20, 3, 18));
        if (rent >= 200)
        {
            shake.Start(12, rent >= 400 ? 2 : 1);
            flash.Start(2, Dim(Red, 0.3f));
        }
        Pause(28, () => Settle(() =>
        {
            if (Board[index].Owner == owner && Board.Cash(p) >= Board.BuyoutPrice(index))
                StartBuyout(index);
            else EndTurn();
        }));
    }

    private void StartBuyout(int index)
    {
        buyoutLot = index;
        SetPhase(BoomPhase.Buyout);
        aiDecideAt = step + 15 + random.Next(15);
        var price = Board.BuyoutPrice(index);
        Say(Active, "TAKE IT?", Gold, $"YEL ${price}", Gold);
        Say(BoomBoard.Rival(Active), "BUYOUT?", Grey, $"${price}", Grey);
    }

    private void BuyoutStep()
    {
        var p = Active;
        var take = IsComputer(p) ? step == aiDecideAt && ai.WantsBuyout(Board, p, buyoutLot) : seats[p].Take;
        if (take && Board.Cash(p) >= Board.BuyoutPrice(buyoutLot))
        {
            TakeOver(p, buyoutLot);
            return;
        }
        if (step - phaseAt >= BuyoutSteps || IsComputer(p) && step > aiDecideAt) EndTurn();
    }

    private void TakeOver(int p, int index)
    {
        var s = Board[index];
        var old = s.Owner;
        var price = Board.BuyoutPrice(index);
        var (x, y) = Centre(index);
        var (tx, ty) = TileRect(index);
        particles.Shatter(tx, ty, 6, 6, PlayerColor(old));
        var set = Board.Buyout(p, index);
        Buyouts++;
        Sfx.Play(Sfx.Hit);
        Sfx.Play(BoomtownSounds.Cash);
        Fling(CashPoint(p).X, CashPoint(p).Y, CashPoint(old), Gold, 12);
        rings.Add(new Ring(x, y, 1.5f, 18) { Color = PlayerColor(p), AltColor = Red });
        shake.Start(12, 2);
        hitStop.Trigger(4);
        flash.Start(3, Dim(PlayerColor(p), 0.3f));
        FlashLot(index, PlayerColor(p), 20);
        Say(p, "TAKEN!", PlayerColor(p), $"-${price}", Red);
        Say(old, "BOUGHT OUT", Red, $"+${price}", Gold);
        Pause(40, () =>
        {
            if (set) DistrictComplete(p, s.District, EndTurn);
            else EndTurn();
        });
    }

    // ---------- Cards ----------

    private void ApplyCard()
    {
        var p = Active;
        card = Board.DrawCard(p);
        var good = card.CashChange > 0 || card.CashChange == 0 && card.Title is "GRANT" or "LAND GRAB" or "FAST LANE" or "STORM";
        var c = good ? Gold : Red;
        Sfx.Play(good ? Sfx.PowerUp : Sfx.PowerDown, 0.8f);
        Say(p, card.Title, c, card.Detail, Color.White);
        Say(BoomBoard.Rival(p), card.Title, Purple, card.Detail, Grey);
        var (cx, cy) = Centre(Board.Position(p));
        particles.Burst(cx - 3, cy - 3, 6, 6, Purple, 12);
        if (card.CashChange > 0) Fling(cx, cy, CashPoint(p), Gold, 6);
        if (card.CashChange < 0) Fling(CashPoint(p).X, CashPoint(p).Y, (cx, cy), Red, 6);
        if (card.Title == "GALA NIGHT") Fling(CashPoint(BoomBoard.Rival(p)).X, CashPoint(BoomBoard.Rival(p)).Y, CashPoint(p), Gold, 6);
        if (card.Title == "CRASH") { shake.Start(14, 2); flash.Start(3, Dim(Red, 0.3f)); }
        if (card.LotTouched >= 0)
        {
            var (lx, ly) = Centre(card.LotTouched);
            rings.Add(new Ring(lx, ly, 1.2f, 12) { Color = c, AltColor = Purple });
            FlashLot(card.LotTouched, c, 30);
            lotBuiltAt[card.LotTouched] = step;
        }
    }

    private void AfterCard()
    {
        if (card?.Moved == 0)
        {
            StartHops(BoomBoard.Squares - Board.Position(Active));
            return;
        }
        var touched = card?.LotTouched ?? -1;
        if (touched >= 0 && card!.Title == "LAND GRAB" && Board.SetOwner(Board[touched].District) == Active)
        {
            Settle(() => DistrictComplete(Active, Board[touched].District, EndTurn));
            return;
        }
        Settle(EndTurn);
    }

    // ---------- Money trouble, the tide and the end ----------

    /// <summary>Sells off the lots of anyone in debt, then carries on (or ends the game on a bankruptcy).</summary>
    private void Settle(Action then)
    {
        var sold = false;
        for (var p = 1; p <= 2; p++)
        {
            if (Board.Cash(p) >= 0) continue;
            var lots = Board.Liquidate(p);
            foreach (var i in lots)
            {
                var (tx, ty) = TileRect(i);
                particles.Shatter(tx, ty, 6, 6, PlayerColor(p));
                sold = true;
            }
            if (lots.Count > 0)
            {
                Sfx.Play(Sfx.Break);
                Say(p, "SOLD OFF", Red, $"{lots.Count} LOT{(lots.Count > 1 ? "S" : "")}", Grey);
                shake.Start(10, 1);
            }
        }
        if (CheckBankrupt()) return;
        if (sold) Pause(40, then);
        else then();
    }

    private bool CheckBankrupt()
    {
        if (Phase is BoomPhase.Tally or BoomPhase.Over) return true;
        for (var p = 1; p <= 2; p++)
        {
            if (Board.Cash(p) >= 0) continue;
            if (Board.Liquidate(p).Count > 0 && Board.Cash(p) >= 0) continue;
            StartTally("BANKRUPT", loser: p);
            return true;
        }
        return false;
    }

    private void RiseTide()
    {
        Board.Tide++;
        nextTideAt += TideEverySteps;
        tideAt = step;
        Sfx.Play(Sfx.Bonus, 0.8f);
        flash.Start(3, Dim(Gold, 0.3f));
        Say(1, "BOOM TIMES!", Gold, "RENT +25%", Gold);
        Say(2, "BOOM TIMES!", Gold, "RENT +25%", Gold);
        for (var i = 0; i < BoomBoard.Squares; i++) FlashLotAt(i, Gold, tideAt + i * 2, 8);
    }

    private void StartTally(string reason, int loser = 0)
    {
        endReason = reason;
        var w1 = Board.NetWorth(1);
        var w2 = Board.NetWorth(2);
        winner = loser != 0 ? BoomBoard.Rival(loser) : w1 > w2 ? 1 : w2 > w1 ? 2 : 0;
        SetPhase(BoomPhase.Tally);
        flash.Start(3, Color.FromArgb(40, 40, 50));
        Say(1, reason, Color.White, "", Grey);
        Say(2, reason, Color.White, "", Grey);
    }

    private void Crown()
    {
        for (var p = 1; p <= 2; p++)
        {
            var text = winner == 0 ? "DRAW" : winner == p ? (IsComputer(p) ? "CPU WINS" : "YOU WIN!") : IsComputer(BoomBoard.Rival(p)) ? "CPU WINS" : "YOU LOSE";
            Say(p, text, winner == p ? PlayerColor(p) : winner == 0 ? Color.White : Grey, endReason == "BANKRUPT" ? "BANKRUPT" : "RICHEST WINS", Grey);
        }
        if (winner != 0)
        {
            flash.Start(4, Dim(PlayerColor(winner), 0.4f));
            foreach (var s in Board.Lots.Where(s => s.Owner == winner)) FlashLotAt(s.Index, Color.White, step + s.Index * 2, 10);
        }
        shake.Start(8, 1);
    }

    private void Firework()
    {
        var c = PlayerColor(winner);
        // Over the winner's half, so the loser can still read theirs.
        float x = 12 + random.Next(40), y = winner == 1 ? 38 + random.Next(16) : 9 + random.Next(16);
        for (var i = 0; i < 14; i++)
        {
            var a = i * MathF.PI * 2 / 14;
            particles.Add(x, y, MathF.Cos(a) * 0.9f, MathF.Sin(a) * 0.9f, i % 3 == 0 ? Gold : c, 18);
        }
    }

    private void Finish()
    {
        SetPhase(BoomPhase.Over);
        State = winner switch { 1 => GameOverState.Player1Wins, 2 => GameOverState.Player2Wins, _ => GameOverState.Draw };
    }

    // ---------- Effects helpers ----------

    private void Say(int player, string a, Color ca, string b, Color cb)
    {
        var seat = seats[player];
        seat.LineA = a;
        seat.LineB = b;
        seat.ColorA = ca;
        seat.ColorB = cb;
        seat.LineAt = step;
    }

    private void Pop(int player, string text, Color color) => pops[player].Add(text, 44, 44, color, 30);

    private void Fling(float fromX, float fromY, (float X, float Y) to, Color color, int count)
    {
        particles.Fling(fromX, fromY, to.X, to.Y, color, count, spread: 2, altColor: Color.White);
    }

    private void Puff(float x, float y, Color color, int count, float speed)
    {
        for (var i = 0; i < count; i++)
        {
            var a = random.NextSingle() * MathF.PI * 2;
            var v = speed * (0.4f + random.NextSingle() * 0.6f);
            particles.Add(x, y, MathF.Cos(a) * v, MathF.Sin(a) * v, color, 10 + random.Next(8));
        }
    }

    private void FlashLot(int index, Color color, int steps) => FlashLotAt(index, color, step, steps);

    private void FlashLotAt(int index, Color color, int from, int steps)
    {
        lotFlashColor[index] = color;
        lotFlashUntil[index] = from + steps;
        lotFlashFrom[index] = from;
    }

    private readonly int[] lotFlashFrom = new int[BoomBoard.Squares];
}
