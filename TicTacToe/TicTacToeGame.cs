using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Sounds;

namespace TicTacToe;

public enum TicTacToeMode
{
    /// <summary>Two players, facing each other across the box.</summary>
    Versus,
    /// <summary>Player 1 against the computer, which plays from the far seat.</summary>
    VsComputer,
}

public enum TicTacToePhase
{
    Pick,
    Intro,
    Play,
    Result,
    MatchOver,
}

/// <summary>
/// Tic Tac Toe on the 64x64 panel, as a match: first to three rounds (Ultimate is one long game).
/// It opens on a picker with three rule sets:
///   Classic: three in a row.
///   Fade: you only keep three marks; your oldest blinks, and goes when you place a fourth.
///   Ultimate: nine small boards. Where you play inside a small board sends your rival to that board.
///
/// Player 1 is X (cyan) at the near end; player 2 is O (pink), turned round at the far end. Each
/// player's strip shows their mark, their round wins and whose turn it is. Who starts alternates.
///
/// Controls: stick moves your cursor (hold to repeat); Green places your mark. On the picker the
/// stick chooses and Green starts.
///
/// The effects are there to say something: a mark is drawn stroke by stroke; the square where your
/// rival would win next glows faintly with their ghost mark; a win strikes a line through the three,
/// freezes for a beat and sends the point flying to the winner's strip while the loser's marks
/// crumble. Ultimate tints the board you must play in, and a spark shows where your move sends them.
///
/// Runs in fixed 30-per-second steps timed by a clock, like Othello, Breakout and Tetris.
/// </summary>
public class TicTacToeGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    // Layout: the board fills (7, 7) to (56, 56), leaving a strip at each end for each player.
    private const int Origin = 7;
    private const int BoardPixels = 50;
    private const int StripY = 58;

    // Timing, in steps.
    private const int RepeatDelay = 8;       // A held stick waits 267 ms...
    private const int RepeatEvery = 3;       // ...then moves a cell every 100 ms.
    private const int GridDrawSteps = 16;    // The grid grows out from the middle at the start of a match.
    private const int IntroSteps = 40;
    private const int StrikeGrow = 7;        // The winning line takes this long to cross the board.
    private const int SweepAt = 58;          // Then the board clears for the next round...
    private const int WinSteps = 84;         // ...and the next round starts.
    private const int DrawRoundSteps = 66;
    private const int MatchOverSteps = 180;
    private const int ResultTextAt = 24;
    private const int MaxRounds = 9;         // Classic between careful players draws a lot.

    private static readonly Color[] PlayerColors = { Color.Empty, Color.FromArgb(40, 224, 224), Color.FromArgb(255, 79, 166) };
    private static readonly Color GridColor = Color.FromArgb(40, 48, 84);
    private static readonly Color BigGridColor = Color.FromArgb(78, 88, 140);
    private static readonly Color Grey = Color.FromArgb(96, 96, 110);
    private static readonly Color Gold = Color.FromArgb(255, 196, 0);
    private static readonly Color Red = Color.FromArgb(255, 59, 48);

    private static readonly string[] RuleNames = { "CLASSIC", "FADE", "ULTIMATE" };
    private static readonly string[] RuleHints = { "3 IN A ROW", "ONLY 3 MARKS", "9 BOARDS" };

    private readonly TicTacToeMode mode;
    private readonly Func<double> clockMs;
    private readonly TttAi ai;
    private readonly Seat[] seats = { null!, new(), new() };

    // Effects. Particles, rings and the shake are in screen coordinates; pop-ups face the player they're for.
    private readonly Particles particles = new(gravity: 0f);
    private readonly FloatingText[] pops = { null!, new(), new() };
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly List<Ring> rings = new();
    private readonly Random fxRandom;

    private TttRules rules;
    private int pick;
    private TttBoard board = new(TttRules.Classic);
    private readonly int[] placedAt = new int[81];        // Step each mark started drawing; -1 if drawn before.
    private readonly int[] smallAt = new int[9];          // Ultimate: step each won board's big mark started.
    private readonly HashSet<int> hidden = new();         // Marks that have crumbled away (cells, or 100 + small board).
    private readonly List<(int Key, int At, Color Color)> crumbles = new();
    private List<int> danger = new();
    private Landing? landing;
    private bool afterMove;

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private int busyUntil;
    private int round;
    private int starter = 1;
    private readonly int[] wins = new int[3];
    private readonly int[] shownWins = new int[3];        // Wins shown in the strips: a point counts once it lands.
    private readonly int[] pipFlashUntil = new int[3];
    private int roundWinner;
    private int[]? strikeLine;

    private Task<int>? thinking;
    private int thinkingSince;
    private int? aiTarget;
    private int aiNextStep;

    private sealed record Landing(TttMove Move, int At, bool Blocked);

    private sealed class Seat
    {
        public int X = 1, Y = 1;
        public bool Left, Right, Up, Down;
        public bool GreenWas = true;          // A press must start during your turn.
        public bool PendingPlace;
        public int HeldDx, HeldDy, HeldSteps;
        public int BumpUntil;                 // The cursor flashes red after a press on a square you can't take.
        public bool? LightShown;
        public int LightWrittenAt = int.MinValue;
    }

    /// <param name="rules">Skip the picker and play these rules (for tests and tools).</param>
    public TicTacToeGame(TicTacToeMode mode = TicTacToeMode.Versus, TttRules? rules = null, Func<double>? clockMs = null,
        Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        fxRandom = random ?? new Random();
        ai = new TttAi(new Random(fxRandom.Next()));
        Phase = TicTacToePhase.Pick;
        if (rules != null)
        {
            pick = (int)rules.Value;
            StartMatch();
        }
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public TicTacToePhase Phase { get; private set; }
    public TttRules Rules => rules;
    /// <summary>The rules highlighted on the picker.</summary>
    public int PickIndex => pick;
    public TttBoard Board => board;
    public int Steps => step;
    public int Round => round;
    public int Moves { get; private set; }
    public int Wins(int player) => wins[player];
    public int RoundsToWin => rules == TttRules.Ultimate ? 1 : 3;
    public (int X, int Y) Cursor(int player) => (seats[player].X, seats[player].Y);
    public bool CanAct(int player) => Ready && board.Turn == player;
    public bool CanPick(int player) => Phase == TicTacToePhase.Pick && (player == 1 || mode == TicTacToeMode.Versus);
    /// <summary>True while the computer is still working out its move (tests wait for it).</summary>
    public bool ComputerThinking => thinking is { IsCompleted: false };
    /// <summary>How long the computer thinks about each move.</summary>
    public int ComputerThinkMs { get => ai.TimeBudgetMs; set => ai.TimeBudgetMs = value; }

    private bool IsComputer(int player) => mode == TicTacToeMode.VsComputer && player == 2;

    private bool Ready => Phase == TicTacToePhase.Play && step >= busyUntil && landing == null && !afterMove && !board.IsOver;

    private bool Ultimate => rules == TttRules.Ultimate;

    private int DrawSteps => Ultimate ? 5 : 9;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    // Player 2 sits at the far end, so their stick is turned round to match what they see.
    public void Handle2PInput(IPlayerConsole console) => PlayerInput(2, new PlayerConsoleInversionDecorator(console));

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        var active = CanPick(player) ||
                     Phase == TicTacToePhase.Play && board.Turn == player && !IsComputer(player) && !board.IsOver;
        if (active)
        {
            // Only players who can act are read: each controller read is a slow I2C transfer.
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            seat.Left = stick.IsLeft();
            seat.Right = stick.IsRight();
            seat.Up = stick.IsUp();
            seat.Down = stick.IsDown();
            var green = buttons.IsGreenPushed();
            if (green && !seat.GreenWas) seat.PendingPlace = true;
            seat.GreenWas = green;
        }
        else
        {
            seat.Left = seat.Right = seat.Up = seat.Down = false;
        }

        // Green lights when pressing it would do something. Written only when it changes, or every half second.
        var light = CanPick(player) || CanAct(player) && !IsComputer(player) && board.IsLegal(CursorCell(seat));
        if (light == seat.LightShown && step - seat.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: false, green: light, blue: false, yellow: false);
        seat.LightShown = light;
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
        for (var i = crumbles.Count - 1; i >= 0; i--)
        {
            var c = crumbles[i];
            if (step < c.At) continue;
            crumbles.RemoveAt(i);
            if (!hidden.Add(c.Key)) continue;
            if (c.Key >= 100) ShatterBig(c.Key - 100, c.Color);
            else ShatterMark(c.Key, board[c.Key], c.Color);
        }

        switch (Phase)
        {
            case TicTacToePhase.Pick:
                PickStep();
                break;
            case TicTacToePhase.Intro:
                if (step - phaseAt >= IntroLength)
                {
                    Phase = TicTacToePhase.Play;
                    StartTurn();
                }
                break;
            case TicTacToePhase.Play:
                PlayStep();
                break;
            case TicTacToePhase.Result:
                ResultStep();
                break;
            case TicTacToePhase.MatchOver:
                MatchOverStep();
                break;
        }
    }

    private int IntroLength => round == 1 ? GridDrawSteps + IntroSteps : IntroSteps;

    // ---------- Picker ----------

    private void PickStep()
    {
        for (var p = 1; p <= 2; p++)
        {
            if (!CanPick(p)) continue;
            var seat = seats[p];
            var dx = (seat.Right ? 1 : 0) - (seat.Left ? 1 : 0);
            if (dx != seat.HeldDx)
            {
                seat.HeldDx = dx;
                if (dx != 0)
                {
                    pick = (pick + dx + 3) % 3;
                    Sfx.Play(Sfx.Tick);
                    var (cx, cy) = TileCentre(pick);
                    Puff(cx, cy, Color.White, 8, 0.6f);
                }
            }
            if (seat.PendingPlace)
            {
                seat.PendingPlace = false;
                Sfx.Play(Sfx.Select);
                var (cx, cy) = TileCentre(pick);
                rings.Add(new Ring(cx, cy, 1.3f, 26) { Color = PlayerColors[1], AltColor = PlayerColors[2] });
                flash.Start(2, Color.FromArgb(30, 30, 40));
                StartMatch();
                return;
            }
        }
    }

    private static (float X, float Y) TileCentre(int index) => (2 + index * 21 + 8.5f, 31.5f);

    // ---------- Rounds ----------

    private void StartMatch()
    {
        rules = (TttRules)pick;
        ai.Blunder = rules switch { TttRules.Classic => 0.3, TttRules.Fade => 0.2, _ => 0.1 };
        round = 1;
        starter = 1;
        StartRound();
    }

    private void StartRound()
    {
        board = new TttBoard(rules, starter);
        Array.Fill(placedAt, -1);
        Array.Fill(smallAt, -1);
        hidden.Clear();
        crumbles.Clear();
        danger.Clear();
        strikeLine = null;
        roundWinner = 0;
        landing = null;
        afterMove = false;
        var middle = Ultimate ? 4 : 1;
        for (var p = 1; p <= 2; p++)
        {
            seats[p].X = seats[p].Y = middle;
            seats[p].PendingPlace = false;
        }
        Phase = TicTacToePhase.Intro;
        phaseAt = step;
    }

    // At the start of a turn: work out the threats to show, and move into Ultimate's forced board.
    private void StartTurn()
    {
        var seat = seats[board.Turn];
        seat.GreenWas = true;
        seat.PendingPlace = false;
        danger = IsComputer(board.Turn) ? new List<int>() : board.WinningCells(TttBoard.Rival(board.Turn));
        if (Ultimate && board.Forced >= 0 && TttBoard.BoardOf(CursorCell(seat)) != board.Forced)
        {
            // Into the board you're sent to: the middle if it's free, else the free square nearest it.
            var slot = Enumerable.Range(0, 9).Where(s => board[TttBoard.CellAt(board.Forced, s)] == 0)
                .OrderBy(s => Math.Abs(s % 3 - 1) + Math.Abs(s / 3 - 1)).First();
            var cell = TttBoard.CellAt(board.Forced, slot);
            seat.X = cell % 9;
            seat.Y = cell / 9;
        }
    }

    private void PlayStep()
    {
        if (landing != null && step >= landing.At)
        {
            var l = landing;
            landing = null;
            Land(l);
        }
        if (step < busyUntil || landing != null) return;
        if (afterMove)
        {
            afterMove = false;
            if (board.IsOver)
            {
                StartResult();
                return;
            }
            StartTurn();
        }
        if (IsComputer(board.Turn)) ComputerStep();
        else HumanStep(seats[board.Turn]);
    }

    private void HumanStep(Seat seat)
    {
        MoveCursor(seat);
        if (!seat.PendingPlace) return;
        seat.PendingPlace = false;
        var cell = CursorCell(seat);
        if (board.IsLegal(cell)) Place(cell);
        else
        {
            seat.BumpUntil = step + 8;
            shake.Start(3, 1, sidewaysOnly: true);
            Sfx.Play(Sfx.Error);
        }
    }

    // Stick: one square at once, then repeats while held.
    private void MoveCursor(Seat seat)
    {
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
        if (seat.HeldSteps >= RepeatDelay && (seat.HeldSteps - RepeatDelay) % RepeatEvery == 0) Nudge(seat, dx, dy);
    }

    private void Nudge(Seat seat, int dx, int dy)
    {
        int minX = 0, minY = 0, max = board.Size - 1, maxX = max, maxY = max;
        if (Ultimate && board.Forced >= 0)
        {
            // Sent to a small board: the cursor stays inside it.
            minX = board.Forced % 3 * 3;
            minY = board.Forced / 3 * 3;
            maxX = minX + 2;
            maxY = minY + 2;
        }
        var (ox, oy) = (seat.X, seat.Y);
        seat.X = Math.Clamp(seat.X + dx, minX, maxX);
        seat.Y = Math.Clamp(seat.Y + dy, minY, maxY);
        if (ox != seat.X || oy != seat.Y) Sfx.Play(Sfx.Tick);
    }

    private int CursorCell(Seat seat) => seat.Y * board.Size + seat.X;

    // The computer thinks in the background, then walks its cursor to the square so you can follow it.
    private void ComputerStep()
    {
        var seat = seats[board.Turn];
        if (aiTarget == null)
        {
            if (thinking == null)
            {
                thinkingSince = step;
                var snapshot = board.Copy();
                thinking = Task.Run(() => ai.Choose(snapshot));
            }
            if (!thinking.IsCompleted || step - thinkingSince < 14) return;
            aiTarget = thinking.Result;
            thinking = null;
            aiNextStep = step + 3;
        }
        if (step < aiNextStep) return;
        var target = aiTarget.Value;
        var (tx, ty) = (target % board.Size, target / board.Size);
        if (seat.X != tx || seat.Y != ty)
        {
            seat.X += Math.Sign(tx - seat.X);
            seat.Y += Math.Sign(ty - seat.Y);
            aiNextStep = step + (Ultimate ? 2 : 4);
            return;
        }
        aiTarget = null;
        Place(target);
    }

    private void Place(int cell)
    {
        var blocked = danger.Contains(cell);
        var move = board.Play(cell);
        Moves++;
        danger.Clear();
        placedAt[cell] = step;
        if (move.Vanished >= 0)
        {
            // Fade: the oldest mark goes as the new one is drawn.
            placedAt[move.Vanished] = -1;
            ShatterMark(move.Vanished, move.Player, ColorFx.Dim(PlayerColors[move.Player], 0.7f));
            Sfx.Play(Sfx.Break, 0.5f);
        }
        landing = new Landing(move, step + DrawSteps, blocked);
        busyUntil = step + DrawSteps + 3;
        afterMove = true;
    }

    // The pen lifts: everything a move means is shown now.
    private void Land(Landing l)
    {
        var move = l.Move;
        var player = move.Player;
        var color = PlayerColors[player];
        var (cx, cy) = CellCentre(move.Cell);
        InkSparks(move.Cell, player, Ultimate ? 3 : 6);
        Sfx.Play(TicTacToeSounds.Mark, pitch: player == 2 ? 0.9f : 1.1f);

        if (l.Blocked && !board.IsOver) PopAt(player, cx, cy, "BLOCK", Color.White);
        else if (!Ultimate && !board.IsOver && board.WinningCells(player).Count >= 2)
        {
            // Two ways to win next turn: they can only stop one.
            PopAt(player, cx, cy, "FORK", Gold);
            Sfx.Play(Sfx.Combo);
            shake.Start(4);
        }

        if (move.SmallWon >= 0)
        {
            var (bx, by) = BoardCentre(move.SmallWon);
            smallAt[move.SmallWon] = step;
            Sfx.Play(Sfx.Match);
            rings.Add(new Ring(bx, by, 1.2f, 13) { Color = color, AltColor = ColorFx.Dim(color, 0.5f) });
            shake.Start(5);
            busyUntil = Math.Max(busyUntil, step + 13);
        }
        else if (move.SmallFilled >= 0)
        {
            var (bx, by) = BoardCentre(move.SmallFilled);
            Puff(bx, by, Grey, 8, 0.5f);
        }

        if (board.IsOver)
        {
            busyUntil = Math.Max(busyUntil, step + 6);   // A breath before the strike.
            return;
        }
        if (Ultimate)
        {
            var next = board.Turn;
            if (board.Forced >= 0)
            {
                // A spark from the square you played to the board it sends your rival to.
                var (tx, ty) = BoardCentre(board.Forced);
                particles.Fling(cx, cy, tx, ty, ColorFx.Dim(PlayerColors[next], 0.8f), 5, spread: 1);
            }
            else PopAt(next, 31.5f, 31.5f, "ANY BOARD", PlayerColors[next]);
        }
    }

    // ---------- Results ----------

    private void StartResult()
    {
        Phase = TicTacToePhase.Result;
        phaseAt = step;
        roundWinner = board.Winner;
        strikeLine = board.WinLine;
        if (roundWinner > 0) wins[roundWinner]++;
        if (roundWinner == 0)
        {
            // A draw: everything greys out, then crumbles from the middle outward.
            for (var p = 1; p <= 2; p++) PopAt(p, 31.5f, 31.5f, "DRAW", Color.White, 40);
            foreach (var cell in OccupiedCells())
            {
                var (x, y) = CellCentre(cell);
                var ring = (int)(Math.Max(Math.Abs(x - 31.5f), Math.Abs(y - 31.5f)) / 6);
                crumbles.Add((cell, step + 16 + ring * 4, Grey));
            }
        }
        else if (strikeLine == null)
        {
            // Ultimate with every board decided and no line: the most boards wins.
            for (var p = 1; p <= 2; p++) PopAt(p, 31.5f, 31.5f, "MOST BOARDS", PlayerColors[roundWinner], 44);
        }
    }

    private void ResultStep()
    {
        var t = step - phaseAt;
        if (roundWinner > 0 && t == StrikeGrow) Impact();
        if (roundWinner > 0 && t == SweepAt && !MatchDecided)
        {
            // Clear what's left for the next round, a wave from the winning line outward.
            var (mx, my) = StrikeMiddle();
            foreach (var cell in OccupiedCells())
            {
                var (x, y) = CellCentre(cell);
                var distance = (int)(MathF.Sqrt((x - mx) * (x - mx) + (y - my) * (y - my)) / 5);
                crumbles.Add((cell, step + distance * 2, ColorFx.Dim(PlayerColors[board[cell]], 0.8f)));
            }
        }
        if (roundWinner > 0 && t > StrikeGrow && t < SweepAt && t % 5 == 0 && strikeLine != null)
        {
            // The winning three glint.
            var i = strikeLine[t / 5 % 3];
            var (x, y) = Ultimate ? BoardCentre(i) : CellCentre(i);
            Puff(x, y, Color.White, 2, 0.5f);
        }

        if (t < (roundWinner > 0 ? WinSteps : DrawRoundSteps)) return;
        if (MatchDecided)
        {
            Phase = TicTacToePhase.MatchOver;
            phaseAt = step;
            return;
        }
        round++;
        starter = TttBoard.Rival(starter);
        StartRound();
    }

    private bool MatchDecided =>
        wins[1] >= RoundsToWin || wins[2] >= RoundsToWin || Ultimate || round >= MaxRounds;

    /// <summary>1 or 2 for the player who won the match (or leads when it stops), 0 for a draw.</summary>
    public int MatchWinner => Math.Sign(wins[1] - wins[2]) switch { 1 => 1, -1 => 2, _ => 0 };

    // The winning line lands: freeze, flash, a shockwave, and the point flies to the winner's strip.
    private void Impact()
    {
        var winner = roundWinner;
        var color = PlayerColors[winner];
        hitStop.Trigger(4);
        Sfx.Play(Sfx.Score);
        flash.Start(3, ColorFx.Dim(color, 0.12f));
        shake.Start(8, 1);
        var (mx, my) = StrikeMiddle();
        rings.Add(new Ring(mx, my, 1.5f, 36) { Color = color, AltColor = Color.White });

        // The loser's marks crumble, nearest the line first.
        var loser = TttBoard.Rival(winner);
        foreach (var cell in OccupiedCells().Where(c => board[c] == loser))
        {
            var (x, y) = CellCentre(cell);
            var distance = (int)(MathF.Sqrt((x - mx) * (x - mx) + (y - my) * (y - my)) / 5);
            crumbles.Add((cell, step + 6 + distance * 3, ColorFx.Dim(PlayerColors[loser], 0.6f)));
        }
        if (Ultimate)
            for (var b = 0; b < 9; b++)
                if (board.SmallOwner(b) == loser) crumbles.Add((100 + b, step + 10 + b, ColorFx.Dim(PlayerColors[loser], 0.6f)));

        var (px, py) = PipScreen(winner, wins[winner] - 1);
        particles.Fling(mx, my, px, py, color, 12, () =>
        {
            shownWins[winner] = wins[winner];
            pipFlashUntil[winner] = step + 10;
            Puff(px, py, Color.White, 8, 0.7f);
        }, spread: 3, altColor: Color.White);
    }

    private void MatchOverStep()
    {
        var t = step - phaseAt;
        var winner = MatchWinner;
        if (winner > 0 && t < 130 && t % 10 == 0)
        {
            // Fireworks in the winner's colours.
            float x = fxRandom.Next(14, 50), y = fxRandom.Next(12, 50);
            for (var i = 0; i < 16; i++)
            {
                var angle = i * MathF.Tau / 16;
                var speed = Rand(0.6f, 1.0f);
                var c = i % 4 == 0 ? Color.White : i % 4 == 2 ? Gold : PlayerColors[winner];
                particles.Add(x, y, MathF.Cos(angle) * speed, MathF.Sin(angle) * speed, c, (int)Rand(18, 28));
            }
        }
        if (t >= MatchOverSteps && State == GameOverState.None)
            State = winner == 1 ? GameOverState.Player1Wins : winner == 2 ? GameOverState.Player2Wins : GameOverState.Draw;
    }

    private IEnumerable<int> OccupiedCells() =>
        Enumerable.Range(0, board.CellCount).Where(c => board[c] != 0 && !hidden.Contains(c));

    // ---------- Effect helpers ----------

    private void Puff(float x, float y, Color color, int count, float speed)
    {
        for (var i = 0; i < count; i++)
        {
            var angle = i * MathF.Tau / count + Rand(-0.3f, 0.3f);
            var s = speed * Rand(0.6f, 1.1f);
            particles.Add(x, y, MathF.Cos(angle) * s, MathF.Sin(angle) * s, color, (int)Rand(7, 13));
        }
    }

    // As the pen lifts, a few sparks fly off the fresh ink, away from the mark's middle.
    private void InkSparks(int cell, int owner, int count)
    {
        var (left, top, size, thick) = MarkBox(cell);
        var pixels = MarkPixels(owner == 2, size, thick);
        var c = (size - 1) / 2f;
        for (var i = 0; i < count; i++)
        {
            var (x, y) = pixels[fxRandom.Next(pixels.Length)];
            float dx = x - c, dy = y - c;
            var length = MathF.Max(0.5f, MathF.Sqrt(dx * dx + dy * dy));
            var speed = Rand(0.45f, 0.8f);
            particles.Add(left + x, top + y, dx / length * speed, dy / length * speed,
                i % 2 == 0 ? Color.White : PlayerColors[owner], (int)Rand(6, 11));
        }
    }

    // A mark breaks into its own pixels, which drift apart and fade.
    private void ShatterMark(int cell, int owner, Color color)
    {
        var (left, top, size, thick) = MarkBox(cell);
        ShatterPixels(left, top, size, MarkPixels(owner == 2, size, thick), color);
    }

    private void ShatterBig(int b, Color color)
    {
        var (left, top) = BoardBox(b);
        ShatterPixels(left + 1, top + 1, 12, MarkPixels(board.SmallOwner(b) == 2, 12, 2), color);
    }

    private void ShatterPixels(int left, int top, int size, (int X, int Y)[] pixels, Color color)
    {
        var c = (size - 1) / 2f;
        foreach (var (x, y) in pixels)
        {
            var vx = (x - c) * 0.07f + Rand(-0.15f, 0.15f);
            var vy = (y - c) * 0.07f + Rand(-0.15f, 0.15f);
            particles.Add(left + x, top + y, vx, vy, color, (int)Rand(12, 22));
        }
    }

    private void PopAt(int player, float x, float y, string text, Color color, int life = 30)
    {
        if (IsComputer(player)) return;
        var (lx, ly) = Local(player, (int)x, (int)y);
        pops[player].Add(text, lx, Math.Clamp(ly - 9, 2, 50), color, life);
    }

    private float Rand(float min, float max) => min + (float)fxRandom.NextDouble() * (max - min);

    // Screen coordinates as player 2 sees them (turned round), or unchanged for player 1.
    private static (int X, int Y) Local(int player, int x, int y) => player == 1 ? (x, y) : (63 - x, 63 - y);

    // ---------- Geometry ----------

    // Classic and Fade: 16-pixel squares with 1-pixel lines. Ultimate: 4-pixel squares in 14-pixel
    // boards, 4 pixels apart with a double line between.
    private (int Left, int Top, int Size) CellBox(int cell)
    {
        if (Ultimate)
        {
            int x = cell % 9, y = cell / 9;
            return (Origin + x / 3 * 18 + x % 3 * 5, Origin + y / 3 * 18 + y % 3 * 5, 4);
        }
        return (Origin + cell % 3 * 17, Origin + cell / 3 * 17, 16);
    }

    private (int Left, int Top, int Size, int Thick) MarkBox(int cell)
    {
        var (left, top, size) = CellBox(cell);
        return Ultimate ? (left, top, 4, 1) : (left + 2, top + 2, 12, 2);
    }

    private static (int Left, int Top) BoardBox(int b) => (Origin + b % 3 * 18, Origin + b / 3 * 18);

    private (float X, float Y) CellCentre(int cell)
    {
        var (left, top, size) = CellBox(cell);
        return (left + (size - 1) / 2f, top + (size - 1) / 2f);
    }

    private static (float X, float Y) BoardCentre(int b)
    {
        var (left, top) = BoardBox(b);
        return (left + 6.5f, top + 6.5f);
    }

    private ((float X, float Y) From, (float X, float Y) To) StrikeEnds()
    {
        var line = strikeLine!;
        var a = Ultimate ? BoardCentre(line[0]) : CellCentre(line[0]);
        var b = Ultimate ? BoardCentre(line[2]) : CellCentre(line[2]);
        // Reach a little past the outer two.
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        var reach = Ultimate ? 8 : 7;
        dx /= length;
        dy /= length;
        return ((a.X - dx * reach, a.Y - dy * reach), (b.X + dx * reach, b.Y + dy * reach));
    }

    private (float X, float Y) StrikeMiddle()
    {
        if (strikeLine == null) return (31.5f, 31.5f);
        return Ultimate ? BoardCentre(strikeLine[1]) : CellCentre(strikeLine[1]);
    }

    // A round-win pip in a player's strip, in screen coordinates.
    private (float X, float Y) PipScreen(int player, int index)
    {
        var (x, y) = (Ultimate ? 11 : 10 + Math.Clamp(index, 0, 2) * 5, StripY + 2);
        var (sx, sy) = Local(player, x, y);
        return (sx, sy);
    }

    private static readonly Dictionary<(bool O, int Size, int Thick), (int X, int Y)[]> MarkCache = new();

    /// <summary>
    /// The pixels of an X or an O, in the order a pen draws them: X top-left to bottom-right then
    /// top-right to bottom-left; O clockwise from the top.
    /// </summary>
    private static (int X, int Y)[] MarkPixels(bool o, int size, int thick)
    {
        if (MarkCache.TryGetValue((o, size, thick), out var cached)) return cached;
        var list = new List<(int X, int Y)>();
        if (!o)
        {
            for (var i = 0; i < size; i++)
            for (var k = 0; k < thick; k++)
                if (i + k < size) list.Add((i + k, i));
            for (var i = 0; i < size; i++)
            for (var k = 0; k < thick; k++)
                if (size - 1 - i - k >= 0) list.Add((size - 1 - i - k, i));
        }
        else
        {
            var c = (size - 1) / 2f;
            float outer = size / 2f, inner = outer - thick;
            var ring = new List<(int X, int Y, float Angle)>();
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var d = MathF.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                if (d <= inner || d > outer) continue;
                var angle = MathF.Atan2(x - c, -(y - c));
                if (angle < 0) angle += MathF.Tau;
                ring.Add((x, y, angle));
            }
            list.AddRange(ring.OrderBy(p => p.Angle).Select(p => (p.X, p.Y)));
        }
        var result = list.Distinct().ToArray();
        MarkCache[(o, size, thick)] = result;
        return result;
    }

    private static void DrawMark(IDisplay d, bool o, int left, int top, int size, int thick, Color color, float progress = 1)
    {
        var pixels = MarkPixels(o, size, thick);
        var shown = progress >= 1 ? pixels.Length : (int)MathF.Ceiling(pixels.Length * Math.Max(0, progress));
        for (var i = 0; i < shown; i++)
        {
            // The pen tip glows white while it draws.
            var c = i == shown - 1 && progress < 1 ? Color.White : color;
            d.SetPixel(left + pixels[i].X, top + pixels[i].Y, c);
        }
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);
        var rotated = new RotatedDisplay(display);

        if (Phase == TicTacToePhase.Pick)
        {
            DrawPicker(display, d, rotated);
        }
        else
        {
            if (Ultimate) DrawUltimateTints(d);
            DrawGrid(d);
            DrawMarks(d);
            DrawDanger(d);
            DrawCursor(d);
            DrawStrike(d);
            DrawStrip(display, 1);
            DrawStrip(rotated, 2);
        }
        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);
        pops[1].Draw(display);
        pops[2].Draw(rotated);

        if (Phase == TicTacToePhase.Intro)
        {
            var t = step - phaseAt - (round == 1 ? GridDrawSteps : 0);
            if (t >= 2 && t < IntroSteps - 4)
                for (var p = 1; p <= 2; p++)
                    if (!IsComputer(p)) DrawCentreText(p == 1 ? display : rotated, IntroText(t), PlayerColors[p]);
        }
        else if (Phase == TicTacToePhase.MatchOver && step - phaseAt >= ResultTextAt || State != GameOverState.None)
        {
            for (var p = 1; p <= 2; p++)
                if (!IsComputer(p)) DrawResult(p == 1 ? display : rotated, p);
        }
    }

    private string IntroText(int t)
    {
        if (Ultimate) return t < 18 ? "ULTIMATE" : "WIN 3 BOARDS";
        if (round == 1)
            return rules == TttRules.Fade && t < 18 ? "ONLY 3 MARKS" : "FIRST TO 3";
        if (wins[1] == RoundsToWin - 1 && wins[2] == RoundsToWin - 1) return "DECIDER";
        return $"ROUND {round}";
    }

    private float GridProgress =>
        Phase == TicTacToePhase.Intro && round == 1 ? Math.Clamp((step - phaseAt) / (float)GridDrawSteps, 0, 1) : 1;

    // The grid grows out from the middle at the start of a match. Its lines carry a hint of the
    // colour of the player to move.
    private void DrawGrid(IDisplay d)
    {
        var length = (int)(BoardPixels * GridProgress) / 2 * 2;
        if (length <= 0) return;
        var from = 32 - length / 2;
        var tint = Phase == TicTacToePhase.Play ? Blend(GridColor, PlayerColors[board.Turn], 0.18f) : GridColor;
        if (!Ultimate)
        {
            foreach (var p in new[] { 23, 40 })
            {
                d.DrawRectangle(p, from, 1, length, tint, tint);
                d.DrawRectangle(from, p, length, 1, tint, tint);
            }
            return;
        }

        var big = Phase == TicTacToePhase.Play ? Blend(BigGridColor, PlayerColors[board.Turn], 0.15f) : BigGridColor;
        foreach (var p in new[] { 22, 40 })
        {
            d.DrawRectangle(p, from, 2, length, big, big);
            d.DrawRectangle(from, p, length, 2, big, big);
        }
        var small = (int)(14 * GridProgress);
        if (small <= 0) return;
        for (var b = 0; b < 9; b++)
        {
            var (left, top) = BoardBox(b);
            var owner = board.SmallOwner(b);
            var color = owner != 0 ? ColorFx.Dim(GridColor, 0.5f)
                : Playable(b) ? ColorFx.Dim(PlayerColors[board.Turn], board.Forced >= 0 ? 0.3f + 0.2f * Pulse(0.15f) : 0.3f)
                : GridColor;
            var start = 7 - small / 2;
            foreach (var p in new[] { 4, 9 })
            {
                d.DrawRectangle(left + p, top + start, 1, small, color, color);
                d.DrawRectangle(left + start, top + p, small, 1, color, color);
            }
        }
    }

    private bool Playable(int b) =>
        Phase == TicTacToePhase.Play && !board.IsOver && board.SmallOwner(b) == 0 && (board.Forced < 0 || board.Forced == b);

    private float Pulse(float speed) => MathF.Abs(MathF.Sin(step * speed));

    // Ultimate: the empty squares of the board(s) the player to move may use glow faintly.
    private void DrawUltimateTints(IDisplay d)
    {
        if (Phase != TicTacToePhase.Play) return;
        var level = board.Forced >= 0 ? 0.1f + 0.06f * Pulse(0.15f) : 0.07f;
        var color = ColorFx.Dim(PlayerColors[board.Turn], level);
        for (var b = 0; b < 9; b++)
        {
            if (!Playable(b)) continue;
            for (var slot = 0; slot < 9; slot++)
            {
                var cell = TttBoard.CellAt(b, slot);
                if (board[cell] != 0) continue;
                var (left, top, size) = CellBox(cell);
                d.DrawRectangle(left, top, size, size, color, color);
            }
        }
    }

    private void DrawMarks(IDisplay d)
    {
        var t = step - phaseAt;
        var result = Phase is TicTacToePhase.Result or TicTacToePhase.MatchOver;
        var fadeHints = rules == TttRules.Fade && Phase == TicTacToePhase.Play && !board.IsOver;
        var moverOldest = fadeHints ? board.Oldest(board.Turn) : -1;
        var rivalOldest = fadeHints ? board.Oldest(TttBoard.Rival(board.Turn)) : -1;

        for (var cell = 0; cell < board.CellCount; cell++)
        {
            var owner = board[cell];
            if (owner == 0 || hidden.Contains(cell)) continue;
            var color = PlayerColors[owner];
            var progress = placedAt[cell] < 0 ? 1 : (step - placedAt[cell]) / (float)DrawSteps;

            if (Ultimate && board.SmallOwner(TttBoard.BoardOf(cell)) is var so && so != 0)
                color = so == TttBoard.Filled ? ColorFx.Dim(Grey, 0.5f) : ColorFx.Dim(color, 0.25f);
            if (cell == moverOldest)
                color = ColorFx.Dim(color, step / 7 % 2 == 0 ? 0.25f : 0.8f);   // Goes when you place your next.
            else if (cell == rivalOldest)
                color = ColorFx.Dim(color, 0.55f);                              // Goes when they place theirs.
            if (result && roundWinner == 0)
                color = Blend(color, Grey, Math.Min(1, t / 10f));
            else if (result && !Ultimate && strikeLine != null && Array.IndexOf(strikeLine, cell) >= 0 && t > StrikeGrow
                     && ColorFx.Twinkle(step, cell * 5, 12, 2))
                color = Color.White;

            var (left, top, size, thick) = MarkBox(cell);
            DrawMark(d, owner == 2, left, top, size, thick, color, progress);
        }

        if (!Ultimate) return;
        for (var b = 0; b < 9; b++)
        {
            var owner = board.SmallOwner(b);
            if (owner is not (1 or 2) || hidden.Contains(100 + b)) continue;
            var progress = smallAt[b] < 0 ? 1 : (step - smallAt[b]) / 10f;
            var color = PlayerColors[owner];
            if (result && strikeLine != null && Array.IndexOf(strikeLine, b) >= 0 && t > StrikeGrow && ColorFx.Twinkle(step, b * 5, 12, 2))
                color = Color.White;
            var (left, top) = BoardBox(b);
            DrawMark(d, owner == 2, left + 1, top + 1, 12, 2, color, progress);
        }
    }

    // Where your rival would win next move: their ghost mark, breathing faintly.
    private void DrawDanger(IDisplay d)
    {
        if (!Ready || IsComputer(board.Turn) || danger.Count == 0) return;
        var rival = TttBoard.Rival(board.Turn);
        var color = ColorFx.Dim(PlayerColors[rival], 0.12f + 0.2f * Pulse(0.12f));
        foreach (var cell in danger)
        {
            if (board[cell] != 0) continue;
            var (left, top, size, thick) = MarkBox(cell);
            DrawMark(d, rival == 2, left, top, size, thick, color);
        }
    }

    private void DrawCursor(IDisplay d)
    {
        if (Phase != TicTacToePhase.Play || board.IsOver || landing != null || step < busyUntil) return;
        var player = board.Turn;
        var seat = seats[player];
        var cell = CursorCell(seat);
        var legal = board.IsLegal(cell);
        var pulse = 0.55f + 0.45f * Pulse(0.18f);
        var color = step < seat.BumpUntil ? Red : ColorFx.Dim(PlayerColors[player], legal ? pulse : pulse * 0.4f);
        var (left, top, size) = CellBox(cell);
        if (Ultimate)
        {
            d.DrawRectangle(left - 1, top - 1, size + 2, size + 2, color);
            return;
        }
        // Corner brackets, sitting on the grid lines round the square.
        int x0 = left - 1, y0 = top - 1, x1 = left + size, y1 = top + size;
        const int arm = 4;
        foreach (var (cx, cy, sx, sy) in new[] { (x0, y0, 1, 1), (x1, y0, -1, 1), (x0, y1, 1, -1), (x1, y1, -1, -1) })
        {
            for (var i = 0; i < arm; i++)
            {
                d.SetPixel(cx + i * sx, cy, color);
                d.SetPixel(cx, cy + i * sy, color);
            }
        }
    }

    // The winning line: a white-hot core with a glow in the winner's colour, struck end to end.
    private void DrawStrike(IDisplay d)
    {
        if (strikeLine == null || roundWinner == 0 || Phase is not (TicTacToePhase.Result or TicTacToePhase.MatchOver)) return;
        var t = Phase == TicTacToePhase.Result ? step - phaseAt : WinSteps;
        if (Phase == TicTacToePhase.Result && t >= SweepAt && !MatchDecided) return;
        var grow = Math.Clamp(t / (float)StrikeGrow, 0, 1);
        var color = PlayerColors[roundWinner];
        var core = t <= StrikeGrow + 6 ? Color.White : Blend(color, Color.White, 0.6f);
        var ((ax, ay), (bx, by)) = StrikeEnds();
        float dx = bx - ax, dy = by - ay;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        var (px, py) = ((int)MathF.Round(-dy / length), (int)MathF.Round(dx / length));
        var samples = (int)(length * 2 * grow);
        for (var i = 0; i <= samples; i++)
        {
            var x = (int)MathF.Round(ax + dx * i / (length * 2));
            var y = (int)MathF.Round(ay + dy * i / (length * 2));
            d.SetPixel(x + px, y + py, color);
            d.SetPixel(x - px, y - py, color);
            d.SetPixel(x, y, core);
        }
    }

    // Each player's strip, in their own coordinates: their mark, their round wins and whose turn it is.
    private void DrawStrip(IDisplay d, int player)
    {
        var color = PlayerColors[player];
        DrawMark(d, player == 2, 1, StripY, 5, 1, color);
        if (Ultimate)
            TinyFont.Draw(d, 9, StripY, color, board.SmallBoardsWon(player).ToString());
        else
        {
            for (var k = 0; k < RoundsToWin; k++)
            {
                var x = 8 + k * 5;
                if (shownWins[player] > k)
                {
                    var c = step < pipFlashUntil[player] && k == shownWins[player] - 1 ? Color.White : color;
                    d.DrawRectangle(x, StripY + 1, 3, 3, c, c);
                }
                else d.DrawRectangle(x, StripY + 1, 3, 3, ColorFx.Dim(color, 0.3f));
            }
        }

        if (Phase != TicTacToePhase.Play || board.IsOver) return;
        string? status = null;
        var statusColor = color;
        if (board.Turn == player && IsComputer(player))
        {
            status = "THINKING";
            statusColor = ColorFx.Dim(color, 0.6f);
        }
        else if (board.Turn == player)
        {
            status = mode == TicTacToeMode.VsComputer ? "YOUR MOVE" : "YOUR TURN";
            statusColor = step % 30 < 20 ? color : ColorFx.Dim(color, 0.5f);
        }
        if (status != null) TinyFont.Draw(d, 64 - TinyFont.Width(status), StripY, statusColor, status);
    }

    // YOU WIN / YOU LOSE / DRAW with the score, facing each player.
    private void DrawResult(IDisplay d, int player)
    {
        var winner = MatchWinner;
        int mine = Ultimate ? board.SmallBoardsWon(player) : wins[player];
        int theirs = Ultimate ? board.SmallBoardsWon(TttBoard.Rival(player)) : wins[TttBoard.Rival(player)];
        var word = winner == 0 ? "DRAW" : winner == player ? "YOU WIN" : "YOU LOSE";
        var color = winner == 0 ? Color.White : winner == player ? Gold : Red;
        DrawCentreText(d, $"{word} {mine}-{theirs}", step % 20 < 14 ? color : ColorFx.Dim(color, 0.6f));
    }

    // A line of text on a black strip in the half of the board nearest the player.
    private static void DrawCentreText(IDisplay d, string text, Color color)
    {
        const int y = 43;
        d.DrawRectangle(Origin + 1, y - 2, BoardPixels - 2, 9, Color.Black, Color.Black);
        TinyFont.DrawCentered(d, 32, y, color, text);
    }

    // ---------- Picker ----------

    // Three tiles across the middle, each playing a little loop of its rules. The chosen one's
    // name faces each player who can choose.
    private void DrawPicker(IDisplay screen, IDisplay d, IDisplay rotated)
    {
        for (var i = 0; i < 3; i++)
        {
            var left = 2 + i * 21;
            const int top = 23;
            var chosen = i == pick;
            var frame = chosen ? Blend(PlayerColors[1], PlayerColors[2], (MathF.Sin(step * 0.08f) + 1) / 2) : Color.FromArgb(36, 36, 52);
            d.DrawRectangle(left, top, 18, 18, frame);
            var dim = chosen ? 1f : 0.35f;
            switch (i)
            {
                case 0:
                    DrawClassicTile(d, left + 2, top + 2, dim);
                    break;
                case 1:
                    DrawFadeTile(d, left + 2, top + 2, dim);
                    break;
                default:
                    DrawUltimateTile(d, left + 1, top + 1, dim);
                    break;
            }
        }

        for (var p = 1; p <= 2; p++)
        {
            var view = p == 1 ? screen : rotated;
            if (!CanPick(p))
            {
                // The computer's seat: a title across the top instead, facing player 1.
                TinyFont.DrawCentered(screen, 32, 8, Color.FromArgb(90, 90, 120), "TIC TAC TOE");
                continue;
            }
            TinyFont.DrawCentered(view, 32, 46, PlayerColors[p], RuleNames[pick]);
            TinyFont.DrawCentered(view, 32, 53, ColorFx.Dim(PlayerColors[p], 0.55f), RuleHints[pick]);
        }
    }

    private static void DrawMiniGrid(IDisplay d, int left, int top, Color color)
    {
        foreach (var p in new[] { 4, 9 })
        {
            d.DrawRectangle(left + p, top, 1, 14, color, color);
            d.DrawRectangle(left, top + p, 14, 1, color, color);
        }
    }

    // X wins on the diagonal, the line flashes, and round again.
    private void DrawClassicTile(IDisplay d, int left, int top, float dim)
    {
        DrawMiniGrid(d, left, top, ColorFx.Dim(GridColor, dim * 1.4f));
        int[] script = { 4, 1, 0, 3, 8 };
        var t = step % 96;
        var shown = Math.Min(script.Length, t / 12 + 1);
        var won = t >= script.Length * 12;
        for (var i = 0; i < shown; i++)
        {
            var cell = script[i];
            var color = PlayerColors[i % 2 == 0 ? 1 : 2];
            if (won && i % 2 == 0 && step / 4 % 2 == 0) color = Color.White;
            var progress = i == shown - 1 && !won ? (t % 12) / 5f : 1;
            DrawMark(d, i % 2 == 1, left + cell % 3 * 5, top + cell / 3 * 5, 4, 1, ColorFx.Dim(color, dim), progress);
        }
    }

    // Marks keep arriving; only three of each stay, and the oldest blinks before it goes.
    private void DrawFadeTile(IDisplay d, int left, int top, float dim)
    {
        DrawMiniGrid(d, left, top, ColorFx.Dim(GridColor, dim * 1.4f));
        int[] script = { 4, 0, 8, 2, 6, 1, 3, 7, 5 };
        var n = step / 14 % 36;
        for (var player = 1; player <= 2; player++)
        {
            // Player 1 has the even moves, player 2 the odd ones; each keeps its last three.
            var mine = Enumerable.Range(0, n + 1).Where(m => m % 2 == player - 1).TakeLast(3).ToList();
            foreach (var m in mine)
            {
                var cell = script[m % script.Length];
                var color = PlayerColors[player];
                var nextIsMine = (n + 1) % 2 == player - 1;
                if (mine.Count == 3 && m == mine[0] && nextIsMine) color = ColorFx.Dim(color, step / 5 % 2 == 0 ? 0.25f : 0.8f);
                DrawMark(d, player == 2, left + cell % 3 * 5, top + cell / 3 * 5, 4, 1, ColorFx.Dim(color, dim));
            }
        }
    }

    // Nine tiny boards filling up, with the one you're sent to glowing.
    private void DrawUltimateTile(IDisplay d, int left, int top, float dim)
    {
        var big = ColorFx.Dim(BigGridColor, dim);
        d.DrawRectangle(left + 5, top, 1, 16, big, big);
        d.DrawRectangle(left + 10, top, 1, 16, big, big);
        d.DrawRectangle(left, top + 5, 16, 1, big, big);
        d.DrawRectangle(left, top + 10, 16, 1, big, big);
        var phase = step / 10;
        var forced = phase % 9;
        for (var b = 0; b < 9; b++)
        {
            int bx = left + b % 3 * 6 + 1, by = top + b / 3 * 6 + 1;
            for (var s = 0; s < 9; s++)
            {
                var hash = (b * 7 + s * 13 + phase / 9 * 5) % 11;
                var color = hash < 3 ? PlayerColors[1] : hash < 6 ? PlayerColors[2] : Color.Empty;
                if (color == Color.Empty)
                {
                    if (b != forced) continue;
                    color = ColorFx.Dim(PlayerColors[1 + phase / 9 % 2], 0.35f);
                }
                d.SetPixel(bx + s % 3, by + s / 3, ColorFx.Dim(color, dim * 0.8f));
            }
        }
    }

    private static Color Blend(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}
