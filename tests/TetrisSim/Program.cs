// Headless checks for Tetris, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/TetrisSim [games]
// Checks the rules directly, then plays whole games with a computer player on the controller,
// and fails loudly if anything throws, draws off the screen, overlaps, stalls, or never ends.
using System.Drawing;
using Core;
using Core.Sounds;
using Core.Display;
using Tetris;
using Tetris.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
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
    var game = new TetrisGame(TetrisMode.Marathon, () => clock);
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

// Rubble: what clears send, cancelling, and rubble rising when a piece clears nothing.
{
    Check(TetrisBoard.AttackFor(1, false, false, 0, false) == 0 && TetrisBoard.AttackFor(2, false, false, 0, false) == 1
          && TetrisBoard.AttackFor(4, false, false, 0, false) == 4 && TetrisBoard.AttackFor(2, true, false, 0, false) == 4,
        "attack: single 0, double 1, quad 4, T-spin double 4");
    Check(TetrisBoard.AttackFor(4, false, true, 0, false) == 5 && TetrisBoard.AttackFor(1, false, false, 2, false) == 1
          && TetrisBoard.AttackFor(1, false, false, 6, false) == 3 && TetrisBoard.AttackFor(1, false, false, 0, true) == 6,
        "attack: +1 back-to-back, +1 for a 3-clear combo, +3 for 7, +6 perfect");

    var b = BoardStartingWith(0);
    b.QueueGarbage(3);
    for (var x = 0; x < 10; x++) if (x < 3 || x > 6) b.Cells[19, x] = Pieces.Garbage;
    b.Cells[18, 0] = Pieces.Garbage; // Left behind after the single, so the next piece can't clear.
    Run(b, new BoardInput { HardDrop = true });
    var events = b.TakeEvents();
    Check(b.IncomingGarbage == 3 && !events.OfType<GarbageSent>().Any(), "a single sends nothing and cancels nothing");
    Run(b, new BoardInput(), TetrisBoard.ClearSteps);
    var stackBefore = b.StackTop;
    Run(b, new BoardInput { HardDrop = true });
    events = b.TakeEvents();
    var landed = events.OfType<GarbageLanded>().SingleOrDefault();
    var holes = Enumerable.Range(0, 10).Count(x => b.Cells[19, x] == 0);
    Check(landed is { Rows: 3 } && b.IncomingGarbage == 0 && holes == 1,
        $"placing a piece without clearing raises the 3 waiting rows, each with one gap (stack top {stackBefore} -> {b.StackTop})");

    var c = BoardStartingWith(0);
    c.QueueGarbage(2);
    for (var y = 16; y < 20; y++) for (var x = 1; x < 10; x++) c.Cells[y, x] = Pieces.Garbage;
    c.Cells[15, 9] = Pieces.Garbage; // Something left over, so it isn't a perfect clear.
    Run(c, new BoardInput { RotateClockwise = true });
    for (var i = 0; i < 14; i++) Run(c, new BoardInput { Left = i % 2 == 0 });
    Run(c, new BoardInput { HardDrop = true });
    events = c.TakeEvents();
    var cleared = events.OfType<LinesCleared>().SingleOrDefault();
    var sent = events.OfType<GarbageSent>().SingleOrDefault();
    Check(cleared is { Count: 4 } && c.IncomingGarbage == 0 && sent is { Rows: 2 },
        $"a quad cancels the 2 waiting rows and sends the other 2 ({cleared?.Count} lines, sent {sent?.Rows})");

    var d = BoardStartingWith(0);
    for (var y = 2; y < 20; y++) for (var x = 0; x < 9; x++) d.Cells[y, x] = (x + y) % 3 == 0 ? 0 : Pieces.Garbage;
    d.QueueGarbage(8);
    Run(d, new BoardInput { HardDrop = true });
    Check(d.IsToppedOut, "rubble that pushes the stack off the top tops out");
}

// A quad sets off lightning on the board: one bolt per cleared row and a strike from the top.
{
    var b = BoardStartingWith(0);
    for (var y = 16; y < 20; y++) for (var x = 1; x < 10; x++) b.Cells[y, x] = Pieces.Garbage;
    b.Cells[15, 9] = Pieces.Garbage;
    var field = new TetrisField(b, 3);
    var keys = new Keys();
    void Press(JoystickDirection stick, Buttons buttons = Buttons.None)
    {
        keys.Stick = stick; keys.Buttons = buttons;
        field.ReadInput(keys); field.Step();
        keys.Stick = JoystickDirection.None; keys.Buttons = Buttons.None;
        field.ReadInput(keys); field.Step();
    }
    Press(JoystickDirection.Up);
    for (var i = 0; i < 6; i++) Press(JoystickDirection.Left);
    Press(JoystickDirection.None, Buttons.Green);
    var boltsAfterQuad = field.Bolts.Count;
    var display = new CheckingDisplay();
    var quadSnaps = Environment.GetEnvironmentVariable("TETRIS_SNAP");
    for (var i = 0; i < 30; i++)
    {
        field.Draw(display);
        if (quadSnaps != null && i < 12) { var pd = new PixelDisplay(); field.Draw(pd); pd.Save(Path.Combine(quadSnaps, $"quad-{i:D2}.ppm")); }
        field.Step();
    }
    Check(boltsAfterQuad == 5, $"a quad sets off five bolts, one per row and a strike ({boltsAfterQuad})");
    Check(field.Bolts.Count == 0 && display.OffScreen == 0, "the bolts fade and stay on screen");
}

// Player 2's display is turned round: a rectangle lands at the mirrored spot, the same size.
{
    var display = new RecordingDisplay();
    new RotatedDisplay(display).DrawRectangle(1, 8, 3, 3, Color.Red);
    new RotatedDisplay(display).SetPixel(0, 0, Color.Red);
    Check(display.Rects.Single() == (60, 53, 3, 3) && display.Pixels.Single() == (63, 63),
        $"a rotated 3x3 at (1,8) covers (60..62, 53..55); (0,0) becomes (63,63) ({display.Rects.Single()})");
}

// Flung particles arrive and call back once.
{
    var particles = new Core.Effects.Particles();
    var arrived = 0;
    particles.Fling(5, 40, 58, 5, Color.Red, 12, () => arrived++);
    for (var i = 0; i < 100; i++) particles.Update();
    Check(arrived == 1 && !particles.Flinging, "a fling arrives and calls back exactly once");
}

// Blitz ends after two minutes, with a score.
{
    var clock = 0.0;
    var game = new TetrisGame(TetrisMode.Blitz, () => clock, new Random(7));
    var pilot = new Autopilot(() => game.Board, new Random(8));
    var display = new CheckingDisplay();
    var frames = 0;
    while (game.State == GameOverState.None && frames < 10 * 60 * 30)
    {
        clock += 33;
        game.HandleInput(pilot);
        game.Update();
        game.Draw(display);
        frames++;
    }
    var minutes = frames * 33 / 1000.0 / 60;
    Console.WriteLine($"     blitz: ended after {minutes:0.00} min, {game.Board.Lines} lines, score {game.Board.Score}");
    Check(game.State == GameOverState.EndOfGame && !game.Board.IsToppedOut && minutes is > 2 and < 2.1,
        "Blitz ends when the two minutes are up");
    Check(game.HighScoreKey == "tetris-blitz" && display.OffScreen == 0, "Blitz has its own table and draws on screen");
}

// Whole versus matches: a computer player on each controller.
for (var run = 0; run < Math.Max(2, games / 2); run++)
{
    var clock = 0.0;
    var game = new DuoTetrisGame(() => clock, new Random(run));
    var display = new CheckingDisplay();
    var pilots = new[]
    {
        new Autopilot(() => game.Board(0), new Random(run + 200)),
        new Autopilot(() => game.Board(1), new Random(run + 300)),
    };
    int frames = 0, overlaps = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 30)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        frames++;
        for (var p = 0; p < 2; p++)
        {
            var piece = game.Board(p).Current;
            if (piece != null && !game.Board(p).Fits(piece.Type, piece.Rotation, piece.X, piece.Y)) overlaps++;
        }
    }
    Console.WriteLine($"     match {run + 1}: {game.State} after {frames * 39 / 1000.0 / 60:0.0} min, {game.Round} rounds, " +
                      $"wins {game.Wins(0)}-{game.Wins(1)}, {game.GarbageSentTotal} rubble rows sent");
    Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins && game.Wins(0) + game.Wins(1) is >= 2 and <= 3,
        $"match {run + 1}: someone wins two rounds and the match ends");
    Check(game.GarbageSentTotal > 0, $"match {run + 1}: rubble gets sent");
    Check(display.OffScreen == 0, $"match {run + 1}: nothing drawn off screen ({display.OffScreen})");
    Check(overlaps == 0, $"match {run + 1}: pieces never overlap the stack");
}

// Snapshots: set TETRIS_SNAP to a folder to save versus frames as images (every 30 s of play, and through each round's end).
var snapDir = Environment.GetEnvironmentVariable("TETRIS_SNAP");
if (snapDir != null)
{
    var clock = 0.0;
    var game = new DuoTetrisGame(() => clock, new Random(3));
    var pilots = new[] { new Autopilot(() => game.Board(0), new Random(4)), new Autopilot(() => game.Board(1), new Random(5)) };
    for (var frame = 1; game.State == GameOverState.None && frame < 30 * 60 * 10; frame++)
    {
        clock += 33;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        var roundJustEnded = game.Board(0).IsToppedOut || game.Board(1).IsToppedOut;
        if (frame % 900 != 0 && !(roundJustEnded && frame % 20 == 0)) continue;
        var pixels = new PixelDisplay();
        game.Draw(pixels);
        pixels.Save(Path.Combine(snapDir, $"versus-{frame:00000}.ppm"));
    }
}

// Whole games.
var levels = new List<int>();
for (var run = 0; run < games; run++)
{
    var clock = 0.0;
    var game = new TetrisGame(TetrisMode.Marathon, () => clock, new Random(run));
    var display = new CheckingDisplay();
    var pilot = new Autopilot(() => game.Board, new Random(run + 100));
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
if (levels.Count > 0) Check(levels.Max() >= 11, $"games get past level 10 without crashing (best level {levels.Max()})");

// Sounds fired during the runs above.
Check(Audio.PlayCount("place") > 0, "the \"place\" sound played");
Check(Audio.PlayCount("tetris rotate") > 0, "the \"tetris rotate\" sound played");

Check(Core.Sounds.Audio.PlayCount("tetris korobeiniki") > 0, "music: tetris korobeiniki plays");
Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            if (fillColor != null || i == 0 || j == 0 || i == width - 1 || j == height - 1)
                SetPixel(x + i, y + j, fillColor != null && i > 0 && j > 0 && i < width - 1 && j < height - 1 ? fillColor.Value : color);
    }

    /// <summary>Saves as a PPM, each LED an 8x8 square with a dark gap, like the panel.</summary>
    public void Save(string path)
    {
        using var f = File.Create(path);
        var header = System.Text.Encoding.ASCII.GetBytes("P6 512 512 255\n");
        f.Write(header);
        for (var y = 0; y < 512; y++)
        for (var x = 0; x < 512; x++)
        {
            var c = x % 8 == 7 || y % 8 == 7 ? Color.FromArgb(9, 9, 11) : pixels[x / 8, y / 8];
            if (c.R + c.G + c.B == 0 && x % 8 != 7 && y % 8 != 7) c = Color.FromArgb(20, 20, 25);
            f.WriteByte(c.R); f.WriteByte(c.G); f.WriteByte(c.B);
        }
    }
}

class RecordingDisplay : IDisplay
{
    public readonly List<(int, int, int, int)> Rects = new();
    public readonly List<(int, int)> Pixels = new();
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) => Pixels.Add((x, y));
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => Rects.Add((x, y, width, height));
}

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
    private readonly Func<TetrisBoard> boardOf;
    private readonly Random random;
    private ActivePiece? planned;
    private (int Rotation, int X) target;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    public int Holds;

    private TetrisBoard board => boardOf();

    /// <param name="board">The board to play; versus makes new boards each round.</param>
    public Autopilot(Func<TetrisBoard> board, Random random)
    {
        boardOf = board;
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

class Keys : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
