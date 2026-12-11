using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Sounds;

namespace Othello;

public enum OthelloMode
{
    /// <summary>Two players, facing each other across the box.</summary>
    Versus,
    /// <summary>Player 1 against the computer, which plays from the far seat.</summary>
    VsComputer,
}

/// <summary>
/// Othello on the 64x64 panel. The board sits in the middle; each player's strip faces their
/// own seat, player 1 (cyan) at the near end and player 2 (pink) turned round at the far end.
/// The bars down both sides show who holds more of the board.
///
/// Controls on your turn: stick moves your cursor (hold to repeat); Green places a disc;
/// Blue jumps to your next legal move. Dots mark legal moves, and the discs your move would
/// flip blink. Captured discs flip in a ripple outward from the new one. A player with no move
/// passes automatically; when neither can move, the most discs wins.
///
/// Runs in fixed 30-per-second steps timed by a clock, like Breakout and Tetris.
/// </summary>
public class OthelloGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    // Layout: 8 cells of 6 pixels (5 for the disc, 1 for the grid line) from (7, 7) to (55, 55).
    private const int Origin = 7;
    private const int Pitch = 6;
    private const int BoardPixels = OthelloBoard.Size * Pitch + 1;
    private const int StripY = 58;           // Text row of each player's strip, in their own coordinates.

    // Timing, in steps.
    private const int RepeatDelay = 8;       // A held stick waits 267 ms...
    private const int RepeatEvery = 3;       // ...then moves a cell every 100 ms.
    private const int FlipStagger = 3;       // Each disc further out starts flipping this much later.
    private const int FlipSteps = 6;
    private const int PassSteps = 50;
    private const int FinaleSteps = 190;
    private const int ResultAt = 24;
    private const int IntroSteps = 45;       // The starting discs pop in, then READY / GO.
    private const int DissolveAt = 30;       // Into the finale, when the loser's discs start to go.

    private static readonly Color[] PlayerColors = { Color.Empty, Color.FromArgb(40, 224, 224), Color.FromArgb(255, 79, 166) };
    private static readonly Color GridLine = Color.FromArgb(18, 46, 40);
    private static readonly Color Gold = Color.FromArgb(255, 196, 0);
    private static readonly Color Red = Color.FromArgb(255, 59, 48);

    private readonly OthelloMode mode;
    private readonly Func<double> clockMs;
    private readonly OthelloAi ai;
    private readonly OthelloBoard board = new();
    private readonly Seat[] seats = { null!, new(), new() };

    // Effects. Particles and the shake are in screen coordinates; pop-ups face the player who made them.
    private readonly Particles particles = new(gravity: 0f);
    private readonly FloatingText[] pops = { null!, new(), new() };
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly GridDissolve dissolve = new();
    private readonly List<Flip> flips = new();
    private readonly Random fxRandom = new();
    private (int X, int Y, int At) placed = (-1, -1, 0);

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int busyUntil;                    // No one moves until the flips finish.
    private int passUntil = -1;
    private int finaleAt = -1;
    private Task<(int X, int Y)?>? thinking;
    private int thinkingSince;
    private (int X, int Y)? aiTarget;
    private int aiNextStep;

    private sealed class Seat
    {
        public int CursorX = 3, CursorY = 4;
        public bool Left, Right, Up, Down;
        public bool GreenWas = true, BlueWas = true;     // A press must start during your turn.
        public bool PendingPlace, PendingJump;
        public int HeldDx, HeldDy, HeldSteps;
        public int PassedAt = -1000;
        public (bool Green, bool Blue)? LightsShown;
        public int LightsWrittenAt = int.MinValue;
        public int BumpUntil;                          // The cursor flashes red after an illegal press.
    }

    private static readonly (int X, int Y)[] IntroOrder = { (3, 4), (4, 4), (4, 3), (3, 3) };

    private sealed record Flip(int X, int Y, int From, int To, int Start);

    public OthelloGame(OthelloMode mode = OthelloMode.Versus, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        ai = new OthelloAi(4, random);
        seats[2].CursorX = 4;
        seats[2].CursorY = 3;
        Turn = 1;
        busyUntil = IntroSteps;
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public OthelloBoard Board => board;
    public int Turn { get; private set; }
    public int Steps => step;
    public bool IsFinished => finaleAt >= 0;
    public int Passes { get; private set; }
    public int Moves { get; private set; }
    public (int X, int Y) Cursor(int player) => (seats[player].CursorX, seats[player].CursorY);
    public bool CanAct(int player) => Ready && Turn == player;
    /// <summary>True while the computer is still working out its move (tests wait for it).</summary>
    public bool ComputerThinking => thinking is { IsCompleted: false };

    private bool IsComputer(int player) => mode == OthelloMode.VsComputer && player == 2;

    /// <summary>True when the player whose turn it is can act.</summary>
    private bool Ready => finaleAt < 0 && passUntil < 0 && step >= busyUntil;

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    // Player 2 sits at the far end, so their stick is turned round to match what they see.
    public void Handle2PInput(IPlayerConsole console) => PlayerInput(2, new PlayerConsoleInversionDecorator(console));

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        var myTurn = Turn == player && !IsComputer(player) && finaleAt < 0;
        if (myTurn)
        {
            // Only the player whose turn it is is read: each controller read is a slow I2C transfer.
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            seat.Left = stick.IsLeft();
            seat.Right = stick.IsRight();
            seat.Up = stick.IsUp();
            seat.Down = stick.IsDown();
            var green = buttons.IsGreenPushed();
            var blue = buttons.IsBluePushed();
            if (green && !seat.GreenWas) seat.PendingPlace = true;
            if (blue && !seat.BlueWas) seat.PendingJump = true;
            seat.GreenWas = green;
            seat.BlueWas = blue;
        }

        // Green: your cursor is on a legal move. Blue: your turn (it jumps to a legal move).
        // Lights are written only when they change, or every half second.
        var lights = (Green: myTurn && Ready && board.IsLegal(seat.CursorX, seat.CursorY, player), Blue: myTurn && Ready);
        if (lights == seat.LightsShown && step - seat.LightsWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: false, green: lights.Green, blue: lights.Blue, yellow: false);
        seat.LightsShown = lights;
        seat.LightsWrittenAt = step;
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
        foreach (var f in flips)
            if (step == f.Start) Sfx.Play(OthelloSounds.Flip, pitch: 1 + 0.06f * Math.Min(7, (f.Start - placed.At - 3) / FlipStagger));
        if (hitStop.Consume()) return;
        flash.Update();
        if (step <= IntroSteps && step % 6 == 0 && step / 6 <= 4)
        {
            // The four starting discs pop in, one at a time.
            var (x, y) = IntroOrder[step / 6 - 1];
            Sparkle(x, y, board[x, y], 8);
        }
        particles.Update();
        pops[1].Update();
        pops[2].Update();
        shake.Update();
        foreach (var f in flips)
            if (step == f.Start + FlipSteps - 1) Sparkle(f.X, f.Y, f.To, 2);
        flips.RemoveAll(f => step >= f.Start + FlipSteps);

        if (finaleAt >= 0)
        {
            Finale();
            return;
        }
        if (passUntil >= 0)
        {
            if (step >= passUntil)
            {
                passUntil = -1;
                Turn = OthelloBoard.Rival(Turn);
                StartTurn();
            }
            return;
        }
        if (step < busyUntil) return;

        if (IsComputer(Turn)) ComputerStep();
        else HumanStep(seats[Turn]);
    }

    private void HumanStep(Seat seat)
    {
        if (seat.PendingJump)
        {
            seat.PendingJump = false;
            JumpToNextLegal(seat);
        }
        MoveCursor(seat);
        if (seat.PendingPlace)
        {
            seat.PendingPlace = false;
            if (!Place(seat.CursorX, seat.CursorY))
            {
                seat.BumpUntil = step + 8;
                shake.Start(3);
                Sfx.Play(Sfx.Error);
            }
        }
    }

    // Stick: one cell at once, then repeats while held.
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

    private static void Nudge(Seat seat, int dx, int dy)
    {
        var (ox, oy) = (seat.CursorX, seat.CursorY);
        seat.CursorX = Math.Clamp(seat.CursorX + dx, 0, OthelloBoard.Size - 1);
        seat.CursorY = Math.Clamp(seat.CursorY + dy, 0, OthelloBoard.Size - 1);
        if (ox != seat.CursorX || oy != seat.CursorY) Sfx.Play(Sfx.Tick);
    }

    // Blue: the next legal move after the cursor, reading order (as the player sees the board).
    private void JumpToNextLegal(Seat seat)
    {
        var moves = board.LegalMoves(Turn);
        if (moves.Count == 0) return;
        int Order((int X, int Y) m) => Turn == 1 ? m.Y * 8 + m.X : (7 - m.Y) * 8 + (7 - m.X);
        var here = Order((seat.CursorX, seat.CursorY));
        var next = moves.OrderBy(Order).FirstOrDefault(m => Order(m) > here, moves.OrderBy(Order).First());
        seat.CursorX = next.X;
        seat.CursorY = next.Y;
        Sfx.Play(Sfx.Swish, 0.6f);
    }

    // The computer thinks in the background (a deep search can take a moment on the Pi), then
    // walks its cursor over to the move so the player can see what it's doing.
    private void ComputerStep()
    {
        var seat = seats[Turn];
        if (aiTarget == null)
        {
            thinking ??= StartThinking();
            if (!thinking.IsCompleted || step - thinkingSince < 18) return;
            aiTarget = thinking.Result;
            thinking = null;
            aiNextStep = step + 4;
            if (aiTarget == null) return;
        }
        if (step < aiNextStep) return;
        var (tx, ty) = aiTarget.Value;
        if (seat.CursorX != tx || seat.CursorY != ty)
        {
            seat.CursorX += Math.Sign(tx - seat.CursorX);
            seat.CursorY += Math.Sign(ty - seat.CursorY);
            aiNextStep = step + 4;
            return;
        }
        aiTarget = null;
        Place(tx, ty);
    }

    private Task<(int X, int Y)?> StartThinking()
    {
        thinkingSince = step;
        var snapshot = board.Copy();
        var player = Turn;
        return Task.Run(() => ai.Choose(snapshot, player));
    }

    private bool Place(int x, int y)
    {
        var player = Turn;
        var flipped = board.Play(x, y, player);
        if (flipped.Count == 0) return false;
        Moves++;
        Sfx.Play(Sfx.Place, pitch: IsComputer(player) ? 0.85f : 1);

        placed = (x, y, step);
        var rival = OthelloBoard.Rival(player);
        var last = 0;
        foreach (var (fx, fy, distance) in flipped)
        {
            var start = step + 3 + (distance - 1) * FlipStagger;
            flips.RemoveAll(f => f.X == fx && f.Y == fy);
            flips.Add(new Flip(fx, fy, rival, player, start));
            last = Math.Max(last, start + FlipSteps);
        }
        busyUntil = last + 4;

        var (cx, cy) = CellCentre(x, y);
        for (var i = 0; i < 10; i++)
        {
            var angle = i * MathF.PI / 5;
            particles.Add(cx, cy, MathF.Cos(angle) * 0.9f, MathF.Sin(angle) * 0.9f, PlayerColors[player], 8);
        }

        var line = 0;
        if (OthelloBoard.IsCorner(x, y))
        {
            // A corner can never be taken back: freeze, flash and shake.
            Pop(player, x, y, "CORNER", Gold, line++);
            Sfx.Play(Sfx.Score);
            hitStop.Trigger(5);
            flash.Start(3, Color.FromArgb(48, 38, 0));
            shake.Start(6);
            Sparkle(x, y, player, 16);
        }
        if (flipped.Count >= 6) Pop(player, x, y, "+" + flipped.Count, PlayerColors[player], line);
        if (flipped.Count >= 10)
        {
            hitStop.Trigger(4);
            shake.Start(8, 1);
        }

        Turn = rival;
        StartTurn();
        return true;
    }

    // At the start of a turn: pass if there's no move, finish if neither player has one.
    private void StartTurn()
    {
        var seat = seats[Turn];
        seat.GreenWas = seat.BlueWas = true;
        seat.PendingPlace = seat.PendingJump = false;
        if (board.HasMove(Turn)) return;
        if (!board.HasMove(OthelloBoard.Rival(Turn)))
        {
            StartFinale();
            return;
        }
        Passes++;
        seat.PassedAt = Math.Max(step, busyUntil);
        passUntil = seat.PassedAt + PassSteps;
        var (lx, ly) = Local(Turn, Origin + BoardPixels / 2, Origin + BoardPixels / 2);
        pops[Turn].Add("PASS", lx, ly, Red, 40);
        Sfx.Play(Sfx.Miss);
    }

    private void StartFinale()
    {
        finaleAt = Math.Max(step, busyUntil);
        var loser = Winner == 0 ? 0 : OthelloBoard.Rival(Winner);
        if (loser == 0) return;
        // The loser's discs shatter, from the middle of the board outward.
        var cells = new List<(int, int)>();
        for (var y = 0; y < OthelloBoard.Size; y++)
            for (var x = 0; x < OthelloBoard.Size; x++)
                if (board[x, y] == loser) cells.Add((x, y));
        dissolve.Start(cells, (x, y) => (int)Math.Max(Math.Abs(x - 3.5f), Math.Abs(y - 3.5f)),
            (x, y) => particles.Shatter(Origin + 1 + x * Pitch, Origin + 1 + y * Pitch, 5, 5, ColorFx.Dim(PlayerColors[loser], 0.6f)),
            delay: finaleAt - step + DissolveAt, stepsPerWave: 6);
    }

    private void Finale()
    {
        dissolve.Update();
        var since = step - finaleAt;
        var winner = Winner;
        // The winner's discs keep twinkling.
        if (winner > 0 && since % 4 == 0)
        {
            for (var i = 0; i < 3; i++)
            {
                var x = fxRandom.Next(8);
                var y = fxRandom.Next(8);
                if (board[x, y] == winner) Sparkle(x, y, winner, 2);
            }
        }
        if (since >= FinaleSteps && State == GameOverState.None)
            State = winner == 1 ? GameOverState.Player1Wins : winner == 2 ? GameOverState.Player2Wins : GameOverState.Draw;
    }

    /// <summary>1 or 2 for the player with more discs, 0 for a draw.</summary>
    public int Winner => Math.Sign(board.Count(1) - board.Count(2)) switch { 1 => 1, -1 => 2, _ => 0 };

    private void Sparkle(int x, int y, int player, int count)
    {
        var (cx, cy) = CellCentre(x, y);
        for (var i = 0; i < count; i++)
        {
            var color = i % 3 == 0 ? Color.White : PlayerColors[player];
            particles.Add(cx + Rand(-2, 2), cy + Rand(-2, 2), Rand(-0.7f, 0.7f), Rand(-0.7f, 0.7f), color, (int)Rand(6, 14));
        }
    }

    private void Pop(int player, int x, int y, string text, Color color, int line)
    {
        var (cx, cy) = CellCentre(x, y);
        var (lx, ly) = Local(player, (int)cx, (int)cy);
        pops[player].Add(text, lx, Math.Clamp(ly - 8 + line * 6, 2, 50), color, 32);
    }

    private static (float X, float Y) CellCentre(int x, int y) => (Origin + 3 + x * Pitch, Origin + 3 + y * Pitch);

    // Screen coordinates as player 2 sees them (turned round), or unchanged for player 1.
    private static (int X, int Y) Local(int player, int x, int y) => player == 1 ? (x, y) : (63 - x, 63 - y);

    private float Rand(float min, float max) => min + (float)fxRandom.NextDouble() * (max - min);

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);
        DrawGrid(d);
        DrawDiscs(d);
        DrawHints(d);
        DrawCursor(d);
        particles.Draw(d);
        DrawBars(display);

        var rotated = new RotatedDisplay(display);
        DrawStrip(display, 1);
        DrawStrip(rotated, 2);
        pops[1].Draw(display);
        pops[2].Draw(rotated);
        if (finaleAt >= 0 && step - finaleAt >= ResultAt)
        {
            DrawResult(display, 1);
            DrawResult(rotated, 2);
        }
        else if (step > 26 && step <= IntroSteps)
        {
            var text = step < 40 ? "READY" : "GO";
            DrawCentreText(display, text, PlayerColors[1]);
            DrawCentreText(rotated, text, PlayerColors[2]);
        }
    }

    private void DrawGrid(IDisplay d)
    {
        // The board's edge glows in the colour of the player to move.
        var edge = finaleAt >= 0 ? GridLine : ColorFx.Dim(PlayerColors[Turn], 0.35f);
        for (var i = 0; i <= OthelloBoard.Size; i++)
        {
            var color = i == 0 || i == OthelloBoard.Size ? edge : GridLine;
            var p = Origin + i * Pitch;
            d.DrawRectangle(p, Origin, 1, BoardPixels, color, color);
            d.DrawRectangle(Origin, p, BoardPixels, 1, color, color);
        }
    }

    private void DrawDiscs(IDisplay d)
    {
        var winner = finaleAt >= 0 ? Winner : 0;
        var finale = finaleAt >= 0 ? step - finaleAt : 0;
        for (var y = 0; y < OthelloBoard.Size; y++)
        for (var x = 0; x < OthelloBoard.Size; x++)
        {
            var owner = board[x, y];
            if (owner == 0) continue;
            var width = 5;
            var flip = flips.FirstOrDefault(f => f.X == x && f.Y == y);
            if (flip != null && step < flip.Start + FlipSteps)
            {
                // Edge-on flip: narrow in the old colour, then widen in the new one.
                var t = step - flip.Start;
                if (t < 0) owner = flip.From;
                else (owner, width) = t switch { 0 => (flip.From, 3), 1 => (flip.From, 1), 2 => (flip.To, 1), 3 => (flip.To, 3), _ => (flip.To, 5) };
            }

            if (finaleAt >= 0 && dissolve.IsGone(x, y)) continue;
            if (step <= IntroSteps && Array.IndexOf(IntroOrder, (x, y)) is var order && order >= 0 && step < (order + 1) * 6) continue;
            var color = PlayerColors[owner];
            if (winner > 0 && owner == winner && ColorFx.Twinkle(step, x * 7 + y * 13, 30, 2)) color = Color.White;
            else if (x == placed.X && y == placed.Y && step - placed.At < 3) color = Color.White;
            else if (winner > 0 && owner != winner) color = ColorFx.Dim(color, Math.Max(0.3f, 1 - finale / 40f));
            else if (Turn != owner && finaleAt < 0 && IsPreviewed(x, y) && step % 16 < 7)
                color = ColorFx.Dim(PlayerColors[Turn], 0.75f);   // This disc would flip.
            DrawDisc(d, x, y, color, width);
        }
    }

    private bool IsPreviewed(int x, int y)
    {
        if (!Ready || IsComputer(Turn)) return false;
        var seat = seats[Turn];
        return board.FlipsFor(seat.CursorX, seat.CursorY, Turn).Any(f => f.X == x && f.Y == y);
    }

    /// <summary>A round-cornered disc, 5 pixels across, or narrower while it flips.</summary>
    private static void DrawDisc(IDisplay d, int x, int y, Color color, int width)
    {
        var left = Origin + 1 + x * Pitch;
        var top = Origin + 1 + y * Pitch;
        if (width == 5)
        {
            d.DrawRectangle(left + 1, top, 3, 5, color, color);
            d.DrawRectangle(left, top + 1, 5, 3, color, color);
            d.SetPixel(left + 1, top + 1, Blend(color, Color.White, 0.45f));
            return;
        }
        var x0 = left + (5 - width) / 2;
        d.DrawRectangle(x0, top + (width == 1 ? 0 : 1), width, width == 1 ? 5 : 3, color, color);
        if (width == 3) d.DrawRectangle(x0 + 1, top, 1, 5, color, color);
    }

    private static Color Blend(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    // A dim dot in every square the player to move could play.
    private void DrawHints(IDisplay d)
    {
        if (!Ready || IsComputer(Turn)) return;
        var color = ColorFx.Dim(PlayerColors[Turn], 0.35f);
        foreach (var (x, y) in board.LegalMoves(Turn))
            d.SetPixel(Origin + 3 + x * Pitch, Origin + 3 + y * Pitch, color);
    }

    private void DrawCursor(IDisplay d)
    {
        if (finaleAt >= 0) return;
        var seat = seats[Turn];
        var legal = board.IsLegal(seat.CursorX, seat.CursorY, Turn);
        var pulse = 0.55f + 0.45f * MathF.Abs(MathF.Sin(step * 0.18f));
        var color = step < seat.BumpUntil ? Red : ColorFx.Dim(PlayerColors[Turn], legal ? pulse : pulse * 0.45f);
        d.DrawRectangle(Origin + seat.CursorX * Pitch, Origin + seat.CursorY * Pitch, Pitch + 1, Pitch + 1, color);
    }

    // Tug of war: each side bar shows player 1's share from the near end, player 2's from the far.
    private void DrawBars(IDisplay d)
    {
        int c1 = board.Count(1), c2 = board.Count(2);
        var near = (int)MathF.Round(BoardPixels * c1 / (float)(c1 + c2));
        foreach (var x in new[] { 2, 60 })
        {
            if (BoardPixels - near > 0) d.DrawRectangle(x, Origin, 2, BoardPixels - near, PlayerColors[2], PlayerColors[2]);
            if (near > 0) d.DrawRectangle(x, Origin + BoardPixels - near, 2, near, PlayerColors[1], PlayerColors[1]);
        }
    }

    // Each player's strip, in their own coordinates: their disc and count, and whose turn it is.
    private void DrawStrip(IDisplay d, int player)
    {
        var color = PlayerColors[player];
        d.DrawRectangle(2, StripY, 3, 5, color, color);
        d.DrawRectangle(1, StripY + 1, 5, 3, color, color);
        TinyFont.Draw(d, 8, StripY, color, board.Count(player).ToString());

        string? status = null;
        var statusColor = Color.White;
        if (finaleAt >= 0) return;
        if (step - seats[player].PassedAt < PassSteps)
        {
            status = "PASS";
            statusColor = Red;
        }
        else if (Turn == player && IsComputer(player))
        {
            status = "THINKING";
            statusColor = ColorFx.Dim(color, 0.6f);
        }
        else if (Turn == player)
        {
            status = mode == OthelloMode.VsComputer ? "YOUR MOVE" : "YOUR TURN";
            statusColor = step % 30 < 20 ? color : ColorFx.Dim(color, 0.5f);
        }
        if (status != null) TinyFont.Draw(d, 64 - TinyFont.Width(status), StripY, statusColor, status);
    }

    // WIN / LOSE / DRAW with the score, across the board, facing each player.
    private void DrawResult(IDisplay d, int player)
    {
        int mine = board.Count(player), theirs = board.Count(OthelloBoard.Rival(player));
        var winner = Winner;
        var word = winner == 0 ? "DRAW" : winner == player ? "WIN" : "LOSE";
        var color = winner == 0 ? Color.White : winner == player ? Gold : Red;
        DrawCentreText(d, $"{word} {mine}-{theirs}", step % 20 < 14 ? color : ColorFx.Dim(color, 0.6f));
    }

    // A line of text on a black strip in the half of the board nearest the player.
    private static void DrawCentreText(IDisplay d, string text, Color color)
    {
        const int y = 39;
        d.DrawRectangle(Origin + 1, y - 2, BoardPixels - 2, 9, Color.Black, Color.Black);
        TinyFont.DrawCentered(d, 32, y, color, text);
    }
}
