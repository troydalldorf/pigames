using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Scores;
using Core.Sounds;

namespace Patchbay;

public enum PatchbayMode
{
    /// <summary>One player: Ladder or Surge, picked on the opening screen.</summary>
    Solo,
    /// <summary>Two players, each on their own half with the same board; first to solve takes the point.</summary>
    Race,
    /// <summary>Two players on one shared board: a wire belongs to whoever closes it.</summary>
    Claim,
}

public enum PatchbayRun { Ladder, Surge }

public enum PatchbayPhase
{
    Pick,     // 1P: choose Ladder (and its starting size) or Surge.
    Intro,    // The board's jacks pop in (Race: a countdown).
    Play,
    Solved,   // The board powers up (Race: the round's result).
    Over,     // The final card, then the game reports its result.
}

/// <summary>
/// Patchbay: an original wire puzzle for the 64x64 panel. Connect each pair of coloured jacks
/// with a wire. Wires can't cross, and a board is only solved when every cell carries a wire.
///
///   Stick moves the cursor (hold to run). Hold Green on a jack or a wire and steer to draw it;
///   steer back over it to shorten it. Red pulls the wire under the cursor. Blue lays one wire
///   along its known route, at a cost (1P only). Yellow is the arcade's pause.
///
/// Bridges carry two wires across each other: one straight across, one straight up and down.
///
/// 1P LADDER: 5x5 up to 10x10, three boards a rung. From 6x6 the second board of each rung has
/// bridges (two from 8x8) and from 7x7 the third has dead cells. Stars come from hints, a time
/// bonus from speed. You can start from any rung you've reached.
/// 1P SURGE: two minutes on the clock; each solved board adds time and the boards grow, with a
/// bridge from the fifth board on.
/// 2P RACE: each player has the same 5x5 on their own half; first to solve takes the point, first to 5.
/// CLAIM: one 8x8 board for both. Close a wire and it's yours and locked; run through your rival's
/// unfinished wire and you cut it. When every wire is closed, the player with more cells wins.
///
/// Runs in fixed 30-per-second steps timed by a clock.
/// </summary>
public sealed partial class PatchbayGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    public const int Rungs = 6;
    public const int BoardsPerRung = 3;
    public const int FirstSize = 5;
    public const int SurgeStartSeconds = 120;
    public const int SurgeHintSeconds = 10;
    public const int RaceSize = 5;
    public const int RaceTarget = 5;
    public const int ClaimSize = 8;

    private const int RepeatDelay = 8;
    private const int RepeatEvery = 3;
    private const int IntroSteps = 24;
    private const int CountdownSteps = 45;
    private const int LadderSolvedSteps = 80;
    private const int SurgeSolvedSteps = 40;
    private const int RaceRoundSteps = 70;
    private const int OverSteps = 100;
    private const int SkipAfter = 30;        // A solved card can be skipped with Green after this long.

    private readonly PatchbayMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { null!, new(), new() };
    private readonly Patchwork?[] work = new Patchwork?[3];
    private readonly int[][] closedAt = { Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>() };
    private readonly int[] wins = new int[3];

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private PatchbayRun run;
    private int pickRow;
    private int pickRung;
    private int unlocked;
    private int bestLadder, bestSurge;
    private int rung, boardInRung;
    private int score;
    private int lastPoints, lastStars, lastBonusSeconds;
    private int boardsSolved;
    private int hints;
    private int boardStartStep;
    private int surgeLeft;
    private int round;
    private int roundWinner;
    private bool ladderDone;
    private GameOverState result = GameOverState.EndOfGame;

    private sealed class Seat
    {
        public int X, Y;
        public int Drawing = -1;
        public int HeldDx, HeldDy, HeldSteps;
        public int PendingDx, PendingDy;
        public bool Green, Red, Blue;
        public bool GreenWas = true, RedWas = true, BlueWas = true;
        public bool PendingGreen, PendingRed, PendingBlue;
        public int BumpUntil = -1;
        public (bool, bool, bool, bool)? LightShown;
        public int LightWrittenAt = int.MinValue;
    }

    /// <param name="mode">Which game.</param>
    /// <param name="run">1P only: skip the opening screen and play this (for tests and tools).</param>
    /// <param name="startRung">With <paramref name="run"/> Ladder: the rung to start on.</param>
    public PatchbayGame(PatchbayMode mode = PatchbayMode.Solo, PatchbayRun? run = null, int startRung = 0,
        Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        switch (mode)
        {
            case PatchbayMode.Solo:
                unlocked = LoadUnlocked();
                bestLadder = Best("patchbay-ladder");
                bestSurge = Best("patchbay-surge");
                Phase = PatchbayPhase.Pick;
                pickRung = unlocked;
                if (run != null)
                {
                    pickRow = run == PatchbayRun.Ladder ? 0 : 1;
                    pickRung = Math.Clamp(startRung, 0, Rungs - 1);
                    StartSolo();
                }
                break;
            case PatchbayMode.Race:
                NewRaceRound();
                break;
            case PatchbayMode.Claim:
                SetBoard(1, new Patchwork(PatchBoard.Generate(ClaimSize, ClaimWires, 0, NewSeed()), lockClosed: true));
                CentreCursors();
                Enter(PatchbayPhase.Intro);
                break;
        }
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // ---------- Read-only views, for tests and tools ----------

    public PatchbayMode Mode => mode;
    public PatchbayRun Run => run;
    public PatchbayPhase Phase { get; private set; }
    public int Steps => step;
    public int PhaseSteps => step - phaseAt;
    /// <summary>The board <paramref name="player"/> is playing (both play the same one in Claim).</summary>
    public Patchwork Work(int player) => (mode == PatchbayMode.Race ? work[player] : work[1])!;
    public (int X, int Y) Cursor(int player) => (seats[player].X, seats[player].Y);
    public int CursorCell(int player) => Work(player).Board.Index(seats[player].X, seats[player].Y);
    public int Drawing(int player) => seats[player].Drawing;
    /// <summary>True when the player sits across the box from the picture and steers the other way round.</summary>
    public bool Inverted(int player) => mode == PatchbayMode.Claim && player == 2;
    public int Rung => rung;
    public int BoardInRung => boardInRung;
    public int Score => score;
    public int BoardsSolved => boardsSolved;
    public int Hints => hints;
    public int SurgeSecondsLeft => (surgeLeft + StepsPerSecond - 1) / StepsPerSecond;
    public int Wins(int player) => wins[player];
    public int Round => round;
    public int Unlocked => unlocked;
    public bool LadderDone => ladderDone;

    public bool CanAct(int player) => Phase switch
    {
        PatchbayPhase.Pick => player == 1,
        PatchbayPhase.Play => player == 1 || mode != PatchbayMode.Solo,
        PatchbayPhase.Solved => player == 1 && mode == PatchbayMode.Solo,
        _ => false,
    };

    // ---------- High scores and saved progress ----------

    public string HighScoreKey => mode switch
    {
        PatchbayMode.Race => "patchbay-race",
        PatchbayMode.Claim => "patchbay-claim",
        _ => run == PatchbayRun.Ladder ? "patchbay-ladder" : "patchbay-surge",
    };

    public string HighScoreTitle => run == PatchbayRun.Ladder ? "PATCHBAY LADDER" : "PATCHBAY SURGE";
    public int FinalScore => mode == PatchbayMode.Solo ? score : 0;

    private static int Best(string key) =>
        HighScoreTable.Load(key).Entries.Select(e => e.Score).DefaultIfEmpty(0).Max();

    private static string UnlockFile => Path.Combine(Path.GetDirectoryName(HighScoreTable.Directory)!, "patchbay-ladder.txt");

    private static int LoadUnlocked()
    {
        try
        {
            return File.Exists(UnlockFile) && int.TryParse(File.ReadAllText(UnlockFile).Trim(), out var r) ? Math.Clamp(r, 0, Rungs - 1) : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private void SaveUnlocked()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UnlockFile)!);
            File.WriteAllText(UnlockFile, unlocked.ToString());
        }
        catch (Exception e)
        {
            Console.WriteLine($"Patchbay: couldn't save the ladder: {e.Message}");
        }
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode != PatchbayMode.Solo) PlayerInput(2, console);
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        if (CanAct(player))
        {
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            var (dx, dy) = Direction(stick, seat);
            if (Inverted(player)) (dx, dy) = (-dx, -dy);
            if ((dx, dy) != (0, 0) && (dx, dy) != (seat.HeldDx, seat.HeldDy)) (seat.PendingDx, seat.PendingDy) = (dx, dy);
            (seat.HeldDx, seat.HeldDy) = (dx, dy);
            seat.Green = buttons.IsGreenPushed();
            seat.Red = buttons.IsRedPushed();
            seat.Blue = buttons.IsBluePushed();
            if (seat.Green && !seat.GreenWas) seat.PendingGreen = true;
            if (seat.Red && !seat.RedWas) seat.PendingRed = true;
            if (seat.Blue && !seat.BlueWas) seat.PendingBlue = true;
            seat.GreenWas = seat.Green;
            seat.RedWas = seat.Red;
            seat.BlueWas = seat.Blue;
        }
        else
        {
            // A press has to start while you can act: one held through a change of phase doesn't count.
            seat.HeldDx = seat.HeldDy = seat.PendingDx = seat.PendingDy = 0;
            seat.Green = seat.Red = seat.Blue = false;
            seat.PendingGreen = seat.PendingRed = seat.PendingBlue = false;
            seat.GreenWas = seat.RedWas = seat.BlueWas = true;
            seat.Drawing = -1;
        }

        // Lights show what each button would do now. Written only when they change, or every half second.
        var lights = Lights(player);
        if (lights == seat.LightShown && step - seat.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(lights.Red, lights.Green, lights.Blue, lights.Yellow);
        seat.LightShown = lights;
        seat.LightWrittenAt = step;
    }

    // One direction at a time: on a diagonal keep whichever half of it was already held, else go sideways.
    private static (int, int) Direction(JoystickDirection stick, Seat seat)
    {
        int dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        int dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        if (dx != 0 && dy != 0)
        {
            if (seat.HeldDy == dy && seat.HeldDx == 0) return (0, dy);
            return (dx, 0);
        }
        return (dx, dy);
    }

    private (bool Red, bool Green, bool Blue, bool Yellow) Lights(int player)
    {
        if (!CanAct(player)) return (false, false, false, false);
        if (Phase is PatchbayPhase.Pick or PatchbayPhase.Solved) return (false, true, false, false);
        var seat = seats[player];
        var w = Work(player);
        var cell = CursorCell(player);
        var on = w.WireOn(cell);
        var pickable = on >= 0 && !(w.LockClosed && w.Closed(on)) && (w.Board.JackAt(cell) >= 0 || w.Path(on).Contains(cell));
        var pullable = on >= 0 && w.Path(on).Count > 0 && !(w.LockClosed && w.Closed(on));
        var hint = mode == PatchbayMode.Solo && w.FirstOffRoute() >= 0;
        return (pullable, seat.Drawing >= 0 || pickable, hint, false);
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
        for (var i = 0; i < Math.Min(steps, 3) && State == GameOverState.None; i++) Step();
    }

    private void Step()
    {
        step++;
        UpdateEffects();
        switch (Phase)
        {
            case PatchbayPhase.Pick:
                PickStep();
                break;
            case PatchbayPhase.Intro:
                if (step - phaseAt >= (mode == PatchbayMode.Race ? CountdownSteps : IntroSteps))
                {
                    Enter(PatchbayPhase.Play);
                    boardStartStep = step;
                }
                break;
            case PatchbayPhase.Play:
                for (var p = 1; p <= (mode == PatchbayMode.Solo ? 1 : 2); p++)
                {
                    if (Phase != PatchbayPhase.Play) break;
                    SeatStep(p);
                }
                if (Phase == PatchbayPhase.Play && mode == PatchbayMode.Solo && run == PatchbayRun.Surge && surgeLeft is > 0 and <= 10 * StepsPerSecond && surgeLeft % StepsPerSecond == 0)
                    Sfx.Play((surgeLeft / StepsPerSecond) % 2 == 0 ? Sfx.TickTock : Sfx.Tock);
                if (Phase == PatchbayPhase.Play && mode == PatchbayMode.Solo && run == PatchbayRun.Surge && --surgeLeft <= 0)
                {
                    surgeLeft = 0;
                    seats[1].Drawing = -1;
                    result = GameOverState.EndOfGame;
                    Enter(PatchbayPhase.Over);
                }
                break;
            case PatchbayPhase.Solved:
                SolvedStep();
                break;
            case PatchbayPhase.Over:
                if (step - phaseAt >= OverSteps) State = result;
                break;
        }
    }

    private void Enter(PatchbayPhase phase)
    {
        Phase = phase;
        phaseAt = step;
    }

    /// <summary>A move asked for this step: a fresh push now, or a held one once it starts repeating.</summary>
    private static (int Dx, int Dy) NextMove(Seat seat)
    {
        if ((seat.PendingDx, seat.PendingDy) != (0, 0))
        {
            var move = (seat.PendingDx, seat.PendingDy);
            seat.PendingDx = seat.PendingDy = 0;
            seat.HeldSteps = 0;
            return move;
        }
        if ((seat.HeldDx, seat.HeldDy) == (0, 0))
        {
            seat.HeldSteps = 0;
            return (0, 0);
        }
        seat.HeldSteps++;
        return seat.HeldSteps >= RepeatDelay && (seat.HeldSteps - RepeatDelay) % RepeatEvery == 0 ? (seat.HeldDx, seat.HeldDy) : (0, 0);
    }

    // ---------- 1P: the opening screen ----------

    private void PickStep()
    {
        var seat = seats[1];
        var (dx, dy) = NextMove(seat);
        if (dy != 0) pickRow = Math.Clamp(pickRow + dy, 0, 1);
        if (dx != 0 && pickRow == 0) pickRung = Math.Clamp(pickRung + dx, 0, unlocked);
        if (seat.PendingGreen)
        {
            seat.PendingGreen = false;
            StartSolo();
        }
        seat.PendingRed = seat.PendingBlue = false;
    }

    public int PickRow => pickRow;
    public int PickRung => pickRung;

    private void StartSolo()
    {
        run = pickRow == 0 ? PatchbayRun.Ladder : PatchbayRun.Surge;
        rung = run == PatchbayRun.Ladder ? pickRung : 0;
        boardInRung = 0;
        score = 0;
        boardsSolved = 0;
        surgeLeft = SurgeStartSeconds * StepsPerSecond;
        NewSoloBoard();
    }

    private int SoloSize => run == PatchbayRun.Ladder
        ? FirstSize + rung
        : boardsSolved switch { < 2 => 5, < 4 => 6, < 7 => 7, _ => 8 };

    private void NewSoloBoard()
    {
        var size = SoloSize;
        var ladder = run == PatchbayRun.Ladder;
        var dead = ladder && boardInRung == BoardsPerRung - 1 && size >= 7 ? size - 3 : 0;
        var bridges = ladder ? (boardInRung == 1 && size >= 6 ? (size >= 8 ? 2 : 1) : 0) : boardsSolved >= 4 ? 1 : 0;
        var wires = dead > 0 ? size - 1 : size;
        SetBoard(1, new Patchwork(PatchBoard.Generate(size, wires, dead, NewSeed(), bridges)));
        hints = 0;
        CentreCursors();
        Enter(PatchbayPhase.Intro);
    }

    // ---------- 2P ----------

    private static int ClaimWires => ClaimSize;

    private void NewRaceRound()
    {
        round++;
        var board = PatchBoard.Generate(RaceSize, RaceSize, 0, NewSeed());
        SetBoard(1, new Patchwork(board));
        SetBoard(2, new Patchwork(board));
        roundWinner = 0;
        CentreCursors();
        Enter(PatchbayPhase.Intro);
    }

    private int NewSeed() => random.Next(1, int.MaxValue);

    private void SetBoard(int table, Patchwork w)
    {
        work[table] = w;
        closedAt[table] = Enumerable.Repeat(-1, w.Board.Wires.Count).ToArray();
        ClearEffects(table);
    }

    private void CentreCursors()
    {
        for (var p = 1; p <= 2; p++)
        {
            var size = (work[mode == PatchbayMode.Race ? p : 1] ?? work[1])!.Board.Size;
            seats[p].X = seats[p].Y = size / 2;
            seats[p].Drawing = -1;
        }
    }

    // ---------- Playing ----------

    private int Table(int player) => mode == PatchbayMode.Race ? player : 1;

    private void SeatStep(int p)
    {
        var seat = seats[p];
        var w = Work(p);
        if (seat.PendingGreen)
        {
            seat.PendingGreen = false;
            TryBegin(p);
        }
        if (!seat.Green) seat.Drawing = -1;
        if (seat.PendingRed)
        {
            seat.PendingRed = false;
            var on = w.WireOn(CursorCell(p));
            if (on >= 0 && w.Pull(on))
            {
                closedAt[Table(p)][on] = -1;
                for (var q = 1; q <= 2; q++)
                    if (seats[q].Drawing == on && Table(q) == Table(p)) seats[q].Drawing = -1;
                Sfx.Play(Sfx.Back);
                PulledEffect(p, on);
                AfterChange(p);
            }
            else Bump(p);
        }
        if (seat.PendingBlue)
        {
            seat.PendingBlue = false;
            if (mode == PatchbayMode.Solo) Hint();
        }
        if (Phase != PatchbayPhase.Play) return;
        var (dx, dy) = NextMove(seat);
        if ((dx, dy) != (0, 0)) Move(p, dx, dy);
    }

    private void TryBegin(int p)
    {
        var seat = seats[p];
        var w = Work(p);
        var cell = CursorCell(p);
        var target = w.WireOn(cell);
        var other = seats[3 - p];
        // Two players can't hold the same wire.
        if (mode == PatchbayMode.Claim && target >= 0 && other.Drawing == target)
        {
            Bump(p);
            return;
        }
        var wire = w.Begin(cell);
        if (wire < 0)
        {
            Bump(p);
            return;
        }
        seat.Drawing = wire;
        Sfx.Play(Sfx.Click);
        closedAt[Table(p)][wire] = w.Closed(wire) ? closedAt[Table(p)][wire] : -1;
        PickedEffect(p, wire, cell);
    }

    private void Move(int p, int dx, int dy)
    {
        var seat = seats[p];
        var w = Work(p);
        int nx = seat.X + dx, ny = seat.Y + dy;
        if (!w.Board.Inside(nx, ny))
        {
            Bump(p);
            return;
        }
        if (seat.Drawing < 0)
        {
            (seat.X, seat.Y) = (nx, ny);
            Sfx.Play(Sfx.Tick, 0.5f);
            return;
        }
        var wire = seat.Drawing;
        var cell = w.Board.Index(nx, ny);
        var res = w.Extend(wire, cell, out var cut);
        if (res == StepResult.Blocked)
        {
            Bump(p);
            return;
        }
        (seat.X, seat.Y) = (nx, ny);
        if (res != StepResult.Closed) Sfx.Play(Sfx.Tick, 0.6f, res == StepResult.Backed ? 0.8f : 1.15f);
        if (res == StepResult.Backed && !w.Closed(wire)) closedAt[Table(p)][wire] = -1;
        if (res == StepResult.Cut)
        {
            closedAt[Table(p)][cut] = -1;
            Sfx.Play(Sfx.Hit, 0.8f);
            CutEffect(p, cut, cell);
            var rival = seats[3 - p];
            // A rival drawing the wire that was cut loses their grip on it.
            if (mode == PatchbayMode.Claim && rival.Drawing == cut) rival.Drawing = -1;
        }
        if (res == StepResult.Closed)
        {
            closedAt[Table(p)][wire] = step;
            if (mode == PatchbayMode.Claim) w.Claim(wire, p);
            Sfx.Play(Sfx.Match);
            ClosedEffect(p, wire, cell);
        }
        AfterChange(p);
    }

    private void Bump(int p)
    {
        seats[p].BumpUntil = step + 6;
        Sfx.Play(Sfx.Error, 0.5f);
    }

    private void Hint()
    {
        var w = Work(1);
        var wire = w.FirstOffRoute();
        if (wire < 0)
        {
            Bump(1);
            return;
        }
        seats[1].Drawing = -1;
        w.LayRoute(wire);
        for (var i = 0; i < closedAt[1].Length; i++)
            if (!w.Closed(i)) closedAt[1][i] = -1;
        closedAt[1][wire] = step;
        hints++;
        if (run == PatchbayRun.Surge) surgeLeft = Math.Max(1, surgeLeft - SurgeHintSeconds * StepsPerSecond);
        Sfx.Play(Sfx.Pickup);
        HintEffect(wire);
        AfterChange(1);
    }

    private void AfterChange(int p)
    {
        var w = Work(p);
        switch (mode)
        {
            case PatchbayMode.Solo when w.Solved:
                SoloSolved();
                break;
            case PatchbayMode.Race when w.Solved:
                roundWinner = p;
                wins[p]++;
                seats[1].Drawing = seats[2].Drawing = -1;
                Sfx.Play(Sfx.LevelUp);
                SolvedEffect(p);
                Enter(PatchbayPhase.Solved);
                break;
            case PatchbayMode.Claim:
                CheckClaimEnd();
                break;
        }
    }

    private void SoloSolved()
    {
        var w = Work(1);
        var seconds = (step - boardStartStep) / StepsPerSecond;
        var live = w.Board.LiveCells;
        lastStars = hints switch { 0 => 3, 1 => 2, _ => 1 };
        lastBonusSeconds = 0;
        if (run == PatchbayRun.Ladder)
            lastPoints = live * 10 * lastStars + Math.Max(0, live - seconds) * 5;
        else
        {
            lastPoints = live * 10 + Math.Max(0, live - seconds) * 2;
            lastBonusSeconds = w.Board.Size * 2;
            surgeLeft += lastBonusSeconds * StepsPerSecond;
        }
        score += lastPoints;
        boardsSolved++;
        seats[1].Drawing = -1;
        Sfx.Play(Sfx.LevelUp);
        SolvedEffect(1);
        Enter(PatchbayPhase.Solved);
    }

    private void CheckClaimEnd()
    {
        var w = Work(1);
        var wires = w.Board.Wires.Count;
        for (var i = 0; i < wires; i++)
            if (!w.Closed(i) && w.Routable(i)) return;
        // Every wire is closed, or walled in by locked ones: those fizzle out.
        for (var i = 0; i < wires; i++)
        {
            if (w.Closed(i)) continue;
            FizzleEffect(i);
            w.Pull(i);
        }
        seats[1].Drawing = seats[2].Drawing = -1;
        int a = w.Claimed(1), b = w.Claimed(2);
        result = a > b ? GameOverState.Player1Wins : b > a ? GameOverState.Player2Wins : GameOverState.Draw;
        SolvedEffect(1);
        Enter(PatchbayPhase.Over);
    }

    private void SolvedStep()
    {
        var since = step - phaseAt;
        SolvedSparkle(since);
        if (mode == PatchbayMode.Race)
        {
            if (since < RaceRoundSteps) return;
            if (wins[roundWinner] >= RaceTarget)
            {
                result = roundWinner == 1 ? GameOverState.Player1Wins : GameOverState.Player2Wins;
                Enter(PatchbayPhase.Over);
            }
            else NewRaceRound();
            return;
        }

        var seat = seats[1];
        var skip = seat.PendingGreen && since >= SkipAfter;
        seat.PendingGreen = seat.PendingRed = seat.PendingBlue = false;
        if (!skip && since < (run == PatchbayRun.Ladder ? LadderSolvedSteps : SurgeSolvedSteps)) return;
        if (run == PatchbayRun.Surge)
        {
            NewSoloBoard();
            return;
        }
        boardInRung++;
        if (boardInRung == BoardsPerRung)
        {
            boardInRung = 0;
            rung++;
            if (rung < Rungs && rung > unlocked)
            {
                unlocked = rung;
                SaveUnlocked();
            }
        }
        if (rung >= Rungs)
        {
            ladderDone = true;
            rung = Rungs - 1;
            result = GameOverState.Player1Wins;
            Enter(PatchbayPhase.Over);
            return;
        }
        NewSoloBoard();
    }
}
