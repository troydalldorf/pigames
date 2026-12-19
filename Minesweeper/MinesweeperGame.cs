using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Sounds;
using Core.Effects;
using Core.Scores;

namespace Minesweeper;

public enum MinesweeperMode
{
    /// <summary>One player clears a board against the clock.</summary>
    Solo,
    /// <summary>Two players take turns on one board, claiming mines; first to most of them wins.</summary>
    Hunt,
}

public enum MinesweeperPhase
{
    Pick,
    Ready,          // The board is up; nothing is laid until the first dig.
    Generating,     // Laying a board that can be solved from that first dig.
    Intro,          // Mine Hunt's title card.
    Play,
    Flip,           // Mine Hunt: the screen folds round to face the next player.
    Lost,
    Won,
    Over,           // The result card.
}

public sealed record MineLevel(string Name, int Width, int Height, int Mines, int Par, int Bonus, int Rate, Color Color);

/// <summary>
/// Minesweeper for the 64x64 panel.
///
/// Solo: pick Easy (9x9, 10 mines), Medium (16x16, 40) or Hard (30x16, 99). Every board is laid
/// after your first dig so that it opens up there and can be cleared by reasoning alone: there is
/// never a forced guess. Bigger boards scroll with the cursor; Yellow shows all of it, and
/// again goes back (player one holds Yellow to pause).
///   Stick moves (hold to run). Green digs; Green on a number whose flags are all placed opens the
///   rest round it. Red flags; Red on a number that needs all its hidden cells flags them all.
///   Blue is a hint: the cursor jumps to a cell that's provably safe, for 15 seconds on the clock.
/// The score is cells cleared, plus a bonus and a time bonus for a cleared board; each size keeps
/// its own high-score table.
///
/// Mine Hunt (2P): one 16x16 board with 51 mines, taken in turns. Dig a mine and it's yours, and
/// you go again; dig a safe cell and it opens, and the turn passes. First to 26 wins. The screen
/// turns round to face whoever's turn it is.
///
/// The effects say what happened: openings ripple out from the dig; a number dims once its flags
/// are all placed; a lost board goes off in a chain from the mine you hit and shows the flags that
/// were wrong; a cleared one flags its last mines in a sweep, glows and sets off fireworks.
///
/// Runs in fixed 30-per-second steps timed by a clock, like Tic Tac Toe and Othello.
/// </summary>
public sealed partial class MinesweeperGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed, IHoldYellowToPause
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    public static readonly MineLevel[] Levels =
    {
        new("EASY", 9, 9, 10, 90, 300, 5, Color.FromArgb(60, 220, 110)),
        new("MEDIUM", 16, 16, 40, 300, 1500, 8, Color.FromArgb(255, 196, 0)),
        new("HARD", 30, 16, 99, 700, 4000, 10, Color.FromArgb(255, 70, 60)),
    };

    public static readonly MineLevel HuntLevel = new("HUNT", 16, 16, 51, 0, 0, 0, Color.White);
    public const int HuntTarget = 26;
    public const int HintSeconds = 15;

    // Timing, in steps.
    private const int RepeatDelay = 7;
    private const int RepeatEvery = 2;
    private const int RingSteps = 2;          // An opening spreads a ring of cells every 2 steps.
    private const int MinGenerating = 10;
    private const int GenerateBudgetMs = 2500;
    private const int IntroSteps = 75;
    private const int FlipSteps = 16;
    private const int CardDelay = 24;         // The result card ignores Green this long after it appears.
    private const int CardTimeout = 15 * StepsPerSecond;

    private readonly MinesweeperMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { null!, new(), new() };
    private readonly int[] best = new int[3];

    // Effects, in screen coordinates as the current viewer sees them.
    private readonly Particles particles = new(gravity: 0.05f, maxParticles: 500);
    private readonly FloatingText pops = new();
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly List<Ring> rings = new();

    private MineField field;
    private int levelIndex;
    private int pick = 0;
    private int[] openAt = Array.Empty<int>();       // Step each cell's opening reaches it.
    private int[] flagAt = Array.Empty<int>();
    private int[] blowAt = Array.Empty<int>();       // Lost board: step each unflagged mine goes off.
    private int[] owner = Array.Empty<int>();        // Mine Hunt: who claimed each mine.
    private List<(int Cell, int At)> blasts = new();
    private int blastIndex;

    private double lastMs = double.NaN;
    private readonly MusicLoop music = new();
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private int startStep = -1;
    private int? endStep;
    private int penalty;
    private int firstDig = -1;
    private int struck = -1;
    private int effectsDoneAt;
    private int cardAt;
    private bool won;
    private int turn = 1;
    private int viewer = 1;
    private int passAt = -1;
    private readonly int[] claimed = new int[3];
    private int lastDig = -1, lastDigBy, lastDigAt;
    private int hintCell = -1, hintAt;
    private int nudgeCell = -1, nudgeAt;
    private Task<GeneratedBoard>? generating;
    private float camX, camY;
    private bool camSnap = true;

    private sealed class Seat
    {
        public int X, Y;
        public float GlideX, GlideY;
        public bool Left, Right, Up, Down;
        public bool Green, Red, Blue, Map;
        public bool GreenWas = true, RedWas = true, BlueWas = true, YellowWas = true;
        public bool PendingDig, PendingFlag, PendingHint;
        public int HeldDx, HeldDy, HeldSteps;
        public int BumpUntil;
        public (bool, bool, bool, bool)? LightShown;
        public int LightWrittenAt = int.MinValue;
    }

    /// <param name="level">Skip the picker and play this size (0 to 2; for tests and tools).</param>
    public MinesweeperGame(MinesweeperMode mode = MinesweeperMode.Solo, int? level = null, Func<double>? clockMs = null,
        Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        field = new MineField(9, 9, 10);
        if (mode == MinesweeperMode.Hunt)
        {
            StartHunt();
            return;
        }
        for (var i = 0; i < 3; i++)
            best[i] = HighScoreTable.Load(KeyFor(i)).Entries.Select(e => e.Score).DefaultIfEmpty(0).Max();
        Phase = MinesweeperPhase.Pick;
        if (level != null)
        {
            pick = level.Value;
            StartSolo();
        }
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // ---------- Read-only views, for tests and tools ----------

    public MinesweeperMode Mode => mode;
    public MinesweeperPhase Phase { get; private set; }
    public MineField Field => field;
    public MineLevel Level => mode == MinesweeperMode.Hunt ? HuntLevel : Levels[levelIndex];
    public int PickIndex => pick;
    public int Steps => step;
    public int Turn => turn;
    /// <summary>Which player the screen faces.</summary>
    public int Viewer => viewer;
    public int Claimed(int player) => claimed[player];
    public (int X, int Y) Cursor(int player) => (seats[player].X, seats[player].Y);
    public int CursorCell(int player) => field.Index(seats[player].X, seats[player].Y);
    public bool Busy => generating is { IsCompleted: false };
    public bool NoGuess { get; private set; }
    public int Hints { get; private set; }
    public bool Won => won;
    public int Seconds => startStep < 0 ? 0 : Math.Min(999, ((endStep ?? step) - startStep) / StepsPerSecond + penalty);
    public int Winner => mode == MinesweeperMode.Hunt && Phase is MinesweeperPhase.Won or MinesweeperPhase.Over
        ? (claimed[1] > claimed[2] ? 1 : 2) : 0;

    /// <summary>True when <paramref name="player"/>'s presses are taken.</summary>
    public bool CanAct(int player) => Phase switch
    {
        MinesweeperPhase.Pick => player == 1,
        MinesweeperPhase.Ready => player == 1,
        MinesweeperPhase.Play => mode == MinesweeperMode.Solo ? player == 1 : player == turn && passAt < 0,
        MinesweeperPhase.Over => step - cardAt >= CardDelay,
        _ => false,
    };

    // ---------- High scores ----------

    private static string KeyFor(int level) => "minesweeper-" + Levels[level].Name.ToLowerInvariant();
    public string HighScoreKey => mode == MinesweeperMode.Hunt ? "minesweeper-hunt" : KeyFor(levelIndex);
    public string HighScoreTitle => "MINES " + Level.Name;

    public int FinalScore
    {
        get
        {
            if (mode == MinesweeperMode.Hunt || !field.Laid) return 0;
            var l = Levels[levelIndex];
            var score = field.Revealed * (levelIndex + 1);
            if (won) score += l.Bonus + Math.Max(0, l.Par - Seconds) * l.Rate;
            return score;
        }
    }

    public int Best(int level) => best[level];

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    // Player 2 needs no turning round: the whole picture is turned to face them on their turn.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode == MinesweeperMode.Hunt) PlayerInput(2, console);
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        if (CanAct(player))
        {
            // Only players who can act are read: each controller read is a slow I2C transfer.
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            seat.Left = stick.IsLeft();
            seat.Right = stick.IsRight();
            seat.Up = stick.IsUp();
            seat.Down = stick.IsDown();
            seat.Green = buttons.IsGreenPushed();
            seat.Red = buttons.IsRedPushed();
            seat.Blue = buttons.IsBluePushed();
            var yellow = buttons.IsYellowPushed();
            if (yellow && !seat.YellowWas) seat.Map = !seat.Map && Phase is (MinesweeperPhase.Ready or MinesweeperPhase.Play);
            seat.YellowWas = yellow;
            if (seat.Green && !seat.GreenWas) seat.PendingDig = true;
            if (seat.Red && !seat.RedWas) seat.PendingFlag = true;
            if (seat.Blue && !seat.BlueWas) seat.PendingHint = true;
            seat.GreenWas = seat.Green;
            seat.RedWas = seat.Red;
            seat.BlueWas = seat.Blue;
            if (seat.Green || seat.Red || seat.Blue) seat.Map = false; // Back to the board to see it happen.
        }
        else
        {
            // A press has to start while you can act: one held through a turn change doesn't count.
            seat.Left = seat.Right = seat.Up = seat.Down = false;
            seat.Green = seat.Red = seat.Blue = seat.Map = false;
            seat.PendingDig = seat.PendingFlag = seat.PendingHint = false;
            seat.GreenWas = seat.RedWas = seat.BlueWas = seat.YellowWas = true;
        }

        // Lights show what each button would do now. Written only when they change, or every half second.
        var lights = Lights(player);
        if (lights == seat.LightShown && step - seat.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(lights.Red, lights.Green, lights.Blue, lights.Yellow);
        seat.LightShown = lights;
        seat.LightWrittenAt = step;
    }

    private (bool Red, bool Green, bool Blue, bool Yellow) Lights(int player)
    {
        if (!CanAct(player)) return (false, false, false, false);
        if (Phase is MinesweeperPhase.Pick or MinesweeperPhase.Over) return (false, true, false, false);
        var cell = CursorCell(player);
        var s = field.State(cell);
        var map = !FitsOnScreen;
        if (Phase == MinesweeperPhase.Ready) return (false, true, false, map);
        if (mode == MinesweeperMode.Hunt) return (false, s == CellState.Hidden, false, map);
        var dig = s == CellState.Hidden || field.ChordTargets(cell).Count > 0;
        var flag = s != CellState.Revealed || field.ObviousMines(cell).Count > 0;
        return (flag, dig, true, map);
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
        PlayMusic();
    }

    /// <summary>Kept low, so it doesn't crowd the thinking; it stops dead when a mine goes off or the board is clear.</summary>
    private void PlayMusic()
    {
        if (Phase is MinesweeperPhase.Lost or MinesweeperPhase.Won or MinesweeperPhase.Over) return;
        var close = mode == MinesweeperMode.Hunt ? Math.Max(claimed[1], claimed[2]) >= HuntTarget - 5 : field.Laid && field.SafeLeft <= 15;
        music.Play(MinesweeperMusic.Footsteps, Phase != MinesweeperPhase.Pick && close ? 1 : 0, Phase == MinesweeperPhase.Pick ? 0.35f : 0.45f);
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

        switch (Phase)
        {
            case MinesweeperPhase.Pick:
                PickStep();
                break;
            case MinesweeperPhase.Ready:
            case MinesweeperPhase.Play:
                MoveCursor(Phase == MinesweeperPhase.Play && mode == MinesweeperMode.Hunt ? turn : 1);
                ActStep();
                break;
            case MinesweeperPhase.Generating:
                GeneratingStep();
                break;
            case MinesweeperPhase.Intro:
                if (step - phaseAt >= IntroSteps) Enter(MinesweeperPhase.Play);
                break;
            case MinesweeperPhase.Flip:
                if (step - phaseAt == FlipSteps / 2)
                {
                    turn = 3 - turn;
                    viewer = turn;
                    camSnap = true;
                }
                if (step - phaseAt >= FlipSteps) Enter(MinesweeperPhase.Play);
                break;
            case MinesweeperPhase.Lost:
                BlastStep();
                if (step >= effectsDoneAt) ShowCard();
                break;
            case MinesweeperPhase.Won:
                WonStep();
                if (step >= effectsDoneAt) ShowCard();
                break;
            case MinesweeperPhase.Over:
                OverStep();
                break;
        }

        foreach (var p in new[] { 1, 2 }) Glide(seats[p]);
        UpdateCamera();
    }

    private void Enter(MinesweeperPhase phase)
    {
        Phase = phase;
        phaseAt = step;
    }

    // ---------- Starting ----------

    private void PickStep()
    {
        var seat = seats[1];
        var dy = (seat.Down ? 1 : 0) - (seat.Up ? 1 : 0);
        if (dy != seat.HeldDy)
        {
            seat.HeldDy = dy;
            if (dy != 0)
            {
                pick = (pick + dy + 3) % 3;
                Sfx.Play(Sfx.Tick);
                particles.Burst(6, CardTop(pick) + 2, 52, 8, ColorFx.Dim(Levels[pick].Color, 0.7f), 8);
            }
        }
        if (seat.PendingDig)
        {
            seat.PendingDig = false;
            rings.Add(new Ring(32, CardTop(pick) + 5, 1.6f, 40) { Color = Levels[pick].Color, AltColor = Color.White });
            flash.Start(2, Color.FromArgb(30, 30, 40));
            Sfx.Play(Sfx.Select);
            StartSolo();
        }
    }

    internal static int CardTop(int index) => 12 + index * 12;

    private void NewField(MineLevel level)
    {
        field = new MineField(level.Width, level.Height, level.Mines);
        openAt = new int[field.Cells];
        flagAt = new int[field.Cells];
        blowAt = Enumerable.Repeat(int.MaxValue, field.Cells).ToArray();
        owner = new int[field.Cells];
        foreach (var p in new[] { 1, 2 })
        {
            var seat = seats[p];
            seat.X = level.Width / 2;
            seat.Y = level.Height / 2;
            seat.GlideX = seat.X * Pitch;
            seat.GlideY = seat.Y * Pitch;
            seat.HeldDx = seat.HeldDy = 0;
            seat.PendingDig = seat.PendingFlag = seat.PendingHint = false;
            seat.GreenWas = seat.RedWas = seat.BlueWas = seat.YellowWas = true;
        }
        camSnap = true;
    }

    private void StartSolo()
    {
        levelIndex = pick;
        NewField(Levels[levelIndex]);
        Enter(MinesweeperPhase.Ready);
    }

    private void StartHunt()
    {
        NewField(HuntLevel);
        // Luck is part of Mine Hunt: the mines are laid at random, and a mine is a prize.
        var spots = Enumerable.Range(0, field.Cells).OrderBy(_ => random.Next()).Take(HuntLevel.Mines);
        field.LayExactly(spots);
        Enter(MinesweeperPhase.Intro);
    }

    private void GeneratingStep()
    {
        if (step - phaseAt < MinGenerating || generating is not { IsCompleted: true }) return;
        var board = generating.Result;
        generating = null;
        NoGuess = board.NoGuess;
        field.LayExactly(board.Mines);
        startStep = step;
        Enter(MinesweeperPhase.Play);
        Dig(1, firstDig);
    }

    // ---------- Moving ----------

    private void MoveCursor(int player)
    {
        var seat = seats[player];
        var dx = (seat.Right ? 1 : 0) - (seat.Left ? 1 : 0);
        var dy = (seat.Down ? 1 : 0) - (seat.Up ? 1 : 0);
        if (dx != seat.HeldDx || dy != seat.HeldDy)
        {
            seat.HeldDx = dx;
            seat.HeldDy = dy;
            seat.HeldSteps = 0;
            if (dx != 0 || dy != 0) Nudge(seat, dx, dy);
            return;
        }
        if (dx == 0 && dy == 0) return;
        seat.HeldSteps++;
        var every = seat.HeldSteps > 30 ? 1 : RepeatEvery;
        if (seat.HeldSteps >= RepeatDelay && (seat.HeldSteps - RepeatDelay) % every == 0) Nudge(seat, dx, dy);
    }

    private void Nudge(Seat seat, int dx, int dy)
    {
        var (oldX, oldY) = (seat.X, seat.Y);
        seat.X = Math.Clamp(seat.X + dx, 0, field.Width - 1);
        seat.Y = Math.Clamp(seat.Y + dy, 0, field.Height - 1);
        if (seat.X != oldX || seat.Y != oldY) Sfx.Play(Sfx.Tick, 0.5f);
    }

    private static void Glide(Seat seat)
    {
        float tx = seat.X * Pitch, ty = seat.Y * Pitch;
        seat.GlideX += (tx - seat.GlideX) * 0.55f;
        seat.GlideY += (ty - seat.GlideY) * 0.55f;
        if (Math.Abs(tx - seat.GlideX) < 0.3f) seat.GlideX = tx;
        if (Math.Abs(ty - seat.GlideY) < 0.3f) seat.GlideY = ty;
    }

    // ---------- Acting ----------

    private void ActStep()
    {
        var player = Phase == MinesweeperPhase.Play && mode == MinesweeperMode.Hunt ? turn : 1;
        var seat = seats[player];
        var cell = CursorCell(player);

        if (Phase == MinesweeperPhase.Ready)
        {
            seat.PendingFlag = seat.PendingHint = false;
            if (!seat.PendingDig) return;
            seat.PendingDig = false;
            // Lay the board now, so the first dig opens up and nothing after needs a guess.
            firstDig = cell;
            var (w, h, m, seed) = (field.Width, field.Height, field.MineCount, random.Next());
            generating = Task.Run(() => MineSolver.Generate(w, h, m, cell, new Random(seed), GenerateBudgetMs));
            Enter(MinesweeperPhase.Generating);
            Sfx.Play(MinesweeperSounds.Reveal);
            var (sx, sy) = CellCentre(cell);
            rings.Add(new Ring(sx, sy, 2.2f, 70) { Color = Color.FromArgb(60, 200, 255), AltColor = Color.FromArgb(10, 60, 90) });
            return;
        }

        if (passAt >= 0)
        {
            if (step >= passAt)
            {
                passAt = -1;
                Enter(MinesweeperPhase.Flip);
            }
            return;
        }

        if (seat.PendingDig)
        {
            seat.PendingDig = false;
            Dig(player, cell);
        }
        if (Phase != MinesweeperPhase.Play) return;
        if (seat.PendingFlag)
        {
            seat.PendingFlag = false;
            if (mode == MinesweeperMode.Solo) Flag(cell);
        }
        if (seat.PendingHint)
        {
            seat.PendingHint = false;
            if (mode == MinesweeperMode.Solo) Hint();
        }
    }

    private void Dig(int player, int cell)
    {
        var seat = seats[player];
        switch (field.State(cell))
        {
            case CellState.Flagged:
                Bump(seat);
                return;
            case CellState.Revealed:
                if (mode == MinesweeperMode.Hunt) { Bump(seat); return; }
                Chord(cell);
                return;
        }

        if (field.IsMine(cell))
        {
            field.Open(cell);
            if (mode == MinesweeperMode.Hunt) Claim(player, cell);
            else Lose(cell);
            return;
        }

        var opened = field.Open(cell);
        var lastRing = Spread(opened, step);
        Sfx.PlayVaried(MinesweeperSounds.Reveal);
        if (opened.Count >= 12)
        {
            Sfx.Play(MinesweeperSounds.Flood);
            var (sx, sy) = CellCentre(cell);
            rings.Add(new Ring(sx, sy, Pitch / (float)RingSteps, Math.Min(60, (lastRing + 1) * Pitch))
                { Color = Color.FromArgb(70, 110, 170), AltColor = Color.FromArgb(20, 30, 60) });
        }

        if (mode == MinesweeperMode.Hunt)
        {
            lastDig = cell;
            lastDigBy = player;
            lastDigAt = step;
            passAt = step + lastRing * RingSteps + 14;
            return;
        }
        if (field.Cleared) Win(cell, lastRing);
    }

    /// <summary>Times each opened cell to its ring and returns the furthest ring.</summary>
    private int Spread(List<(int Cell, int Ring)> opened, int from)
    {
        var last = 0;
        foreach (var (c, r) in opened)
        {
            openAt[c] = from + Math.Min(r, 30) * RingSteps;
            last = Math.Max(last, Math.Min(r, 30));
        }
        return last;
    }

    private void Chord(int cell)
    {
        var targets = field.ChordTargets(cell);
        if (targets.Count == 0)
        {
            // Not ready: show the cells it's counting.
            nudgeCell = cell;
            nudgeAt = step;
            Sfx.Play(Sfx.Error, 0.5f);
            return;
        }
        var (sx, sy) = CellCentre(cell);
        rings.Add(new Ring(sx, sy, 1.2f, 9) { Color = Color.FromArgb(150, 190, 255), AltColor = Color.FromArgb(40, 60, 110) });
        var lastRing = 0;
        Sfx.PlayVaried(MinesweeperSounds.Reveal);
        foreach (var t in targets.Where(t => !field.IsMine(t)))
            lastRing = Math.Max(lastRing, 1 + Spread(field.Open(t), step + RingSteps));
        var mine = targets.FirstOrDefault(field.IsMine, -1);
        if (mine >= 0)
        {
            field.Open(mine);
            Lose(mine);
            return;
        }
        if (field.Cleared) Win(cell, lastRing);
    }

    private void Flag(int cell)
    {
        var seat = seats[1];
        var (sx, sy) = CellCentre(cell);
        if (field.State(cell) == CellState.Revealed)
        {
            var obvious = field.ObviousMines(cell);
            if (obvious.Count == 0) { Bump(seat); return; }
            Sfx.Play(MinesweeperSounds.Flag);
            var i = 0;
            foreach (var o in obvious)
            {
                field.ToggleFlag(o);
                flagAt[o] = step + 2 * i++;
            }
            rings.Add(new Ring(sx, sy, 1.2f, 9) { Color = Color.FromArgb(255, 90, 70), AltColor = Color.FromArgb(90, 20, 20) });
            return;
        }
        field.ToggleFlag(cell);
        if (field.State(cell) == CellState.Flagged)
        {
            flagAt[cell] = step;
            Sfx.Play(MinesweeperSounds.Flag);
            particles.Burst(sx - 2, sy - 2, 4, 3, Color.FromArgb(255, 70, 50), 5);
        }
        else
        {
            Sfx.Play(MinesweeperSounds.Unflag);
            particles.Burst(sx - 2, sy - 1, 4, 3, Color.FromArgb(120, 120, 140), 3);
        }
    }

    private void Hint()
    {
        var seat = seats[1];
        var safe = MineSolver.Hint(field, CursorCell(1));
        if (safe == null)
        {
            pops.Add("NO HINT", 32, 50, Color.FromArgb(160, 160, 180));
            Sfx.Play(Sfx.Error, 0.6f);
            return;
        }
        Hints++;
        penalty += HintSeconds;
        hintCell = safe.Value;
        hintAt = step;
        Sfx.Play(Sfx.Pickup);
        seat.X = safe.Value % field.Width;
        seat.Y = safe.Value / field.Width;
        pops.Add("+" + HintSeconds, 52, 8, Color.FromArgb(255, 120, 80), 36);
    }

    private void Bump(Seat seat)
    {
        seat.BumpUntil = step + 8;
        Sfx.Play(Sfx.Error, 0.7f);
    }

    // ---------- Mine Hunt ----------

    private void Claim(int player, int cell)
    {
        owner[cell] = player;
        flagAt[cell] = step;
        claimed[player]++;
        var (sx, sy) = CellCentre(cell);
        var color = PlayerColor(player);
        rings.Add(new Ring(sx, sy, 1.5f, 16) { Color = color, AltColor = Color.White });
        particles.Burst(sx - 3, sy - 3, 6, 6, color, 14);
        pops.Add("+1", sx, sy - 9, color, 26);
        Sfx.Play(Sfx.Coin, 0.8f, claimed[player] > claimed[3 - player] ? 1.1f : 1);
        flash.Start(2, ColorFx.Dim(color, 0.25f));
        lastDig = cell;
        lastDigBy = player;
        lastDigAt = step;
        if (claimed[player] < HuntTarget && claimed[1] + claimed[2] < field.MineCount) return;

        // The hunt is over: the rest of the mines show themselves, nearest first.
        won = true;
        endStep = step;
        Enter(MinesweeperPhase.Won);
        ScheduleBlasts(cell, 2);
        effectsDoneAt = step + Math.Max(70, LastBlast + 30);
    }

    internal static Color PlayerColor(int player) =>
        player == 1 ? Color.FromArgb(40, 224, 224) : Color.FromArgb(255, 79, 166);

    // ---------- Ending ----------

    private void Lose(int cell)
    {
        struck = cell;
        endStep = step;
        Enter(MinesweeperPhase.Lost);
        var (sx, sy) = CellCentre(cell);
        hitStop.Trigger(5);
        Sfx.Play(MinesweeperSounds.Boom);
        flash.Start(3, Color.FromArgb(255, 240, 200));
        shake.Start(16, 2);
        particles.Burst(sx - 4, sy - 4, 8, 8, Color.FromArgb(255, 200, 60), 30);
        particles.Burst(sx - 3, sy - 3, 6, 6, Color.FromArgb(255, 70, 30), 24);
        rings.Add(new Ring(sx, sy, 2.4f, 40) { Color = Color.FromArgb(255, 160, 40), AltColor = Color.FromArgb(255, 50, 20) });
        ScheduleBlasts(cell, 3);
        effectsDoneAt = step + LastBlast + 40;
    }

    /// <summary>Sets the unclaimed, unflagged mines to go off in order of distance from <paramref name="from"/>.</summary>
    private void ScheduleBlasts(int from, int perRing)
    {
        int fx = from % field.Width, fy = from / field.Width;
        var mines = field.Mines()
            .Where(m => m != from && field.State(m) != CellState.Flagged && owner[m] == 0)
            .Select(m => (Cell: m, Dist: Math.Max(Math.Abs(m % field.Width - fx), Math.Abs(m / field.Width - fy))))
            .OrderBy(m => m.Dist).ToList();
        var far = mines.Count == 0 ? 1 : mines[^1].Dist;
        var pace = Math.Min(perRing, 75f / far);
        blasts = mines.Select(m => (m.Cell, step + 12 + (int)(m.Dist * pace))).ToList();
        blastIndex = 0;
        foreach (var (c, at) in blasts) blowAt[c] = at;
    }

    private int LastBlast => blasts.Count == 0 ? 0 : blasts[^1].At - step;

    private void BlastStep()
    {
        var shook = false;
        while (blastIndex < blasts.Count && blasts[blastIndex].At <= step)
        {
            var (sx, sy) = CellCentre(blasts[blastIndex++].Cell);
            particles.Burst(sx - 2, sy - 2, 5, 5, Color.FromArgb(255, 150, 40), 5);
            particles.Add(sx, sy, 0, -0.4f, Color.FromArgb(255, 240, 180), 8);
            if (!shook)
            {
                shake.Start(3, 1);
                Sfx.PlayVaried(Sfx.SmallExplosion, 0.5f);
            }
            shook = true;
        }
    }

    private void Win(int lastCell, int lastRing)
    {
        won = true;
        endStep = step;
        Enter(MinesweeperPhase.Won);
        int lx = lastCell % field.Width, ly = lastCell / field.Width;
        var start = step + lastRing * RingSteps + 4;
        foreach (var m in field.FlagRemaining())
            flagAt[m] = start + Math.Max(Math.Abs(m % field.Width - lx), Math.Abs(m / field.Width - ly));
        celebrateFrom = start + 10;
        effectsDoneAt = celebrateFrom + 90;
    }

    private int celebrateFrom;

    private void WonStep()
    {
        if (mode == MinesweeperMode.Hunt)
        {
            BlastStep();
            if (step - phaseAt is > 10 and < 70 && (step - phaseAt) % 9 == 0) Firework(PlayerColor(Winner));
            return;
        }
        var t = step - celebrateFrom;
        if (t == 0)
        {
            flash.Start(3, ColorFx.Dim(Level.Color, 0.35f));
            pops.Add("CLEAR", 32, 30, Color.White, 40);
        }
        if (t is >= 0 and < 72 && t % 8 == 0) Firework(Color.Empty);
    }

    private static readonly Color[] FireworkColors =
    {
        Color.FromArgb(255, 80, 80), Color.FromArgb(255, 196, 0), Color.FromArgb(80, 230, 120),
        Color.FromArgb(70, 170, 255), Color.FromArgb(200, 110, 255), Color.FromArgb(255, 255, 255),
    };

    private void Firework(Color color)
    {
        float x = 8 + random.Next(48), y = 14 + random.Next(30);
        var c = color.IsEmpty ? FireworkColors[random.Next(FireworkColors.Length)] : color;
        for (var i = 0; i < 18; i++)
        {
            var a = i * MathF.Tau / 18;
            var speed = 0.7f + (i % 3) * 0.25f;
            particles.Add(x, y, MathF.Cos(a) * speed, MathF.Sin(a) * speed - 0.2f, i % 4 == 0 ? Color.White : c, 22 + i % 5);
        }
        rings.Add(new Ring(x, y, 1.4f, 6) { Color = c, AltColor = ColorFx.Dim(c, 0.4f) });
    }

    private void ShowCard()
    {
        Enter(MinesweeperPhase.Over);
        cardAt = step;
        if (mode == MinesweeperMode.Hunt) viewer = Winner;
        foreach (var p in new[] { 1, 2 }) seats[p].PendingDig = false;
    }

    private void OverStep()
    {
        var pressed = seats[1].PendingDig || seats[2].PendingDig;
        seats[1].PendingDig = seats[2].PendingDig = false;
        if (!pressed && step - cardAt < CardTimeout) return;
        State = mode == MinesweeperMode.Hunt
            ? Winner == 1 ? GameOverState.Player1Wins : GameOverState.Player2Wins
            : won ? GameOverState.Player1Wins : GameOverState.EndOfGame;
    }
}
