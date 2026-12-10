using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Scores;
using Tetris.Bits;

namespace Tetris;

/// <summary>
/// One-player Tetris, Marathon: play until the stack reaches the top. The board is on the left;
/// the next three pieces, the hold box, score, level and lines are on the right.
///
/// Controls: stick left/right move (hold to slide), down soft-drops, up rotates clockwise;
/// Blue rotates anticlockwise, Green hard-drops, Red holds. Yellow pauses (the runner does that).
///
/// Like Breakout, the game runs in fixed 30-per-second steps timed by a clock, so its speed
/// doesn't depend on how long a frame takes.
/// </summary>
public class TetrisGame : IPlayableGameElement, IHighScoreGame
{
    private const double StepMs = 1000.0 / TetrisBoard.StepsPerSecond;
    private const int Cell = 3;
    private const int BoardLeft = 1;   // The board's cells start at x=1, y=2, inside a 1-pixel border.
    private const int BoardTop = 2;
    private const int EndSteps = 90;   // Top-out animation and GAME OVER, before the runner moves on.

    private static readonly Color[] LevelColors =
    {
        Color.FromArgb(61, 123, 255), Color.FromArgb(47, 224, 106), Color.FromArgb(255, 196, 0),
        Color.FromArgb(255, 138, 31), Color.FromArgb(255, 79, 166), Color.FromArgb(180, 107, 255),
        Color.FromArgb(40, 224, 224),
    };
    private static readonly Color Muted = Color.FromArgb(138, 138, 153);

    private readonly Func<double> clockMs;
    private readonly TetrisBoard board;

    // Input: held state from the latest read, and presses waiting for the next step.
    private bool left, right, down;
    private bool upWas, blueWas, greenWas, redWas;
    private bool pendingRotateCw, pendingRotateCcw, pendingHardDrop, pendingHold;

    private readonly List<(int X, int Y, int Steps)> lockFlash = new();
    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int endedAtStep = -1;

    /// <param name="clockMs">Milliseconds clock; tests pass a fake one. Defaults to real time.</param>
    /// <param name="random">Piece order; tests pass a seeded one.</param>
    public TetrisGame(Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        board = new TetrisBoard(20, random);
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "tetris-1p";
    public string HighScoreTitle => "TETRIS";
    public int FinalScore => board.Score;

    // Read-only views, for tests and tools.
    public TetrisBoard Board => board;
    public int Steps => step;

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        left = stick.IsLeft();
        right = stick.IsRight();
        down = stick.IsDown();

        var up = stick.IsUp();
        var blue = buttons.IsBluePushed();
        var green = buttons.IsGreenPushed();
        var red = buttons.IsRedPushed();
        if (up && !upWas) pendingRotateCw = true;
        if (blue && !blueWas) pendingRotateCcw = true;
        if (green && !greenWas) pendingHardDrop = true;
        if (red && !redWas) pendingHold = true;
        upWas = up;
        blueWas = blue;
        greenWas = green;
        redWas = red;

        // Red: hold is available. Green blinks when the stack is near the top.
        var danger = board.StackTop < 5 && !board.IsToppedOut;
        console.LightButtons(
            red: board.Current != null && board.CanHold,
            green: danger && step % 10 < 6,
            blue: false,
            yellow: false);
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
        for (var i = lockFlash.Count - 1; i >= 0; i--)
        {
            var f = lockFlash[i];
            if (f.Steps <= 1) lockFlash.RemoveAt(i);
            else lockFlash[i] = f with { Steps = f.Steps - 1 };
        }

        if (endedAtStep >= 0)
        {
            if (step - endedAtStep >= EndSteps && State == GameOverState.None) State = GameOverState.EndOfGame;
            return;
        }

        var input = new BoardInput
        {
            Left = left,
            Right = right,
            Down = down,
            RotateClockwise = pendingRotateCw,
            RotateAnticlockwise = pendingRotateCcw,
            HardDrop = pendingHardDrop,
            Hold = pendingHold,
        };
        pendingRotateCw = pendingRotateCcw = pendingHardDrop = pendingHold = false;
        board.Step(input);

        foreach (var e in board.TakeEvents())
        {
            switch (e)
            {
                case PieceLocked locked:
                    foreach (var (x, y) in locked.Cells) lockFlash.Add((x, y, 3));
                    break;
                case ToppedOut:
                    endedAtStep = step;
                    break;
            }
        }
    }

    public void Draw(IDisplay display)
    {
        DrawBorder(display);
        DrawStack(display);
        DrawPiece(display);
        DrawPanel(display);
        if (endedAtStep >= 0) DrawGameOver(display);
    }

    private Color LevelColor => LevelColors[(board.Level - 1) % LevelColors.Length];

    private void DrawBorder(IDisplay d)
    {
        var color = ColorFx.Dim(LevelColor, 0.55f);
        var bottom = BoardTop + board.Rows * Cell;
        for (var y = BoardTop - 1; y <= bottom; y++)
        {
            d.SetPixel(0, y, color);
            d.SetPixel(31, y, color);
        }
        for (var x = 0; x < 32; x++)
        {
            d.SetPixel(x, BoardTop - 1, color);
            d.SetPixel(x, bottom, color);
        }
    }

    private void DrawStack(IDisplay d)
    {
        // After a top-out the stack turns grey from the bottom up, one row a step.
        var greyFrom = endedAtStep >= 0 ? board.Rows - (step - endedAtStep) : board.Rows;
        var clearing = board.ClearingRows;
        var flashOn = clearing != null && board.ClearProgress % 2 == 0;

        for (var y = 0; y < board.Rows; y++)
        {
            var clearingRow = clearing != null && clearing.Contains(y);
            for (var x = 0; x < TetrisBoard.Columns; x++)
            {
                var cell = board.Cells[y, x];
                if (cell == 0) continue;
                if (clearingRow && flashOn) DrawCell(d, x, y, Color.White, solid: true);
                else if (y >= greyFrom) DrawCell(d, x, y, Pieces.GarbageColor);
                else DrawCell(d, x, y, Pieces.ColorOfCell(cell));
            }
        }
        foreach (var (x, y, _) in lockFlash)
            if (y >= 0 && board.Cells[y, x] != 0) DrawCell(d, x, y, Color.White, solid: true);
    }

    private void DrawPiece(IDisplay d)
    {
        var p = board.Current;
        if (p == null) return;
        var cells = Pieces.Cells[p.Type][p.Rotation];
        var color = Pieces.ColorOf(p.Type);

        var ghostY = board.GhostY();
        var ghost = ColorFx.Dim(color, 0.22f);
        foreach (var (cx, cy) in cells)
            if (ghostY + cy >= 0)
                d.DrawRectangle(BoardLeft + (p.X + cx) * Cell, BoardTop + (ghostY + cy) * Cell, Cell, Cell, ghost);

        foreach (var (cx, cy) in cells)
            if (p.Y + cy >= 0)
                DrawCell(d, p.X + cx, p.Y + cy, color);
    }

    /// <summary>A 3x3 cell: a bright ring around a darker centre, or solid.</summary>
    private static void DrawCell(IDisplay d, int x, int y, Color color, bool solid = false)
    {
        var px = BoardLeft + x * Cell;
        var py = BoardTop + y * Cell;
        d.DrawRectangle(px, py, Cell, Cell, color);
        d.SetPixel(px + 1, py + 1, solid ? color : ColorFx.Dim(color, 0.45f));
    }

    private void DrawPanel(IDisplay d)
    {
        for (var i = 0; i < board.Next.Count; i++)
        {
            var type = board.Next[i];
            var color = i == 0 ? Pieces.ColorOf(type) : ColorFx.Dim(Pieces.ColorOf(type), i == 1 ? 0.7f : 0.45f);
            DrawMini(d, type, 40, 3 + i * 7, color);
        }

        var frame = Color.FromArgb(38, 38, 38);
        d.DrawRectangle(38, 26, 14, 8, frame);
        if (board.HoldPiece >= 0)
        {
            var color = Pieces.ColorOf(board.HoldPiece);
            DrawMini(d, board.HoldPiece, 40, 28, board.CanHold ? color : ColorFx.Dim(color, 0.3f));
        }

        DrawRight(d, board.Score.ToString(), 38, Color.White);
        DrawRight(d, "LV" + board.Level, 46, LevelColor);
        DrawRight(d, board.Lines.ToString(), 54, Muted);
    }

    /// <summary>A piece at 2 pixels per cell, in its spawn rotation, top-left at (x, y).</summary>
    private static void DrawMini(IDisplay d, int type, int x, int y, Color color)
    {
        var cells = Pieces.Cells[type][0];
        var minX = cells.Min(c => c.X);
        var minY = cells.Min(c => c.Y);
        foreach (var (cx, cy) in cells)
            d.DrawRectangle(x + (cx - minX) * 2, y + (cy - minY) * 2, 2, 2, color, color);
    }

    private static void DrawRight(IDisplay d, string text, int y, Color color) =>
        TinyFont.Draw(d, 64 - TinyFont.Width(text), y, color, text);

    private void DrawGameOver(IDisplay d)
    {
        if (step - endedAtStep < board.Rows) return;
        var color = step % 20 < 14 ? Color.White : Muted;
        d.DrawRectangle(1, 24, 30, 15, Color.Black, Color.Black);
        TinyFont.DrawCentered(d, 16, 26, color, "GAME");
        TinyFont.DrawCentered(d, 16, 32, color, "OVER");
    }
}
