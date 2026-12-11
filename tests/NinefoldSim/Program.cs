// Headless checks for Ninefold, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/NinefoldSim
// Checks the puzzle maker over hundreds of boards, then plays every mode through the controller
// with a bot that walks the cursor, holds Green and points the stick at the keypad digit like a
// person: Rush across several boards (with mistakes, hints and notes), Rush left alone until the
// clock runs out, Drop until stones fill the board, and Claim between a fast and a slow player
// (player 2 steering from across the box). Measures panel light. NINEFOLD_SNAP=<folder> saves frames.
using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using Ninefold;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var snapDir = Environment.GetEnvironmentVariable("NINEFOLD_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
Environment.SetEnvironmentVariable("PIGAMES_DATA", Path.Combine(Path.GetTempPath(), "ninefold-sim-" + Environment.ProcessId));

// ---------- The puzzle maker ----------
{
    var random = new Random(7);
    foreach (var target in new[] { NinefoldGame.FirstGivens, 33, NinefoldGame.FewestGivens, NinefoldGame.ClaimGivens })
    {
        var bad = 0;
        var counts = new List<int>();
        var watch = Stopwatch.StartNew();
        const int boards = 200;
        for (var k = 0; k < boards; k++)
        {
            var (puzzle, sol) = Sudoku.Make(target, random);
            counts.Add(puzzle.Count(v => v != 0));
            if (sol.Any(v => v is < 1 or > 9)) bad++;
            for (var u = 0; u < 27; u++)
                if (Sudoku.Units[u].Select(c => sol[c]).Distinct().Count() != 9) bad++;
            for (var c = 0; c < 81; c++)
                if (puzzle[c] != 0 && puzzle[c] != sol[c]) bad++;
            if (Sudoku.CountSolutions((int[])puzzle.Clone(), 2) != 1) bad++;
            if (!Sudoku.SolvableBySingles(puzzle)) bad++;
        }
        Check(bad == 0, $"{boards} boards made for {target} givens: valid solutions, one solution each, solvable by singles alone (givens {counts.Min()}-{counts.Max()}, {watch.Elapsed.TotalMilliseconds / boards:0.0} ms a board)");
    }
    var g = new int[81];
    g[0] = 5;
    Check(!Sudoku.Allowed(g, 8, 5) && !Sudoku.Allowed(g, 72, 5) && !Sudoku.Allowed(g, 20, 5) && Sudoku.Allowed(g, 30, 5), "a digit is barred from its row, column and box and nowhere else");
}

// ---------- Playing ----------

var display = new PixelDisplay();
var lightLog = new Dictionary<string, (double Sum, int Frames, double Peak)>();

(NinefoldGame Game, int Frames) Play(string tag, NinefoldMode mode, Func<NinefoldGame, Bot> bot1, Func<NinefoldGame, Bot>? bot2 = null,
    int maxSeconds = 1200, Action<NinefoldGame, Bot, int>? onFrame = null, int seed = 1)
{
    var ms = 0.0;
    var game = new NinefoldGame(mode, () => ms, new Random(seed));
    var b1 = bot1(game);
    var b2 = bot2?.Invoke(game);
    var frames = 0;
    while (game.State == GameOverState.None && frames < maxSeconds * 30)
    {
        ms += 1000.0 / 30;
        frames++;
        game.HandleInput(b1);
        if (b2 != null) game.Handle2PInput(b2);
        game.Update();
        display.Reset();
        game.Draw(display);
        var (sum, n, peak) = lightLog.GetValueOrDefault(tag);
        lightLog[tag] = (sum + game.Brightness, n + 1, Math.Max(peak, game.Brightness));
        onFrame?.Invoke(game, b1, frames);
        if (snapDir != null && (frames % 90 == 0 || game.Phase != NinefoldPhase.Play && frames % 6 == 0))
            display.Save(Path.Combine(snapDir, $"{tag}-{frames:000000}.ppm"));
    }
    return (game, frames);
}

// Rush: a quick player who slips now and then, takes a hint now and then, and stops after four boards.
{
    var sawFever = false;
    var sawKeypad = false;
    var (game, frames) = Play("rush", NinefoldMode.Rush, g => new Bot(g, 1) { MistakeEvery = 9, HintEvery = 23, StopAfterBoards = 4 },
        onFrame: (g, b, f) =>
        {
            sawFever |= g.Fever > 0;
            sawKeypad |= g.KeypadOpen(1);
        });
    Check(game.State == GameOverState.EndOfGame && game.Phase == NinefoldPhase.Over, $"Rush ends when the clock runs out ({frames / 30} s)");
    Check(game.Board == 5, $"the bot solved four boards and reached the fifth (board {game.Board})");
    Check(sawKeypad, "holding Green opens the keypad");
    Check(sawFever && game.Fevers > 0, $"quick digits build the combo to FEVER ({game.Fevers} fevers)");
    Check(game.Mistakes > 0 && game.HintsUsed > 0, $"mistakes and hints were taken ({game.Mistakes} mistakes, {game.HintsUsed} hints)");
    Check(game.FinalScore == game.Score && game.Score > 2000, $"the score is reported for the high-score table ({game.Score})");
    Check(game.HighScoreKey == "ninefold-rush", "Rush keeps its own high-score table");
}

// Rush, left alone: the clock runs down from two minutes.
{
    var (game, frames) = Play("rush-idle", NinefoldMode.Rush, g => new Bot(g, 1) { Idle = true });
    var seconds = frames / 30.0;
    Check(game.State == GameOverState.EndOfGame && game.Score == 0 && seconds is > 120 and < 126, $"an untouched Rush ends after its two minutes ({seconds:0.0} s, then the card)");
}

// Notes: Red turns them on, and the keypad then pencils a digit in instead of placing it.
{
    var ms = 0.0;
    var game = new NinefoldGame(NinefoldMode.Rush, () => ms, new Random(3));
    var script = new ScriptConsole();
    void Frame(JoystickDirection s, Buttons b)
    {
        script.Stick = s;
        script.Buttons = b;
        ms += 1000.0 / 30;
        game.HandleInput(script);
        game.Update();
    }
    var empty = Enumerable.Range(0, 81).First(c => game.Grid[c] == 0);
    while (game.Cursor(1) != (empty % 9, empty / 9))
    {
        var (x, y) = game.Cursor(1);
        var dir = x < empty % 9 ? JoystickDirection.Right : x > empty % 9 ? JoystickDirection.Left : y < empty / 9 ? JoystickDirection.Down : JoystickDirection.Up;
        Frame(dir, Buttons.None);
        Frame(JoystickDirection.None, Buttons.None);
    }
    Frame(JoystickDirection.None, Buttons.Red);
    Frame(JoystickDirection.None, Buttons.None);
    var notesOn = game.NotesOn;
    Frame(JoystickDirection.None, Buttons.Green);
    Frame(JoystickDirection.UpAndLeft, Buttons.Green);
    var sel = game.KeypadDigit(1);
    Frame(JoystickDirection.UpAndLeft, Buttons.None);
    Frame(JoystickDirection.None, Buttons.None);
    Check(notesOn && sel == 1 && game.Grid[empty] == 0 && game.NotesAt(empty) == 1 << 1, "Red turns notes on; up-left on the keypad is 1, and it's pencilled in, not placed");
    var probe = new LightProbe();
    for (var i = 0; i < 20; i++)
    {
        ms += 1000.0 / 30;
        game.HandleInput(probe);
        game.Update();
    }
    Check(probe.Red && probe.Green && probe.Blue && !probe.Yellow, "Rush lights Red, Green and Blue, and leaves Yellow (pause) to the arcade");
}

// Drop: a player who looks for clears, then walks away so the stones fill the board.
{
    var levels = 1;
    var (game, frames) = Play("drop", NinefoldMode.Drop, g => new Bot(g, 1) { Every = 3 },
        onFrame: (g, b, f) =>
        {
            levels = Math.Max(levels, g.Level);
            if (f == 30 * 240) b.Idle = true;
        });
    Check(game.State == GameOverState.EndOfGame, $"Drop ends when the board is full ({frames / 30} s)");
    Check(game.Clears >= 10 && levels >= 3, $"the bot cleared rows, columns and boxes ({game.Clears} clears, level {levels}, score {game.Score})");
    Check(game.StonesDropped > 0 && Enumerable.Range(0, 81).All(c => game.Grid[c] != 0 || game.IsStone(c)), $"stones fall when the fuse runs out, until no cell is empty ({game.StonesDropped} stones)");
    Check(game.HighScoreKey == "ninefold-drop" && game.FinalScore == game.Score, "Drop keeps its own high-score table");
}

// Claim: a quick player 1 against a slower player 2 who sits across the box and slips more.
{
    var sawLock = false;
    var (game, frames) = Play("claim", NinefoldMode.Claim,
        g => new Bot(g, 1) { Every = 2, MistakeEvery = 12 },
        g => new Bot(g, 2) { Every = 4, MistakeEvery = 5 },
        onFrame: (g, b, f) => sawLock |= g.Locked(2) > 0);
    var claimed1 = Enumerable.Range(0, 81).Count(c => game.Owner(c) == 1);
    var claimed2 = Enumerable.Range(0, 81).Count(c => game.Owner(c) == 2);
    var empty = Enumerable.Range(0, 81).Count(c => !game.IsGiven(c));
    Check(game.Phase == NinefoldPhase.Over && game.Grid.All(v => v != 0), $"Claim ends when the board is solved ({frames / 30} s)");
    Check(claimed2 > 0 && claimed1 + claimed2 == empty, $"both players claimed cells, player 2 steering from across the box ({claimed1} to {claimed2})");
    Check(sawLock, "a wrong digit locks the player out");
    Check(game.ClaimScore(1) >= claimed1 && game.ClaimScore(2) >= claimed2 && (game.ClaimScore(1) - claimed1) % 3 == 0, $"scores are cells plus 3 a unit ({game.ClaimScore(1)} to {game.ClaimScore(2)})");
    var expect = game.ClaimScore(1) > game.ClaimScore(2) ? GameOverState.Player1Wins : game.ClaimScore(2) > game.ClaimScore(1) ? GameOverState.Player2Wins : GameOverState.Draw;
    Check(game.State == expect && game.FinalScore == 0, $"the higher score wins ({game.State})");
}

foreach (var (tag, (sum, n, peak)) in lightLog)
    Check(peak < 255 * 0.7, $"light in {tag}: average {sum / n:0} of 255, peak {peak:0} (panel cap 178)");

// ---------- Sound ----------
Check(Audio.PlayCount("place") > 0 && Audio.PlayCount("error") > 0 && Audio.PlayCount("clear") > 0 && Audio.PlayCount("level up") > 0,
    $"digits placed, mistakes buzzed, units cleared and boards solved all sound ({Audio.PlayCount("place")} places, {Audio.PlayCount("error")} errors, {Audio.PlayCount("clear")} clears)");

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Reset() => Array.Clear(pixels);
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color;
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }

    public void Save(string path)
    {
        using var f = File.Create(path);
        var header = System.Text.Encoding.ASCII.GetBytes("P6\n64 64\n255\n");
        f.Write(header);
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var c = pixels[x, y];
            f.WriteByte(c.R);
            f.WriteByte(c.G);
            f.WriteByte(c.B);
        }
    }
}

class LightProbe : IPlayerConsole
{
    public bool Red, Green, Blue, Yellow;
    public JoystickDirection ReadJoystick() => JoystickDirection.None;
    public Buttons ReadButtons() => Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => (Red, Green, Blue, Yellow) = (red, green, blue, yellow);
}

class ScriptConsole : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

/// <summary>
/// Plays one seat through the stick and buttons. Each frame it takes the next planned frame of
/// input; when the plan runs out it looks at the board and plans one more move: a step of the
/// cursor towards its target, or (on the target) Green held, the stick pointed at the digit on the
/// keypad, and Green let go. In Drop it taps Green instead. Player 2 sits across the box, so its
/// cursor steps are turned round, but it points at keypad digits from its own side.
/// </summary>
class Bot : IPlayerConsole
{
    private readonly NinefoldGame game;
    private readonly int player;
    private readonly Queue<(JoystickDirection, Buttons)> plan = new();
    private (JoystickDirection Stick, Buttons Buttons) now;
    private int placements;
    public int Every = 1;
    public int MistakeEvery;
    public int HintEvery;
    public int StopAfterBoards = int.MaxValue;
    public bool Idle;

    public Bot(NinefoldGame game, int player)
    {
        this.game = game;
        this.player = player;
    }

    public JoystickDirection ReadJoystick()
    {
        if (plan.Count == 0) Plan();
        now = plan.Count > 0 ? plan.Dequeue() : (JoystickDirection.None, Buttons.None);
        return now.Stick;
    }

    public Buttons ReadButtons() => now.Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private void Rest(int n)
    {
        for (var i = 0; i < n; i++) plan.Enqueue((JoystickDirection.None, Buttons.None));
    }

    private static JoystickDirection KeyFor(int digit)
    {
        int kx = (digit - 1) % 3 - 1, ky = (digit - 1) / 3 - 1;
        var d = JoystickDirection.None;
        if (kx < 0) d |= JoystickDirection.Left;
        if (kx > 0) d |= JoystickDirection.Right;
        if (ky < 0) d |= JoystickDirection.Up;
        if (ky > 0) d |= JoystickDirection.Down;
        return d;
    }

    private void Plan()
    {
        if (Idle || !game.CanAct(player) || game.Board > StopAfterBoards || game.KeypadOpen(player) || game.Clearing)
        {
            Rest(1);
            return;
        }
        var grid = game.Grid.ToArray();
        int target, digit;
        if (game.Mode == NinefoldMode.Drop)
        {
            target = DropTarget(grid, game.Hold);
            digit = game.Hold;
            if (target < 0)
            {
                Rest(2);
                return;
            }
        }
        else
        {
            if (game.Mode == NinefoldMode.Claim && game.Locked(player) > 0)
            {
                Rest(2);
                return;
            }
            if (HintEvery > 0 && placements > 0 && placements % HintEvery == 0)
            {
                placements++;
                plan.Enqueue((JoystickDirection.None, Buttons.Blue));
                Rest(Every);
                return;
            }
            // The other player's target is likely the first single; a slow player 2 looks further along.
            var single = Sudoku.Single(grid);
            if (single == null)
            {
                Rest(2);
                return;
            }
            (target, digit) = (single.Value.Cell, single.Value.Digit);
            if (player == 2)
            {
                var other = game.Cursor(1);
                if (other == (target % 9, target / 9))
                {
                    var g2 = (int[])grid.Clone();
                    g2[target] = digit;
                    if (Sudoku.Single(g2) is { } s2) (target, digit) = (s2.Cell, s2.Digit);
                }
            }
        }
        var (x, y) = game.Cursor(player);
        int tx = target % 9, ty = target / 9;
        if ((x, y) != (tx, ty))
        {
            var dir = x < tx ? JoystickDirection.Right : x > tx ? JoystickDirection.Left : y < ty ? JoystickDirection.Down : JoystickDirection.Up;
            if (game.Inverted(player)) dir = Flip(dir);
            plan.Enqueue((dir, Buttons.None));
            Rest(Every);
            return;
        }
        if (game.Mode == NinefoldMode.Drop)
        {
            plan.Enqueue((JoystickDirection.None, Buttons.Green));
            Rest(Every);
            return;
        }
        placements++;
        if (MistakeEvery > 0 && placements % MistakeEvery == 0) digit = digit % 9 + 1;
        var key = KeyFor(digit);
        plan.Enqueue((JoystickDirection.None, Buttons.Green));
        plan.Enqueue((key, Buttons.Green));
        plan.Enqueue((key, Buttons.None));
        Rest(Every);
    }

    private static JoystickDirection Flip(JoystickDirection d) => d switch
    {
        JoystickDirection.Left => JoystickDirection.Right,
        JoystickDirection.Right => JoystickDirection.Left,
        JoystickDirection.Up => JoystickDirection.Down,
        _ => JoystickDirection.Up,
    };

    /// <summary>Drop: the legal cell that finishes the most units, else the one in the fullest units.</summary>
    private int DropTarget(int[] grid, int hold)
    {
        var best = -1;
        var bestScore = -1;
        for (var c = 0; c < 81; c++)
        {
            if (!game.Legal(c, hold)) continue;
            var score = 0;
            foreach (var u in Sudoku.CellUnits[c])
            {
                var filled = Sudoku.Units[u].Count(i => grid[i] != 0);
                var stones = Sudoku.Units[u].Any(i => game.IsStone(i));
                score += stones ? 0 : filled == 8 ? 1000 : filled * filled;
            }
            if (score > bestScore) (best, bestScore) = (c, score);
        }
        return best;
    }
}
