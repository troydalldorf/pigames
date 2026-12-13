// dotnet run --project tests/LaserLabSim
// LASERLAB_SNAP=/tmp/lab saves native 64x64 RGB PPM frames of the actual game.
using System.Drawing;
using System.Numerics;
using Core;
using Core.Display;
using Core.Sounds;
using LaserLab;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off");
int failures = 0;
void Check(bool good, string message)
{
    Console.WriteLine($"{(good ? "ok  " : "FAIL")} {message}");
    if (!good) failures++;
}

var snaps = Environment.GetEnvironmentVariable("LASERLAB_SNAP");
var frame = new Panel();
if (snaps != null) Directory.CreateDirectory(snaps);
void Snapshot(LaserLabGame game, string name, bool save = true)
{
    frame.Clear();
    game.Draw(frame);
    if (save && snaps != null) File.WriteAllBytes(Path.Combine(snaps, name + ".ppm"),
        System.Text.Encoding.ASCII.GetBytes("P6\n64 64\n255\n").Concat(frame.Pixels).ToArray());
}

foreach (var dir in Enum.GetValues<Direction>())
foreach (bool back in new[] { false, true })
    Check(Optics.Reflect(Optics.Reflect(dir, back), back) == dir && Optics.Reflect(dir, back) != dir,
        $"reflection is reversible: {dir} {(back ? "backslash" : "slash")}");

foreach (var level in LabCampaign.Levels)
{
    var solved = Optics.Trace(level, 0);
    var scrambled = Optics.Trace(level, level.InitialMask);
    var nearest = Optics.NearestSolution(level, level.InitialMask);
    Check(solved.Solved && !scrambled.Solved && nearest is uint m && Optics.Trace(level, m).Solved,
        $"{level.Name}: known solution, unsolved start, working hint");
    if (nearest is uint best)
    {
        var distance = BitOperations.PopCount(best ^ level.InitialMask);
        Check(Enumerable.Range(0, 1 << level.Adjustable.Count).All(i =>
            BitOperations.PopCount((uint)i ^ level.InitialMask) >= distance || !Optics.Trace(level, (uint)i).Solved),
            $"{level.Name}: nearest hint minimizes flips");
    }
}

var wrong = new LabLevel("WRONG COLOR", "", new[] { ">...C..", ".......", ".......", ".......", ".......", "......." }, 0);
Check(!Optics.Trace(wrong, 0).Solved && Optics.Trace(wrong, 0).Powered.Count == 0, "wrong-colored receiver stays dark");
var blocked = new LabLevel("WALL", "", new[] { ">..#R..", ".......", ".......", ".......", ".......", "......." }, 0);
Check(!Optics.Trace(blocked, 0).Solved, "wall blocks beam");
// Splitter sends a ray around a rectangle and back through itself. A visited directed
// cell/band bounds the trace even when the splitter's transmitted path repeats forever.
var loop = new LabLevel("LOOP", "", new[] { ".......", ">/....\\", ".......", ".......", ".s..../", "R......" }, 0);
// More direct loop: an emitter enters a splitter which turns north, follows two mirrors
// then returns from the west through the same splitter. The repeated east state terminates.
var cycle = new LabLevel("CYCLE", "", new[] { ".......", ">s..\\..", ".......", ".......", ".\\../..", "R......" }, 0);
// All configurations must be bounded, including branches that revisit cells.
var bounded = new[] { loop, cycle }.All(l => Enumerable.Range(0, 1 << l.Adjustable.Count)
    .All(m => Optics.Trace(l, (uint)m).Rays.Count <= LabLevel.Width * LabLevel.Height * 8));
Check(bounded, "cyclic and splitting layouts terminate within the state bound");

var c1 = new Pad(); var c2 = new Pad();
void Tick(LaserLabGame game, int steps = 1)
{
    for (var i = 0; i < steps; i++)
    {
        game.HandleInput(c1); game.Handle2PInput(c2); game.Update();
        Snapshot(game, "latest", false);
    }
}
void Tap(LaserLabGame game, Pad pad, Buttons button)
{
    pad.Buttons = button; Tick(game);
    pad.Buttons = Buttons.None; Tick(game);
}
void Move(LaserLabGame game, Cell target, int player = 1)
{
    var pad = player == 1 ? c1 : c2;
    var i = 0;
    while (game.Cursor(player) != target && i++ < 50)
    {
        var c = game.Cursor(player);
        var direction = target.X > c.X ? JoystickDirection.Right : target.X < c.X ? JoystickDirection.Left :
            target.Y > c.Y ? JoystickDirection.Down : JoystickDirection.Up;
        if (player == 2) direction = direction switch
        {
            JoystickDirection.Right => JoystickDirection.Left,
            JoystickDirection.Left => JoystickDirection.Right,
            JoystickDirection.Up => JoystickDirection.Down,
            _ => JoystickDirection.Up
        };
        pad.Stick = direction; Tick(game); pad.Stick = JoystickDirection.None; Tick(game);
    }
    if (game.Cursor(player) != target) throw new Exception("Cursor didn't arrive");
}

var solo = new LaserLabGame();
Snapshot(solo, "00-briefing");
c1.Buttons = Buttons.Green; Tick(solo, 3);
Check(solo.Phase == LabPhase.Briefing, "launch button must be released");
c1.Buttons = Buttons.None; Tick(solo); Tap(solo, c1, Buttons.Green);
Check(solo.Phase == LabPhase.Play && solo.Moves == 0, "briefing green starts without flipping");
Snapshot(solo, "01-first-light");
var before = solo.Mask;
Tap(solo, c1, Buttons.Green);
Check(solo.Trace.Solved && solo.Moves == 1, "green flips selected optic; receiver powers");
Tap(solo, c1, Buttons.Red);
Check(solo.Mask == before && !solo.Trace.Solved, "undo cancels the pending clear");
Tap(solo, c1, Buttons.Blue);
Check(solo.Trace.Solved && solo.Hints == 1, "blue applies a valid hint with cost");
Tick(solo, 15);
Check(solo.Phase == LabPhase.Powered && solo.Score < 1000, "charged board awards reduced score");
Snapshot(solo, "02-first-power");
Tick(solo, 82);
Check(solo.LevelIndex == 1 && solo.Phase == LabPhase.Play, "next chamber starts automatically");
var coop = new LaserLabGame(true);
Tick(coop); Tap(coop, c2, Buttons.Green);
Check(coop.Phase == LabPhase.Play, "P2 can start co-op");
var target = new Cell(4, 2);
Move(coop, target, 2);
Check(coop.Cursor(2) == target && coop.Cursor(1) != target, "P2 inverted stick moves independent cursor");
Move(coop, Cell.At(coop.Level.Adjustable[0]), 2);
Tap(coop, c2, Buttons.Green);
Tick(coop, 100);
Check(coop.LevelIndex == 1, "P2 can clear shared bench");
Snapshot(coop, "03-coop");

foreach (var game in new[] { solo, coop })
{
    int loops = 0;
    while (game.State == GameOverState.None && loops++ < 1000)
    {
        if (game.Phase == LabPhase.Play)
        {
            var solution = Optics.NearestSolution(game.Level, game.Mask);
            if (solution is uint m && m != game.Mask)
            {
                var c = game.Level.Adjustable[BitOperations.TrailingZeroCount(m ^ game.Mask)];
                Move(game, Cell.At(c));
                Tap(game, c1, Buttons.Green);
            }
            else Tick(game, 15);
        }
        else if (game.Phase == LabPhase.Powered)
        {
            Snapshot(game, $"power-{game.LevelIndex + 1:00}-{game.HighScoreKey}");
            Tick(game, 90);
            if (game.Phase == LabPhase.Play) Snapshot(game, $"room-{game.LevelIndex + 1:00}-{game.HighScoreKey}");
        }
        else Tick(game, 110);
    }
    Snapshot(game, $"finish-{game.HighScoreKey}");
    Check(game.State == (game == solo ? GameOverState.ScoreComplete : GameOverState.TeamWins) &&
        game.LevelIndex == LabCampaign.Levels.Count - 1 && game.Score > 0,
        $"{game.HighScoreKey}: entire campaign completes, score {game.Score}");
}
Check(frame.MaxBrightness < 85 && frame.AverageBrightness < 45,
    $"brightness stays in the existing Shunt cabinet budget (average {frame.AverageBrightness:F1}, peak {frame.MaxBrightness:F1}/255)");
return failures == 0 ? 0 : 1;

sealed class Pad : IPlayerConsole
{
    public Buttons Buttons;
    public JoystickDirection Stick;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
sealed class Panel : IDisplay
{
    public int Width => 64;
    public int Height => 64;
    public byte[] Pixels { get; } = new byte[64 * 64 * 3];
    private double maxBrightness, sumBrightness;
    private int frames;
    public double AverageBrightness => sumBrightness / Math.Max(1, frames);
    public double MaxBrightness => Math.Max(maxBrightness, Brightness);
    private double Brightness => Enumerable.Range(0, 4096).Average(i => Math.Max(Pixels[3 * i], Math.Max(Pixels[3 * i + 1], Pixels[3 * i + 2])));
    public void Clear() { var b = Brightness; maxBrightness = Math.Max(maxBrightness, b); sumBrightness += b; frames++; Array.Clear(Pixels); }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color c)
    {
        if (x is < 0 or >= 64 || y is < 0 or >= 64) throw new Exception($"Out of bounds: {x},{y}");
        var i = (y * 64 + x) * 3;
        Pixels[i] = c.R; Pixels[i + 1] = c.G; Pixels[i + 2] = c.B;
    }
    // Game draws all primitives on its own off-screen canvas.
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) => throw new NotSupportedException();
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => throw new NotSupportedException();
}
