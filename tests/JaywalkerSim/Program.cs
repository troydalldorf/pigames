// Headless checks for Jaywalker, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/JaywalkerSim [games]
// Checks the street, then plays whole games through the controllers with a computer walker on each seat,
// failing loudly if anything throws, draws off the screen, or never ends. JAYWALKER_SNAP=<dir> saves frames.
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using Jaywalker;
using Jaywalker.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var holdUpMedian = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 6;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// The street.
{
    var a = new Street(7);
    var b = new Street(7);
    a.EnsureRows(400);
    b.EnsureRows(400);
    Check(Enumerable.Range(0, 400).All(i => a[i].Kind == b[i].Kind && a[i].Vehicles.Count == b[i].Vehicles.Count), "the same seed makes the same street");
    Check(Enumerable.Range(1, 11).All(k => a[k * Street.StreetRows].Checkpoint && a[k * Street.StreetRows].Safe), "every street starts with a crosswalk checkpoint");
    Check(Enumerable.Range(0, 400).Where(i => a[i].Kind == RowKind.River).All(i => a[i].Vehicles.Count >= 2), "every river row has logs");
    var longest = 0;
    var run = 0;
    for (var i = 0; i < 400; i++)
    {
        run = a[i].Safe ? 0 : run + 1;
        longest = Math.Max(longest, run);
    }
    Check(longest <= 8, $"never more than 8 hazard rows without a safe row ({longest})");
    var kinds = Enumerable.Range(0, 140).Select(i => a[i].Kind).Distinct().ToList();
    Check(new[] { RowKind.Road, RowKind.Rail, RowKind.River, RowKind.Freeway }.All(kinds.Contains), "the first four streets have roads, rails, rivers and freeways");

    // A train always gets its warning first.
    var warned = 0;
    var trains = 0;
    var c = new Street(3);
    c.EnsureRows(80);
    var rails = Enumerable.Range(0, 80).Where(i => c[i].Kind == RowKind.Rail).ToList();
    var seen = new HashSet<int>();
    var warning = new Dictionary<int, int>();
    for (var t = 0; t < 2000; t++)
    {
        foreach (var i in rails)
            if (Street.TrainComing(c[i])) warning[i] = warning.GetValueOrDefault(i) + 1;
        c.Move(0, 80, 1);
        foreach (var i in rails)
        foreach (var v in c[i].Vehicles)
            if (v.Kind == VehicleKind.Train && seen.Add(v.Id))
            {
                trains++;
                if (warning.GetValueOrDefault(i) >= 30) warned++;
                warning[i] = 0;
            }
    }
    Check(trains > 5 && warned == trains, $"every train is announced by the crossing lights ({warned} of {trains})");

    var x = new Street(11, crossfire: true);
    Check(x.Count == Street.CrossfireRows && x[0].Safe && x[15].Safe && x[8].Safe, "Crossfire's street is one screen, kerb to kerb, with a median");
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new JaywalkerGame(JaywalkerMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// One hop.
{
    double clock = 0;
    var game = new JaywalkerGame(JaywalkerMode.Solo, () => clock, new Random(1));
    var idle = new Stick(JoystickDirection.None);
    while (!game.Running) { clock += 33.4; game.HandleInput(idle); game.Update(); }
    var r = game.JayOf(0).R;
    game.HandleInput(new Stick(JoystickDirection.Up));
    for (var i = 0; i < 8; i++) { clock += 33.4; game.Update(); game.HandleInput(idle); }
    Check(Audio.PlayCount("jaywalker hop") > 0, "hopping makes a sound");
    Check(game.JayOf(0).R == r + 1, $"a push up hops one row ({r} to {game.JayOf(0).R})");
}

// Holding the stick up is no free ride: a plain hop is only 2 pixels high, so traffic hits Jay mid-hop.
{
    var reached = new List<int>();
    var causes = "";
    for (var seed = 0; seed < 12; seed++)
    {
        double clock = 0;
        var game = new JaywalkerGame(JaywalkerMode.Solo, () => clock, new Random(seed));
        var idle = new Stick(JoystickDirection.None);
        var up = new Stick(JoystickDirection.Up);
        while (!game.Running) { clock += 33.4; game.HandleInput(idle); game.Update(); }
        for (var f = 0; f < 3000 && !game.JayOf(0).Down && game.State == GameOverState.None; f++)
        {
            clock += 33.4;
            game.HandleInput(up);
            game.Update();
        }
        reached.Add(game.JayOf(0).MaxRow);
        causes += string.Concat(new[] { "SPLAT", "FLATTENED", "SPLASH", "SWEPT", "PAVED" }.Where(n => game.Count(n) > 0).Select(n => n + " "));
    }
    reached.Sort();
    Check(reached[reached.Count / 2] < 30, $"holding up dies early (rows reached before the first death: {string.Join(", ", reached)}; killed by {causes})");
}

// A whole game holding the stick up, at the cabinet's frame rate: it must not out-run a careful walker.
{
    var rows = new List<int>();
    for (var seed = 0; seed < 8; seed++)
    {
        double clock = 0;
        var game = new JaywalkerGame(JaywalkerMode.Solo, () => clock, new Random(seed));
        var up = new Stick(JoystickDirection.Up);
        for (var f = 0; f < 20000 && game.State == GameOverState.None; f++)
        {
            clock += 45;
            game.HandleInput(up);
            game.Update();
        }
        rows.Add(game.JayOf(0).MaxRow);
        Console.WriteLine($"     holding up, game {seed}: row {game.JayOf(0).MaxRow}, score {game.JayOf(0).Score}; " + string.Join(" ", new[] { "SPLAT", "FLATTENED", "SPLASH", "SWEPT", "PAVED", "SMASH" }.Where(n => game.Count(n) > 0).Select(n => $"{n.ToLower()} {game.Count(n)}")));
    }
    rows.Sort();
    holdUpMedian = rows[rows.Count / 2];
    Check(holdUpMedian < 35, $"holding up for a whole game gets nowhere much (median row {holdUpMedian}): no free run after a respawn");
}

// Whole games through the controllers.
var snapDir = Environment.GetEnvironmentVariable("JAYWALKER_SNAP");
var runs = new List<(JaywalkerMode Mode, int Seed, float Blunder)>();
var crossfireOnly = Environment.GetEnvironmentVariable("JAYWALKER_ONLY") == "crossfire";
if (!crossfireOnly) for (var i = 0; i < games; i++) runs.Add((JaywalkerMode.Solo, i, i % 2 == 0 ? 0 : 0.03f));
for (var i = 0; i < Math.Max(4, games); i++) runs.Add((JaywalkerMode.Crossfire, 50 + i, 0.02f));
var p1Wins = 0;
var p2Wins = 0;
var careful = new List<int>();
var totals = new Dictionary<string, int>();
var countNames = new[] { "SPLAT", "FLATTENED", "SPLASH", "SWEPT", "PAVED", "SKIM", "ROOF", "SMASH", "STOMP", "OVERDRIVE", "RUSH", "REVERSE", "BLACKOUT", "BUMP", "ROCKET", "CROSSED" };
foreach (var (mode, seed, blunder) in runs)
{
    var clock = 0.0;
    var game = new JaywalkerGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100), blunder), new Pilot(game, 1, new Random(seed + 200), blunder) };
    var display = new CheckingDisplay();
    var frames = 0;
    var blackout = false;
    while (game.State == GameOverState.None && frames < 30 * 60 * 30)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        frames++;
        blackout |= game.Mutator == "BLACKOUT";
        if (snapDir != null && (frames % 240 == 0 && frames <= 4800 || game.Mutator == "BLACKOUT" && frames % 40 == 0 && frames <= 9000))
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{mode}-{seed}-{frames:00000}.ppm"));
        }
    }
    foreach (var n in countNames) totals[n] = totals.GetValueOrDefault(n) + game.Count(n);
    var name = $"{mode} game {seed}{(blunder > 0 ? " (hurried)" : " (careful)")}";
    var minutes = frames * 39 / 1000.0 / 60;
    var counts = string.Join(" ", countNames.Where(n => game.Count(n) > 0).Select(n => $"{n.ToLower()} {game.Count(n)}"));
    if (mode == JaywalkerMode.Solo)
    {
        var j = game.JayOf(0);
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, row {j.MaxRow} (street {Street.StreetOf(j.MaxRow) + 1}), score {j.Score}; {counts}");
        Check(game.State == GameOverState.EndOfGame, $"{name}: the game ends properly ({game.State})");
        Check(game.FinalScore == j.Score && game.FinalScore > 0, $"{name}: the score goes to the high-score table ({game.FinalScore})");
        if (blunder == 0) careful.Add(j.MaxRow);
    }
    else
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, crossings {game.JayOf(0).Crossings}-{game.JayOf(1).Crossings}, round {game.Round + 1}; {counts}");
        Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins, $"{name}: the match ends with a winner ({game.State})");
        Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
        if (game.State == GameOverState.Player1Wins) p1Wins++;
        if (game.State == GameOverState.Player2Wins) p2Wins++;
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
}
Check(p1Wins > 0 && p2Wins > 0, $"both seats win Crossfire matches ({p1Wins}-{p2Wins}): player 2's controls work the right way round");
careful.Sort();
Check(careful.Count > 0 && careful[careful.Count / 2] >= 4 * holdUpMedian, $"a careful walker goes far beyond one holding the stick up (median {holdUpMedian})");
Check(careful.Count > 0 && careful[careful.Count / 2] >= 60, $"a careful walker gets well into the game (rows reached: {string.Join(", ", careful)})");
Console.WriteLine("     totals: " + string.Join(" ", totals.Select(kv => $"{kv.Key.ToLower()} {kv.Value}")));
foreach (var n in new[] { "SPLAT", "SPLASH", "PAVED", "SKIM", "STOMP", "OVERDRIVE", "SMASH", "RUSH", "REVERSE", "BLACKOUT", "ROCKET", "CROSSED" })
    Check(totals[n] > 0, $"{n.ToLower()} happens in play");

Check(Core.Sounds.Audio.PlayCount("jaywalker rag") > 0, "music: jaywalker rag plays");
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

class Stick : IPlayerConsole
{
    private readonly JoystickDirection direction;
    public Stick(JoystickDirection direction) => this.direction = direction;
    public JoystickDirection ReadJoystick() => direction;
    public Buttons ReadButtons() => Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

/// <summary>
/// Plays one seat through its controller: the computer walker decides, and this pushes the stick that
/// way for one frame, then lets go. Player 2 sits across the table, so their stick is the other way
/// round: to go down the screen they push away from themselves, which the stick reads as up.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly JaywalkerGame game;
    private readonly int id;
    private readonly JayBot bot;
    private bool pushed, pressed;

    public Pilot(JaywalkerGame game, int id, Random random, float blunder)
    {
        this.game = game;
        this.id = id;
        bot = new JayBot(random, blunder);
    }

    public JoystickDirection ReadJoystick()
    {
        var jay = game.JayOf(Math.Min(id, game.Street.Count > 16 ? 0 : 1));
        if (pushed || !game.Running || jay.Down || jay.Airborne || jay.Queue.Count > 0)
        {
            pushed = false;
            return JoystickDirection.None;
        }
        var move = bot.Decide(game.Street, jay, game.Wall);
        var screen = move switch
        {
            Move.Up => JoystickDirection.Up,
            Move.Down => JoystickDirection.Down,
            Move.Left => JoystickDirection.Left,
            Move.Right => JoystickDirection.Right,
            _ => JoystickDirection.None,
        };
        pushed = screen != JoystickDirection.None;
        if (id == 0) return screen;
        return screen switch
        {
            JoystickDirection.Up => JoystickDirection.Down,
            JoystickDirection.Down => JoystickDirection.Up,
            JoystickDirection.Left => JoystickDirection.Right,
            JoystickDirection.Right => JoystickDirection.Left,
            _ => JoystickDirection.None,
        };
    }

    public Buttons ReadButtons()
    {
        if (pressed || !game.Running)
        {
            pressed = false;
            return Buttons.None;
        }
        var jay = game.JayOf(Math.Min(id, game.Street.Count > 16 ? 0 : 1));
        var buttons = Buttons.None;
        if (jay.Meter >= 1) buttons |= Buttons.Yellow;
        if (bot.WantsStomp(jay, game.Wall)) buttons |= Buttons.Red;
        pressed = buttons != Buttons.None;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
