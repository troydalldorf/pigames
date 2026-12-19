using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace Recall;

public enum EchoMode
{
    /// <summary>The box plays a growing chain of colours; press it back.</summary>
    Solo,
    /// <summary>Two players build one chain: replay all of it, then add a step for the other.</summary>
    Chain,
}

public enum EchoPhase
{
    Ready,
    Show,
    Input,
    Add,
    Good,
    Fail,
    RoundOver,
    Over,
}

/// <summary>
/// Echo: a memory game for the four coloured buttons. The panel is four quadrants, one per button,
/// and the buttons themselves light to show the chain, so it plays from the lights alone (the box's
/// sound is weak).
///
/// Solo: the chain plays, you press it back, and it grows by one each round, a little faster each
/// time. Every 4th round is a reverse round: the cross between the quadrants glows purple and you
/// press the chain backwards. A wrong button, or 8 s without a press, ends the game; the button you
/// should have pressed blinks. Your score is the longest chain you completed.
///
/// Chain (2P): nothing is played for you. On your turn you press the whole chain from memory, then
/// add one step of your own, which lights on both sides. Then it's the other player's go. A slip
/// gives your rival the round; first to two rounds wins.
/// </summary>
public sealed class EchoGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame, IClockTimed, IHoldYellowToPause
{
    /// <summary>Yellow counts as it goes down: it's one of the four notes.</summary>
    public bool YellowActsOnPress => true;

    public static readonly Buttons[] Colors = { Buttons.Red, Buttons.Yellow, Buttons.Green, Buttons.Blue };
    private const Buttons AllButtons = Buttons.Red | Buttons.Yellow | Buttons.Green | Buttons.Blue;

    public const int PressTimeout = 8 * Stepper.StepsPerSecond;
    public const int RoundsToWin = 2;
    private const int Size = 28;
    private const int GoodSteps = 22;
    private const int FailSteps = 60;
    private const int RoundOverSteps = 80;
    private const int OverSteps = 150;
    private const int ChainIntroSteps = 60;

    private static readonly Color CrossColor = Color.FromArgb(110, 30, 170);

    private readonly EchoMode mode;
    private readonly Stepper stepper;
    private readonly Random random;
    private readonly Seat[] seats = { null!, new(), new() };
    private readonly Particles particles = new(gravity: 0f);
    private readonly List<Ring> rings = new();
    private readonly ScreenShake shake = new();
    private readonly List<Buttons> chain = new();
    private readonly int[] wins = new int[3];

    private int step;
    private int phaseAt;
    private int k;                 // How many of the chain have been pressed back this turn.
    private int showIndex;
    private int showNextAt;
    private Buttons lit;
    private int litUntil;
    private int deadline;
    private Buttons expected;
    private int starter = 1;
    private int roundWinner;
    private bool p2Darkened;

    public EchoGame(EchoMode mode = EchoMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        this.mode = mode;
        stepper = new Stepper(clockMs);
        this.random = random ?? new Random();
        Phase = EchoPhase.Ready;
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "recall-echo";
    public string HighScoreTitle => "RECALL ECHO";
    public int FinalScore => mode == EchoMode.Solo ? Score : 0;

    // Read-only views, for tests and tools.
    public EchoMode Mode => mode;
    public EchoPhase Phase { get; private set; }
    public IReadOnlyList<Buttons> Sequence => chain;
    public int Pressed => k;
    public bool Reverse => mode == EchoMode.Solo && chain.Count > 0 && chain.Count % 4 == 0;
    public int Turn { get; private set; } = 1;
    public int Score { get; private set; }
    public int Wins(int player) => wins[player];
    public int Steps => step;
    public Buttons Lit => step < litUntil ? lit : Buttons.None;

    /// <summary>The button the player whose turn it is must press next (during Input).</summary>
    public Buttons Expected => Reverse ? chain[chain.Count - 1 - k] : chain[k];

    /// <summary>True when this player's presses count right now.</summary>
    public bool Listening(int player) =>
        Phase == EchoPhase.Ready && mode == EchoMode.Solo && player == 1 ||
        Phase is EchoPhase.Input or EchoPhase.Add && Turn == player;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode == EchoMode.Solo)
        {
            if (!p2Darkened) console.LightButtons(false, false, false, false);
            p2Darkened = true;
            return;
        }
        PlayerInput(2, console);   // Buttons only, so player 2's stick needn't be turned round.
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        var listening = Listening(player);
        if (listening) seat.Read(console);
        else seat.Idle();
        seat.Light(console, step, LightsFor(player, listening));
    }

    // The player who must press sees all four lit, except for the flash of their own press; anyone
    // else sees the chain as it plays and the other player's presses.
    private Buttons LightsFor(int player, bool listening)
    {
        if (Lit != Buttons.None) return Lit;
        if (Phase == EchoPhase.Fail && step / 5 % 2 == 0) return expected;
        if (Phase == EchoPhase.Ready && mode == EchoMode.Solo) return Colors[step / 8 % 4];
        return listening ? AllButtons : Buttons.None;
    }

    // ---------- Update ----------

    public void Update()
    {
        var due = stepper.Due();
        for (var i = 0; i < due; i++) Step();
    }

    private void Step()
    {
        step++;
        particles.Update();
        shake.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        var t = step - phaseAt;

        switch (Phase)
        {
            case EchoPhase.Ready:
                if (mode == EchoMode.Solo)
                {
                    if (seats[1].TakePresses() != Buttons.None) NextSoloRound();
                }
                else if (t >= ChainIntroSteps) StartTurn(starter);
                break;
            case EchoPhase.Show:
                ShowStep();
                break;
            case EchoPhase.Input:
                InputStep();
                break;
            case EchoPhase.Add:
                AddStep();
                break;
            case EchoPhase.Good:
                if (t >= GoodSteps)
                {
                    if (mode == EchoMode.Solo) NextSoloRound();
                    else StartTurn(3 - Turn);
                }
                break;
            case EchoPhase.Fail:
                if (t >= FailSteps)
                {
                    if (mode == EchoMode.Solo) Enter(EchoPhase.Over);
                    else Enter(EchoPhase.RoundOver);
                }
                break;
            case EchoPhase.RoundOver:
                if (t >= RoundOverSteps)
                {
                    if (wins[roundWinner] >= RoundsToWin) Enter(EchoPhase.Over);
                    else
                    {
                        starter = 3 - starter;
                        chain.Clear();
                        StartTurn(starter);
                    }
                }
                break;
            case EchoPhase.Over:
                if (t >= OverSteps && State == GameOverState.None)
                    State = mode == EchoMode.Solo ? GameOverState.EndOfGame
                        : wins[1] > wins[2] ? GameOverState.Player1Wins : GameOverState.Player2Wins;
                break;
        }
    }

    private void Enter(EchoPhase phase)
    {
        Phase = phase;
        phaseAt = step;
    }

    private int OnSteps => Math.Max(6, 15 - chain.Count / 2);
    private int GapSteps => Math.Max(3, 6 - chain.Count / 6);

    private void NextSoloRound()
    {
        chain.Add(Colors[random.Next(4)]);
        showIndex = 0;
        showNextAt = step + 18;
        lit = Buttons.None;
        Enter(EchoPhase.Show);
    }

    private void ShowStep()
    {
        if (step < litUntil || step < showNextAt) return;
        if (lit != Buttons.None)
        {
            lit = Buttons.None;
            showNextAt = step + GapSteps;
            return;
        }
        if (showIndex < chain.Count)
        {
            Light(chain[showIndex++], OnSteps);
            return;
        }
        k = 0;
        deadline = step + PressTimeout;
        Enter(EchoPhase.Input);
    }

    private void StartTurn(int player)
    {
        Turn = player;
        k = 0;
        deadline = step + PressTimeout;
        seats[player].Idle();
        Enter(chain.Count > 0 ? EchoPhase.Input : EchoPhase.Add);
    }

    private static Buttons First(Buttons presses) => Colors.FirstOrDefault(c => presses.HasFlag(c), Buttons.None);

    private void InputStep()
    {
        var press = First(seats[Turn].TakePresses());
        if (press == Buttons.None)
        {
            if (step >= deadline) Slip();
            return;
        }
        if (press != Expected)
        {
            Slip();
            return;
        }
        Light(press, 6);
        Puff(press, 5);
        k++;
        deadline = step + PressTimeout;
        if (k < chain.Count) return;

        if (mode == EchoMode.Solo)
        {
            Score = chain.Count;
            foreach (var c in Colors) Puff(c, 6);
            if (chain.Count % 5 == 0) rings.Add(new Ring(32, 32, 1.4f, 34) { Color = RecallColors.Gold, AltColor = Color.White });
            Sfx.Play(chain.Count % 5 == 0 ? Sfx.Bonus : Sfx.Clear, 0.6f);
            Enter(EchoPhase.Good);
        }
        else Enter(EchoPhase.Add);
    }

    private void AddStep()
    {
        var press = First(seats[Turn].TakePresses());
        if (press == Buttons.None)
        {
            if (step >= deadline) Slip();
            return;
        }
        chain.Add(press);
        Light(press, 10);
        Puff(press, 10);
        Enter(EchoPhase.Good);
    }

    private void Slip()
    {
        expected = Phase == EchoPhase.Add ? Buttons.None : Expected;
        lit = Buttons.None;
        litUntil = 0;
        shake.Start(10, 2);
        Sfx.Play(RecallSounds.EchoWrong);
        if (mode == EchoMode.Chain)
        {
            roundWinner = 3 - Turn;
            wins[roundWinner]++;
        }
        Enter(EchoPhase.Fail);
    }

    private void Light(Buttons button, int forSteps)
    {
        lit = button;
        litUntil = step + forSteps;
        Sfx.Play(RecallSounds.EchoPad(button));
    }

    private static (int X, int Y) Corner(Buttons b) => b switch
    {
        Buttons.Red => (2, 2),
        Buttons.Yellow => (34, 2),
        Buttons.Green => (2, 34),
        _ => (34, 34),
    };

    private void Puff(Buttons b, int count)
    {
        var (x, y) = Corner(b);
        particles.Burst(x + 4, y + 4, Size - 8, Size - 8, Color.White, count);
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        var d = new OffsetDisplay(display);
        shake.Apply(d);
        var rotated = new RotatedDisplay(display);

        if (Reverse && Phase is EchoPhase.Show or EchoPhase.Input)
        {
            Gfx.Fill(d, 30, 0, 4, 64, CrossColor);
            Gfx.Fill(d, 0, 30, 64, 4, CrossColor);
        }
        DrawTimer(display);
        for (var i = 0; i < 4; i++) DrawQuadrant(d, Colors[i], i);
        DrawHub(d);
        if (mode == EchoMode.Chain) DrawPips(display);
        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);

        switch (Phase)
        {
            case EchoPhase.Ready when mode == EchoMode.Chain:
                Message(display, 1, "CHAIN", Turn == 1 ? "YOU START" : "ADD ONE EACH");
                Message(rotated, 2, "CHAIN", "ADD ONE EACH");
                break;
            case EchoPhase.RoundOver:
                for (var p = 1; p <= 2; p++)
                    Message(p == 1 ? display : rotated, p, roundWinner == p ? "YOUR ROUND" : "THEIR ROUND", $"CHAIN {chain.Count}");
                break;
            case EchoPhase.Over when step - phaseAt >= 10:
                if (mode == EchoMode.Solo) Message(display, 1, "CHAIN", Score.ToString());
                else
                    for (var p = 1; p <= 2; p++)
                        Message(p == 1 ? display : rotated, p, wins[p] > wins[3 - p] ? "YOU WIN" : "YOU LOSE", $"{wins[p]} - {wins[3 - p]}");
                break;
        }
    }

    private void DrawQuadrant(IDisplay d, Buttons b, int index)
    {
        var (x, y) = Corner(b);
        var on = Lit == b
                 || Phase == EchoPhase.Fail && expected == b && step / 5 % 2 == 0
                 || Phase == EchoPhase.Ready && mode == EchoMode.Solo && step / 8 % 4 == index;
        var color = RecallColors.Of(b);
        Gfx.Fill(d, x, y, Size, Size, on ? color : RecallColors.Dim(color, Phase == EchoPhase.Over ? 0.08f : 0.16f));
        foreach (var (cx, cy) in new[] { (x, y), (x + Size - 1, y), (x, y + Size - 1), (x + Size - 1, y + Size - 1) })
            d.SetPixel(cx, cy, Color.Black);
    }

    private void DrawHub(IDisplay d)
    {
        Gfx.Fill(d, 25, 26, 14, 13, Color.Black);
        string text;
        var color = Color.White;
        if (Phase == EchoPhase.Ready) text = mode == EchoMode.Solo ? "GO" : "";
        else if (mode == EchoMode.Solo)
        {
            text = (Phase == EchoPhase.Over ? Score : chain.Count).ToString();
            if (Reverse) color = Color.FromArgb(200, 120, 255);
            if (Phase is EchoPhase.Fail or EchoPhase.Over) color = RecallColors.Bad;
        }
        else
        {
            color = RecallColors.Player(Turn);
            text = Phase switch
            {
                EchoPhase.Input => (chain.Count - k).ToString(),
                EchoPhase.Add => "+",
                _ => chain.Count.ToString(),
            };
            if (Phase is EchoPhase.Input or EchoPhase.Add)
            {
                // A little arrow pointing at whoever is to press.
                if (Turn == 1)
                {
                    Gfx.Fill(d, 30, 36, 4, 1, color);
                    Gfx.Fill(d, 31, 37, 2, 1, color);
                }
                else
                {
                    Gfx.Fill(d, 31, 27, 2, 1, color);
                    Gfx.Fill(d, 30, 28, 4, 1, color);
                }
            }
        }
        if (text.Length > 0) TinyFont.Draw(d, 32 - (TinyFont.Width(text) + 1) / 2, 30, color, text);
    }

    // The time left to press runs round the edge of the panel.
    private void DrawTimer(IDisplay d)
    {
        if (Phase is not (EchoPhase.Input or EchoPhase.Add)) return;
        var left = Math.Clamp((deadline - step) / (float)PressTimeout, 0, 1);
        var n = (int)(left * 252);
        var color = mode == EchoMode.Solo ? Color.FromArgb(90, 90, 110) : RecallColors.Dim(RecallColors.Player(Turn), 0.6f);
        if (left < 0.25f && step / 4 % 2 == 0) color = RecallColors.Bad;
        for (var i = 0; i < n; i++)
        {
            var (x, y) = i switch
            {
                < 63 => (i, 0),
                < 126 => (63, i - 63),
                < 189 => (63 - (i - 126), 63),
                _ => (0, 63 - (i - 189)),
            };
            d.SetPixel(x, y, color);
        }
    }

    // Round wins, in the gap between the quadrants at each player's end.
    private void DrawPips(IDisplay d)
    {
        for (var i = 0; i < RoundsToWin; i++)
        {
            Gfx.Fill(d, 31, 59 - i * 4, 2, 2, i < wins[1] ? RecallColors.P1 : RecallColors.Dim(RecallColors.P1, 0.2f));
            Gfx.Fill(d, 31, 3 + i * 4, 2, 2, i < wins[2] ? RecallColors.P2 : RecallColors.Dim(RecallColors.P2, 0.2f));
        }
    }

    private static void Message(IDisplay d, int player, string top, string bottom)
    {
        var w = Math.Max(TinyFont.Width(top), TinyFont.Width(bottom)) + 6;
        Gfx.Panel(d, 32 - w / 2, 42, w, 15, RecallColors.Player(player));
        TinyFont.DrawCentered(d, 32, 44, RecallColors.Gold, top);
        TinyFont.DrawCentered(d, 32, 50, Color.White, bottom);
    }
}
