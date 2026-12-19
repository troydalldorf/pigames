using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Sounds;
using Tetris.Bits;

namespace Tetris;

/// <summary>
/// Two-player Tetris, best of three. Player 1's board is on the left; player 2's is on the right,
/// turned round to face the far seat. Clearing two or more lines sends rubble to the rival: it
/// waits in a red meter beside their board, their own clears cancel it, and it rises from the
/// bottom when they place a piece without clearing. Top out and you lose the round. Speed rises
/// every 40 seconds, so rounds end.
///
/// Each player's strip above their board shows score, hold, next and rounds won.
/// </summary>
public class DuoTetrisGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    public const int Rows = 18;
    public const int SpeedUpEvery = 40 * TetrisBoard.StepsPerSecond;
    private const double StepMs = 1000.0 / TetrisBoard.StepsPerSecond;
    private const int BoardTop = 8;            // Leaves a strip at the top for score, hold, next and wins.
    private const int MessageAt = 20;          // Steps after a round ends before WIN / LOSE shows.
    private const int RoundPause = 110;        // Steps from a round ending to the next starting.
    private const int MatchPause = 170;        // Steps from the match ending to the runner's game-over screen.

    private static readonly Color[] PlayerColors = { Color.FromArgb(40, 224, 224), Color.FromArgb(255, 79, 166) };
    private static readonly Color Gold = Color.FromArgb(255, 196, 0);
    private static readonly Color Red = Color.FromArgb(255, 59, 48);
    private static readonly Color Orange = Color.FromArgb(255, 138, 31);
    private static readonly Color Pip = Color.FromArgb(42, 42, 51);

    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly int[] wins = new int[2];
    private readonly Particles flings = new();     // Rubble on its way, in screen coordinates.
    private TetrisField[] fields = null!;
    private readonly MusicLoop music = new();
    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int roundStartStep;
    private int roundOverAt = -1;
    private int roundWinner = -1;                  // -1 for a draw: both topped out on the same step.

    /// <param name="clockMs">Milliseconds clock; tests pass a fake one. Defaults to real time.</param>
    /// <param name="random">Piece order; tests pass a seeded one.</param>
    public DuoTetrisGame(Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        StartRound();
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public TetrisBoard Board(int player) => fields[player].Board;
    public int Wins(int player) => wins[player];
    public int Round { get; private set; }
    public int GarbageSentTotal { get; private set; }
    public bool MatchOver => wins.Max() >= 2;

    private void StartRound()
    {
        Round++;
        // Both boards get the same pieces in the same order, so a round is decided by play.
        var seed = random.Next();
        fields = new[]
        {
            new TetrisField(new TetrisBoard(Rows, new Random(seed), levelsFromLines: false), BoardTop),
            new TetrisField(new TetrisBoard(Rows, new Random(seed), levelsFromLines: false), BoardTop),
        };
        flings.Clear();
        roundStartStep = step;
        roundOverAt = -1;
        roundWinner = -1;
        foreach (var f in fields) f.ShowBanner(wins[0] == 1 && wins[1] == 1 ? "DECIDER" : "ROUND " + Round);
    }

    public void HandleInput(IPlayerConsole console) => PlayerInput(0, console);

    public void Handle2PInput(IPlayerConsole console) => PlayerInput(1, console);

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var f = fields[player];
        f.ReadInput(console);
        // Green blinks when rubble is waiting or the stack is near the top.
        f.LightButtons(console, f.InDanger || f.Board.IncomingGarbage > 0);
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
        if (roundOverAt < 0) music.Play(TetrisMusic.Korobeiniki, TetrisMusic.Pace(fields[0].Board.Level * 2, fields.Any(f => f.InDanger)));
    }

    private void Step()
    {
        step++;
        flings.Update();

        if (roundOverAt >= 0)
        {
            foreach (var f in fields) f.Step();
            var since = step - roundOverAt;
            if (MatchOver)
            {
                if (since >= MatchPause && State == GameOverState.None)
                    State = wins[0] > wins[1] ? GameOverState.Player1Wins : GameOverState.Player2Wins;
            }
            else if (since >= RoundPause)
            {
                StartRound();
            }
            return;
        }

        // Speed rises with time, the same on both boards.
        var level = 1 + (step - roundStartStep) / SpeedUpEvery;
        if (level > fields[0].Board.Level)
        {
            foreach (var f in fields)
            {
                f.Board.SetLevel(level);
                f.ShowBanner("SPEED " + level, 30);
            }
        }

        for (var p = 0; p < 2; p++)
        {
            foreach (var e in fields[p].Step())
                if (e is GarbageSent sent) Send(p, sent.Rows);
        }

        var out0 = fields[0].IsToppedOut;
        var out1 = fields[1].IsToppedOut;
        if (!out0 && !out1) return;
        roundOverAt = step;
        roundWinner = out0 && out1 ? -1 : out0 ? 1 : 0;
        if (roundWinner >= 0)
        {
            wins[roundWinner]++;
            fields[roundWinner].Stop();
        }
        flings.Clear();
    }

    // Rubble flies from the sender's board to the rival's meter, and waits there once it arrives.
    private void Send(int from, int rows)
    {
        GarbageSentTotal += rows;
        var to = 1 - from;
        var sender = fields[from];
        var target = fields[to].Board;
        var (fx, fy) = sender.CellCentre(4.5f, Rows - 6);
        var (sx, sy) = ToScreen(from, (int)fx, (int)fy);
        var (tx, ty) = ToScreen(to, TetrisField.Width - 1, sender.BoardBottom - 2);
        flings.Fling(sx, sy, tx, ty, Red, 10 + rows * 6, () => target.QueueGarbage(rows), altColor: Color.White);
    }

    private static (int X, int Y) ToScreen(int player, int x, int y) => player == 0 ? (x, y) : (63 - x, 63 - y);

    public void Draw(IDisplay display)
    {
        var views = new[] { display, new RotatedDisplay(display) };
        for (var p = 0; p < 2; p++)
        {
            var d = views[p];
            var f = fields[p];
            f.Draw(d);
            DrawStrip(d, p);
            DrawMeter(d, f);
            if (roundOverAt >= 0 && step - roundOverAt >= MessageAt && (!f.IsToppedOut || f.StepsSinceTopOut >= TetrisField.CrumbleAt))
                DrawResult(d, p);
        }
        flings.Draw(display);
    }

    // Score, hold, next and rounds won, above the board.
    private void DrawStrip(IDisplay d, int player)
    {
        var board = fields[player].Board;
        var score = Math.Min(board.Score, 99999).ToString();
        TinyFont.Draw(d, 0, 0, PlayerColors[player], score);
        if (board.HoldPiece >= 0)
        {
            var color = Pieces.ColorOf(board.HoldPiece);
            TetrisField.DrawMini(d, board.HoldPiece, 20, 1, board.CanHold ? ColorFx.Dim(color, 0.8f) : ColorFx.Dim(color, 0.3f), 1);
        }
        if (board.Next.Count > 0) TetrisField.DrawMini(d, board.Next[0], 25, 1, Pieces.ColorOf(board.Next[0]), 1);
        for (var i = 0; i < 2; i++)
        {
            var color = i < wins[player] ? Gold : Pip;
            d.DrawRectangle(30, i * 3, 2, 2, color, color);
        }
    }

    // Waiting rubble: a red bar up the inside edge of the board, three pixels a row.
    private void DrawMeter(IDisplay d, TetrisField f)
    {
        var height = Math.Min(f.Board.IncomingGarbage * TetrisField.Cell, Rows * TetrisField.Cell);
        if (height == 0) return;
        var color = f.Steps % 10 < 6 ? Red : Orange;
        d.DrawRectangle(TetrisField.Width - 1, f.BoardBottom - height, 1, height, color, color);
    }

    private void DrawResult(IDisplay d, int player)
    {
        var f = fields[player];
        if (roundWinner < 0) f.DrawMessage(d, Color.White, "DRAW");
        else if (roundWinner != player) f.DrawMessage(d, Red, "LOSE");
        else if (MatchOver) f.DrawMessage(d, Gold, "CHAMP", "WINS", Color.White);
        else f.DrawMessage(d, Gold, "WIN");
    }
}
