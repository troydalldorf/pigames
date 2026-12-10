// Headless checks for Othello, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/OthelloSim [games]
// Checks the rules directly, then plays whole games through the controllers (player 2's stick
// turned round, as on the box) and against the computer, and fails loudly if anything throws,
// draws off the screen, stalls, or ends wrongly. OTHELLO_SNAP=<folder> saves frames as images.
using System.Drawing;
using Core;
using Core.Display;
using Othello;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 4;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Opening: four legal moves for player 1, each flipping one disc.
{
    var b = new OthelloBoard();
    var moves = b.LegalMoves(1);
    Check(moves.Count == 4 && moves.All(m => b.FlipsFor(m.X, m.Y, 1).Count == 1), $"the opening has 4 legal moves ({moves.Count})");
    Check(b.Count(1) == 2 && b.Count(2) == 2, "two discs each to start");
    var flipped = b.Play(moves[0].X, moves[0].Y, 1);
    Check(flipped.Count == 1 && b.Count(1) == 4 && b.Count(2) == 1, "a move flips the outflanked disc");
    Check(b.Play(0, 0, 2).Count == 0 && b[0, 0] == 0, "an illegal move changes nothing");
}

// Flipping in several directions at once, with distances for the ripple.
{
    var b = new OthelloBoard();
    for (var x = 0; x < 8; x++) for (var y = 0; y < 8; y++) b.Set(x, y, 0);
    b.Set(0, 0, 1); b.Set(1, 0, 2); b.Set(2, 0, 2);   // Row: two to flip.
    b.Set(3, 3, 1); b.Set(2, 2, 2); b.Set(1, 1, 2);   // Diagonal: two to flip.
    b.Set(3, 1, 2); b.Set(3, 2, 1);                    // Down: one to flip.
    var flips = b.FlipsFor(3, 0, 1);
    Check(flips.Count == 3 && flips.Any(f => f is (2, 0, 1)) && flips.Any(f => f is (1, 0, 2)) && flips.Any(f => f is (3, 1, 1)),
        $"lines in every direction flip, nearest first ({string.Join(" ", flips)})");
    var diag = b.FlipsFor(0, 0, 1);
    Check(diag.Count == 0, "an occupied square is never legal");
    var corner = new OthelloBoard();
    Check(OthelloBoard.IsCorner(7, 0) && !OthelloBoard.IsCorner(6, 0), "corners are the four corner squares");
}

// No move for one player: the other keeps playing; no move for either: game over.
{
    var b = new OthelloBoard();
    for (var x = 0; x < 8; x++) for (var y = 0; y < 8; y++) b.Set(x, y, 1);
    b.Set(7, 7, 0);
    b.Set(6, 7, 2);
    Check(!b.HasMove(2) && b.HasMove(1) && !b.IsOver, "a player with no move must pass while the other can play");
    b.Play(7, 7, 1);
    Check(b.IsOver && b.Count(2) == 0, "a full board is over");
}

// The computer beats a greedy player, who always flips as many discs as possible.
{
    var wins = 0;
    for (var g = 0; g < 4; g++)
    {
        var b = new OthelloBoard();
        var computer = new OthelloAi(4, new Random(g));
        var player = g % 2 + 1; // Alternate who starts.
        var computerIs = 2;
        while (!b.IsOver)
        {
            var moves = b.LegalMoves(player);
            if (moves.Count > 0)
            {
                var m = player == computerIs ? computer.Choose(b, player)!.Value
                    : moves.OrderByDescending(mv => b.FlipsFor(mv.X, mv.Y, player).Count).First();
                b.Play(m.X, m.Y, player);
            }
            player = OthelloBoard.Rival(player);
        }
        if (b.Count(computerIs) > b.Count(OthelloBoard.Rival(computerIs))) wins++;
    }
    Check(wins >= 3, $"the computer beats a greedy player ({wins} of 4)");
}

// The computer beats a player who picks at random.
{
    var wins = 0;
    for (var g = 0; g < 6; g++)
    {
        var b = new OthelloBoard();
        var rng = new Random(g);
        var computer = new OthelloAi(4, new Random(g + 50));
        var player = 1;
        while (!b.IsOver)
        {
            var moves = b.LegalMoves(player);
            if (moves.Count > 0)
            {
                var m = player == 2 ? computer.Choose(b, 2)!.Value : moves[rng.Next(moves.Count)];
                b.Play(m.X, m.Y, player);
            }
            player = OthelloBoard.Rival(player);
        }
        if (b.Count(2) > b.Count(1)) wins++;
    }
    Check(wins >= 5, $"the computer beats random play ({wins} of 6)");
}

// Speed: steps follow the clock, not the frame count.
{
    double clock = 0;
    var game = new OthelloGame(OthelloMode.Versus, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Steps;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Steps - at33 * 2) <= 2, $"steps follow the clock ({at33}, then {game.Steps - at33})");
}

// Whole games through the controllers: two autopilots in versus, then one against the computer.
var snapDir = Environment.GetEnvironmentVariable("OTHELLO_SNAP");
for (var run = 0; run < games; run++)
{
    var mode = run % 2 == 0 ? OthelloMode.Versus : OthelloMode.VsComputer;
    var clock = 0.0;
    var game = new OthelloGame(mode, () => clock, new Random(run));
    var pilots = new[] { null!, new Autopilot(game, 1, new Random(run + 10)), new Autopilot(game, 2, new Random(run + 20)) };
    var display = new CheckingDisplay();
    int frames = 0, lastMoves = 0, idle = 0, illegal = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 20)
    {
        // The computer thinks in real time while this clock is fake: wait for it, as the box would.
        while (game.ComputerThinking) Thread.Sleep(1);
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[1]);
        game.Handle2PInput(pilots[2]);
        game.Update();
        game.Draw(display);
        frames++;
        if (game.Board.Count(0) + game.Board.Count(1) + game.Board.Count(2) != 64) illegal++;
        if (game.Moves == lastMoves) idle++; else idle = 0;
        lastMoves = game.Moves;
        if (idle > 30 * 60)
        {
            Console.WriteLine($"     STALL: turn {game.Turn}, canAct1 {game.CanAct(1)}, canAct2 {game.CanAct(2)}, cursor2 {game.Cursor(2)}, finished {game.IsFinished}, legal2 {string.Join(" ", game.Board.LegalMoves(2))}, legal1 {string.Join(" ", game.Board.LegalMoves(1))}");
            break;
        }
        if (snapDir != null && run < 2 && (frames % 450 == 0 || game.IsFinished && frames % 60 == 0))
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{mode}-{frames:00000}.ppm"));
        }
    }
    int c1 = game.Board.Count(1), c2 = game.Board.Count(2);
    Console.WriteLine($"     game {run + 1} ({mode}): {game.State} after {frames * 39 / 1000.0 / 60:0.0} min, " +
                      $"{game.Moves} moves, {game.Passes} passes, {c1}-{c2}");
    var expected = c1 > c2 ? GameOverState.Player1Wins : c2 > c1 ? GameOverState.Player2Wins : GameOverState.Draw;
    Check(game.State == expected && game.Board.IsOver, $"game {run + 1}: ends when neither can move, with the right winner");
    Check(display.OffScreen == 0, $"game {run + 1}: nothing drawn off screen ({display.OffScreen})");
    Check(idle <= 30 * 60, $"game {run + 1}: never stalls for a minute");
    Check(pilots[1].Presses > 0 && (mode == OthelloMode.VsComputer || pilots[2].Presses > 0), $"game {run + 1}: both seats played through their controllers");
}

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class CheckingDisplay : IDisplay
{
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x < 0 || y < 0 || x > 63 || y > 63) OffScreen++; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        SetPixel(x, y, color);
        SetPixel(x + width - 1, y + height - 1, color);
    }
}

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
                SetPixel(x + i, y + j, fillColor ?? color);
    }

    /// <summary>Saves as a PPM, each LED an 8x8 square with a dark gap, like the panel.</summary>
    public void Save(string path)
    {
        using var f = File.Create(path);
        f.Write(System.Text.Encoding.ASCII.GetBytes("P6 512 512 255\n"));
        for (var y = 0; y < 512; y++)
        for (var x = 0; x < 512; x++)
        {
            var gap = x % 8 == 7 || y % 8 == 7;
            var c = gap ? Color.FromArgb(9, 9, 11) : pixels[x / 8, y / 8];
            if (!gap && c.R + c.G + c.B == 0) c = Color.FromArgb(20, 20, 25);
            f.WriteByte(c.R); f.WriteByte(c.G); f.WriteByte(c.B);
        }
    }
}

/// <summary>
/// Plays one seat like a person: picks a move (sometimes Blue to jump, sometimes a random legal
/// move, now and then an illegal press), walks the cursor there with the stick, and presses Green.
/// Holds each input for two frames and lets go for two. Player 2's stick is turned round by the
/// game, so this pushes the opposite way to move on screen.
/// </summary>
class Autopilot : IPlayerConsole
{
    private readonly OthelloGame game;
    private readonly int player;
    private readonly Random random;
    private (int X, int Y)? target;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    public int Presses;

    public Autopilot(OthelloGame game, int player, Random random)
    {
        this.game = game;
        this.player = player;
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
        if (!game.CanAct(player)) { target = null; return; }
        if (target == null || !game.Board.IsLegal(target.Value.X, target.Value.Y, player))
        {
            var moves = game.Board.LegalMoves(player);
            if (random.NextDouble() < 0.15) { buttons = Buttons.Blue; return; }
            if (random.NextDouble() < 0.05) { buttons = Buttons.Green; Presses++; return; } // A wrong press now and then.
            target = moves[random.Next(moves.Count)];
        }
        var (cx, cy) = game.Cursor(player);
        var (tx, ty) = target.Value;
        var flip = player == 2;
        if (cx < tx) stick = flip ? JoystickDirection.Left : JoystickDirection.Right;
        else if (cx > tx) stick = flip ? JoystickDirection.Right : JoystickDirection.Left;
        else if (cy < ty) stick = flip ? JoystickDirection.Up : JoystickDirection.Down;
        else if (cy > ty) stick = flip ? JoystickDirection.Down : JoystickDirection.Up;
        else { buttons = Buttons.Green; Presses++; target = null; }
    }
}
