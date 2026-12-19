using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Cards;
using Core.Effects;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace Blackjack;

public enum BlackjackPhase { Shuffle, Bet, Deal, Play, Dealer, Settle, Over }

/// <summary>
/// Blackjack for one player against the dealer, over one shoe of two decks. You start with $100;
/// whatever you hold when the cut card comes out (or when you can't cover the $10 minimum) is your
/// score.
///
/// Controls: on the bet, the stick sets the stake (up/down by 10, right doubles it, left halves it)
/// and Green deals. In a hand, Green hits, Red stands, Blue doubles, Yellow splits. Only the
/// buttons you can use are lit, and the legend at the bottom matches their colours.
///
/// Cards slide out of the shoe (top right, which visibly empties) and turn over; the dealer lifts
/// the hole card to peek under an ace or a ten. Chips sit on the felt as stacks and fly to and from
/// your bankroll. A blackjack rings out in gold; a bust burns red and the chips go up to the dealer.
///
/// Runs in fixed 30-per-second steps timed by a clock.
/// </summary>
public partial class BlackjackGame : IPlayableGameElement, IOwnButtonLights, IHighScoreGame, IClockTimed, IHoldYellowToPause
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    public const int StartChips = 100;
    public const int MinBet = 10;
    public const int Decks = 2;
    public const int CutCards = 30;

    private const int RepeatDelay = 8;
    private const int RepeatEvery = 2;
    private const int FlipSteps = 6;
    private const int ShuffleSteps = 64;

    private readonly Func<double> clockMs;
    private readonly Random random;

    private readonly List<Hand> hands = new();
    private readonly List<List<CardView>> handViews = new();
    private Hand dealer = new();
    private readonly List<CardView> dealerViews = new();
    private readonly List<CardView> discards = new();
    private readonly int[] spot = new int[BlackjackRules.MaxHands];

    private readonly List<(int At, int Order, Action Do)> script = new();
    private int scriptEnd;
    private int scriptOrder;

    // Effects.
    private readonly Particles particles = new(gravity: 0.06f);
    private readonly FloatingText pops = new();
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly List<Ring> rings = new();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private int peekUntil = -1;
    private int shownChips = StartChips;
    private int lastBet = MinBet;
    private string overTitle = "";

    // Input.
    private bool up, down, left, right;
    private bool greenWas = true, redWas = true, blueWas = true, yellowWas = true;
    private bool greenPress, redPress, bluePress, yellowPress;
    private int heldDir, heldSteps;
    private (bool R, bool G, bool B, bool Y)? lightsShown;
    private int lightsWrittenAt = int.MinValue;

    /// <summary>A card on the table: where it is, where it's going, and whether it's face up.</summary>
    private sealed class CardView
    {
        public PlayingCard Card;
        public float X, Y;
        public bool FaceUp;
        public int FlipAt = -1;
        public bool Sideways;
        public int RedUntil = -1;
        public int GlintAt = -1;
    }

    public BlackjackGame(Func<double>? clockMs = null, Random? random = null, Shoe? shoe = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        Shoe = shoe ?? new Shoe(Decks, this.random, CutCards);
        Phase = BlackjackPhase.Shuffle;
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "blackjack-1p";
    public string HighScoreTitle => "BLACKJACK";
    public int FinalScore => Chips;

    // Read-only views, for tests and tools.
    public BlackjackPhase Phase { get; private set; }
    public Shoe Shoe { get; }
    public int Chips { get; private set; } = StartChips;
    public int Bet { get; private set; } = MinBet;
    public int HandsPlayed { get; private set; }
    public IReadOnlyList<Hand> Hands => hands;
    public Hand Dealer => dealer;
    public int Active { get; private set; } = -1;
    public int Steps => step;
    public bool Busy => script.Count > 0;
    /// <summary>True when the player can choose: a bet to deal, or an action on the active hand.</summary>
    public bool Waiting => !Busy && Phase is BlackjackPhase.Bet or BlackjackPhase.Play;
    public bool CanHit => Phase == BlackjackPhase.Play && !Busy && BlackjackRules.CanHit(hands[Active]);
    public bool CanDouble => Phase == BlackjackPhase.Play && !Busy && BlackjackRules.CanDouble(hands[Active], Chips);
    public bool CanSplit => Phase == BlackjackPhase.Play && !Busy && BlackjackRules.CanSplit(hands[Active], hands.Count, Chips);
    public bool CanStand => Phase == BlackjackPhase.Play && !Busy;
    /// <summary>Chips actually on the felt right now (bets not yet settled).</summary>
    public int OnTable => spot.Sum();

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        up = stick.IsUp();
        down = stick.IsDown();
        left = stick.IsLeft();
        right = stick.IsRight();
        Edge(buttons.IsGreenPushed(), ref greenWas, ref greenPress);
        Edge(buttons.IsRedPushed(), ref redWas, ref redPress);
        Edge(buttons.IsBluePushed(), ref blueWas, ref bluePress);
        Edge(buttons.IsYellowPushed(), ref yellowWas, ref yellowPress);

        // Each button lights when pressing it would do something. Written only when that changes,
        // or every half second.
        var lights = Phase switch
        {
            BlackjackPhase.Bet when !Busy => (false, true, false, false),
            BlackjackPhase.Play when !Busy => (true, CanHit, CanDouble, CanSplit),
            BlackjackPhase.Over => (false, step - phaseAt > OverMinSteps, false, false),
            _ => (false, false, false, false),
        };
        if (lights == lightsShown && step - lightsWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: lights.Item1, green: lights.Item2, blue: lights.Item3, yellow: lights.Item4);
        lightsShown = lights;
        lightsWrittenAt = step;
    }

    private static void Edge(bool now, ref bool was, ref bool press)
    {
        if (now && !was) press = true;
        was = now;
    }

    private void ClearPresses() => greenPress = redPress = bluePress = yellowPress = false;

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
        pops.Update();
        shake.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        if (shownChips != Chips) shownChips += Math.Sign(Chips - shownChips) * Math.Max(1, Math.Abs(Chips - shownChips) / 6);
        MoveCards();
        RunScript();

        switch (Phase)
        {
            case BlackjackPhase.Shuffle:
                if (step - phaseAt >= ShuffleSteps) StartBetting();
                break;
            case BlackjackPhase.Bet:
                if (!Busy) BetStep();
                break;
            case BlackjackPhase.Play:
                if (!Busy) PlayStep();
                break;
            case BlackjackPhase.Over:
                if (step - phaseAt > OverMinSteps && greenPress || step - phaseAt > OverMaxSteps) State = GameOverState.EndOfGame;
                break;
        }
        ClearPresses();
    }

    private const int OverMinSteps = 60;
    private const int OverMaxSteps = 300;

    // ---------- The script: timed steps of dealing and settling ----------

    /// <summary>Runs <paramref name="action"/> <paramref name="delay"/> steps after the last thing queued.</summary>
    private void Then(int delay, Action action)
    {
        scriptEnd = Math.Max(scriptEnd, step) + delay;
        script.Add((scriptEnd, scriptOrder++, action));
    }

    private void RunScript()
    {
        while (true)
        {
            var due = script.Where(s => s.At <= step).OrderBy(s => s.At).ThenBy(s => s.Order).FirstOrDefault();
            if (due.Do == null) return;
            script.Remove(due);
            due.Do();
        }
    }

    // ---------- Betting ----------

    private void StartBetting()
    {
        Phase = BlackjackPhase.Bet;
        phaseAt = step;
        Active = -1;
        Bet = Math.Clamp(lastBet, MinBet, Chips / MinBet * MinBet);
        spot[0] = Bet;
        spot[1] = 0;
        heldDir = 0;
    }

    private void BetStep()
    {
        var dir = up ? 1 : down ? -1 : right ? 2 : left ? -2 : 0;
        if (dir != heldDir)
        {
            heldDir = dir;
            heldSteps = 0;
            if (dir != 0) ChangeBet(dir);
        }
        else if (dir is 1 or -1 && ++heldSteps >= RepeatDelay && (heldSteps - RepeatDelay) % RepeatEvery == 0)
        {
            ChangeBet(dir);
        }

        if (greenPress) Deal();
    }

    private void ChangeBet(int dir)
    {
        var max = Chips / MinBet * MinBet;
        var was = Bet;
        Bet = dir switch
        {
            1 => Bet + MinBet,
            -1 => Bet - MinBet,
            2 => Bet * 2,
            _ => Bet / 2 / MinBet * MinBet,
        };
        Bet = Math.Clamp(Bet, MinBet, max);
        spot[0] = Bet;
        if (Bet == was)
        {
            shake.Start(3, 1, sidewaysOnly: true);
            Sfx.Play(Sfx.Error, 0.6f);
            return;
        }
        Sfx.Play(Sfx.Tick, pitch: Bet > was ? 1.1f : 0.9f);
        var (sx, sy) = SpotCentre(0, 1);
        if (Bet > was) particles.Burst(sx - 3, sy - 4, 6, 3, Chips_Color(Bet), 4);
    }

    private static Color Chips_Color(int amount) => Core.Cards.Chips.Top(amount);

    // ---------- Dealing ----------

    private void Deal()
    {
        lastBet = Bet;
        Sfx.Play(Sfx.Coin);
        Chips -= Bet;
        HandsPlayed++;
        hands.Clear();
        handViews.Clear();
        hands.Add(new Hand { Bet = Bet });
        handViews.Add(new List<CardView>());
        spot[0] = Bet;
        dealer = new Hand();
        dealerViews.Clear();
        Phase = BlackjackPhase.Deal;
        phaseAt = step;
        Active = 0;

        Then(2, () => DealTo(0));
        Then(7, () => DealDealer(faceUp: true));
        Then(7, () => DealTo(0));
        Then(7, () => DealDealer(faceUp: false));
        Then(10, AfterDeal);
    }

    private const float ShoeX = 50, ShoeY = 0;

    private CardView NewView(PlayingCard card, bool faceUp, bool sideways = false)
    {
        var v = new CardView { Card = card, X = ShoeX, Y = ShoeY, Sideways = sideways };
        if (faceUp) v.FlipAt = step + 5;
        return v;
    }

    private void DealTo(int hand, bool sideways = false)
    {
        var card = Shoe.Draw();
        var wasCut = Shoe.CutReached && Shoe.Remaining == CutCards;
        Sfx.PlayVaried(Sfx.Card);
        hands[hand].Cards.Add(card);
        handViews[hand].Add(NewView(card, true, sideways));
        if (wasCut) CutCardOut();
    }

    private void DealDealer(bool faceUp)
    {
        var card = Shoe.Draw();
        var wasCut = Shoe.CutReached && Shoe.Remaining == CutCards;
        Sfx.PlayVaried(Sfx.Card, 0.8f);
        dealer.Cards.Add(card);
        dealerViews.Add(NewView(card, faceUp));
        if (wasCut) CutCardOut();
    }

    // The red cut card shows: this is the last hand of the shoe.
    private void CutCardOut()
    {
        pops.Add("LAST HAND", 32, 24, Color.FromArgb(255, 80, 80), 40);
        particles.Burst(52, 1, 9, 4, CardArt.Red, 8);
    }

    private void AfterDeal()
    {
        if (BlackjackRules.DealerPeeks(dealer.Cards[0]))
        {
            // The dealer lifts the hole card's corner to look for blackjack.
            peekUntil = step + 20;
            Then(22, () =>
            {
                if (dealer.Total == 21)
                {
                    RevealHole();
                    pops.Add("DEALER BJ", 32, 22, Color.FromArgb(255, 80, 80), 36);
                    Sfx.Play(Sfx.Miss);
                    shake.Start(8, 1);
                    Then(18, Settle);
                }
                else AfterPeek();
            });
        }
        else AfterPeek();
    }

    private void AfterPeek()
    {
        if (hands[0].IsBlackjack)
        {
            BlackjackFx(0);
            Then(16, RevealHole);
            Then(14, Settle);
            return;
        }
        Phase = BlackjackPhase.Play;
        phaseAt = step;
        Active = 0;
    }

    private void RevealHole()
    {
        if (dealerViews.Count > 1 && dealerViews[1].FlipAt < 0)
        {
            dealerViews[1].FlipAt = step;
            Sfx.Play(Sfx.Click);
        }
    }

    // ---------- Playing ----------

    private void PlayStep()
    {
        if (greenPress && CanHit) Hit();
        else if (bluePress && CanDouble) DoubleDown();
        else if (yellowPress && CanSplit) Split();
        else if (redPress && CanStand) Stand();
        else if (greenPress || bluePress || yellowPress)
        {
            shake.Start(3, 1, sidewaysOnly: true);
            Sfx.Play(Sfx.Error);
        }
    }

    /// <summary>Hit the active hand (for tests and tools, as if Green were pressed).</summary>
    public void Hit()
    {
        if (!CanHit) return;
        DealTo(Active);
        Then(8, AfterCard);
    }

    public void Stand()
    {
        if (!CanStand) return;
        Advance();
    }

    public void DoubleDown()
    {
        if (!CanDouble) return;
        var h = hands[Active];
        Chips -= h.Bet;
        h.Bet *= 2;
        h.Doubled = true;
        Sfx.Play(Sfx.Coin);
        var i = Active;
        var (sx, sy) = SpotCentre(i, hands.Count);
        particles.Fling(8, 2, sx, sy, Chips_Color(h.Bet / 2), 6, () => spot[i] = hands.Count > i ? hands[i].Bet : 0);
        Then(10, () => DealTo(i, sideways: true));
        Then(9, AfterCard);
    }

    public void Split()
    {
        if (!CanSplit) return;
        var h = hands[Active];
        Chips -= h.Bet;
        var aces = h.Cards[0].Rank == 1;
        var second = new Hand { Bet = h.Bet, FromSplit = true, SplitAces = aces };
        second.Cards.Add(h.Cards[1]);
        h.Cards.RemoveAt(1);
        h.FromSplit = true;
        h.SplitAces = aces;
        hands.Insert(Active + 1, second);
        Sfx.Play(Sfx.Coin);
        var views = handViews[Active];
        handViews.Insert(Active + 1, new List<CardView> { views[1] });
        views.RemoveAt(1);
        spot[0] = hands[0].Bet;
        spot[1] = 0;
        var (fx, fy) = SpotCentre(1, 2);
        particles.Fling(8, 2, fx, fy, Chips_Color(h.Bet), 6, () => spot[1] = hands.Count > 1 ? hands[1].Bet : 0);
        pops.Add("SPLIT", 32, 22, Color.FromArgb(255, 210, 63), 24);
        var i = Active;
        if (aces)
        {
            // Split aces: one card each, then it's the dealer's turn.
            Then(12, () => DealTo(i));
            Then(8, () => DealTo(i + 1));
            Then(10, () =>
            {
                hands[i].Done = hands[i + 1].Done = true;
                Active = hands.Count - 1;
                Advance();
            });
            return;
        }
        Then(12, () => DealTo(i));
        Then(8, AfterCard);
    }

    // A card has landed on the active hand: bust, stop at 21, or wait for the next choice.
    private void AfterCard()
    {
        var h = hands[Active];
        if (h.IsBust)
        {
            BustFx(Active);
            Then(16, Advance);
        }
        else if (!BlackjackRules.CanHit(h))
        {
            if (h.Total == 21) TwentyOneFx(Active);
            Then(8, Advance);
        }
    }

    private void Advance()
    {
        if (Active >= 0 && Active < hands.Count) hands[Active].Done = true;
        Active++;
        if (Active < hands.Count)
        {
            var i = Active;
            if (hands[i].Cards.Count < 2)
            {
                Then(6, () => DealTo(i));
                Then(8, AfterCard);
            }
            return;
        }
        Active = -1;
        DealerTurn();
    }

    // ---------- The dealer ----------

    private void DealerTurn()
    {
        Phase = BlackjackPhase.Dealer;
        phaseAt = step;
        Then(6, RevealHole);
        if (hands.All(h => h.IsBust))
        {
            Then(14, Settle);
            return;
        }
        Then(12, DealerNext);
    }

    private void DealerNext()
    {
        if (BlackjackRules.DealerDraws(dealer.Cards))
        {
            DealDealer(faceUp: true);
            Then(13, DealerNext);
            return;
        }
        dealer.Done = true;
        if (dealer.IsBust) DealerBustFx();
        Then(dealer.IsBust ? 22 : 10, Settle);
    }

    // ---------- Settling ----------

    private void Settle()
    {
        Phase = BlackjackPhase.Settle;
        phaseAt = step;
        dealer.Done = true;
        RevealHole();
        for (var i = 0; i < hands.Count; i++)
        {
            var k = i;
            if (hands[k].IsBust)
            {
                hands[k].Result = HandResult.Bust;
                continue;
            }
            Then(k == 0 ? 4 : 24, () => SettleHand(k));
        }
        Then(34, ClearTable);
    }

    private void SettleHand(int i)
    {
        var h = hands[i];
        h.Result = BlackjackRules.Settle(h, dealer);
        var pay = BlackjackRules.Payout(h.Result, h.Bet);
        Chips += pay;
        var (sx, sy) = SpotCentre(i, hands.Count);
        var (cx, _) = HandCentre(i);
        switch (h.Result)
        {
            case HandResult.Blackjack:
            case HandResult.Win:
                pops.Add($"+{pay - h.Bet}", AmountX(i), SpotY - 8, h.Result == HandResult.Blackjack ? Gold : Color.FromArgb(90, 255, 120), 30);
                Sfx.Play(h.Result == HandResult.Blackjack ? Sfx.Bonus : Sfx.Score);
                // The dealer pays onto the stack, then it all comes home.
                particles.Fling(32, 6, sx, sy, Chips_Color(pay - h.Bet), 8, () =>
                {
                    spot[i] = pay;
                    rings.Add(new Ring(sx, sy - 2, 0.9f, 8) { Color = Color.FromArgb(90, 255, 120), AltColor = Color.FromArgb(20, 90, 40) });
                    Then(8, () => SendHome(i));
                });
                break;
            case HandResult.Push:
                Sfx.Play(Sfx.Click);
                Then(6, () => SendHome(i));
                break;
            default:
                pops.Add($"-{h.Bet}", AmountX(i), SpotY - 8, Color.FromArgb(255, 90, 80), 30);
                Sfx.Play(Sfx.Miss);
                TakeChips(i);
                foreach (var v in handViews[i]) v.RedUntil = step + 14;
                break;
        }
    }

    private void SendHome(int i)
    {
        var (sx, sy) = SpotCentre(i, hands.Count);
        var amount = spot[i];
        spot[i] = 0;
        if (amount > 0) particles.Fling(sx, sy - 2, 8, 2, Chips_Color(amount), Math.Min(12, 3 + amount / 20), null, 3,
            Color.FromArgb(255, 210, 63));
    }

    // The dealer rakes the stake in.
    private void TakeChips(int i)
    {
        var (sx, sy) = SpotCentre(i, hands.Count);
        var amount = spot[i];
        spot[i] = 0;
        if (amount > 0) particles.Fling(sx, sy - 2, 32, 1, Chips_Color(amount), Math.Min(10, 3 + amount / 20), null, 3);
    }

    private void ClearTable()
    {
        // Everything slides off to the discard tray on the left.
        foreach (var v in hands.SelectMany((_, i) => handViews[i]).Concat(dealerViews))
        {
            v.FaceUp = v.FaceUp || v.FlipAt >= 0;
            discards.Add(v);
        }
        handViews.Clear();
        dealerViews.Clear();
        Then(12, () =>
        {
            discards.Clear();
            hands.Clear();
            dealer = new Hand();
            if (Chips < MinBet) GameOver("BROKE");
            else if (Shoe.CutReached) GameOver("SHOE DONE");
            else StartBetting();
        });
    }

    private void GameOver(string title)
    {
        overTitle = title;
        Phase = BlackjackPhase.Over;
        phaseAt = step;
        spot[0] = spot[1] = 0;
        if (Chips > StartChips)
        {
            rings.Add(new Ring(32, 34, 1.2f, 34) { Color = Color.FromArgb(255, 210, 63), AltColor = Color.FromArgb(120, 80, 10) });
            particles.Burst(10, 30, 44, 8, Color.FromArgb(255, 210, 63), 30);
        }
        else
        {
            shake.Start(6, 1);
        }
    }

    // Winnings and losses float up beside the stake, away from the totals.
    private float AmountX(int i)
    {
        var (sx, _) = SpotCentre(i, hands.Count);
        return hands.Count <= 1 || i == 1 ? sx + 18 : sx - 12;
    }

    // ---------- Effects ----------

    private void BlackjackFx(int i)
    {
        var (cx, cy) = HandCentre(i);
        var gold = Color.FromArgb(255, 210, 63);
        Sfx.Play(Sfx.Bonus);
        hitStop.Trigger(4);
        flash.Start(3, Color.FromArgb(60, 45, 0));
        rings.Add(new Ring(cx, cy, 1.4f, 28) { Color = gold, AltColor = Color.FromArgb(255, 255, 200) });
        particles.Burst(cx - 10, cy - 6, 20, 10, gold, 26);
        particles.Burst(cx - 8, cy - 4, 16, 6, Color.White, 10);
        foreach (var v in handViews[i]) v.GlintAt = step + 6;
    }

    private void TwentyOneFx(int i)
    {
        var (cx, cy) = HandCentre(i);
        Sfx.Play(Sfx.Match);
        particles.Burst(cx - 8, cy - 6, 16, 4, Color.FromArgb(255, 210, 63), 10);
        foreach (var v in handViews[i]) v.GlintAt = step + 6;
    }

    private void BustFx(int i)
    {
        var (cx, cy) = HandCentre(i);
        shake.Start(8, 1);
        Sfx.Play(Sfx.Miss);
        hitStop.Trigger(3);
        foreach (var v in handViews[i]) v.RedUntil = step + 30;
        particles.Burst(cx - 10, cy - 6, 20, 12, Color.FromArgb(255, 60, 30), 18);
        particles.Burst(cx - 8, cy - 4, 16, 8, Color.FromArgb(255, 160, 40), 10);
        var (sx, sy) = SpotCentre(i, hands.Count);
        pops.Add($"-{hands[i].Bet}", AmountX(i), SpotY - 8, Color.FromArgb(255, 90, 80), 30);
        hands[i].Result = HandResult.Bust;
        TakeChips(i);
    }

    private void DealerBustFx()
    {
        Sfx.Play(Sfx.Score);
        shake.Start(8, 1);
        flash.Start(2, Color.FromArgb(30, 60, 30));
        foreach (var v in dealerViews) v.RedUntil = step + 30;
        var left = DealerLeft();
        particles.Burst(left, 8, Math.Max(10, DealerWidth()), 13, Color.FromArgb(255, 160, 40), 24);
    }
}
