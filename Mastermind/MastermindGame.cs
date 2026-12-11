using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace Mastermind;

public enum MastermindMode
{
    /// <summary>One code: 4 pegs, 6 colours, 10 rows.</summary>
    Classic,
    /// <summary>Eight floors of codes, each harder than the last, from per-peg clues up to 6 pegs and 8 colours.</summary>
    Ladder,
    /// <summary>Crack as many codes as you can before the fuse round the screen burns down.</summary>
    Fuse,
    /// <summary>Two players crack the same code; first to crack it takes the round.</summary>
    Race,
    /// <summary>Each player sets a code in secret, then cracks the other's.</summary>
    Duel,
}

public enum MastermindPhase
{
    Pick,
    Set,
    Intro,
    Play,
    Reveal,
    Over,
}

/// <summary>
/// Mastermind, rebuilt for the 64x64 panel. It opens on a picker.
///
/// Solo modes (Classic, Ladder, Fuse) use the whole panel: the board on the left, and on the right
/// a live count of how many codes the clues still allow, which rolls down after each guess. Blue
/// spends an intel charge to light up a heat map of which colours can still sit in each slot, and
/// to say whether the draft is still a possible answer (LIVE) or already ruled out (DEAD). Scores
/// go to a high-score table per mode.
///
/// Two players sit at either end (Race, Duel), each with half the panel facing them. In Race both
/// crack one code, and each can read the other's clues upside down: spying is allowed. In Duel each
/// first sets a code for the other, shown only as blanks unless Blue is held. First to two rounds.
///
/// Controls: left/right picks a slot, up/down changes its colour (hold to repeat), Green sends,
/// Red clears a peg (in a duel's setup, rolls a random code), Blue is intel or peek.
///
/// Runs in fixed 30-per-second steps timed by a clock, like Tic Tac Toe and Tetris.
/// </summary>
public class MastermindGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    private const int RepeatDelay = 9;
    private const int RepeatEvery = 4;
    private const int RevealSteps = 96;
    private const int OverSteps = 240;
    private const int SkipAfter = 45;
    private const int WinsNeeded = 2;
    private const int MaxRounds = 5;
    private const int FuseStart = 120 * StepsPerSecond;
    private const int FuseMax = 180 * StepsPerSecond;
    private const int FuseBonus = 40 * StepsPerSecond;
    private const int FusePerimeter = 252;

    private static readonly Color Aqua = Color.FromArgb(40, 220, 214);
    private static readonly Color Pink = Color.FromArgb(255, 92, 170);
    private static readonly Color Send = Color.FromArgb(70, 236, 110);
    private static readonly Color Blue = Color.FromArgb(80, 150, 255);
    private static readonly Color Ink = Breaker.Ink;
    private static readonly Color Rail = Breaker.Rail;
    private static readonly Color Gold = Breaker.Gold;
    private static readonly Color Danger = Breaker.Danger;
    private static readonly Color Ember = Color.FromArgb(255, 120, 20);

    internal static readonly (Variant Variant, string Name)[] Floors =
    {
        (new Variant(3, 4, 8, ClueStyle.Spot), "WARM UP"),
        (new Variant(4, 5, 8, ClueStyle.Spot), "SPOT ON"),
        (new Variant(4, 6, 10, ClueStyle.Classic), "CLASSIC"),
        (new Variant(4, 6, 8, ClueStyle.Classic), "8 ROWS"),
        (new Variant(5, 6, 10, ClueStyle.Classic), "5 PEGS"),
        (new Variant(5, 7, 10, ClueStyle.Classic), "7 COLORS"),
        (new Variant(5, 8, 11, ClueStyle.Classic), "8 COLORS"),
        (new Variant(6, 8, 11, ClueStyle.Classic), "GRANDMASTER"),
    };

    private static readonly MastermindMode[] SoloModes = { MastermindMode.Classic, MastermindMode.Ladder, MastermindMode.Fuse };
    private static readonly MastermindMode[] DuoModes = { MastermindMode.Race, MastermindMode.Duel };

    private readonly int players;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly int[]? fixedSecret;
    private readonly Breaker[] boards = new Breaker[3];
    private readonly Pad[] pads = { null!, new(), new() };
    private readonly Dictionary<MastermindMode, int> best = new();

    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private int pick;

    // Solo.
    private int score;
    private int floor;
    private int cracks;
    private int streak;
    private int charges;
    private int fuse;
    private float shownFuse;
    private string outcome = "";

    // Two players.
    private readonly int[] wins = new int[3];
    private int round;
    private int roundWinner;
    private readonly bool[] outShown = new bool[3];

    private sealed class Pad
    {
        public bool Left, Right, Up, Down;
        public bool GreenWas = true, RedWas = true, BlueWas = true;
        public bool Green, Red, Blue;      // presses waiting for the next step
        public bool BlueHeld;
        public int HeldDir = -1, HeldSteps;
        public (bool, bool, bool)? Lights;
        public int LightsAt = int.MinValue;
    }

    /// <param name="players">1 for the solo modes, 2 for Race and Duel.</param>
    /// <param name="mode">Skip the picker and play this mode (for tests and tools).</param>
    /// <param name="secret">Use this code instead of random ones (for tests).</param>
    public MastermindGame(int players = 1, MastermindMode? mode = null, Func<double>? clockMs = null, Random? random = null,
        int[]? secret = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.players = players;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        fixedSecret = secret;
        boards[1] = new Breaker(players == 1 ? 0 : 1);
        if (players == 2) boards[2] = new Breaker(2);
        Phase = MastermindPhase.Pick;
        if (players == 1)
        {
            foreach (var m in SoloModes) best[m] = LoadBest(m);
        }
        if (mode != null)
        {
            pick = Math.Max(0, Array.IndexOf(Modes, mode.Value));
            Start(mode.Value);
        }
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // IHighScoreGame: one table per solo mode.
    public string HighScoreKey => $"mastermind-{Mode.ToString().ToLowerInvariant()}";
    public string HighScoreTitle => Mode switch
    {
        MastermindMode.Ladder => "MIND LADDER",
        MastermindMode.Fuse => "MIND FUSE",
        _ => "MASTERMIND",
    };
    public int FinalScore => players == 1 ? score : 0;

    // Read-only views, for tests and tools.
    public MastermindPhase Phase { get; private set; }
    public MastermindMode Mode { get; private set; }
    public int Steps => step;
    public int Score => score;
    public int Floor => floor;
    public int Cracks => cracks;
    public int Charges => charges;
    public int FuseSteps => fuse;
    public int Round => round;
    public int Wins(int player) => wins[player];
    public int PickIndex => pick;
    internal Breaker Board(int player) => boards[player];

    private MastermindMode[] Modes => players == 1 ? SoloModes : DuoModes;
    private bool Solo => players == 1;
    private Breaker Me => boards[1];
    private IEnumerable<int> Seats => Solo ? new[] { 1 } : new[] { 1, 2 };

    private static int LoadBest(MastermindMode mode)
    {
        try
        {
            var table = HighScoreTable.Load($"mastermind-{mode.ToString().ToLowerInvariant()}");
            return table.Entries.Count > 0 ? table.Entries[0].Score : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadPad(1, console);

    // Player 2 sits at the far end, so their stick is turned round to match what they see.
    public void Handle2PInput(IPlayerConsole console) => ReadPad(2, new PlayerConsoleInversionDecorator(console));

    private bool Listening(int player)
    {
        if (player == 2 && Solo) return false;
        return Phase switch
        {
            MastermindPhase.Pick => true,
            MastermindPhase.Set => !boards[player].Locked,
            MastermindPhase.Play => !boards[player].Done,
            MastermindPhase.Over => step - phaseAt >= SkipAfter,
            _ => false,
        };
    }

    private void ReadPad(int player, IPlayerConsole console)
    {
        var pad = pads[player];
        if (Listening(player))
        {
            // Only players who can act are read: each controller read is a slow I2C transfer.
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            pad.Left = stick.IsLeft();
            pad.Right = stick.IsRight();
            pad.Up = stick.IsUp();
            pad.Down = stick.IsDown();
            Edge(buttons.IsGreenPushed(), ref pad.GreenWas, ref pad.Green);
            Edge(buttons.IsRedPushed(), ref pad.RedWas, ref pad.Red);
            Edge(buttons.IsBluePushed(), ref pad.BlueWas, ref pad.Blue);
            pad.BlueHeld = buttons.IsBluePushed();
        }
        else
        {
            pad.Left = pad.Right = pad.Up = pad.Down = pad.BlueHeld = false;
            // A button held through a phase change mustn't count as a fresh press in the next.
            pad.GreenWas = pad.RedWas = pad.BlueWas = true;
        }

        // Lights say what a press would do. Written only when they change, or every half second.
        var lights = Lights(player);
        if (lights == pad.Lights && step - pad.LightsAt < StepsPerSecond / 2) return;
        console.LightButtons(red: lights.Item1, green: lights.Item2, blue: lights.Item3, yellow: false);
        pad.Lights = lights;
        pad.LightsAt = step;
    }

    private static void Edge(bool down, ref bool was, ref bool pressed)
    {
        if (down && !was) pressed = true;
        was = down;
    }

    private (bool Red, bool Green, bool Blue) Lights(int player)
    {
        if (player == 2 && Solo) return (false, false, false);
        var b = boards[player];
        return Phase switch
        {
            MastermindPhase.Pick => (false, true, false),
            MastermindPhase.Set when !b.Locked => (true, b.DraftFull, true),
            MastermindPhase.Play when !b.Done => (b.Draft[b.Cursor] != null, b.DraftFull && !b.Busy(step),
                Solo && !b.Intel && charges > 0),
            MastermindPhase.Over => (false, step - phaseAt >= SkipAfter, false),
            _ => (false, false, false),
        };
    }

    /// <summary>The stick as a single move this step, with hold-to-repeat: (dx, dy), up is +1.</summary>
    private (int Dx, int Dy) Stick(Pad pad)
    {
        // A diagonal belongs to the horizontal axis, so the peg being changed never slides away.
        var dir = pad.Left ? 0 : pad.Right ? 1 : pad.Up ? 2 : pad.Down ? 3 : -1;
        if (dir != pad.HeldDir)
        {
            pad.HeldDir = dir;
            pad.HeldSteps = 0;
        }
        else
        {
            pad.HeldSteps++;
            if (dir < 0 || pad.HeldSteps < RepeatDelay || (pad.HeldSteps - RepeatDelay) % RepeatEvery != 0) return (0, 0);
        }
        return dir switch { 0 => (-1, 0), 1 => (1, 0), 2 => (0, 1), 3 => (0, -1), _ => (0, 0) };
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
        shake.Update();
        foreach (var p in Seats)
        {
            boards[p].UpdateEffects();
            boards[p].LandPins(step);
        }
        if (Solo && Mode == MastermindMode.Fuse && Phase is MastermindPhase.Intro or MastermindPhase.Play or MastermindPhase.Reveal)
            FuseEffects();

        switch (Phase)
        {
            case MastermindPhase.Pick:
                PickStep();
                break;
            case MastermindPhase.Set:
                SetStep();
                break;
            case MastermindPhase.Intro:
                if (step - phaseAt >= IntroSteps) Enter(MastermindPhase.Play);
                break;
            case MastermindPhase.Play:
                PlayStep();
                break;
            case MastermindPhase.Reveal:
                if (step - phaseAt >= RevealSteps) AfterReveal();
                break;
            case MastermindPhase.Over:
                OverStep();
                break;
        }

        foreach (var p in Seats)
        {
            var pad = pads[p];
            pad.Green = pad.Red = pad.Blue = false;
        }
    }

    private void Enter(MastermindPhase phase)
    {
        Phase = phase;
        phaseAt = step;
    }

    private int IntroSteps => Mode switch
    {
        MastermindMode.Ladder => 60,
        MastermindMode.Fuse => cracks + fails == 0 ? 45 : 24,
        _ => 40,
    };

    private int fails;

    // ---------- Picker ----------

    private void PickStep()
    {
        foreach (var p in Seats)
        {
            var pad = pads[p];
            var (_, dy) = Stick(pad);
            if (dy != 0) pick = (pick - dy + Modes.Length) % Modes.Length;
            if (pad.Green)
            {
                Start(Modes[pick]);
                return;
            }
        }
    }

    private void Start(MastermindMode mode)
    {
        Mode = mode;
        charges = mode switch { MastermindMode.Classic => 1, MastermindMode.Ladder => 2, MastermindMode.Fuse => 1, _ => 0 };
        fuse = FuseStart;
        shownFuse = 0;
        if (mode == MastermindMode.Duel) BeginSet();
        else BeginCode();
    }

    private Variant CurrentVariant => Mode == MastermindMode.Ladder ? Floors[floor].Variant : Variant.Standard;

    private void BeginCode()
    {
        var variant = CurrentVariant;
        var secret = fixedSecret is { } s && s.Length == variant.Pegs ? s : MmRules.RandomCode(variant, random);
        round++;
        foreach (var p in Seats)
        {
            boards[p].NewCode(variant, secret, step);
            boards[p].ClearEffects();
            Layout(boards[p]);
            outShown[p] = false;
        }
        Enter(MastermindPhase.Intro);
    }

    private void Layout(Breaker b)
    {
        if (Solo)
        {
            b.BoardX = 3;
            b.BoardTop = 9;
            var width = (b.V.Pegs - 1) * Breaker.DraftPitch + 5;
            b.DraftX = 32 - (width + 1) / 2;
            b.DraftY = 56;
        }
        else
        {
            b.BoardX = 2;
            b.BoardTop = 9;
            b.DraftX = 2;
            b.DraftY = 51;
        }
    }

    // ---------- Duel setup ----------

    private void BeginSet()
    {
        round++;
        foreach (var p in Seats)
        {
            boards[p].StartSetting(Variant.Standard, step);
            boards[p].ClearEffects();
            Layout(boards[p]);
        }
        Enter(MastermindPhase.Set);
    }

    private void SetStep()
    {
        foreach (var p in Seats)
        {
            var b = boards[p];
            if (b.Locked) continue;
            var pad = pads[p];
            var (dx, dy) = Stick(pad);
            if (dx != 0)
            {
                b.Move(dx);
                Sfx.Play(Sfx.Tick, 0.5f);
            }
            if (dy != 0)
            {
                b.Cycle(dy, step);
                Sfx.Play(Sfx.Click, 0.5f, 0.9f + 0.04f * (b.Draft[b.Cursor] ?? 0));
            }
            if (pad.Red)
            {
                b.Randomize(random, step);
                Sfx.Play(Sfx.Swish);
            }
            if (pad.Green)
            {
                if (b.DraftFull)
                {
                    b.Locked = true;
                    Sfx.Play(Sfx.Select);
                    b.Flash(step, 12, p == 1 ? Aqua : Pink);
                    b.Rings.Add(new Ring(15, b.DraftY + 2, 1.4f, 20) { Color = p == 1 ? Aqua : Pink, AltColor = Rail });
                }
                else
                {
                    b.Send(step); // Flashes the gaps.
                    Sfx.Play(Sfx.Error, 0.5f);
                }
            }
        }

        if (!boards[1].Locked || !boards[2].Locked) return;
        // Each cracks the code the other set.
        var forOne = boards[2].DraftCode;
        var forTwo = boards[1].DraftCode;
        boards[1].NewCode(Variant.Standard, forOne, step);
        boards[2].NewCode(Variant.Standard, forTwo, step);
        foreach (var p in Seats) outShown[p] = false;
        Enter(MastermindPhase.Intro);
    }

    // ---------- Play ----------

    private void PlayStep()
    {
        foreach (var p in Seats) PlayInput(p);

        if (Solo)
        {
            if (Mode == MastermindMode.Fuse)
            {
                fuse--;
                if (fuse > 0 && fuse <= 10 * StepsPerSecond && fuse % StepsPerSecond == 0)
                    Sfx.Play(fuse / StepsPerSecond % 2 == 0 ? Sfx.TickTock : Sfx.Tock);
                if (fuse <= 0)
                {
                    fuse = 0;
                    TimeUp();
                    return;
                }
            }
            var last = Me.Last;
            if (last == null || step < last.DoneAt) return;
            if (Me.Solved) SoloCrack();
            else if (Me.Full) SoloFail();
            return;
        }

        // A board that runs out of rows sits out; the other keeps going.
        foreach (var p in Seats)
        {
            var b = boards[p];
            if (outShown[p] || !b.Full || b.Solved || b.Busy(step)) continue;
            outShown[p] = true;
            b.Flash(step, 14, Danger);
            Sfx.Play(Sfx.Miss);
        }

        // The round goes to whoever sent the winning row first, once its clues have landed.
        var first = Math.Min(boards[1].SolvedAt, boards[2].SolvedAt);
        if (first != int.MaxValue)
        {
            var landed = Seats.Any(p => boards[p].SolvedAt == first && !boards[p].Busy(step));
            if (!landed) return;
            var one = boards[1].SolvedAt == first;
            var two = boards[2].SolvedAt == first;
            EndRound(one && two ? 0 : one ? 1 : 2);
        }
        else if (Seats.All(p => boards[p].Full && !boards[p].Busy(step))) EndRound(0);
    }

    private void PlayInput(int p)
    {
        var b = boards[p];
        var pad = pads[p];
        var (dx, dy) = Stick(pad);
        if (b.Done) return;
        if (dx != 0)
        {
            b.Move(dx);
            Sfx.Play(Sfx.Tick, 0.5f);
        }
        if (dy != 0)
        {
            b.Cycle(dy, step);
            Sfx.Play(Sfx.Click, 0.5f, 0.9f + 0.04f * (b.Draft[b.Cursor] ?? 0));
        }
        if (pad.Red)
        {
            if (b.Draft[b.Cursor] != null)
            {
                b.Erase();
                Sfx.Play(Sfx.Back, 0.7f);
            }
            else
            {
                b.Bump(step);
                Sfx.Play(Sfx.Error, 0.5f);
            }
        }
        if (pad.Blue)
        {
            if (Solo && !b.Intel && charges > 0)
            {
                charges--;
                b.Intel = true;
                b.IntelAt = step;
                Sfx.Play(Sfx.PowerUp);
            }
            else
            {
                b.Bump(step);
                Sfx.Play(Sfx.Error, 0.5f);
            }
        }
        if (pad.Green)
        {
            if (b.Busy(step))
            {
                b.Bump(step);
                Sfx.Play(Sfx.Error, 0.5f);
            }
            else if (b.Send(step) != null) Sfx.Play(Sfx.Place);
            else Sfx.Play(Sfx.Error, 0.5f);
        }
    }

    private int CrackScore(Breaker b)
    {
        var v = b.V;
        var seconds = (step - b.CodeAt) / StepsPerSecond;
        var points = v.Difficulty * 10 * (v.Rows - b.Rows.Count + 1) + v.Difficulty * Math.Max(0, 90 - seconds) / 3;
        if (b.Intel) points = points * 2 / 3;
        if (Mode == MastermindMode.Ladder) points += 100 * (floor + 1);
        if (Mode == MastermindMode.Fuse) points = points * (4 + Math.Min(streak, 4)) / 4;
        return (points + 4) / 5 * 5;
    }

    private void SoloCrack()
    {
        var points = CrackScore(Me);
        score += points;
        cracks++;
        streak++;
        outcome = Mode == MastermindMode.Ladder && floor == Floors.Length - 1 ? "CHAMPION" : "CRACKED";
        Sfx.Play(Sfx.LevelUp);
        Celebrate(Me, Gold);
        Me.Pops.Add($"+{points}", 48, 44, Gold, 44);
        if (Mode == MastermindMode.Fuse)
        {
            fuse = Math.Min(FuseMax, fuse + FuseBonus);
            if (cracks % 3 == 0) charges++;
            Me.Pops.Add("+0:40", 48, 36, Ember, 44);
        }
        Enter(MastermindPhase.Reveal);
    }

    private void SoloFail()
    {
        fails++;
        streak = 0;
        outcome = "LOCKED";
        Sfx.Play(Sfx.Miss);
        Me.Flash(step, 18, Danger);
        shake.Start(10, 1, sidewaysOnly: true);
        Enter(MastermindPhase.Reveal);
    }

    private void TimeUp()
    {
        outcome = "TIME UP";
        Me.Flash(step, 18, Danger);
        shake.Start(12, 1);
        Enter(MastermindPhase.Over);
    }

    /// <summary>The crack: the secret drops in, rings spread from it and each peg bursts in its own colour.</summary>
    private void Celebrate(Breaker b, Color color)
    {
        hitStop.Trigger(4);
        b.Flash(step, 16, color);
        var centerX = b.DraftPegX(0) + ((b.V.Pegs - 1) * Breaker.DraftPitch + 5) / 2f;
        b.Rings.Add(new Ring(centerX, b.DraftY + 2, 1.3f, 26) { Color = color, AltColor = Color.White });
        b.Rings.Add(new Ring(centerX, b.DraftY + 2, 0.8f, 18) { Color = Color.White, AltColor = color });
        for (var i = 0; i < b.V.Pegs; i++)
            b.Fx.Burst(b.DraftPegX(i), b.DraftY - 2, 5, 3, PegArt.Colors[b.Secret[i]], 7);
    }

    private void EndRound(int winner)
    {
        roundWinner = winner;
        if (winner != 0) wins[winner]++;
        Sfx.Play(winner != 0 ? Sfx.LevelUp : Sfx.Bonus);
        foreach (var p in Seats)
        {
            if (winner == p || winner == 0 && boards[p].Solved) Celebrate(boards[p], p == 1 ? Aqua : Pink);
            else boards[p].Flash(step, 16, Danger);
        }
        if (winner != 0) shake.Start(8, 1, sidewaysOnly: true);
        Enter(MastermindPhase.Reveal);
    }

    private void AfterReveal()
    {
        if (Solo)
        {
            switch (Mode)
            {
                case MastermindMode.Ladder when Me.Solved && floor < Floors.Length - 1:
                    floor++;
                    if (floor is 3 or 6) charges++;
                    BeginCode();
                    return;
                case MastermindMode.Fuse:
                    BeginCode();
                    return;
                default:
                    if (outcome == "CHAMPION")
                    {
                        // Clearing the top floor is worth a bonus for every intel charge left over.
                        score += charges * 250;
                    }
                    Enter(MastermindPhase.Over);
                    return;
            }
        }

        if (wins[1] >= WinsNeeded || wins[2] >= WinsNeeded || round >= MaxRounds) Enter(MastermindPhase.Over);
        else if (Mode == MastermindMode.Duel) BeginSet();
        else BeginCode();
    }

    // ---------- Over ----------

    private void OverStep()
    {
        var t = step - phaseAt;
        // Confetti for a good finish.
        if (Solo && outcome is "CRACKED" or "CHAMPION" && t < 90 && t % 6 == 0)
            Me.Fx.Burst(random.Next(4, 56), 0, 4, 1, PegArt.Colors[random.Next(8)], 3);
        if (!Solo && t < 90 && t % 6 == 0)
        {
            var w = wins[1] > wins[2] ? 1 : wins[2] > wins[1] ? 2 : 0;
            if (w != 0) boards[w].Fx.Burst(random.Next(2, 28), 0, 3, 1, PegArt.Colors[random.Next(8)], 3);
        }

        var skip = t >= SkipAfter && Seats.Any(p => pads[p].Green);
        if (t < OverSteps && !skip) return;
        if (Solo) State = GameOverState.EndOfGame;
        else State = wins[1] > wins[2] ? GameOverState.Player1Wins
            : wins[2] > wins[1] ? GameOverState.Player2Wins
            : GameOverState.Draw;
    }

    // ---------- Fuse ----------

    private void FuseEffects()
    {
        // The drawn fuse catches up with the real one, so added time visibly grows back.
        shownFuse += (fuse - shownFuse) * 0.12f;
        if (Math.Abs(fuse - shownFuse) < 2) shownFuse = fuse;
        if (Phase == MastermindPhase.Play && step % 2 == 0)
        {
            var (x, y) = FusePoint(FuseLit - 1);
            Me.Fx.Add(x, y, (float)(random.NextDouble() - 0.5), -(float)random.NextDouble() * 0.8f,
                random.Next(3) == 0 ? Color.White : Gold, random.Next(5, 10));
        }
    }

    private int FuseLit => Math.Clamp((int)MathF.Ceiling(shownFuse / FuseMax * FusePerimeter), 1, FusePerimeter);

    /// <summary>The i-th pixel round the edge of the panel, clockwise from the top-left corner.</summary>
    private static (int X, int Y) FusePoint(int i)
    {
        i = Math.Clamp(i, 0, FusePerimeter - 1);
        if (i < 64) return (i, 0);
        if (i < 127) return (63, i - 63);
        if (i < 190) return (63 - (i - 126), 63);
        return (0, 63 - (i - 189));
    }

    // ---------- Draw ----------

    public void Draw(IDisplay display)
    {
        var root = new OffsetDisplay(new ClipDisplay(display));
        shake.Apply(root);
        if (Solo) DrawSolo(root);
        else
        {
            DrawSeat(root, 1);
            DrawSeat(new RotatedDisplay(root), 2);
        }
    }

    private void DrawSolo(IDisplay d)
    {
        var b = Me;
        if (Phase == MastermindPhase.Pick)
        {
            DrawSoloPicker(d);
            return;
        }
        if (Phase == MastermindPhase.Over)
        {
            DrawSoloOver(d);
            b.DrawEffects(d);
            return;
        }

        b.DrawFlash(d, step, 64);
        if (Mode == MastermindMode.Fuse) DrawFuse(d);

        // Header: what you're playing on the left, the score on the right.
        var label = Mode switch
        {
            MastermindMode.Ladder => $"FLOOR {floor + 1}",
            MastermindMode.Fuse => $"FUSE {(fuse + StepsPerSecond - 1) / StepsPerSecond}",
            _ => "CLASSIC",
        };
        var labelColor = Mode == MastermindMode.Fuse && fuse < 15 * StepsPerSecond ? ColorFx.Pulse(Danger, Ember, step, 5) : Aqua;
        if (Phase == MastermindPhase.Reveal)
        {
            label = outcome;
            labelColor = outcome == "LOCKED" ? Danger : ColorFx.Pulse(Gold, Color.White, step, 4);
        }
        TinyFont.Draw(d, 2, 2, labelColor, label);
        var scoreText = score.ToString();
        TinyFont.Draw(d, 62 - TinyFont.Width(scoreText), 2, Color.White, scoreText);
        d.DrawLine(1, 8, 62, 8, Rail);

        if (Phase == MastermindPhase.Intro)
        {
            DrawSoloIntro(d);
            return;
        }

        var editing = Phase == MastermindPhase.Play;
        if (b.Rows.Count == 0 && editing) DrawWelcome(d, b, 1, 7);
        else b.DrawBoard(d, step, Aqua, editing);
        d.DrawLine(33, 9, 33, 54, Rail);
        b.DrawIntel(d, step, Aqua, 35, 9, 28, charges);
        d.DrawLine(1, 55, 62, 55, Rail);
        var revealing = Phase == MastermindPhase.Reveal;
        b.DrawDraft(d, step, Aqua, revealing ? DraftView.Secret : DraftView.Edit, phaseAt);
        b.DrawEffects(d);
    }

    private void DrawSoloIntro(IDisplay d)
    {
        var t = step - phaseAt;
        var v = CurrentVariant;
        // A band of light sweeps down as the board resets.
        var sweepY = 9 + t * 3;
        if (sweepY < 63) d.DrawLine(1, sweepY, 62, sweepY, ColorFx.Dim(Aqua, 0.6f));

        string title, name;
        switch (Mode)
        {
            case MastermindMode.Ladder:
                title = $"FLOOR {floor + 1}";
                name = Floors[floor].Name;
                break;
            case MastermindMode.Fuse:
                title = $"CODE {cracks + fails + 1}";
                name = cracks + fails == 0 ? "LIGHT IT UP" : streak > 1 ? $"STREAK {streak}" : "NEXT LOCK";
                break;
            default:
                title = "CRACK IT";
                name = "4 PEGS 6 COLORS";
                break;
        }
        if (t >= 4) TinyFont.DrawCentered(d, 32, 16, Color.White, title, title.Length <= 7 ? 2 : 1);
        if (t >= 12) TinyFont.DrawCentered(d, 32, 30, Gold, name);
        if (t >= 20 && Mode == MastermindMode.Ladder)
        {
            TinyFont.DrawCentered(d, 32, 38, Ink, $"{v.Pegs} PEGS {v.Colors} COLORS");
            TinyFont.DrawCentered(d, 32, 46, v.Clues == ClueStyle.Spot ? Gold : Ink,
                v.Clues == ClueStyle.Spot ? "CLUE PER PEG" : $"{v.Rows} ROWS");
        }
        // The pegs of this floor's palette, popping in left to right.
        var shown = Math.Clamp((t - 24) / 3, 0, v.Colors);
        var x0 = 32 - (v.Colors * 6 - 1) / 2;
        for (var c = 0; c < shown; c++) PegArt.Draw(d, x0 + c * 6, 55, c, 5);
    }

    /// <summary>Before the first guess, the board explains itself.</summary>
    private static void DrawWelcome(IDisplay d, Breaker b, int x, int pitch)
    {
        var top = b.BoardTop + 1;
        TinyFont.Draw(d, x, top, Ink, "<> SLOT");
        TinyFont.Draw(d, x, top + pitch, Ink, "^V COLOR");
        TinyFont.Draw(d, x, top + pitch * 2, Send, "G SEND");
        TinyFont.Draw(d, x, top + pitch * 3, Pink, "R CLEAR");
        // What the pins mean: white for a peg in the right spot, amber for a right colour elsewhere.
        var spotY = top + pitch * 4;
        var colorY = top + pitch * 5;
        if (b.V.Clues == ClueStyle.Spot) d.DrawLine(x, spotY + 3, x + 2, spotY + 3, Breaker.ExactPin);
        else d.SetPixel(x + 1, spotY + 2, Breaker.ExactPin);
        TinyFont.Draw(d, x + 5, spotY, Breaker.ExactPin, "SPOT");
        d.SetPixel(x + 1, colorY + (b.V.Clues == ClueStyle.Spot ? 3 : 2), Breaker.NearPin);
        TinyFont.Draw(d, x + 5, colorY, Breaker.NearPin, "COLOR");
    }

    private void DrawFuse(IDisplay d)
    {
        var lit = FuseLit;
        var low = fuse < 15 * StepsPerSecond;
        for (var i = 0; i < lit - 1; i++)
        {
            var (x, y) = FusePoint(i);
            // A slow crawl of brighter dots runs along the cord toward the flame.
            var crawl = (i + step / 2) % 6 == 0;
            var color = low ? ColorFx.Pulse(Danger, ColorFx.Dim(Danger, 0.4f), step, 4) : ColorFx.Dim(Ember, crawl ? 0.7f : 0.32f);
            d.SetPixel(x, y, color);
        }
        var (ex, ey) = FusePoint(lit - 1);
        d.SetPixel(ex, ey, step % 4 < 2 ? Color.White : Gold);
    }

    private void DrawSoloPicker(IDisplay d)
    {
        DrawTitle(d, 32, 3, "MASTERMIND");
        // A code being cracked: pegs flick through colours, then settle as their pins light.
        for (var i = 0; i < 4; i++)
        {
            var settle = (step / 8 + i * 3) % 24;
            var color = settle < 12 ? (step / 4 + i) % 6 : (i * 2 + step / 192) % 6;
            PegArt.Draw(d, 13 + i * 7, 11, color, 5);
            var pinLit = settle >= 12;
            d.SetPixel(44 + i % 2 * 2, 12 + i / 2 * 2, pinLit ? i < 2 ? Breaker.ExactPin : Breaker.NearPin : Rail);
        }

        for (var i = 0; i < SoloModes.Length; i++)
        {
            var y = 20 + i * 8;
            var on = i == pick;
            var name = SoloModes[i].ToString().ToUpperInvariant();
            if (on)
            {
                d.DrawRectangle(4, y - 2, 56, 9, ColorFx.Dim(Aqua, 0.6f));
                TinyFont.Draw(d, 7, y, step / 8 % 2 == 0 ? Aqua : Color.White, ">");
            }
            TinyFont.DrawCentered(d, 33, y, on ? Color.White : ColorFx.Dim(Ink, 0.7f), name);
        }

        var (line1, line2) = SoloModes[pick] switch
        {
            MastermindMode.Classic => ("4 PEGS 6 COLORS", "10 ROWS"),
            MastermindMode.Ladder => ("8 FLOORS", "HARDER EACH ONE"),
            _ => ("BEAT THE FUSE", "+0:40 A CRACK"),
        };
        TinyFont.DrawCentered(d, 32, 45, Ink, line1);
        TinyFont.DrawCentered(d, 32, 51, Ink, line2);
        var top = best.TryGetValue(SoloModes[pick], out var s) && s > 0 ? $"BEST {s}" : "G START";
        TinyFont.DrawCentered(d, 32, 58, top.StartsWith("BEST") ? Gold : Send, top);
    }

    private void DrawSoloOver(IDisplay d)
    {
        var t = step - phaseAt;
        var good = outcome is "CRACKED" or "CHAMPION";
        var headline = Mode switch
        {
            MastermindMode.Fuse => "TIME UP",
            MastermindMode.Ladder when outcome == "CHAMPION" => "CHAMPION",
            MastermindMode.Ladder => $"FLOOR {floor + 1}",
            _ => outcome,
        };
        var headColor = good ? ColorFx.Pulse(Gold, Color.White, step, 6) : headline == "TIME UP" ? Ember : Danger;
        TinyFont.DrawCentered(d, 32, 4, headColor, headline, headline.Length <= 7 ? 2 : 1);

        if (Mode == MastermindMode.Classic && !good) DrawSecretRow(d, 20);
        else
        {
            var stat = Mode switch
            {
                MastermindMode.Fuse => cracks == 1 ? "1 CODE" : $"{cracks} CODES",
                MastermindMode.Ladder when outcome == "CHAMPION" => "ALL 8 FLOORS",
                MastermindMode.Ladder => outcome == "LOCKED" ? "LOCKED OUT" : "CLIMBED",
                _ => $"IN {Me.Rows.Count} ROWS",
            };
            TinyFont.DrawCentered(d, 32, 20, Ink, stat);
        }

        TinyFont.DrawCentered(d, 32, 30, Ink, "SCORE");
        // The score counts up.
        var shownScore = (int)(score * Math.Min(1f, t / 40f));
        TinyFont.DrawCentered(d, 32, 37, Color.White, shownScore.ToString(), 2);

        var previous = best.GetValueOrDefault(Mode);
        if (t >= 44)
        {
            if (score > previous && score > 0) TinyFont.DrawCentered(d, 32, 53, ColorFx.Pulse(Gold, Color.White, step, 5), "NEW BEST!");
            else if (previous > 0) TinyFont.DrawCentered(d, 32, 53, Gold, $"BEST {previous}");
        }
    }

    private void DrawSecretRow(IDisplay d, int y)
    {
        var b = Me;
        var width = (b.V.Pegs - 1) * Breaker.DraftPitch + 5;
        var x0 = 32 - (width + 1) / 2;
        for (var i = 0; i < b.V.Pegs; i++) PegArt.Draw(d, x0 + i * Breaker.DraftPitch, y, b.Secret[i], 5);
    }

    private static void DrawTitle(IDisplay d, int centerX, int y, string text)
    {
        var x = centerX - TinyFont.Width(text) / 2;
        for (var i = 0; i < text.Length; i++)
            TinyFont.Draw(d, x + i * TinyFont.Advance, y, PegArt.Colors[i % 6], text[i].ToString());
    }

    // ---------- Two players ----------

    private void DrawSeat(IDisplay d, int p)
    {
        var b = boards[p];
        var accent = p == 1 ? Aqua : Pink;
        var rival = p == 1 ? 2 : 1;
        d.DrawLine(31, 0, 31, 63, Rail);

        if (Phase == MastermindPhase.Pick)
        {
            DrawSeatPicker(d, accent);
            return;
        }
        if (Phase == MastermindPhase.Over)
        {
            DrawSeatOver(d, p, accent);
            b.DrawEffects(d);
            return;
        }

        b.DrawFlash(d, step, 31);

        // Header: who you are, rounds won, and rows used.
        TinyFont.Draw(d, 1, 1, accent, $"P{p}");
        for (var i = 0; i < WinsNeeded; i++)
        {
            var x = 11 + i * 4;
            if (wins[p] > i) d.DrawRectangle(x, 2, 3, 3, Gold, Gold);
            else d.DrawRectangle(x, 2, 3, 3, Rail);
        }
        if (Phase is MastermindPhase.Play or MastermindPhase.Reveal)
        {
            var tries = $"{Math.Min(b.Rows.Count + 1, b.V.Rows)}";
            TinyFont.Draw(d, 30 - TinyFont.Width(tries), 1, Ink, tries);
        }
        d.DrawLine(0, 7, 30, 7, Rail);

        if (Phase == MastermindPhase.Set)
        {
            DrawSeatSet(d, p, accent);
            return;
        }
        if (Phase == MastermindPhase.Intro)
        {
            var t = step - phaseAt;
            TinyFont.DrawCentered(d, 15, 14, Color.White, $"ROUND {round}");
            if (t >= 10) TinyFont.DrawCentered(d, 15, 24, Gold, Mode == MastermindMode.Race ? "SAME" : $"P{rival}S");
            if (t >= 10) TinyFont.DrawCentered(d, 15, 31, Gold, "CODE");
            if (t >= 20 && Mode == MastermindMode.Race) TinyFont.DrawCentered(d, 15, 41, Ink, "SPYING OK");
            var sweepY = 8 + t * 2;
            if (sweepY < 63) d.DrawLine(0, sweepY, 30, sweepY, ColorFx.Dim(accent, 0.6f));
            return;
        }

        var editing = Phase == MastermindPhase.Play && !b.Done;
        if (b.Rows.Count == 0 && editing) DrawWelcome(d, b, 0, 6);
        else b.DrawBoard(d, step, accent, editing);
        d.DrawLine(0, 49, 30, 49, Rail);

        DraftView view;
        if (Phase == MastermindPhase.Reveal) view = DraftView.Secret;
        else if (b.Full && !b.Busy(step)) view = DraftView.Waiting;
        else view = DraftView.Edit;
        b.DrawDraft(d, step, accent, view, phaseAt);

        string prompt;
        Color color;
        if (Phase == MastermindPhase.Reveal)
        {
            (prompt, color) = roundWinner == p ? ("CRACKED", ColorFx.Pulse(Gold, Color.White, step, 4))
                : roundWinner == 0 ? ("DRAW", Ink)
                : ("BEATEN", Danger);
        }
        else if (b.Full && !b.Busy(step)) (prompt, color) = ("OUT", Danger);
        else if (b.Busy(step)) (prompt, color) = ("...", Ink);
        else if (b.DraftFull) (prompt, color) = ("G SEND", Send);
        else (prompt, color) = (b.Space.Count < 1000 ? $"{b.Space.Count} LEFT" : $"{b.Space.Count}", Ink);
        TinyFont.DrawCentered(d, 15, 58, color, prompt);
        b.DrawEffects(d);
    }

    private void DrawSeatSet(IDisplay d, int p, Color accent)
    {
        var b = boards[p];
        var rival = p == 1 ? 2 : 1;
        if (b.Locked)
        {
            TinyFont.DrawCentered(d, 15, 14, accent, "LOCKED");
            TinyFont.DrawCentered(d, 15, 24, Ink, "WAITING");
            TinyFont.DrawCentered(d, 15, 31, Ink, $"FOR P{rival}");
        }
        else
        {
            TinyFont.DrawCentered(d, 15, 10, Color.White, "SET A");
            TinyFont.DrawCentered(d, 15, 17, Color.White, "CODE");
            TinyFont.DrawCentered(d, 15, 24, Gold, $"FOR P{rival}");
            TinyFont.Draw(d, 0, 33, Pink, "R RANDOM");
            TinyFont.Draw(d, 0, 40, Blue, "B PEEK");
        }
        d.DrawLine(0, 49, 30, 49, Rail);
        b.DrawDraft(d, step, accent, DraftView.Hidden, peek: pads[p].BlueHeld && !b.Locked);
        var (prompt, color) = b.Locked ? ("SET", accent) : b.DraftFull ? ("G LOCK", Send) : ("FILL 4", Ink);
        TinyFont.DrawCentered(d, 15, 58, color, prompt);
        b.DrawEffects(d);
    }

    private void DrawSeatPicker(IDisplay d, Color accent)
    {
        DrawTitle(d, 15, 2, "MASTER");
        DrawTitle(d, 15, 9, "MIND");
        for (var i = 0; i < DuoModes.Length; i++)
        {
            var y = 21 + i * 9;
            var on = i == pick;
            if (on) d.DrawRectangle(1, y - 2, 29, 9, ColorFx.Dim(accent, 0.6f));
            TinyFont.DrawCentered(d, 15, y, on ? Color.White : ColorFx.Dim(Ink, 0.7f), DuoModes[i].ToString().ToUpperInvariant());
        }
        var (line1, line2) = DuoModes[pick] == MastermindMode.Race ? ("SAME", "CODE") : ("SET", "THEIRS");
        TinyFont.DrawCentered(d, 15, 42, Ink, line1);
        TinyFont.DrawCentered(d, 15, 48, Ink, line2);
        TinyFont.DrawCentered(d, 15, 57, Send, "G GO");
    }

    private void DrawSeatOver(IDisplay d, int p, Color accent)
    {
        var rival = p == 1 ? 2 : 1;
        var won = wins[p] > wins[rival];
        var draw = wins[p] == wins[rival];
        var (title, color) = draw ? ("DRAW", Ink) : won ? ("YOU WIN", ColorFx.Pulse(Gold, Color.White, step, 6)) : ("YOU LOSE", Danger);
        TinyFont.DrawCentered(d, 15, 12, color, title);
        TinyFont.DrawCentered(d, 15, 26, accent, $"{wins[p]} - {wins[rival]}");
        // The last code, so the loser sees what beat them.
        var b = boards[p];
        for (var i = 0; i < b.V.Pegs && b.Secret.Length == b.V.Pegs; i++) PegArt.Draw(d, 2 + i * 7, 40, b.Secret[i], 5);
    }
}
