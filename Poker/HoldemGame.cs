using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Cards;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Sounds;

namespace Poker;

public enum HoldemPhase { Intro, Dealing, Act, Cpu, Between, Over }

/// <summary>
/// Heads-up no-limit Texas Hold'em against the computer, to the last chip. Both start with $500;
/// blinds start at 5/10 and double every eight hands.
///
/// The computer sits at the top with its cards face down; yours are at the bottom, face up, with
/// the name of your best hand above them. The board runs across the middle.
///
/// Controls on your turn: Green checks or calls, Red folds, Blue bets or raises to the amount shown
/// in blue (stick up/down by a big blind, right for the size of the pot, left back to the minimum),
/// Yellow goes all in. Only the buttons you can use are lit.
///
/// Chips fly from stacks to bets, bets sweep into the pot at the end of each street, the pot flies
/// to the winner. At a showdown the computer's cards turn over and the winning five cards glint.
/// </summary>
public class HoldemGame : IPlayableGameElement, IOwnButtonLights, IClockTimed, IHoldYellowToPause
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;
    public const int StartStack = 500;
    public const int HandsPerLevel = 8;

    private const int CpuY = 1, BoardY = 23, YouY = 44;
    private static readonly int[] HoleX = { 21, 31 };
    private const float DeckX = -10, DeckY = 26;

    private static readonly Color Felt = Color.FromArgb(0, 30, 50);
    private static readonly Color Weave = Color.FromArgb(0, 38, 62);

    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly HoldemAi ai;
    private readonly List<TableCard>[] holeViews = { new(), new() };
    private readonly List<TableCard> boardViews = new();
    private readonly List<TableCard> leaving = new();
    private readonly int[] shownBet = new int[2];
    private readonly int[] shownStack = new int[2];
    private int shownPot;

    private readonly List<(int At, int Order, Action Do)> script = new();
    private int scriptEnd, scriptOrder;

    private readonly Particles particles = new(gravity: 0.05f);
    private readonly FloatingText pops = new();
    private readonly ScreenShake shake = new();
    private readonly ScreenFlash flash = new();
    private readonly HitStop hitStop = new();
    private readonly List<Ring> rings = new();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step, phaseAt;
    private Task<(HoldemMove Move, int RaiseTo)>? thinking;
    private int thinkingSince;
    private int raiseTo;
    private string result = "";
    private Color resultColor;
    private bool showdown;
    private string cpuSaid = "";
    private Color cpuSaidColor;

    // Input.
    private bool up, down, left, right;
    private bool greenWas = true, redWas = true, blueWas = true, yellowWas = true;
    private bool greenPress, redPress, bluePress, yellowPress;
    private int heldDir, heldSteps;
    private (bool, bool, bool, bool)? lightsShown;
    private int lightsWrittenAt = int.MinValue;

    public HoldemGame(Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        ai = new HoldemAi(new Random(this.random.Next()));
        Table = new HoldemTable(StartStack);
        shownStack[0] = shownStack[1] = StartStack;
        Phase = HoldemPhase.Intro;
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public HoldemTable Table { get; }
    public HoldemPhase Phase { get; private set; }
    public int HandNumber { get; private set; }
    public int Steps => step;
    public int RaiseTo => raiseTo;
    public bool Busy => script.Count > 0;
    public bool YourTurn => Phase == HoldemPhase.Act && !Busy;
    public bool ComputerThinking => thinking is { IsCompleted: false };
    public int ComputerTrials { get => ai.Trials; set => ai.Trials = value; }
    public bool CanFold => YourTurn && Table.ToCall(0) > 0;
    public bool CanCall => YourTurn;
    public bool CanRaise => YourTurn && Table.CanRaise(0);
    public int Level => (HandNumber - 1) / HandsPerLevel;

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

        var lights = Phase == HoldemPhase.Over ? (false, step - phaseAt > 60, false, false) : (CanFold, CanCall, CanRaise, CanRaise);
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
        foreach (var c in AllCards()) c.Update();
        for (var s = 0; s < 2; s++) shownStack[s] = Tick(shownStack[s], Table.Stack[s]);
        RunScript();

        switch (Phase)
        {
            case HoldemPhase.Intro:
                if (step - phaseAt >= 50) StartHand();
                break;
            case HoldemPhase.Act:
                if (!Busy) YouStep();
                break;
            case HoldemPhase.Cpu:
                CpuStep();
                break;
            case HoldemPhase.Over:
                if (step - phaseAt > 60 && greenPress || step - phaseAt > 360) State = GameOverState.EndOfGame;
                break;
        }
        greenPress = redPress = bluePress = yellowPress = false;
    }

    private static int Tick(int shown, int real) =>
        shown == real ? shown : shown + Math.Sign(real - shown) * Math.Max(1, Math.Abs(real - shown) / 5);

    private IEnumerable<TableCard> AllCards() => holeViews[0].Concat(holeViews[1]).Concat(boardViews).Concat(leaving);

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

    // ---------- A hand ----------

    private void StartHand()
    {
        HandNumber++;
        var level = Level;
        var sb = 5 << level;
        if (HandNumber > 1 && (HandNumber - 1) % HandsPerLevel == 0)
        {
            pops.Add($"BLINDS {sb}/{sb * 2}", 32, 17, PokerStyle.Gold, 44);
            flash.Start(2, Color.FromArgb(40, 30, 0));
        }
        Table.StartHand(new Shoe(1, random), sb, sb * 2);
        Phase = HoldemPhase.Dealing;
        phaseAt = step;
        showdown = false;
        cpuSaid = "";
        result = "";
        shownPot = 0;
        // Blinds go in.
        Sfx.Play(Sfx.Coin, 0.6f);
        for (var s = 0; s < 2; s++)
        {
            var seat = s;
            var (bx, by) = BetSpot(seat);
            particles.Fling(StackX(seat), StackY(seat), bx, by, Chips.Top(Table.Bet[seat]), 4, () => shownBet[seat] = Table.Bet[seat], 2);
        }
        // Two cards each, one at a time, starting with the big blind.
        var first = HoldemTable.Rival(Table.Button);
        for (var k = 0; k < 4; k++)
        {
            var seat = k % 2 == 0 ? first : Table.Button;
            var index = k / 2;
            Then(k == 0 ? 8 : 5, () => DealHole(seat, index));
        }
        Then(12, NextTurn);
    }

    private void DealHole(int seat, int index)
    {
        var card = new TableCard(Table.Hole[seat][index], DeckX, DeckY);
        card.Move(HoleX[index], seat == 0 ? YouY : CpuY);
        Sfx.PlayVaried(Sfx.Card, seat == 0 ? 1 : 0.8f);
        if (seat == 0) card.FlipAt = step + 5;
        holeViews[seat].Add(card);
    }

    private void NextTurn()
    {
        if (Table.HandOver)
        {
            EndOfHand();
            return;
        }
        if (Table.StreetDone)
        {
            Phase = HoldemPhase.Dealing;
            Then(8, GatherBets);
            return;
        }
        if (Table.ToAct == 0)
        {
            Phase = HoldemPhase.Act;
            phaseAt = step;
            raiseTo = Table.MinRaiseTo(0);
            heldDir = 0;
            return;
        }
        Phase = HoldemPhase.Cpu;
        phaseAt = step;
        thinkingSince = step;
        var s = new HoldemSituation(Table.Hole[1].ToArray(), Table.Board.ToArray(), Table.ToCall(1), Table.TotalPot,
            Table.CurrentBet, Table.Stack[1], Table.MinRaiseTo(1), Table.MaxRaiseTo(1), Table.BigBlind, Table.CanRaise(1));
        thinking = Task.Run(() => ai.Decide(s));
    }

    // ---------- You ----------

    private void YouStep()
    {
        var dir = up ? 1 : down ? -1 : right ? 2 : left ? -2 : 0;
        if (dir != heldDir)
        {
            heldDir = dir;
            heldSteps = 0;
            if (dir != 0) AdjustRaise(dir);
        }
        else if (dir is 1 or -1 && ++heldSteps >= 8 && (heldSteps - 8) % 2 == 0) AdjustRaise(dir);

        if (redPress && CanFold) Act(HoldemMove.Fold);
        else if (greenPress) Act(HoldemMove.Call);
        else if (bluePress && CanRaise) Act(HoldemMove.Raise, raiseTo);
        else if (yellowPress && CanRaise) Act(HoldemMove.AllIn);
        else if (redPress || bluePress || yellowPress)
        {
            shake.Start(3, 1, sidewaysOnly: true);
            Sfx.Play(Sfx.Error);
        }
    }

    private void AdjustRaise(int dir)
    {
        if (!Table.CanRaise(0)) return;
        var min = Table.MinRaiseTo(0);
        var max = Table.MaxRaiseTo(0);
        var was = raiseTo;
        raiseTo = dir switch
        {
            1 => raiseTo + Table.BigBlind,
            -1 => raiseTo - Table.BigBlind,
            2 => Table.CurrentBet + Table.TotalPot + Table.ToCall(0),
            _ => min,
        };
        raiseTo = Math.Clamp(raiseTo, min, max);
        if (raiseTo == was)
        {
            shake.Start(2, 1, sidewaysOnly: true);
            Sfx.Play(Sfx.Error, 0.6f);
        }
        else Sfx.Play(Sfx.Tick, pitch: raiseTo > was ? 1.1f : 0.9f);
    }

    /// <summary>You act (for tests and tools, as if the button were pressed).</summary>
    public void Act(HoldemMove move, int to = 0)
    {
        if (!YourTurn) return;
        var done = Table.Act(move, to);
        Show(done);
        Phase = HoldemPhase.Dealing;
        Then(done.Move == HoldemMove.Fold ? 6 : 10, NextTurn);
    }

    // ---------- The computer ----------

    private void CpuStep()
    {
        if (thinking == null || !thinking.IsCompleted || step - thinkingSince < 22) return;
        var (move, to) = thinking.Result;
        thinking = null;
        var done = Table.Act(move, to);
        Show(done);
        Phase = HoldemPhase.Dealing;
        Then(14, NextTurn);
    }

    // Chips move for a bet or call; the computer says what it did.
    private void Show(HoldemAction a)
    {
        var seat = a.Seat;
        var (bx, by) = BetSpot(seat);
        var moved = Table.Bet[seat] - shownBet[seat];
        if (moved > 0) Sfx.Play(Sfx.Coin, seat == 0 ? 1 : 0.8f, seat == 0 ? 1 : 0.85f);
        else if (a.Move == HoldemMove.Check) Sfx.Play(Sfx.Click, 0.8f, seat == 0 ? 1 : 0.85f);
        else if (a.Move == HoldemMove.Fold) Sfx.Play(Sfx.Back, 0.6f, seat == 0 ? 1 : 0.85f);
        if (moved > 0)
            particles.Fling(StackX(seat), StackY(seat), bx, by, Chips.Top(moved), Math.Min(10, 3 + moved / 25),
                () => shownBet[seat] = Table.Bet[seat], 2);
        var text = a.Move switch
        {
            HoldemMove.Fold => "FOLD",
            HoldemMove.Check => "CHECK",
            HoldemMove.Call => "CALL",
            HoldemMove.Bet => $"BET {a.Amount}",
            HoldemMove.Raise => $"RAISE {a.Amount}",
            _ => "ALL IN",
        };
        var color = a.Move switch
        {
            HoldemMove.Fold => PokerStyle.Muted,
            HoldemMove.Check or HoldemMove.Call => PokerStyle.Ink,
            HoldemMove.AllIn => PokerStyle.RedText,
            _ => PokerStyle.Gold,
        };
        if (seat == 1) (cpuSaid, cpuSaidColor) = (text, color);
        else if (a.Move is HoldemMove.Fold) pops.Add("FOLD", 32, 38, PokerStyle.Muted, 24);
        if (a.Move == HoldemMove.AllIn)
        {
            shake.Start(8, 1);
            Sfx.Play(Sfx.Alarm, 0.7f);
            rings.Add(new Ring(bx, by, 1.1f, 16) { Color = PokerStyle.RedText, AltColor = Color.FromArgb(120, 20, 20) });
        }
        if (a.Move == HoldemMove.Fold)
        {
            // Folded cards slide into the middle and fade.
            foreach (var c in holeViews[seat])
            {
                c.Move(27, BoardY + 2);
                c.Dim = 0.4f;
            }
        }
    }

    // ---------- Streets ----------

    private void GatherBets()
    {
        cpuSaid = "";
        for (var s = 0; s < 2; s++)
        {
            var seat = s;
            if (shownBet[seat] == 0) continue;
            var (bx, by) = BetSpot(seat);
            particles.Fling(bx, by, 16, 18, Chips.Top(shownBet[seat]), Math.Min(8, 2 + shownBet[seat] / 30), null, 2);
            shownBet[seat] = 0;
        }
        Then(12, () =>
        {
            var wasRunningOut = Table.RunningOut;
            var dealt = Table.NextStreet();
            shownPot = Table.Pot;
            if (wasRunningOut && holeViews[1].Count > 0 && holeViews[1][0].FlipAt < 0 && Table.Folded < 0)
            {
                // All in: both hands go face up before the rest is dealt.
                foreach (var c in holeViews[1]) c.FlipAt = step;
                Sfx.Play(Sfx.Click);
                pops.Add("ALL IN", 32, 17, PokerStyle.RedText, 30);
            }
            if (Table.Street == Street.Showdown)
            {
                Then(8, Showdown);
                return;
            }
            var start = boardViews.Count;
            for (var k = 0; k < dealt.Count; k++)
            {
                var index = start + k;
                var card = dealt[k];
                Then(k == 0 ? 6 : 5, () =>
                {
                    var view = new TableCard(card, DeckX, DeckY);
                    view.Move(BoardX(index), BoardY);
                    view.FlipAt = step + 5;
                    boardViews.Add(view);
                    Sfx.PlayVaried(Sfx.Card);
                });
            }
            Then(Table.RunningOut ? 26 : 14, NextTurn);
        });
    }

    private static int BoardX(int i) => 3 + 12 * i;

    // ---------- The end of a hand ----------

    private void Showdown()
    {
        showdown = true;
        foreach (var c in holeViews[1])
            if (c.FlipAt < 0)
            {
                c.FlipAt = step;
                Sfx.Play(Sfx.Click);
            }
        Then(14, () =>
        {
            var winner = Table.Winner;
            if (winner >= 0)
            {
                // The winning five glint; everything else dims.
                var best = Table.Value(winner).Cards;
                foreach (var c in AllCards())
                {
                    var inBest = best.Contains(c.Card) && (boardViews.Contains(c) || holeViews[winner].Contains(c));
                    if (inBest)
                    {
                        c.GlintAt = step;
                        c.Lift = 1;
                    }
                    else c.Dim = 0.5f;
                }
            }
            Then(16, EndOfHand);
        });
    }

    private void EndOfHand()
    {
        var winner = Table.Winner;
        var folded = Table.Folded >= 0;
        if (winner == 0)
        {
            result = folded ? "CPU FOLDS" : "YOU WIN";
            resultColor = PokerStyle.GreenText;
        }
        else if (winner == 1)
        {
            result = folded ? "YOU FOLD" : "CPU WINS";
            resultColor = PokerStyle.RedText;
        }
        else
        {
            result = "SPLIT POT";
            resultColor = PokerStyle.Ink;
        }
        shownBet[0] = shownBet[1] = 0;
        shownPot = 0;
        // The pot goes to whoever won it.
        for (var s = 0; s < 2; s++)
        {
            if (Table.Won[s] <= 0) continue;
            particles.Fling(16, 18, StackX(s), StackY(s), Chips.Top(Table.Won[s]), Math.Min(14, 4 + Table.Won[s] / 25), null, 3,
                PokerStyle.Gold);
        }
        if (winner == 0) Sfx.Play(folded ? Sfx.Score : Sfx.Bonus);
        else if (winner == 1) Sfx.Play(Sfx.Miss);
        else Sfx.Play(Sfx.Click);
        if (winner == 0 && !folded)
        {
            rings.Add(new Ring(32, YouY + 6, 1.3f, 24) { Color = PokerStyle.Gold, AltColor = Color.FromArgb(120, 90, 0) });
            particles.Burst(18, YouY - 2, 28, 6, PokerStyle.Gold, 18);
        }
        else if (winner == 1 && !folded) shake.Start(5, 1);
        Phase = HoldemPhase.Between;
        phaseAt = step;
        Then(showdown ? 70 : 40, ClearHand);
    }

    private void ClearHand()
    {
        foreach (var c in AllCards().ToList())
        {
            c.Move(DeckX - 4, DeckY);
            leaving.Add(c);
        }
        holeViews[0].Clear();
        holeViews[1].Clear();
        boardViews.Clear();
        result = "";
        Then(12, () =>
        {
            leaving.Clear();
            if (Table.Stack[0] == 0 || Table.Stack[1] == 0) GameOver();
            else StartHand();
        });
    }

    private void GameOver()
    {
        Phase = HoldemPhase.Over;
        phaseAt = step;
        if (Table.Stack[0] > 0)
        {
            rings.Add(new Ring(32, 32, 1.2f, 34) { Color = PokerStyle.Gold, AltColor = Color.FromArgb(120, 80, 10) });
            particles.Burst(8, 24, 48, 10, PokerStyle.Gold, 40);
            flash.Start(3, Color.FromArgb(50, 40, 0));
        }
        else shake.Start(10, 1);
    }

    // ---------- Places ----------

    private static float StackX(int seat) => 8;
    private static float StackY(int seat) => seat == 0 ? 47 : 3;
    private static (float X, float Y) BetSpot(int seat) => seat == 0 ? (48, YouY + 8) : (48, CpuY + 9);

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        PokerStyle.DrawFelt(display, Felt, Weave);
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);

        if (Phase == HoldemPhase.Intro)
        {
            DrawIntro(display);
            return;
        }

        DrawSeat(d, 0);
        DrawSeat(d, 1);
        DrawPot(d);
        if (cpuSaid != "" && result == "") TinyFont.Draw(d, 63 - TinyFont.Width(cpuSaid), CpuY, cpuSaidColor, cpuSaid);
        foreach (var c in boardViews) c.Draw(d, step);
        foreach (var c in holeViews[1]) c.Draw(d, step);
        foreach (var c in holeViews[0]) c.Draw(d, step);
        foreach (var c in leaving) c.Draw(d, step);
        DrawHandNames(d);
        DrawLegend(display);

        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);
        pops.Draw(display);
        if (Phase == HoldemPhase.Over) DrawOver(display);
    }

    private void DrawIntro(IDisplay d)
    {
        var t = step - phaseAt;
        TinyFont.DrawCentered(d, 32, 8, PokerStyle.Gold, "HOLD EM");
        // Five cards fan out and turn over: a royal flush.
        for (var i = 0; i < 5; i++)
        {
            var f = Math.Clamp((t - i * 3) / 10f, 0, 1);
            var x = (int)(26 + (BoardX(i) - 26) * f);
            var card = new PlayingCard(i == 0 ? 10 : i == 4 ? 1 : 10 + i, Suit.Spades);
            if (t - 18 - i * 3 is >= 0 and < TableCard.FlipSteps)
                CardArt.DrawFlip(d, x, BoardY, card, (t - 18 - i * 3) / (float)TableCard.FlipSteps);
            else CardArt.Draw(d, x, BoardY, card, faceUp: t >= 18 + i * 3 + TableCard.FlipSteps);
        }
        TinyFont.DrawCentered(d, 32, 44, PokerStyle.Ink, "HEADS UP");
        TinyFont.DrawCentered(d, 32, 51, PokerStyle.Muted, $"${StartStack} EACH");
    }

    private void DrawSeat(IDisplay d, int seat)
    {
        var y = seat == 0 ? YouY + 2 : CpuY;
        var stack = "$" + shownStack[seat];
        TinyFont.Draw(d, 1, y, shownStack[seat] != Table.Stack[seat] ? Color.White : PokerStyle.Gold, stack);
        var label = seat == 0 ? "YOU" : "CPU";
        var active = Table.ToAct == seat && !Table.HandOver && Phase is HoldemPhase.Act or HoldemPhase.Cpu;
        var labelColor = active ? PokerStyle.Pulse(seat == 0 ? PokerStyle.GreenText : PokerStyle.Ink, step, 8) : PokerStyle.Muted;
        TinyFont.Draw(d, 1, y + 6, labelColor, label);
        if (seat == 1 && ComputerThinking || seat == 1 && Phase == HoldemPhase.Cpu)
        {
            // Thinking dots.
            for (var k = 0; k < 3; k++)
                if ((step / 5 + k) % 3 != 0) d.SetPixel(14 + k * 2, y + 10, PokerStyle.Muted);
        }
        // The dealer button: a white disc with a D.
        if (Table.Button == seat && HandNumber > 0)
        {
            var bx = 15;
            var by = seat == 0 ? YouY + 9 : CpuY + 7;
            d.DrawRectangle(bx, by - 1, 5, 7, Color.FromArgb(220, 220, 220), Color.FromArgb(220, 220, 220));
            d.DrawRectangle(bx - 1, by, 7, 5, Color.FromArgb(220, 220, 220), Color.FromArgb(220, 220, 220));
            TinyFont.Draw(d, bx + 1, by, Color.FromArgb(20, 20, 30), "D");
        }
        // The bet in front of them.
        if (shownBet[seat] > 0)
        {
            var (bx, by) = BetSpot(seat);
            var w = Chips.DrawStack(d, (int)bx - 2, (int)by + 4, shownBet[seat]);
            TinyFont.Draw(d, (int)bx + w - 1, (int)by - 2, PokerStyle.Ink, shownBet[seat].ToString());
        }
    }

    private void DrawPot(IDisplay d)
    {
        var pot = shownPot;
        if (pot <= 0 || showdown) return;
        Chips.DrawStack(d, 2, 21, pot);
        TinyFont.Draw(d, 9, 16, PokerStyle.Muted, "POT");
        TinyFont.Draw(d, 23, 16, PokerStyle.Ink, pot.ToString());
    }

    private void DrawHandNames(IDisplay d)
    {
        if (Table.Board.Count >= 3 && holeViews[0].Count == 2 && boardViews.Count >= 3 && boardViews.All(c => c.FaceUp(step)))
        {
            var mine = Table.Value(0);
            var won = showdown && Table.Winner == 0;
            TinyFont.DrawCentered(d, 32, 37, won ? PokerStyle.Gold : PokerStyle.Ink, mine.Name);
            if (showdown && holeViews[1].All(c => c.FaceUp(step)))
            {
                var theirs = Table.Value(1);
                TinyFont.DrawCentered(d, 32, 16, Table.Winner == 1 ? PokerStyle.Gold : PokerStyle.Muted, theirs.Name);
            }
        }
    }

    // The bottom line: your buttons in their colours, or how the hand ended.
    private void DrawLegend(IDisplay d)
    {
        const int y = 58;
        if (result != "")
        {
            TinyFont.DrawCentered(d, 32, y, resultColor, result);
            return;
        }
        if (Phase == HoldemPhase.Over) return;
        if (!YourTurn)
        {
            if (Phase == HoldemPhase.Cpu) TinyFont.DrawCentered(d, 32, y, ColorFx.Dim(PokerStyle.Muted, 0.6f), $"HAND {HandNumber}");
            return;
        }
        Word(d, 1, "FLD", 1, CanFold);
        Word(d, 14, Table.ToCall(0) == 0 ? "CHK" : "CALL", 0, true);
        var raise = raiseTo >= Table.MaxRaiseTo(0) ? "ALL" : (Table.CurrentBet == 0 ? "B" : "R") + raiseTo;
        Word(d, 31, raise, 2, CanRaise);
        Word(d, 53, "ALL", 3, CanRaise);
    }

    private static void Word(IDisplay d, int x, string text, int colour, bool on) =>
        TinyFont.Draw(d, x, 58, on ? PokerStyle.Buttons[colour] : ColorFx.Dim(PokerStyle.Buttons[colour], 0.18f), text);

    private void DrawOver(IDisplay d)
    {
        var t = step - phaseAt;
        var h = Math.Min(30, t * 3);
        var top = 32 - h / 2;
        d.DrawRectangle(4, top, 56, h, Color.FromArgb(8, 8, 14), Color.FromArgb(8, 8, 14));
        if (h < 30) return;
        var won = Table.Stack[0] > 0;
        TinyFont.DrawCentered(d, 32, 22, won ? PokerStyle.Gold : PokerStyle.RedText, won ? "YOU WIN" : "BUSTED");
        TinyFont.DrawCentered(d, 32, 30, PokerStyle.Ink, won ? "ALL THE CHIPS" : "CPU HAS IT ALL");
        TinyFont.DrawCentered(d, 32, 38, PokerStyle.Muted, $"{HandNumber} HANDS");
    }
}
