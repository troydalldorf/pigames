// Headless checks for Skyspring, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/SkyspringSim [games]
// Checks the physics and the course builder directly, proves with a computer climber that only steers
// that every gap can be crossed with the stick alone, then plays whole games through the controllers,
// failing loudly if anything throws, draws off the screen, or never ends. SKYSPRING_SNAP=<dir> saves frames.
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using Skyspring;
using Skyspring.Bits;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 3;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Physics and the course builder.
{
    Check(Tower.Reach(Tower.MaxGap) > 8, $"a bounce clears the biggest gap with room to steer ({Tower.Reach(Tower.MaxGap):0.0} px sideways)");
    var t = new Tower(64, 1);
    var bounces = 0;
    var events = new List<(TowerEvent Event, float X, float Y)>();
    for (var i = 0; i < 300; i++) t.Step(new TowerInput(), events);
    bounces = events.Count(e => e.Event == TowerEvent.Bounce);
    Check(t.Flying && bounces >= 4, $"Pip bounces on the ground by themselves ({bounces} bounces in 5 s)");

    t = new Tower(64, 1);
    for (var i = 0; i < 40; i++) t.Step(new TowerInput { Left = true }, null);
    Check(t.PipX > 32, $"leaning left off the edge comes back on the right (x {t.PipX:0.0})");

    var a = new Tower(32, 99);
    var b = new Tower(32, 99);
    Check(a.Ledges.Select(l => (l.X, l.Y, l.Kind)).SequenceEqual(b.Ledges.Select(l => (l.X, l.Y, l.Kind))), "both duel towers get the same ledges from the same seed");

    foreach (var width in new[] { 64, 32 })
    {
        var worstGap = 0f;
        var cloudThenSlider = 0;
        for (var seed = 0; seed < 20; seed++)
        {
            var tower = new Tower(width, seed);
            tower.Cam = -6000;
            tower.Generate();
            var chain = tower.Ledges.Where(l => l.Kind != LedgeKind.Ground).OrderBy(l => l.Index).ToList();
            for (var i = 1; i < chain.Count; i++)
            {
                worstGap = Math.Max(worstGap, chain[i - 1].Y - chain[i].Y);
                if (chain[i - 1].Built == LedgeKind.Cloud && chain[i].Built == LedgeKind.Slider) cloudThenSlider++;
            }
        }
        Check(worstGap <= Tower.MaxGap, $"{width}-wide: no gap bigger than {Tower.MaxGap} px over 1500 m on 20 seeds (worst {worstGap})");
        Check(cloudThenSlider == 0, $"{width}-wide: never a slider straight after a cloud ({cloudThenSlider})");
    }
}

// Every gap can be crossed with the stick alone: a steering-only climber, no crows, many seeds.
foreach (var width in new[] { 64, 32 })
{
    var falls = 0;
    var lowest = int.MaxValue;
    for (var seed = 0; seed < 12; seed++)
    {
        var t = new Tower(width, seed, crows: false);
        var bot = new TowerBot(new Random(seed), buttons: false);
        Ledge? lastOn = null;
        var events = new List<(TowerEvent Event, float X, float Y)>();
        for (var i = 0; i < 60 * 60 * 6 && t.Height < 800 && t.Flying; i++)
        {
            events.Clear();
            t.Step(bot.Decide(t), events);
            foreach (var e in events)
                if (e.Event is TowerEvent.Bounce or TowerEvent.Spring)
                    lastOn = t.Ledges.Where(l => Math.Abs(l.Y - e.Y) < 0.5f).OrderBy(l => t.WrapDistance(l.Center, e.X)).FirstOrDefault() ?? lastOn;
        }
        if (!t.Flying)
        {
            falls++;
            lastOn = t.LastLedge; var next = t.Ledges.FirstOrDefault(l => lastOn != null && l.Index == lastOn.Index + 1);
            Console.WriteLine($"     seed {seed} fell at {t.Height} m from #{lastOn?.Index} {lastOn?.Built}/{lastOn?.Kind} x{lastOn?.X:0.0} w{lastOn?.W} y{lastOn?.Y}; next {next?.Built} x{next?.X:0.0} w{next?.W} y{next?.Y}");
        }
        lowest = Math.Min(lowest, t.Height);
    }
    Check(falls == 0, $"{width}-wide: a climber that only steers never falls, 12 courses to 800 m ({falls} falls, lowest {lowest} m)");
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new SkyspringGame(SkyspringMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Audio.PlayCount("skyspring boing") > 0, "bouncing makes a boing");
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// Sabotage: a rival's crow turns ledges ahead to cloud, but never one you need to wait on.
{
    var t = new Tower(32, 5, fog: true);
    t.Cam = -400;
    t.Generate();
    t.PipY = -100;
    var turned = t.Sabotage(3);
    var bad = t.Ledges.Count(l => l.Sabotaged && t.Ledges.Any(n => n.Index == l.Index + 1 && n.Built == LedgeKind.Slider));
    Check(turned == 3 && bad == 0 && t.Ledges.Where(l => l.Sabotaged).All(l => l.Y < t.PipY),
        $"sabotage turns 3 ledges above Pip to cloud, none before a slider ({turned}, {bad})");
}

// The fog catches anyone who stops climbing.
{
    var t = new Tower(32, 3, fog: true);
    var i = 0;
    for (; i < 60 * 60 && t.Flying; i++) t.Step(new TowerInput(), null);
    Check(!t.Flying, $"the duel fog catches a climber who just bounces on the ground ({i / 60} s)");
}

// Whole games through the controllers.
var snapDir = Environment.GetEnvironmentVariable("SKYSPRING_SNAP");
var runs = new List<(SkyspringMode Mode, int Seed)>();
for (var i = 0; i < games; i++) runs.Add((SkyspringMode.Solo, i));
for (var i = 0; i < Math.Max(2, games); i++) runs.Add((SkyspringMode.Duel, 50 + i));
var p1Wins = 0;
var p2Wins = 0;
foreach (var (mode, seed) in runs)
{
    var clock = 0.0;
    var game = new SkyspringGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100)), new Pilot(game, 1, new Random(seed + 200)) };
    var display = new CheckingDisplay();
    var frames = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 40)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        frames++;
        if (snapDir != null && frames % 240 == 0 && frames <= 4800)
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{mode}-{seed}-{frames:00000}.ppm"));
        }
    }
    var name = $"{mode} game {seed}";
    var minutes = frames * 39 / 1000.0 / 60;
    if (mode == SkyspringMode.Solo)
    {
        var t = game.TowerOf(0);
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, {t.Height} m, stars {t.StarsTaken}, crows downed {t.CrowsDowned}");
        Check(game.State == GameOverState.EndOfGame, $"{name}: the game ends properly ({game.State})");
        Check(game.FinalScore == t.Height && game.FinalScore > 0, $"{name}: the height goes to the high-score table ({game.FinalScore})");
    }
    else
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, rounds {game.Wins(0)}-{game.Wins(1)}, " +
                          $"last heights {game.TowerOf(0).Height}/{game.TowerOf(1).Height} m, cloud attacks on P1/P2 {game.SabotagesReceived(0)}/{game.SabotagesReceived(1)}");
        Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins, $"{name}: the match ends with a winner ({game.State})");
        Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
        if (game.State == GameOverState.Player1Wins) p1Wins++;
        if (game.State == GameOverState.Player2Wins) p2Wins++;
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
}
Check(p1Wins > 0 && p2Wins > 0, $"both seats win duels ({p1Wins}-{p2Wins})");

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
            f.WriteByte(c.R); f.WriteByte(c.G); f.WriteByte(c.B);
        }
    }
}

/// <summary>
/// Plays one tower through its controller like a decent but fallible person: the computer climber
/// decides, and this holds the stick and taps the matching buttons. Player 2's controller isn't turned
/// round: their tower faces them, so their right is right on it.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly SkyspringGame game;
    private readonly int id;
    private readonly TowerBot bot;
    private TowerInput decision;
    private bool green, blue, red;

    public Pilot(SkyspringGame game, int id, Random random)
    {
        this.game = game;
        this.id = id;
        bot = new TowerBot(random, blunderRate: 0.25f);
    }

    public JoystickDirection ReadJoystick()
    {
        decision = game.Running ? bot.Decide(game.TowerOf(id)) : default;
        return decision.Left ? JoystickDirection.Left : decision.Right ? JoystickDirection.Right : JoystickDirection.None;
    }

    public Buttons ReadButtons()
    {
        green = decision.Flutter && !green;
        blue = decision.Rocket && !blue;
        red = decision.Pebble && !red;
        var buttons = Buttons.None;
        if (green) buttons |= Buttons.Green;
        if (blue) buttons |= Buttons.Blue;
        if (red) buttons |= Buttons.Red;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
