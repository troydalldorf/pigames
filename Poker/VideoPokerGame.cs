using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Cards;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace Poker;

public enum VideoPhase { Bet, Dealing, Hold, Drawing, Paid, Over }

/// <summary>
/// Jacks or Better draw poker, as on a casino machine (the full-pay 9/6 table). You have 30 hands
/// and 100 credits; whatever you finish with is your score.
///
/// Bet 1 to 5 credits (stick up/down; five credits makes a royal flush pay 4000), Green deals five
/// cards. Move along them with the stick: push up to hold one (it lifts and gets a gold bar), down
/// to let it go; Yellow or Blue flip the hold too. Green draws new cards for the rest. A paying hand
/// lights up its row of the pay table.
/// </summary>
public class VideoPokerGame : IPlayableGameElement, IOwnButtonLights, IHighScoreGame, IClockTimed, IHoldYellowToPause
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;
    public const int StartCredits = 100;
    public const int Hands = 30;
    public const int MaxBet = 5;

    private const int CardY = 24;
    private const float DeckX = 27, DeckY = -16;
    private static readonly Color Back = Color.FromArgb(4, 4, 22);
    private static readonly Color Weave = Color.FromArgb(8, 8, 30);

    /// <summary>The pay table, best first: name, the category it pays for, credits per credit bet.</summary>
    public static readonly (string Name, PokerCategory Category, int Pays)[] PayTable =
    {
        ("ROYAL FLUSH", PokerCategory.RoyalFlush, 250),
        ("STR FLUSH", PokerCategory.StraightFlush, 50),
        ("4 OF A KIND", PokerCategory.Quads, 25),
        ("FULL HOUSE", PokerCategory.FullHouse, 9),
        ("FLUSH", PokerCategory.Flush, 6),
        ("STRAIGHT", PokerCategory.Straight, 4),
        ("3 OF A KIND", PokerCategory.Trips, 3),
        ("TWO PAIR", PokerCategory.TwoPair, 2),
        ("JACKS+", PokerCategory.Pair, 1),
    };

    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Func<Shoe> newDeck;
    private Shoe deck = null!;
    private readonly TableCard?[] slots = new TableCard?[5];
    private readonly List<TableCard> leaving = new();
    private readonly bool[] held = new bool[5];

    private readonly List<(int At, int Order, Action Do)> script = new();
    private int scriptEnd, scriptOrder;

    private readonly Particles particles = new(gravity: 0.06f);
    private readonly FloatingText pops = new();
    private readonly ScreenShake shake = new();
    private readonly ScreenFlash flash = new();
    private readonly HitStop hitStop = new();
    private readonly List<Ring> rings = new();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step, phaseAt;
    private int shownCredits = StartCredits;
    private int cursor = 2;
    private int winRow = -1;
    private int winAmount;

    private bool up, down, left, right;
    private bool greenWas = true, redWas = true, blueWas = true, yellowWas = true;
    private bool greenPress, redPress, bluePress, yellowPress;
    private int heldDir, heldSteps;
    private (bool, bool, bool, bool)? lightsShown;
    private int lightsWrittenAt = int.MinValue;

    /// <param name="newDeck">Where each hand's deck comes from (tests stack it).</param>
    public VideoPokerGame(Func<double>? clockMs = null, Random? random = null, Func<Shoe>? newDeck = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        this.newDeck = newDeck ?? (() => new Shoe(1, this.random));
        Phase = VideoPhase.Bet;
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "poker-video";
    public string HighScoreTitle => "VIDEO POKER";
    public int FinalScore => Credits;

    public VideoPhase Phase { get; private set; }
    public int Credits { get; private set; } = StartCredits;
    public int Bet { get; private set; } = MaxBet;
    public int HandsPlayed { get; private set; }
    public int Cursor => cursor;
    public bool Busy => script.Count > 0;
    public bool Held(int i) => held[i];
    public PlayingCard? CardAt(int i) => slots[i]?.Card;
    public int LastWin { get; private set; }
    public bool CanDeal => Phase == VideoPhase.Bet && !Busy;
    public bool CanHold => Phase == VideoPhase.Hold && !Busy;

    /// <summary>What a final hand pays per credit, and its pay-table row (-1 if nothing).</summary>
    public static (int Pays, int Row) Pays(IReadOnlyList<PlayingCard> cards)
    {
        var v = PokerHand.Evaluate5(cards);
        if (v.Category == PokerCategory.Pair)
        {
            // Only a pair of jacks or better pays: the pair's rank is the first tie-break.
            var pairRank = v.Score >> 16 & 0xF;
            if (pairRank < 11) return (0, -1);
        }
        for (var i = 0; i < PayTable.Length; i++)
            if (PayTable[i].Category == v.Category) return (PayTable[i].Pays, i);
        return (0, -1);
    }

    /// <summary>The payout for a hand at a bet: a royal flush at five credits pays 4000, not 1250.</summary>
    public static int Payout(int pays, int bet) => pays == 250 && bet == MaxBet ? 4000 : pays * bet;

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

        var lights = Phase switch
        {
            VideoPhase.Bet => (false, CanDeal, false, false),
            VideoPhase.Hold => (false, CanHold, CanHold, CanHold),
            VideoPhase.Over => (false, step - phaseAt > 60, false, false),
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
        foreach (var c in slots) c?.Update();
        foreach (var c in leaving) c.Update();
        leaving.RemoveAll(c => c.Y > 70);
        if (shownCredits != Credits)
            shownCredits += Math.Sign(Credits - shownCredits) * Math.Max(1, Math.Abs(Credits - shownCredits) / 12);
        RunScript();

        var dir = up ? 1 : down ? -1 : right ? 2 : left ? -2 : 0;
        var fresh = dir != heldDir;
        if (fresh) { heldDir = dir; heldSteps = 0; }
        else if (dir != 0) heldSteps++;
        var repeat = !fresh && dir is 2 or -2 && heldSteps >= 8 && (heldSteps - 8) % 3 == 0;

        switch (Phase)
        {
            case VideoPhase.Bet when !Busy:
                if (fresh && dir == 1) ChangeBet(1);
                if (fresh && dir == -1) ChangeBet(-1);
                if (greenPress) Deal();
                break;
            case VideoPhase.Hold when !Busy:
                var before = cursor;
                if ((fresh || repeat) && dir == 2) cursor = Math.Min(4, cursor + 1);
                if ((fresh || repeat) && dir == -2) cursor = Math.Max(0, cursor - 1);
                if (cursor != before) Sfx.Play(Sfx.Tick);
                if (fresh && dir == 1 && !held[cursor]) ToggleHold(cursor);
                if (fresh && dir == -1 && held[cursor]) ToggleHold(cursor);
                if (yellowPress || bluePress) ToggleHold(cursor);
                if (greenPress) Draw();
                break;
            case VideoPhase.Paid when !Busy:
                if (greenPress || step - phaseAt > 75) NextHand();
                break;
            case VideoPhase.Over:
                if (step - phaseAt > 60 && greenPress || step - phaseAt > 360) State = GameOverState.EndOfGame;
                break;
        }
        greenPress = redPress = bluePress = yellowPress = false;
    }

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

    // ---------- Play ----------

    private void ChangeBet(int by)
    {
        var was = Bet;
        Bet = Math.Clamp(Bet + by, 1, Math.Min(MaxBet, Credits));
        if (Bet == was)
        {
            shake.Start(2, 1, sidewaysOnly: true);
            Sfx.Play(Sfx.Error, 0.6f);
        }
        else Sfx.Play(Sfx.Coin, 0.7f, 0.9f + 0.05f * Bet);
    }

    /// <summary>Deals a hand (for tests and tools, as if Green were pressed on the bet).</summary>
    public void Deal()
    {
        if (!CanDeal) return;
        Bet = Math.Min(Bet, Credits);
        Credits -= Bet;
        Sfx.Play(Sfx.Coin);
        HandsPlayed++;
        winRow = -1;
        LastWin = 0;
        deck = newDeck();
        Array.Fill(held, false);
        cursor = 2;
        Phase = VideoPhase.Dealing;
        phaseAt = step;
        particles.Fling(8, 60, 32, 36, Chips.Top(Bet * 5), 3 + Bet, null, 2);
        for (var i = 0; i < 5; i++)
        {
            var k = i;
            Then(i == 0 ? 4 : 3, () => DealInto(k, flipDelay: 4 + (4 - k)));
        }
        Then(14, () =>
        {
            Phase = VideoPhase.Hold;
            phaseAt = step;
            HintPayingHand();
        });
    }

    private void DealInto(int slot, int flipDelay)
    {
        var card = new TableCard(deck.Draw(), DeckX, DeckY);
        card.Move(SlotX(slot), CardY);
        card.FlipAt = step + flipDelay;
        Sfx.PlayVaried(Sfx.Card);
        slots[slot] = card;
    }

    // If the deal already pays, say so (as the machines do).
    private void HintPayingHand()
    {
        var (_, row) = Pays(Hand());
        winRow = row;
    }

    private List<PlayingCard> Hand() => slots.Select(c => c!.Card).ToList();

    /// <summary>Holds or releases a card (for tests and tools).</summary>
    public void ToggleHold(int i)
    {
        if (!CanHold) return;
        cursor = i;
        held[i] = !held[i];
        Sfx.Play(held[i] ? Sfx.Click : Sfx.Tick, pitch: held[i] ? 1 : 0.9f);
        var c = slots[i]!;
        c.Lift = held[i] ? 3 : 0;
        if (held[i]) particles.Burst(SlotX(i), CardY + 13, 9, 1, PokerStyle.Gold, 4);
    }

    /// <summary>Draws replacements for every card not held.</summary>
    public void Draw()
    {
        if (!CanHold) return;
        Phase = VideoPhase.Drawing;
        phaseAt = step;
        var t = 0;
        for (var i = 0; i < 5; i++)
        {
            if (held[i]) continue;
            var k = i;
            // The old card turns down and drops away, the new one comes in.
            Then(t == 0 ? 2 : 3, () =>
            {
                var old = slots[k]!;
                old.HideAt = step;
                old.Lift = 0;
                old.Move(old.X, 80);
                leaving.Add(old);
                DealInto(k, flipDelay: 6);
            });
            t++;
        }
        Then(t == 0 ? 4 : 14, Settle);
    }

    private void Settle()
    {
        var (pays, row) = Pays(Hand());
        winRow = row;
        var win = Payout(pays, Bet);
        LastWin = win;
        Phase = VideoPhase.Paid;
        phaseAt = step;
        if (win > 0)
        {
            // The cards that make the hand glint and lift; the rest dim.
            var value = PokerHand.Evaluate5(Hand());
            var scoring = ScoringCards(value);
            for (var i = 0; i < 5; i++)
            {
                var c = slots[i]!;
                if (scoring.Contains(c.Card)) { c.GlintAt = step + i * 2; c.Lift = 2; }
                else { c.Dim = 0.45f; c.Lift = 0; }
            }
            Credits += win;
            winAmount = win;
            var big = row <= 3;
            Sfx.Play(row == 0 ? Sfx.BigClear : big ? Sfx.Bonus : Sfx.Score);
            particles.Fling(32, 30, 8, 60, PokerStyle.Gold, Math.Min(24, 4 + win / 3), null, 6, Color.White);
            if (big)
            {
                hitStop.Trigger(5);
                flash.Start(4, Color.FromArgb(70, 55, 0));
                rings.Add(new Ring(32, 30, 1.4f, 40) { Color = PokerStyle.Gold, AltColor = Color.FromArgb(255, 255, 200) });
                particles.Burst(2, 20, 60, 20, PokerStyle.Gold, 40);
                shake.Start(10, row == 0 ? 2 : 1);
            }
            else
            {
                rings.Add(new Ring(32, 30, 1.2f, 18) { Color = PokerStyle.Gold, AltColor = Color.FromArgb(120, 90, 0) });
            }
        }
        else
        {
            foreach (var c in slots) { c!.Dim = 0.6f; c.Lift = 0; }
            Sfx.Play(Sfx.Miss, 0.7f);
        }
    }

    // The cards that count: for a pair, two pair, trips or quads, the matched ones; otherwise all five.
    private static HashSet<PlayingCard> ScoringCards(PokerValue v)
    {
        if (v.Category is PokerCategory.Pair or PokerCategory.TwoPair or PokerCategory.Trips or PokerCategory.Quads)
        {
            var groups = v.Cards.GroupBy(c => c.Rank).Where(g => g.Count() >= 2).SelectMany(g => g);
            return groups.ToHashSet();
        }
        return v.Cards.ToHashSet();
    }

    private void NextHand()
    {
        foreach (var c in slots)
        {
            if (c == null) continue;
            c.Move(c.X, 80);
            c.Lift = 0;
            leaving.Add(c);
        }
        Array.Clear(slots);
        Array.Fill(held, false);
        if (Credits <= 0 || HandsPlayed >= Hands)
        {
            Phase = VideoPhase.Over;
            phaseAt = step;
            if (Credits > StartCredits)
            {
                rings.Add(new Ring(32, 32, 1.2f, 34) { Color = PokerStyle.Gold, AltColor = Color.FromArgb(120, 80, 10) });
                particles.Burst(8, 24, 48, 10, PokerStyle.Gold, 30);
            }
            return;
        }
        Phase = VideoPhase.Bet;
        phaseAt = step;
        Bet = Math.Min(Bet, Credits);
    }

    private static int SlotX(int i) => 3 + 12 * i;

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        PokerStyle.DrawFelt(display, Back, Weave);
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);

        if (Phase == VideoPhase.Bet || Phase == VideoPhase.Over) DrawPayTable(d);
        else DrawTop(d);

        foreach (var c in leaving) c.Draw(d, step);
        for (var i = 0; i < 5; i++) slots[i]?.Draw(d, step);
        if (Phase is VideoPhase.Hold or VideoPhase.Drawing or VideoPhase.Paid) DrawHolds(d);
        DrawBottom(display);

        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);
        pops.Draw(display);
        if (Phase == VideoPhase.Over) DrawOver(display);
    }

    // The pay table, with this bet's column; the last winning row stays lit.
    private void DrawPayTable(IDisplay d)
    {
        for (var i = 0; i < PayTable.Length; i++)
        {
            var y = 1 + i * 6;
            var lit = i == winRow && LastWin > 0;
            var nameColor = lit ? PokerStyle.Gold : i == 0 ? Color.FromArgb(255, 120, 200) : PokerStyle.Ink;
            if (lit)
                for (var x = 0; x < 64; x++)
                for (var k = -1; k < 6; k++)
                    d.SetPixel(x, y + k, Color.FromArgb(50, 36, 0));
            TinyFont.Draw(d, 1, y, ColorFx.Dim(nameColor, lit ? 1 : 0.85f), PayTable[i].Name);
            var pay = Payout(PayTable[i].Pays, Bet).ToString();
            TinyFont.Draw(d, 63 - TinyFont.Width(pay), y, lit ? Color.White : PokerStyle.Gold, pay);
        }
    }

    // While playing: credits and bet, and the hand's name once it pays.
    private void DrawTop(IDisplay d)
    {
        TinyFont.Draw(d, 1, 1, PokerStyle.Muted, $"HAND {HandsPlayed}/{Hands}");
        var bet = $"BET {Bet}";
        TinyFont.Draw(d, 63 - TinyFont.Width(bet), 1, PokerStyle.Ink, bet);
        if (winRow >= 0 && (Phase != VideoPhase.Paid || LastWin > 0))
        {
            var name = PayTable[winRow].Name;
            var color = Phase == VideoPhase.Paid ? PokerStyle.Pulse(PokerStyle.Gold, step, 6) : ColorFx.Dim(PokerStyle.Gold, 0.75f);
            TinyFont.DrawCentered(d, 32, 10, color, name);
            if (Phase == VideoPhase.Paid) TinyFont.DrawCentered(d, 32, 16, Color.White, $"WIN {winAmount}");
        }
        else if (Phase == VideoPhase.Paid)
        {
            TinyFont.DrawCentered(d, 32, 12, PokerStyle.Muted, "NO WIN");
        }
    }

    // Gold bars under held cards; the cursor's bracket blinks under the card it's on.
    private void DrawHolds(IDisplay d)
    {
        for (var i = 0; i < 5; i++)
        {
            var x = SlotX(i);
            if (held[i])
                for (var k = 0; k < 9; k++) d.SetPixel(x + k, CardY + 14, PokerStyle.Gold);
            if (Phase == VideoPhase.Hold && i == cursor && step / 6 % 3 != 0)
            {
                var c = Color.White;
                d.SetPixel(x, CardY + 16, c);
                d.SetPixel(x + 8, CardY + 16, c);
                for (var k = 2; k < 7; k++) d.SetPixel(x + k, CardY + 17, c);
            }
        }
        if (Phase == VideoPhase.Hold)
        {
            var label = held[cursor] ? "HELD" : "^ HOLD";
            TinyFont.DrawCentered(d, 32, CardY + 20, held[cursor] ? PokerStyle.Gold : PokerStyle.Muted, label);
        }
    }

    private void DrawBottom(IDisplay d)
    {
        const int y = 58;
        TinyFont.Draw(d, 1, y, shownCredits != Credits ? Color.White : PokerStyle.Gold, "$" + shownCredits);
        switch (Phase)
        {
            case VideoPhase.Bet when !Busy:
                TinyFont.DrawCentered(d, 34, y, PokerStyle.Ink, $"BET {Bet}");
                TinyFont.Draw(d, 63 - TinyFont.Width("DEAL"), y, PokerStyle.Pulse(PokerStyle.Buttons[0], step), "DEAL");
                break;
            case VideoPhase.Hold when !Busy:
                TinyFont.Draw(d, 63 - TinyFont.Width("DRAW"), y, PokerStyle.Pulse(PokerStyle.Buttons[0], step), "DRAW");
                break;
        }
    }

    private void DrawOver(IDisplay d)
    {
        var t = step - phaseAt;
        var h = Math.Min(30, t * 3);
        var top = 30 - h / 2;
        d.DrawRectangle(4, top, 56, h, Color.FromArgb(8, 8, 14), Color.FromArgb(8, 8, 14));
        if (h < 30) return;
        var up = Credits >= StartCredits;
        TinyFont.DrawCentered(d, 32, 19, up ? PokerStyle.Gold : PokerStyle.RedText, Credits <= 0 ? "BROKE" : "CASH OUT");
        var money = "$" + shownCredits;
        TinyFont.DrawCentered(d, 32, 27, Color.White, money, scale: money.Length <= 4 ? 2 : 1);
        var diff = Credits - StartCredits;
        TinyFont.DrawCentered(d, 32, 39, diff >= 0 ? PokerStyle.GreenText : PokerStyle.RedText,
            (diff > 0 ? "+" : diff < 0 ? "-" : "") + Math.Abs(diff));
    }
}
