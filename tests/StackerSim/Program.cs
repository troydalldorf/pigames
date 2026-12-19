// Headless checks for Stacker, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/StackerSim [games]
// Checks the rules directly, proves with a flawless computer player that the speeds can be played at the
// box's slow frame rates, then plays whole games through the controllers with fallible computer players,
// failing loudly if anything throws, draws off the screen, or never ends. STACKER_SNAP=<dir> saves frames.
using System.Drawing;
using Core;
using Core.Sounds;
using Core.Display;
using Stacker;
using Stacker.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 4;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Rules.
{
    var t = new Tower(64);
    Check(t.StartWidth == 24 && t.RowWidth == 24 && t.Floors == 0, $"a 64-wide tower starts 24 wide ({t.StartWidth})");
    var r = t.Drop(t.Top.X + 1);
    Check(r.Kind == DropKind.Perfect && r.Width == 24 && t.Top.X == t.Rows[0].X, "a drop one pixel off is perfect, snaps into line and keeps its width");
    r = t.Drop(t.Top.X + 5);
    Check(r.Kind == DropKind.Cut && r.Width == 19 && r.CutWidth == 5 && r.CutX == t.Top.X + 19, $"five pixels off cuts five off the right ({r.Width}, cut {r.CutWidth} at {r.CutX})");
    r = t.Drop(t.Top.X - 3);
    Check(r.Kind == DropKind.Cut && r.Width == 16 && r.CutX == t.Top.X - 3 && r.CutWidth == 3, "three pixels left cuts three off the left");
    for (var i = 0; i < 2; i++) t.Drop(t.Top.X);
    Check(t.Streak == 2 && t.RowWidth == 16, "two perfects in a row don't grow it");
    r = t.Drop(t.Top.X);
    Check(r.Grew && t.RowWidth == 18, $"the third perfect in a row grows it by 2 ({t.RowWidth})");
    Check(t.Braces == 0 && t.Perfects == 4, $"four perfects earn nothing ({t.Perfects})");
    t.Drop(t.Top.X);
    Check(t.Braces == 1 && t.Perfects == 5, $"the fifth perfect earns a brace ({t.Perfects} perfects)");
    var normal = t.SpeedPerTick;
    Check(t.UseBrace() && Math.Abs(t.SpeedPerTick - normal / 2) < 1e-4 && !t.UseBrace(), "a brace halves the row's speed, once");
    t.Drop(t.Top.X);
    Check(!t.Braced && t.Braces == 0, "the brace lasts one row");
    var m = new Tower(64);
    r = m.Drop(64 - m.RowWidth);
    Check(r.Kind == DropKind.Cut && r.Width == 4, $"a big cut leaves a sliver ({r.Width})");
    r = m.Drop(0);
    Check(r.Kind == DropKind.Miss && m.Floors == 1, "a row with no overlap misses and adds no floor");

    var z = new Tower(64);
    DropResult? zoneDrop = null;
    for (var i = 0; i < 15; i++) zoneDrop = z.Drop(z.Top.X);
    Check(zoneDrop!.NewZone && z.Zone == 1, "floor 15 starts the clouds");
    for (var i = 0; i < 15; i++) z.Drop(z.Top.X);
    var min = 99f;
    var max = -1f;
    var fastest = 0f;
    var last = z.X;
    for (var i = 0; i < 600; i++)
    {
        z.Step();
        min = Math.Min(min, z.X);
        max = Math.Max(max, z.X);
        fastest = Math.Max(fastest, Math.Abs(z.X - last));
        last = z.X;
    }
    Check(z.Zone == 2 && min >= 0 && max <= 64 - z.RowWidth && fastest > z.SpeedPerTick * 1.15f,
        $"the jetstream eases the row, within the lane ({min:0.0}..{max:0.0}, peak {fastest * 60:0} px/s vs {z.SpeedPerTick * 60:0} average)");
    for (var i = 0; i < 15; i++) z.Drop(z.Top.X);
    var hidden = 0;
    for (var i = 0; i < 900; i++)
    {
        z.Step();
        if (!z.RowVisible) hidden++;
    }
    Check(z.Zone == 3 && hidden is > 150 and < 200, $"in orbit the row drops out a fifth of the time ({hidden}/900 ticks)");
    Check(new Tower(32).StartWidth == 12, "a duel tower starts 12 wide");
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new StackerGame(StackerMode.Solo, () => clock, best: 0);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// Playable on the box: frames there take 40-80 ms, so the row jumps several pixels a frame. A flawless player
// pressing on the frame that looks right must still get perfects and never miss, all the way into orbit.
foreach (var mode in new[] { StackerMode.Solo, StackerMode.Duel })
foreach (var frameMs in new[] { 40, 80, 175 })
{
    var goal = mode == StackerMode.Duel ? StackerGame.DuelTarget : 70;
    var lowest = 999;
    var perfectRate = 1.0;
    var misses = 0;
    for (var seed = 0; seed < 3; seed++)
    {
        var (game, frames) = Play(mode, seed, 0f, frameMs, untilFloors: goal);
        var towers = mode == StackerMode.Duel ? 2 : 1;
        lowest = Math.Min(lowest, Enumerable.Range(0, towers).Max(i => game.TowerOf(i).Floors));
        for (var i = 0; i < towers; i++)
        {
            var t = game.TowerOf(i);
            if (game.Missed(i)) misses++;
            perfectRate = Math.Min(perfectRate, t.Perfects / (double)Math.Max(1, t.Floors));
        }
    }
    Check(lowest >= goal && misses == 0 && perfectRate > 0.9,
        $"{mode}, {frameMs} ms frames: a flawless player reaches floor {goal} every time ({lowest}, {misses} misses), {perfectRate:P0} perfect");
}

// Whole games through the controllers.
var snapDir = Environment.GetEnvironmentVariable("STACKER_SNAP");
var p1Wins = 0;
var p2Wins = 0;
for (var i = 0; i < games; i++)
{
    var (game, frames) = Play(StackerMode.Solo, 10 + i, 0.18f, 40 + i % 3 * 20, snap: snapDir);
    var t = game.TowerOf(0);
    var name = $"Solo game {i}";
    Console.WriteLine($"     {name}: {game.State} after {frames * 0.06 / 60:0.0} min, {t.Floors} floors, {t.Perfects} perfects, zone {t.Zone}");
    Check(game.State == GameOverState.EndOfGame, $"{name}: the game ends properly ({game.State})");
    Check(game.FinalScore == t.Floors && t.Floors > 0, $"{name}: the floors go to the high-score table ({game.FinalScore})");
}
for (var i = 0; i < Math.Max(4, games); i++)
{
    var (game, frames) = Play(StackerMode.Duel, 50 + i, 0.2f, 60, snap: snapDir);
    var name = $"Duel game {i}";
    Console.WriteLine($"     {name}: {game.State} at {game.TowerOf(0).Floors}-{game.TowerOf(1).Floors} floors after {frames * 0.06 / 60:0.0} min");
    Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins or GameOverState.Draw, $"{name}: the match ends ({game.State})");
    Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
    if (game.State == GameOverState.Player1Wins) p1Wins++;
    if (game.State == GameOverState.Player2Wins) p2Wins++;
}
Check(p1Wins > 0 && p2Wins > 0, $"both seats win duels ({p1Wins}-{p2Wins})");

// Sounds fired during the runs above.
Check(Audio.PlayCount("place") > 0, "the \"place\" sound played");
Check(Audio.PlayCount("match") > 0, "the \"match\" sound played");

Check(Core.Sounds.Audio.PlayCount("stacker climb") > 0, "music: stacker climb plays");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

(StackerGame Game, int Frames) Play(StackerMode mode, int seed, float errorRate, int frameMs, int untilFloors = int.MaxValue, string? snap = null)
{
    var clock = 0.0;
    var game = new StackerGame(mode, () => clock, new Random(seed), best: 20);
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100), errorRate), new Pilot(game, 1, new Random(seed + 200), errorRate) };
    var display = new CheckingDisplay();
    var jitter = new Random(seed);
    var frames = 0;
    while (game.State == GameOverState.None && frames < 60 * 60 * 20)
    {
        clock += frameMs + jitter.Next(-4, 5);
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        foreach (var p in pilots) p.Look();
        frames++;
        if (Enumerable.Range(0, mode == StackerMode.Duel ? 2 : 1).Any(i => game.TowerOf(i).Floors >= untilFloors) || (untilFloors < 999 && game.IsOver(0))) break;
        if (snap != null && frames % 150 == 0 && frames <= 3000)
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            Directory.CreateDirectory(snap);
            pixels.Save(Path.Combine(snap, $"{mode}-{seed}-{frames:00000}.ppm"));
        }
    }
    if (display.OffScreen > 0) Check(false, $"{mode} game {seed}: nothing drawn off screen ({display.OffScreen})");
    return (game, frames);
}

/// <summary>Presses Green on the frame after the computer player decides, and Yellow when a brace is held and the row is narrow.</summary>
class Pilot : IPlayerConsole
{
    private readonly StackerGame game;
    private readonly int id;
    private readonly StackBot bot;
    private bool press, brace, greenDown, yellowDown;

    public Pilot(StackerGame game, int id, Random random, float errorRate)
    {
        this.game = game;
        this.id = id;
        bot = new StackBot(random, errorRate);
    }

    /// <summary>Called after each frame is drawn: decides what to press on the next one.</summary>
    public void Look()
    {
        if (!game.Running || (id == 1 && game.TowerOf(0).Width == 64)) return;
        var t = game.TowerOf(id);
        press = bot.Decide(t, game.SeenX(id));
        brace = t.Braces > 0 && t.RowWidth < t.StartWidth / 2;
    }

    public JoystickDirection ReadJoystick() => JoystickDirection.None;

    public Buttons ReadButtons()
    {
        var buttons = Buttons.None;
        if (press && !greenDown) buttons |= Buttons.Green;
        if (brace && !yellowDown) buttons |= Buttons.Yellow;
        greenDown = (buttons & Buttons.Green) != 0;
        yellowDown = (buttons & Buttons.Yellow) != 0;
        press = brace = false;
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
