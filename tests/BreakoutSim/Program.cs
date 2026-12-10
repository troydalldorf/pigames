// Headless checks for Breakout and the high-score table, runnable on the Mac:
//   dotnet run --project tests/BreakoutSim
// Plays each mode with a computer player on both controllers, and fails loudly if anything
// throws, draws off the screen, stalls, or never ends.
using System.Drawing;
using Breakout;
using Core;
using Core.Display;
using Core.Scores;

var failures = 0;
var runs = args.Length > 0 ? int.Parse(args[0]) : 3;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

foreach (var mode in Enum.GetValues<BreakoutMode>())
{
    for (var run = 0; run < runs; run++)
    {
        var clock = 0.0;
        var game = new BreakoutGame(mode, () => clock);
        var display = new CheckingDisplay();
        var p1 = new Autopilot(game, 0, flipped: false);
        var p2 = new Autopilot(game, 1, flipped: true);
        int maxLevel = 0, frames = 0, stalledFrames = 0, lastBricks = -1, lastScore = -1;
        var maxBalls = 0;
        while (game.State == GameOverState.None && frames < 60 * 60 * 30) // 60 minutes of play
        {
            // Uneven frame times, like the real box: 33 to 45 ms.
            clock += 33 + (frames % 4) * 4;
            game.HandleInput(p1);
            game.Handle2PInput(p2);
            game.Update();
            display.Clear();
            game.Draw(display);
            frames++;
            maxLevel = Math.Max(maxLevel, game.Level + 1);
            maxBalls = Math.Max(maxBalls, game.Balls.Count);
            var bricks = game.Bricks.Count(b => b.Breakable);
            var score = game.Players.Sum(p => p.Score);
            if (bricks == lastBricks && score == lastScore) stalledFrames++; else stalledFrames = 0;
            lastBricks = bricks; lastScore = score;
            if (stalledFrames > 30 * 120)
            {
                // Two minutes with nothing happening: show where everything is.
                Console.WriteLine("     STALL balls: " + string.Join(" ", game.Balls.Select(b => $"({b.X:0.0},{b.Y:0.0} d={b.Dx:0.00},{b.Dy:0.00} stuck={b.StuckTo})")));
                Console.WriteLine("     STALL bricks: " + string.Join(" ", game.Bricks.Where(b => b.Breakable).Select(b => $"{b.Type}@{b.X},{b.Y}")));
                Console.WriteLine("     STALL paddles: " + string.Join(" ", game.Players.Select(p => $"P{p.Id + 1} x={p.X:0} y={p.Y} lives={p.Lives} active={p.Active}")));
                break;
            }
        }
        var minutes = frames * 39 / 1000.0 / 60;
        Console.WriteLine($"     {mode} run {run + 1}: {game.State} after {minutes:0.0} min, level {maxLevel}, " +
                          $"scores {string.Join("/", game.Players.Select(p => p.Score))}, max balls {maxBalls}");
        Check(display.OffScreen == 0, $"{mode}: nothing drawn off screen ({display.OffScreen})");
        Check(stalledFrames <= 30 * 120, $"{mode}: never stalls for two minutes");
        Check(game.State != GameOverState.None, $"{mode}: game ends");
        Check(maxBalls <= 8, $"{mode}: at most 8 balls");
    }
}

// Speed: game steps follow the clock, not the frame count.
{
    double clock = 0;
    var game = new BreakoutGame(BreakoutMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Steps;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Steps - at33 * 2) <= 2, $"steps follow the clock: {at33} steps per second at 33 ms frames, {game.Steps - at33} at 66 ms frames");
}

// Zap: three charges of chain lightning that hop through nearby bricks, hitting each once.
{
    double clock = 0;
    var game = new BreakoutGame(BreakoutMode.Solo, () => clock);
    var display = new CheckingDisplay();
    void Steps(int n) { for (var i = 0; i < n; i++) { clock += 1000.0 / 30; game.Update(); display.Clear(); game.Draw(display); } }
    Steps(5);
    game.PressGreen(0); // launch the ball
    Steps(3);
    game.GivePowerUp(0, Breakout.Bits.PowerUpKind.Zap);
    Check(game.Players[0].Zaps == 3, "ZAP gives three charges");
    int Hp() => game.Bricks.Where(b => b.Breakable).Sum(b => b.Hp);
    var before = Hp();
    game.PressGreen(0);
    Steps(1);
    var took = before - Hp();
    Check(game.Players[0].Zaps == 2 && game.Zaps.Count == 1, "Green fires one zap");
    Check(took >= 1 && took <= 5, $"a zap hits between 1 and 5 bricks ({took})");
    Steps(40);
    Check(game.Zaps.Count == 0, "the bolt fades out");
    game.PressGreen(0); Steps(20);
    game.PressGreen(0); Steps(20);
    game.PressGreen(0); Steps(20);
    Check(game.Players[0].Zaps == 0, "charges run out");
    Check(display.OffScreen == 0, "zaps draw on screen");
}

// Storm: the ball crackles for 8 s and strikes bricks within reach, then stops.
{
    double clock = 0;
    var game = new BreakoutGame(BreakoutMode.Solo, () => clock);
    var display = new CheckingDisplay();
    void Steps(int n) { for (var i = 0; i < n; i++) { clock += 1000.0 / 30; game.Update(); display.Clear(); game.Draw(display); } }
    Steps(5);
    game.PressGreen(0);
    Steps(3);
    game.GivePowerUp(0, Breakout.Bits.PowerUpKind.Storm);
    Check(game.Balls.All(b => b.Storm > 0), "STORM charges the ball");
    int Hp() => game.Bricks.Where(b => b.Breakable).Sum(b => b.Hp);
    var before = Hp();
    var crackled = false;
    for (var i = 0; i < 120 && game.Balls.Count > 0; i++)
    {
        // Hold the ball among the bricks so the storm has something in reach.
        var ball = game.Balls[0];
        ball.X = 30; ball.Y = 22; ball.Dx = 0.3f; ball.Dy = -0.01f;
        Steps(1);
        crackled |= ball.Crackle != null;
    }
    var took = before - Hp();
    Check(crackled, "the ball carries a crackle");
    Check(took >= 3 && took <= 120 / 14 + 1, $"storm strikes bricks in reach, about every half second ({took} hits in 4 s)");
    Steps(300);
    Check(game.Balls.All(b => b.Storm == 0 && b.Crackle == null), "storm wears off");
    Check(display.OffScreen == 0, "storm draws on screen");
}

// High scores: saved to disk, sorted, capped, reloaded.
{
    var dir = Path.Combine(Path.GetTempPath(), "pigames-test-" + Guid.NewGuid().ToString("N"));
    Environment.SetEnvironmentVariable("PIGAMES_DATA", dir);
    var table = HighScoreTable.Load("breakout-test");
    Check(table.Entries.Count == 0 && table.Qualifies(1) && !table.Qualifies(0), "empty table: any score above 0 qualifies");
    for (var i = 1; i <= 12; i++) table.Add("A" + (char)('A' + i), i * 100);
    var reloaded = HighScoreTable.Load("breakout-test");
    Check(reloaded.Entries.Count == 10, $"capped at 10 entries ({reloaded.Entries.Count})");
    Check(reloaded.Entries[0].Score == 1200 && reloaded.Entries[^1].Score == 300, "sorted high to low, lowest dropped");
    Check(!reloaded.Qualifies(300) && reloaded.Qualifies(301), "a full table needs more than its lowest score");
    Check(reloaded.Add("ZZZ", 1200) == 1, "a tie goes below the existing score");
    File.WriteAllText(reloaded.FilePath, "not json");
    Check(HighScoreTable.Load("breakout-test").Entries.Count == 0, "a corrupt file starts a fresh table instead of crashing");

    // The leaderboard screen: enter initials with the stick and Green, then the table saves.
    var lb = new Leaderboard();
    var finished = new FinishedGame("breakout-test", "BREAKOUT TEST", 5000);
    Check(Leaderboard.Qualifies(finished), "a finished game's score qualifies");
    lb.Begin(finished);
    var script = new ScriptedConsole(
        new[] { "", "up", "", "up", "", "green", "", "right", "", "green", "", "green", "", "green" });
    var screen = new CheckingDisplay();
    for (var i = 0; i < script.Length && !lb.Done; i++) { lb.HandleInput(script); lb.Update(); lb.Draw(screen); script.Next(); }
    var saved = HighScoreTable.Load("breakout-test").Entries;
    Check(saved.Count == 1 && saved[0].Score == 5000, $"leaderboard saved the score ({string.Join(",", saved.Select(e => $"{e.Initials}:{e.Score}"))})");
    Check(saved.Count == 1 && saved[0].Initials == "CAA", $"initials entered with the stick ({saved.FirstOrDefault()?.Initials})");
    Check(lb.Done, "Green on the table continues");
    Check(screen.OffScreen == 0, "leaderboard draws on screen");
    Directory.Delete(dir, true);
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

/// <summary>Plays one paddle: follows the lowest falling ball, launches, fires, sometimes smashes.</summary>
class Autopilot : IPlayerConsole
{
    private readonly BreakoutGame game;
    private readonly int id;
    private readonly bool flipped;
    private readonly Random random = new();
    private int frame;
    private float aim;

    public Autopilot(BreakoutGame game, int id, bool flipped)
    {
        this.game = game;
        this.id = id;
        this.flipped = flipped;
    }

    public JoystickDirection ReadJoystick()
    {
        frame++;
        if (frame % 40 == 0) aim = (float)(random.NextDouble() * 7 - 3.5);
        var p = game.Players[id];
        var target = game.Balls.Where(b => b.StuckTo == null && b.Dy > 0).OrderByDescending(b => b.Y).FirstOrDefault();
        var tx = target != null ? PredictX(target, p.Y) + 1 + aim : 32;
        var d = tx - (p.X + p.Width / 2f);
        var dir = Math.Abs(d) < 1.2f ? 0 : Math.Sign(d);
        // Player 2's controller is mirrored: the game flips it back.
        if (flipped) dir = -dir;
        return dir < 0 ? JoystickDirection.Left : dir > 0 ? JoystickDirection.Right : JoystickDirection.None;
    }

    public Buttons ReadButtons() => frame % 23 < 2 || random.NextDouble() < 0.03 ? Buttons.Green : Buttons.None;

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private static float PredictX(Breakout.Bits.Ball b, float y)
    {
        float x = b.X, yy = b.Y, dx = b.Dx;
        for (var n = 0; yy < y && n < 400; n++)
        {
            x += dx; yy += b.Dy;
            if (x < 0) { x = -x; dx = -dx; }
            if (x > 62) { x = 124 - x; dx = -dx; }
        }
        return x;
    }
}

record FinishedGame(string HighScoreKey, string HighScoreTitle, int FinalScore) : IHighScoreGame;

class ScriptedConsole : IPlayerConsole
{
    private readonly string[] steps;
    private int index;
    public ScriptedConsole(string[] steps) { this.steps = steps; }
    public int Length => steps.Length;
    public void Next() => index++;
    private string Now => index < steps.Length ? steps[index] : "";
    public JoystickDirection ReadJoystick() => Now switch
    {
        "up" => JoystickDirection.Up, "down" => JoystickDirection.Down,
        "left" => JoystickDirection.Left, "right" => JoystickDirection.Right, _ => JoystickDirection.None,
    };
    public Buttons ReadButtons() => Now == "green" ? Buttons.Green : Now == "red" ? Buttons.Red : Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
