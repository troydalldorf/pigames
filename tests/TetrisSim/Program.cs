// Headless checks for Tetris, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/TetrisSim [games]
// Checks the rules directly, then plays whole games with a computer player on the controller,
// and fails loudly if anything throws, draws off the screen, overlaps, stalls, or never ends.
using System.Drawing;
using Core;
using Core.Display;
using Tetris;
using Tetris.Bits;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 5;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

TetrisBoard BoardStartingWith(int type)
{
    for (var seed = 0; ; seed++)
    {
        var b = new TetrisBoard(20, new Random(seed));
        if (b.Current!.Type == type) return b;
    }
}

void Run(TetrisBoard b, BoardInput input, int steps = 1)
{
    for (var i = 0; i < steps; i++) b.Step(input);
}

// A single line: an I piece hard-dropped into a 4-wide gap in the bottom row.
{
    var b = BoardStartingWith(0);
    for (var x = 0; x < 10; x++) if (x < 3 || x > 6) b.Cells[19, x] = Pieces.Garbage;
    var startY = b.Current!.Y;
    Run(b, new BoardInput { HardDrop = true });
    var cleared = b.TakeEvents().OfType<LinesCleared>().SingleOrDefault();
    Check(cleared is { Count: 1, Perfect: true }, "hard-dropping an I into a gap clears one line, leaving the board empty");
    var dropRows = 18 - startY;
    Check(b.Score == 100 + 1000 + 2 * dropRows, $"single + perfect clear score 1100 plus 2 per row dropped ({b.Score})");
    Run(b, new BoardInput(), TetrisBoard.ClearSteps);
    var empty = true;
    for (var y = 0; y < 20; y++) for (var x = 0; x < 10; x++) if (b.Cells[y, x] != 0) empty = false;
    Check(empty && b.Current != null, "the cleared row is removed and the next piece arrives");
}

// Wall kick: a vertical I against the right wall can still turn flat.
{
    var b = BoardStartingWith(0);
    Run(b, new BoardInput { RotateClockwise = true });
    for (var i = 0; i < 20; i++) Run(b, new BoardInput { Right = true });
    var x = b.Current!.X;
    Run(b, new BoardInput { RotateClockwise = true });
    Check(b.Current!.Rotation == 2 && b.Current.X < x, $"I rotates off the right wall (x {x} -> {b.Current.X})");
}

// Holding a piece, and only once per piece.
{
    var b = BoardStartingWith(3);
    var next = b.Next[0];
    Run(b, new BoardInput { Hold = true });
    Check(b.HoldPiece == 3 && b.Current!.Type == next && !b.CanHold, "Hold stores the piece and brings out the next");
    Run(b, new BoardInput { Hold = true });
    Check(b.HoldPiece == 3 && b.Current!.Type == next, "Hold works once per piece");
    Run(b, new BoardInput { HardDrop = true });
    Check(b.CanHold, "Hold is available again for the next piece");
}

// Lock delay: a landed piece can still slide for a moment.
{
    var b = BoardStartingWith(3);
    var landed = b.Current!;
    while (b.Fits(landed.Type, landed.Rotation, landed.X, landed.Y + 1)) b.Step(new BoardInput { Down = true });
    Run(b, new BoardInput(), 10);
    Check(b.Current == landed, "a landed piece waits before locking");
    Run(b, new BoardInput(), 10);
    Check(b.Current != landed, "then it locks");
}

// Speed: game steps follow the clock, not the frame count.
{
    double clock = 0;
    var game = new TetrisGame(() => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Steps;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Steps - at33 * 2) <= 2, $"steps follow the clock: {at33} steps per second at 33 ms frames, {game.Steps - at33} at 66 ms frames");
}

// Effects: a full row dissolves from the centre out and is gone before the board removes it.
{
    var dissolve = new Core.Effects.GridDissolve();
    var order = new List<int>();
    dissolve.Start(Enumerable.Range(0, 10).Select(x => (x, 5)), Core.Effects.GridDissolve.CentreOut(10), (x, _) => order.Add(x), delay: 3);
    var steps = 0;
    while (dissolve.Active && steps < 50) { dissolve.Update(); steps++; }
    Check(order.Count == 10 && order.Take(2).All(x => x is 4 or 5) && order.Skip(8).All(x => x is 0 or 9),
        $"a row dissolves from the middle outward ({string.Join(",", order)})");
    Check(steps < TetrisBoard.ClearSteps, $"the dissolve finishes inside the clear pause ({steps} of {TetrisBoard.ClearSteps} steps)");
    Check(dissolve.IsGone(0, 5) && !dissolve.IsGone(0, 6), "dissolved cells are gone; others aren't");
}

// Effects: a hard-drop streak covers the gap the shape fell through and fades away.
{
    var image = new Core.Effects.Afterimage();
    var display = new CheckingDisplay();
    image.AddPath(4, 2, 4, 20, 1, 3, Color.Red, life: 5);
    image.Draw(display);
    var drawn = display.Drawn;
    for (var i = 0; i < 5; i++) image.Update();
    Check(drawn == 1 && !image.Active, "a streak is one rectangle, gone after its life");
}

// Whole games.
var levels = new List<int>();
for (var run = 0; run < games; run++)
{
    var clock = 0.0;
    var game = new TetrisGame(() => clock, new Random(run));
    var display = new CheckingDisplay();
    var pilot = new Autopilot(game.Board, new Random(run + 100));
    int frames = 0, overlaps = 0, stalled = 0, lastScore = -1, maxLevel = 1;
    while (game.State == GameOverState.None && frames < 60 * 60 * 30)
    {
        clock += 33 + frames % 4 * 4; // Uneven frame times, like the real box.
        game.HandleInput(pilot);
        game.Update();
        game.Draw(display);
        frames++;
        var p = game.Board.Current;
        if (p != null && !game.Board.Fits(p.Type, p.Rotation, p.X, p.Y)) overlaps++;
        maxLevel = Math.Max(maxLevel, game.Board.Level);
        if (game.Board.Score == lastScore) stalled++; else stalled = 0;
        lastScore = game.Board.Score;
        if (stalled > 30 * 60) break;
    }
    levels.Add(maxLevel);
    Console.WriteLine($"     game {run + 1}: {game.State} after {frames * 39 / 1000.0 / 60:0.0} min, " +
                      $"level {maxLevel}, {game.Board.Lines} lines, score {game.Board.Score}, holds {pilot.Holds}");
    Check(display.OffScreen == 0, $"game {run + 1}: nothing drawn off screen ({display.OffScreen})");
    Check(overlaps == 0, $"game {run + 1}: the piece never overlaps the stack");
    Check(stalled <= 30 * 60, $"game {run + 1}: the score never stops for a minute");
    Check(game.State == GameOverState.EndOfGame, $"game {run + 1}: the game ends");
}
Check(levels.Max() >= 11, $"games get past level 10 without crashing (best level {levels.Max()})");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class CheckingDisplay : IDisplay
{
    public int OffScreen;
    public int Drawn;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x < 0 || y < 0 || x > 63 || y > 63) OffScreen++; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        Drawn++;
        SetPixel(x, y, color);
        SetPixel(x + width - 1, y + height - 1, color);
    }
}

/// <summary>
/// Plays like a person on the box: picks a spot for each piece, then taps the stick and buttons,
/// holding each for two frames and letting go for two. Sometimes holds, sometimes picks a worse spot.
/// </summary>
class Autopilot : IPlayerConsole
{
    private readonly TetrisBoard board;
    private readonly Random random;
    private ActivePiece? planned;
    private (int Rotation, int X) target;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    public int Holds;

    public Autopilot(TetrisBoard board, Random random)
    {
        this.board = board;
        this.random = random;
    }

    public JoystickDirection ReadJoystick()
    {
        frame++;
        if (frame % 4 == 0) Decide();
        else if (frame % 4 == 2) { stick = JoystickDirection.None; buttons = Buttons.None; }
        return stick;
    }

    public Buttons ReadButtons() => buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private void Decide()
    {
        stick = JoystickDirection.None;
        buttons = Buttons.None;
        var p = board.Current;
        if (p == null) return;
        if (p != planned)
        {
            planned = p;
            if (board.CanHold && random.NextDouble() < 0.05) { buttons = Buttons.Red; Holds++; planned = null; return; }
            target = Plan(p);
        }
        var turn = (target.Rotation - p.Rotation + 4) % 4;
        if (turn == 3) buttons = Buttons.Blue;
        else if (turn != 0) stick = JoystickDirection.Up;
        else if (target.X < p.X) stick = JoystickDirection.Left;
        else if (target.X > p.X) stick = JoystickDirection.Right;
        else if (random.NextDouble() < 0.2) stick = JoystickDirection.Down; // Soft drop now and then.
        else buttons = Buttons.Green;
    }

    private (int, int) Plan(ActivePiece p)
    {
        var options = new List<(double Score, int Rotation, int X)>();
        for (var r = 0; r < 4; r++)
        for (var x = -2; x < 10; x++)
        {
            if (!board.Fits(p.Type, r, x, p.Y)) continue;
            var y = p.Y;
            while (board.Fits(p.Type, r, x, y + 1)) y++;
            var g = (int[,])board.Cells.Clone();
            var ok = true;
            foreach (var (cx, cy) in Pieces.Cells[p.Type][r])
            {
                if (y + cy < 0) ok = false;
                else g[y + cy, x + cx] = 1;
            }
            if (ok) options.Add((Evaluate(g), r, x));
        }
        if (options.Count == 0) return (p.Rotation, p.X);
        var sorted = options.OrderByDescending(o => o.Score).ToList();
        var pick = random.NextDouble() < 0.1 && sorted.Count > 1 ? sorted[1] : sorted[0];
        return (pick.Rotation, pick.X);
    }

    private double Evaluate(int[,] g)
    {
        int rows = g.GetLength(0), lines = 0, height = 0, holes = 0, bumps = 0, previous = -1;
        for (var y = 0; y < rows; y++)
        {
            var full = true;
            for (var x = 0; x < 10; x++) if (g[y, x] == 0) full = false;
            if (full) lines++;
        }
        for (var x = 0; x < 10; x++)
        {
            var h = 0;
            var seen = false;
            for (var y = 0; y < rows; y++)
            {
                if (g[y, x] != 0) { if (!seen) { h = rows - y; seen = true; } }
                else if (seen) holes++;
            }
            height += h;
            if (previous >= 0) bumps += Math.Abs(h - previous);
            previous = h;
        }
        return -0.51 * height + 0.76 * lines - 0.58 * holes - 0.18 * bumps;
    }
}
