// Headless checks for Blitz, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/BlitzSim [games]
// Checks the city's rules directly, then plays whole games with a computer bomber and fails loudly
// if anything throws, draws off the screen, stalls, or never ends. BLITZ_SNAP=<folder> saves
// contact sheets (PPM) of the first landing and the first crash, a frame every few steps.
using System.Drawing;
using Blitz;
using Blitz.Bits;
using Core;
using Core.Sounds;
using Core.Display;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 6;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// The city: a bomb's power buys floors off the top by cost.
{
    var B = Material.Brick; var S = Material.Steel; var G = Material.Glass; var F = Material.Fuel;
    var city = new City(new[] { B, B, B }, new[] { B, S, S }, new[] { G, G, G, G, G }, new[] { B, F, B });
    Check(city.Blast(0, City.BombPower).Count == 2 && city.Floors(0) == 1, "a bomb takes two brick floors");
    Check(city.Blast(1, City.BombPower).Count == 1 && city.Floors(1) == 2, "a bomb takes one steel floor");
    Check(city.Blast(2, City.BombPower).Count == 4 && city.Floors(2) == 1, "a bomb takes four glass floors");
    var fuel = city.Blast(3, City.BombPower);
    Check(fuel.Count == 2 && fuel[1] == F, "a bomb reaches a fuel tank under one brick floor");
    Check(city.Blast(1, 999).Count == 2 && city.Floors(1) == 0, "a mega bomb flattens a whole building");
    Check(city.TopY(1) == City.GroundY, "a flattened building's top is the grass");
    var tooTall = 0;
    for (var level = 1; level <= 20; level++)
    {
        var c = new City(level, new Random(level));
        if (Enumerable.Range(0, City.Columns).Min(c.TopY) < BlitzGame.CruiseY + 4 + 6) tooTall++;
    }
    Check(tooTall == 0, "no building starts within reach of the plane's starting height");
}

// Speed: steps follow the clock, not the frame count.
{
    double clock = 0;
    var game = new BlitzGame(() => clock, new Random(1));
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Steps;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Steps - at33 * 2) <= 2, $"steps follow the clock ({at33}, then {game.Steps - at33})");
}

// Whole games.
var snapDir = Environment.GetEnvironmentVariable("BLITZ_SNAP");
Sheet? landingSheet = snapDir != null ? new Sheet() : null, crashSheet = snapDir != null ? new Sheet() : null, nightSheet = snapDir != null ? new Sheet() : null;
int totalLandings = 0, totalChains = 0, totalBlimps = 0, bestLevel = 0, pilotSeenOut = 0, chuteSeen = 0;
for (var g = 0; g < games; g++)
{
    var clock = 0.0;
    var game = new BlitzGame(() => clock, new Random(g), startLevel: g % 3 == 2 ? 3 : 1);
    var bot = new Bomber(game, new Random(g + 100), skill: 0.85 - g * 0.05);
    var display = new CheckingDisplay();
    var frames = 0;
    var lastScore = -1;
    var still = 0;
    var landingFrames = 0;
    var crashFrames = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 20)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(bot);
        game.Update();
        game.Draw(display);
        frames++;
        if (game.Pilot is BlitzGame.PilotMode.Cheer) pilotSeenOut++;
        if (game.Pilot is BlitzGame.PilotMode.Chute) chuteSeen++;
        if (game.Score == lastScore) still++; else still = 0;
        lastScore = game.Score;
        if (still > 30 * 120) break;

        if (landingSheet != null && game.Landings <= 1 && game.CurrentPhase is BlitzGame.Phase.Landing or BlitzGame.Phase.Celebrate or BlitzGame.Phase.Takeoff
            && !(game.Landings == 1 && game.CurrentPhase == BlitzGame.Phase.Landing) && landingFrames++ % 5 == 0)
            landingSheet.Add(game);
        if (nightSheet != null && g == 2 && frames % 12 == 0) nightSheet.Add(game);
        if (crashSheet != null && game.Crashes == 1 && game.CurrentPhase is BlitzGame.Phase.Crashed or BlitzGame.Phase.Flying && crashFrames++ % 5 == 0)
            crashSheet.Add(game);
    }
    totalLandings += game.Landings;
    totalChains += game.ChainBlasts;
    totalBlimps += game.BlimpsHit;
    bestLevel = Math.Max(bestLevel, game.Level);
    var name = $"game {g}";
    Console.WriteLine($"     {name}: {game.State} after {frames * 39 / 1000.0 / 60:0.0} min, level {game.Level}, score {game.Score}, " +
                      $"landings {game.Landings}, crashes {game.Crashes}, chains {game.ChainBlasts}, blimps {game.BlimpsHit}");
    Check(game.State == GameOverState.EndOfGame, $"{name}: the game ends properly ({game.State})");
    Check(game.Crashes == 3, $"{name}: it ends after three crashes ({game.Crashes})");
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
    Check(still <= 30 * 120, $"{name}: the score never stalls for two minutes");
    Check(game.FinalScore == game.Score, $"{name}: the right score goes to the high-score table");
}
Check(totalLandings >= games, $"the plane lands after clearing a city ({totalLandings} landings)");
Check(pilotSeenOut > 0, "the pilot climbs out and cheers after a landing");
Check(chuteSeen > 0, "the pilot parachutes down after a crash");
Check(totalChains > 0, $"fuel tanks set off chain blasts ({totalChains})");
Check(totalBlimps > 0, $"blimps get bombed ({totalBlimps})");
Check(bestLevel >= 4, $"good pilots get past the early levels (best level {bestLevel})");
if (snapDir != null)
{
    Directory.CreateDirectory(snapDir);
    landingSheet!.Save(Path.Combine(snapDir, "landing.ppm"));
    crashSheet!.Save(Path.Combine(snapDir, "crash.ppm"));
    nightSheet!.Save(Path.Combine(snapDir, "night.ppm"));
}

// Sounds fired during the runs above.
Check(Audio.PlayCount("blitz bomb drop") > 0, "the \"blitz bomb drop\" sound played");
Check(Audio.PlayCount("explosion") > 0, "the \"explosion\" sound played");

Check(Core.Sounds.Audio.PlayCount("blitz march") > 0, "music: blitz march plays");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

/// <summary>A computer bomber: bombs whatever's in danger first, then whatever's below.</summary>
class Bomber : IPlayerConsole
{
    private readonly BlitzGame game;
    private readonly Random random;
    private readonly double skill;
    private int frame;

    public Bomber(BlitzGame game, Random random, double skill)
    {
        this.game = game;
        this.random = random;
        this.skill = skill;
    }

    public JoystickDirection ReadJoystick() => JoystickDirection.None;

    public Buttons ReadButtons()
    {
        frame++;
        if (game.CurrentPhase == BlitzGame.Phase.Celebrate) return frame % 90 == 0 ? Buttons.Green : Buttons.None;
        if (game.CurrentPhase != BlitzGame.Phase.Flying || frame % 3 != 0) return Buttons.None;
        var x = game.PlaneX + 6;
        if (x < 1 || x > 62) return Buttons.None;
        var column = City.ColumnAt(x);
        if (x % City.ColumnWidth is < 1 or > 5 || game.City.Floors(column) == 0) return Buttons.None;
        if (random.NextDouble() > skill) return Buttons.None;
        var danger = Enumerable.Range(0, City.Columns).Where(game.InDanger).ToList();
        var buttons = Buttons.None;
        if (danger.Count == 0 || danger.Contains(column)) buttons |= Buttons.Green;
        if (danger.Contains(column) && game.City.TopY(column) <= game.PlaneY + 4 && game.Megas > 0) buttons |= Buttons.Blue;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

class CheckingDisplay : IDisplay
{
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x < 0 || y < 0 || x > 63 || y > 63) OffScreen++; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { SetPixel(x - radius, y - radius, color); SetPixel(x + radius, y + radius, color); }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        SetPixel(x, y, color);
        SetPixel(x + width - 1, y + height - 1, color);
    }
}

class PixelDisplay : IDisplay
{
    public readonly Color[,] Pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x is >= 0 and < 64 && y is >= 0 and < 64) Pixels[x, y] = color; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var j = -radius; j <= radius; j++)
        for (var i = -radius; i <= radius; i++)
            if (i * i + j * j <= radius * radius + radius) SetPixel(x + i, y + j, fillColor ?? color);
    }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            if (fillColor != null || i == 0 || j == 0 || i == width - 1 || j == height - 1)
                SetPixel(x + i, y + j, fillColor ?? color);
    }
}

/// <summary>Frames side by side, 6 across, each pixel 4x4, for looking over an animation.</summary>
class Sheet
{
    private readonly List<Color[,]> frames = new();

    public void Add(BlitzGame game)
    {
        if (frames.Count >= 48) return;
        var p = new PixelDisplay();
        game.Draw(p);
        frames.Add(p.Pixels);
    }

    public void Save(string path)
    {
        const int scale = 4, across = 6, cell = 64 * scale + 4;
        var rows = Math.Max(1, (frames.Count + across - 1) / across);
        int w = across * cell, h = rows * cell;
        using var f = File.Create(path);
        f.Write(System.Text.Encoding.ASCII.GetBytes($"P6 {w} {h} 255\n"));
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var n = y / cell * across + x / cell;
            int px = x % cell, py = y % cell;
            var c = Color.FromArgb(60, 60, 70);
            if (n < frames.Count && px < 64 * scale && py < 64 * scale)
            {
                c = frames[n][px / scale, py / scale];
                if (c.R + c.G + c.B == 0) c = Color.FromArgb(12, 12, 16);
            }
            f.WriteByte(c.R); f.WriteByte(c.G); f.WriteByte(c.B);
        }
    }
}
