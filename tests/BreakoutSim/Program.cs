// Headless checks for Breakout and the high-score table, runnable on the Mac:
//   dotnet run --project tests/BreakoutSim
// Checks every level's layout, then plays each mode from the start of every world, each boss and
// Endless with a computer player on both controllers, and fails loudly if anything throws, draws off
// the screen, stalls, or never ends.
using System.Drawing;
using Breakout;
using Breakout.Bits;
using Core;
using Core.Display;
using Core.Scores;
using Core.Sounds;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var runs = args.Length > 0 ? int.Parse(args[0]) : 2;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Keep the sim's saves (worlds reached, high scores) out of the real data folder.
var dataDir = Path.Combine(Path.GetTempPath(), "pigames-test-" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("PIGAMES_DATA", dataDir);

// Every level follows the layout rules; World 1 is today's levels, so only the reachability rules apply to it.
for (var i = 0; i < Levels.Defined; i++)
{
    var problem = Levels.Validate(Levels.Get(i), strict: i >= Levels.PerWorld);
    if (problem != null) Check(false, $"level {i + 1}: {problem}");
}
Check(true, $"all {Levels.Defined} levels pass the layout checks");
{
    var bad = Enumerable.Range(Levels.Defined, 400).Select(i => (i, Levels.Validate(Levels.Get(i), true))).FirstOrDefault(t => t.Item2 != null);
    var bosses = Enumerable.Range(Levels.Defined, 400).Count(i => Levels.Get(i).Boss != BossKind.None);
    Check(bad.Item2 == null, $"400 Endless levels pass the layout checks{(bad.Item2 != null ? $" (level {bad.i + 1}: {bad.Item2})" : "")}, {bosses} of them bosses");
}
Check(Enumerable.Range(0, 8).All(i => Math.Abs(BreakoutGame.ServeSpeed(i) - Math.Min(1.9f, 1.05f + i * 0.08f)) < 0.0001f), "World 1 serve speeds are unchanged");
Check(Enumerable.Range(1, 3).All(w => BreakoutGame.ServeSpeed(w * 8) < BreakoutGame.ServeSpeed(w * 8 - 2)), "each world starts slower than the last one ended");

// Play from the start of every world, each boss, and Endless.
var starts = new[] { 0, 8, 15, 16, 23, 24, 27, 31, 32 };
var bossesBeaten = 0;
foreach (var mode in Enum.GetValues<BreakoutMode>())
foreach (var start in starts)
{
    for (var run = 0; run < runs; run++)
    {
        var clock = 0.0;
        var game = new BreakoutGame(mode, () => clock, start);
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
            var bricks = game.Bricks.Count(b => b.Breakable) + (game.CurrentBoss?.Hp ?? 0) * 1000;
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
        bossesBeaten += game.BossesBeaten;
        var minutes = frames * 39 / 1000.0 / 60;
        var what = $"{mode} from L{start + 1} run {run + 1}";
        Console.WriteLine($"     {what}: {game.State} after {minutes:0.0} min, reached L{maxLevel}, bosses {game.BossesBeaten}, " +
                          $"scores {string.Join("/", game.Players.Select(p => p.Score))}, max balls {maxBalls}");
        if (display.OffScreen != 0) Check(false, $"{what}: drew off screen ({display.OffScreen})");
        if (stalledFrames > 30 * 120) Check(false, $"{what}: stalled for two minutes");
        // A long game is fine as long as it keeps clearing levels (co-op autopilots can last a long time in Endless).
        if (game.State == GameOverState.None && stalledFrames <= 30 * 120 && maxLevel < start + 10)
        {
            Console.WriteLine("     SLOW bricks: " + string.Join(" ", game.Bricks.Where(b => b.Breakable).Select(b => $"{b.Type}@{b.X},{b.Y}")) + $" boss={game.CurrentBoss?.Hp}");
            Check(false, $"{what}: still going after 60 minutes without getting far");
        }
        if (maxBalls > 8) Check(false, $"{what}: {maxBalls} balls (at most 8)");
    }
}
Check(true, "every mode from every world: nothing drawn off screen, no stalls, every game ends or keeps progressing, at most 8 balls (failures listed above)");
Check(bossesBeaten > 0, $"the autopilot beats bosses ({bossesBeaten} in all)");

// World picker: offered once a later world has been reached (the runs above reached World 4).
{
    double clock = 0;
    var game = new BreakoutGame(BreakoutMode.Solo, () => clock);
    Check(game.Picking, "a new game offers the world picker once later worlds are unlocked");
    var script = new ScriptedConsole(new[] { "left", "", "left", "", "right", "", "green", "" });
    var screen = new CheckingDisplay();
    for (var i = 0; i < script.Length; i++) { game.HandleInput(script); clock += 34; game.Update(); game.Draw(screen); script.Next(); }
    Check(!game.Picking && game.Level == 16, $"left, left, right, Green starts World 3 at level 17 (level {game.Level + 1})");
    Check(screen.OffScreen == 0, "the picker draws on screen");
    Directory.Delete(dataDir, true);
    var fresh = new BreakoutGame(BreakoutMode.Solo, () => clock);
    Check(!fresh.Picking && fresh.Level == 0, "with nothing unlocked a game starts straight at level 1");
}

// Two players take equal turns on the front row, which gets first touch of every ball; 1P stays put.
foreach (var mode in Enum.GetValues<BreakoutMode>())
{
    var front = new int[2];
    int swaps = 0, badRows = 0, unfair = 0;
    var starters = new int[2];
    var touches = new int[2]; // Back row, front row.
    for (var run = 0; run < 20; run++)
    {
        var clock = 0.0;
        var game = new BreakoutGame(mode, () => clock, 0);
        var p1 = new Autopilot(game, 0, flipped: false);
        var p2 = new Autopilot(game, 1, flipped: true);
        var wasY = game.Players[0].Y;
        if (mode != BreakoutMode.Solo) starters[wasY == 56 ? 0 : 1]++;
        for (var i = 0; i < 30 * 180 && game.State == GameOverState.None; i++)
        {
            clock += 1000.0 / 30;
            var falling = game.Balls.Any(b => b.StuckTo == null && b.Dy > 0 && b.Y > 46);
            var squash = game.Players.Select(p => p.Squash).ToArray();
            game.HandleInput(p1);
            game.Handle2PInput(p2);
            game.Update();
            var (a, b) = (game.Players[0].Y, game.Players[1].Y);
            if (mode == BreakoutMode.Solo ? a != 60 : Math.Min(a, b) != 56 || Math.Max(a, b) != 60) badRows++;
            if (a != wasY) { swaps++; if (falling) unfair++; }
            wasY = a;
            if (mode == BreakoutMode.Solo) continue;
            front[a == 56 ? 0 : 1]++;
            foreach (var p in game.Players) if (p.Squash > squash[p.Id]) touches[p.Y == 56 ? 1 : 0]++;
        }
    }
    Check(badRows == 0, $"{mode}: paddles are always on their rows");
    if (mode == BreakoutMode.Solo) { Check(swaps == 0, "Solo: the paddle never changes rows"); continue; }
    var share = front[0] / (double)(front[0] + front[1]);
    Check(swaps > 20 && unfair == 0, $"{mode}: rows swap ({swaps} times, every {(front[0] + front[1]) / 30.0 / swaps:0.0} s on average), never with a ball about to land ({unfair})");
    Check(share is > 0.4 and < 0.6, $"{mode}: P1 is in front {share:P0} of the time (started there {starters[0]} of 20); the front row makes {touches[1]} of {touches.Sum()} touches");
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

// High scores: saved to disk, sorted, capped, reloaded.
{
    var dir = dataDir;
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

Check(Audio.PlayCount("break") > 0 && Audio.PlayCount("paddle") > 0 && Audio.PlayCount("wall") > 0, $"play makes sounds: breaks {Audio.PlayCount("break")}, paddle {Audio.PlayCount("paddle")}, wall {Audio.PlayCount("wall")}");
Check(Core.Sounds.Audio.PlayCount("breakout world 1") > 0, "music: breakout world 1 plays");
Check(Core.Sounds.Audio.PlayCount("breakout boss") > 0, "music: breakout boss plays");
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
