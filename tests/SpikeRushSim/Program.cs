// Headless checks for Spike Rush, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/SpikeRushSim [games]
// Checks the physics directly, proves with a flawless computer runner that every course piece can be
// survived, then plays whole games through the controllers with a fallible computer runner on each,
// failing loudly if anything throws, draws off the screen, or never ends. SPIKERUSH_SNAP=<dir> saves frames.
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using SpikeRush;
using SpikeRush.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 3;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Physics.
{
    var lane = new Lane(64, 1);
    lane.Obstacles.Add(new Obstacle { Kind = ObstacleKind.Spike, X = 40, Base = lane.FloorY - 1 });
    var s = lane.State;
    var alive = true;
    for (var i = 0; i < 120 && alive; i++) alive = lane.Step(ref s, new RushInput(), null);
    Check(!alive, "a runner doing nothing crashes into a spike");

    s = lane.State;
    alive = true;
    var jumped = false;
    for (var i = 0; i < 120 && alive; i++)
    {
        var jump = !jumped && s.Cam + Lane.RunnerX + 4 >= 40 - 6;
        jumped |= jump;
        alive = lane.Step(ref s, new RushInput { Jump = jump, Hold = true }, null);
    }
    Check(alive, "a jump clears it");

    s = lane.State;
    for (var i = 0; i < 40; i++) lane.Step(ref s, new RushInput { Flip = i == 0 }, null);
    Check(s.Grav < 0 && s.Grounded && Math.Abs(s.Y - (lane.CeilY + 1)) < 0.01f, $"a flip lands the runner on the ceiling (y {s.Y:0.0})");

    s = lane.State;
    var events = new List<(StepEvent, Obstacle?)>();
    alive = true;
    for (var i = 0; i < 120 && alive; i++) alive = lane.Step(ref s, new RushInput { Dash = s.Cam + Lane.RunnerX + 4 >= 40 - 12 && s.DashTicks == 0 && s.Charges > 0 }, events);
    Check(alive && events.Any(e => e.Item1 == StepEvent.Smash), "a dash smashes straight through it");

    var a = new Lane(32, 99);
    var b = new Lane(32, 99);
    a.Generate();
    b.Generate();
    Check(a.Obstacles.Select(o => (o.Kind, o.X)).SequenceEqual(b.Obstacles.Select(o => (o.Kind, o.X))), "both duel lanes get the same course from the same seed");
}

// Every piece of course can be survived: a flawless computer runner never crashes, in either lane size,
// through every zone and well into the faster loops, with towers dropped in now and then.
foreach (var height in new[] { 64, 32 })
{
    var crashes = 0;
    var furthest = 0;
    for (var seed = 0; seed < 6; seed++)
    {
        var lane = new Lane(height, seed);
        var bot = new RushBot(new Random(seed));
        for (var i = 0; i < 60 * 60 * 3; i++)
        {
            lane.Generate();
            if (height == 32 && i % 600 == 300) lane.AddTower(i);
            if (!lane.Step(ref lane.State, bot.Decide(lane), new List<(StepEvent, Obstacle?)>()))
            {
                crashes++;
                break;
            }
            lane.Prune();
        }
        furthest = Math.Max(furthest, lane.ZoneIndex + 1);
    }
    Check(crashes == 0, $"{height}-row lanes: a flawless runner survives 3 minutes on 6 courses ({crashes} crashes, reached zone {furthest})");
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new SpikeRushGame(SpikeRushMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// Whole games through the controllers.
var snapDir = Environment.GetEnvironmentVariable("SPIKERUSH_SNAP");
var runs = new List<(SpikeRushMode Mode, int Seed)>();
for (var i = 0; i < games; i++) runs.Add((SpikeRushMode.Solo, i));
for (var i = 0; i < Math.Max(2, games); i++) runs.Add((SpikeRushMode.Duel, 50 + i));
var p1Wins = 0;
var p2Wins = 0;
foreach (var (mode, seed) in runs)
{
    var clock = 0.0;
    var game = new SpikeRushGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100)), new Pilot(game, 1, new Random(seed + 200)) };
    var display = new CheckingDisplay();
    var frames = 0;
    var maxScore = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 30)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        frames++;
        maxScore = Math.Max(maxScore, game.ScoreOf(0));
        if (snapDir != null && frames % 300 == 0 && frames <= 3000)
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{mode}-{seed}-{frames:00000}.ppm"));
        }
    }
    var name = $"{mode} game {seed}";
    var minutes = frames * 39 / 1000.0 / 60;
    if (mode == SpikeRushMode.Solo)
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, zone {game.LaneOf(0).ZoneIndex + 1}, {game.LaneOf(0).Distance} m, score {game.ScoreOf(0)}, shards {game.ShardsOf(0)}");
        Check(game.State == GameOverState.EndOfGame, $"{name}: the game ends properly ({game.State})");
        Check(game.FinalScore == game.ScoreOf(0) && game.FinalScore > 0, $"{name}: the score goes to the high-score table ({game.FinalScore})");
    }
    else
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, rounds {game.Wins(0)}-{game.Wins(1)}, towers sent to P1/P2 in the last round: {game.TowersReceived(0)}/{game.TowersReceived(1)}");
        Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins, $"{name}: the match ends with a winner ({game.State})");
        Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
        if (game.State == GameOverState.Player1Wins) p1Wins++;
        if (game.State == GameOverState.Player2Wins) p2Wins++;
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
}
Check(Audio.PlayCount("jump") > 0 && Audio.PlayCount("crash") > 0, "jumps and crashes make sounds");
Check(p1Wins > 0 && p2Wins > 0, $"both seats win duels ({p1Wins}-{p2Wins}): player 2's controls work the right way round");

Check(Core.Sounds.Audio.PlayCount("spike rush") > 0, "music: spike rush plays");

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
                SetPixel(x + i, y + j, fillColor != null && i > 0 && j > 0 && i < width - 1 && j < height - 1 ? fillColor.Value : color);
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
/// Plays one lane through its controller like a decent but fallible person: the computer runner
/// decides, and this presses the matching button for a frame (holding Green through a jump).
/// Player 2's controller isn't turned round: their lane faces them, so up is up for them too.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly SpikeRushGame game;
    private readonly int id;
    private readonly RushBot bot;
    private bool green, blue, red, holding;

    public Pilot(SpikeRushGame game, int id, Random random)
    {
        this.game = game;
        this.id = id;
        bot = new RushBot(random, blunderRate: 0.06f, horizon: 30);
    }

    public JoystickDirection ReadJoystick() => JoystickDirection.None;

    public Buttons ReadButtons()
    {
        var lane = game.LaneOf(Math.Min(id, 1));
        if (!game.Running) return Release();
        var decision = bot.Decide(lane);
        var wasGreen = green;
        var wasBlue = blue;
        var wasRed = red;
        green = decision.Jump ? !wasGreen : holding && !lane.State.Grounded;
        holding = decision.Jump || (holding && !lane.State.Grounded);
        blue = decision.Flip && !wasBlue;
        red = decision.Dash && !wasRed;
        var buttons = Buttons.None;
        if (green) buttons |= Buttons.Green;
        if (blue) buttons |= Buttons.Blue;
        if (red) buttons |= Buttons.Red;
        return buttons;
    }

    private Buttons Release()
    {
        green = blue = red = holding = false;
        return Buttons.None;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
