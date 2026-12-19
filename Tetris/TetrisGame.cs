using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Scores;
using Core.Sounds;
using Tetris.Bits;

namespace Tetris;

public enum TetrisMode
{
    /// <summary>Play until the stack reaches the top.</summary>
    Marathon,
    /// <summary>Two minutes, as many points as you can.</summary>
    Blitz,
}

/// <summary>
/// One-player Tetris. The board is on the left; the next three pieces, the hold box, score,
/// level (or time left, in Blitz) and lines are on the right. Controls are in <see cref="TetrisField"/>;
/// Yellow pauses (the runner does that).
///
/// Like Breakout, the game runs in fixed 30-per-second steps timed by a clock, so its speed
/// doesn't depend on how long a frame takes.
/// </summary>
public class TetrisGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int BlitzSteps = 120 * TetrisBoard.StepsPerSecond;
    private const double StepMs = 1000.0 / TetrisBoard.StepsPerSecond;
    private const int EndSteps = 100;   // The end animation and message, before the runner moves on.
    private static readonly Color Timer = Color.FromArgb(255, 196, 0);
    private static readonly Color Red = Color.FromArgb(255, 59, 48);

    private readonly Func<double> clockMs;
    private readonly TetrisMode mode;
    private readonly TetrisField field;
    private readonly MusicLoop music = new();
    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int endedAtStep = -1;
    private bool timeUp;

    /// <param name="clockMs">Milliseconds clock; tests pass a fake one. Defaults to real time.</param>
    /// <param name="random">Piece order; tests pass a seeded one.</param>
    public TetrisGame(TetrisMode mode = TetrisMode.Marathon, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        this.mode = mode;
        field = new TetrisField(new TetrisBoard(20, random), boardTop: 2);
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => mode == TetrisMode.Blitz ? "tetris-blitz" : "tetris-1p";
    public string HighScoreTitle => mode == TetrisMode.Blitz ? "TETRIS BLITZ" : "TETRIS";
    public int FinalScore => Board.Score;

    // Read-only views, for tests and tools.
    public TetrisBoard Board => field.Board;
    public int Steps => step;
    public bool Ended => endedAtStep >= 0;

    /// <summary>Steps left in Blitz.</summary>
    public int StepsLeft => Math.Max(0, BlitzSteps - step);

    public void HandleInput(IPlayerConsole console)
    {
        field.ReadInput(console);
        field.LightButtons(console, field.InDanger);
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
        // Blitz's last twenty seconds are played at the gallop too.
        if (!Ended) music.Play(TetrisMusic.Korobeiniki, TetrisMusic.Pace(Board.Level, field.InDanger || (mode == TetrisMode.Blitz && StepsLeft < 20 * TetrisBoard.StepsPerSecond)));
    }

    private void Step()
    {
        step++;
        field.Step();

        if (endedAtStep < 0)
        {
            if (field.IsToppedOut)
            {
                endedAtStep = step;
            }
            else if (mode == TetrisMode.Blitz && step >= BlitzSteps)
            {
                timeUp = true;
                field.Stop();
                endedAtStep = step;
            }
        }
        else if (step - endedAtStep >= EndSteps && State == GameOverState.None)
        {
            State = GameOverState.EndOfGame;
        }
    }

    public void Draw(IDisplay display)
    {
        field.Draw(display);
        DrawPanel(display);
        if (endedAtStep < 0) return;
        if (timeUp) field.DrawMessage(display, Color.White, "TIME", Board.Score.ToString(), Timer);
        else if (field.StepsSinceTopOut >= TetrisField.CrumbleAt) field.DrawMessage(display, Color.White, "GAME", "OVER");
    }

    private void DrawPanel(IDisplay d)
    {
        var board = Board;
        for (var i = 0; i < board.Next.Count; i++)
        {
            var type = board.Next[i];
            var color = i == 0 ? Pieces.ColorOf(type) : ColorFx.Dim(Pieces.ColorOf(type), i == 1 ? 0.7f : 0.45f);
            TetrisField.DrawMini(d, type, 40, 3 + i * 7, color);
        }

        var frame = Color.FromArgb(38, 38, 38);
        d.DrawRectangle(38, 26, 14, 8, frame);
        if (board.HoldPiece >= 0)
        {
            var color = Pieces.ColorOf(board.HoldPiece);
            TetrisField.DrawMini(d, board.HoldPiece, 40, 28, board.CanHold ? color : ColorFx.Dim(color, 0.3f));
        }

        DrawRight(d, board.Score.ToString(), 38, Color.White);
        if (mode == TetrisMode.Blitz)
        {
            // Time left; red and blinking for the last ten seconds.
            var seconds = (StepsLeft + TetrisBoard.StepsPerSecond - 1) / TetrisBoard.StepsPerSecond;
            var text = $"{seconds / 60}:{seconds % 60:00}";
            var color = seconds <= 10 ? (step % 10 < 5 ? Red : ColorFx.Dim(Red, 0.4f)) : Timer;
            DrawRight(d, text, 46, color);
        }
        else
        {
            DrawRight(d, "LV" + board.Level, 46, field.LevelColor);
        }
        DrawRight(d, board.Lines.ToString(), 54, TetrisField.Muted);
    }

    private static void DrawRight(IDisplay d, string text, int y, Color color) =>
        TinyFont.Draw(d, 64 - TinyFont.Width(text), y, color, text);
}
