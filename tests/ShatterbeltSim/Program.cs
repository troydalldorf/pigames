// Headless checks for Shatterbelt, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/ShatterbeltSim [games]
// Checks the sector table, each rock's rules on a hand-built field, the clock, that a computer
// pilot clears the sectors, then plays whole 1P, co-op and duel games through the controllers,
// failing loudly if anything throws, draws off the screen, runs too bright, or never ends.
// SHATTERBELT_SNAP=<dir> saves frames.
using System.Drawing;
using Core;
using Core.Display;
using Shatterbelt;
using Shatterbelt.Bits;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 3;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- The sector table ----------
{
    var specials = Enumerable.Range(1, 16).Where(n => Sector.Get(n).Special != Special.None).Select(n => $"{n}:{Sector.Get(n).Special}").ToList();
    Check(string.Join(" ", specials) == "4:Volatile 8:Mother 12:Well 16:Eclipse", $"every fourth sector is special ({string.Join(" ", specials)})");
    var speeds = Enumerable.Range(1, 16).Select(n => Sector.Get(n).Speed).ToList();
    Check(speeds.Zip(speeds.Skip(1)).All(p => p.Second > p.First), "rocks get faster sector by sector");
    var loop = Sector.Get(17).Speed / Sector.Get(1).Speed;
    Check(Math.Abs(loop - 1.15f) < 0.01f && Sector.Get(20).Special == Special.Volatile, $"after 16 the cycle repeats about 15% faster (x{loop:0.00})");
}

// ---------- Rules on a hand-built field ----------
Field Bare(FieldMode mode = FieldMode.Solo, int sector = 1)
{
    var f = new Field(mode, new Random(1));
    f.Load(Sector.Get(sector));
    f.Rocks.Clear();
    f.Ores.Clear();
    var s = f.Ships[0];
    (s.X, s.Y, s.Vx, s.Vy, s.Heading, s.Inv) = (32, 40, 0, 0, 12, 0);
    return f;
}
Rock Place(Field f, float x, float y, int tier, Mat mat)
{
    var r = f.MakeRock(x, y, tier, mat, 0, 0);
    r.Spin = 0;
    f.Rocks.Add(r);
    return r;
}
var none = new[] { new ShipInput(), new ShipInput() };
var fire = new[] { new ShipInput { FirePressed = true }, new ShipInput() };
void Run(Field f, int ticks) { for (var i = 0; i < ticks; i++) f.Step(none); }

{
    var f = Bare();
    Place(f, 32, 22, 3, Mat.Stone);
    f.Step(fire);
    Run(f, 30);
    Check(f.Rocks.Count == 2 && f.Rocks.All(r => r.Tier == 2 && r.Mat == Mat.Stone) && f.Ores.Count >= 3 && f.Ships[0].Score == 20,
        $"a shot splits a big stone into two middle ones and sheds ore ({f.Rocks.Count} rocks, {f.Ores.Count} ore, {f.Ships[0].Score} points)");

    f = Bare();
    var iron = Place(f, 32, 26, 1, Mat.Iron);
    var survived = new List<bool>();
    for (var shot = 0; shot < 3; shot++)
    {
        f.Ships[0].Cool = 0;
        f.Step(fire);
        Run(f, 20);
        survived.Add(f.Rocks.Contains(iron));
        if (shot == 0) Check(iron.Vy < -0.01f && iron.Heat > 0, $"a hit knocks iron back and heats it (vy {iron.Vy:0.000}, heat {iron.Heat:0.0})");
        iron.Vx = iron.Vy = 0;
        (iron.X, iron.Y) = (32, 26);
    }
    Check(survived.SequenceEqual(new[] { true, true, false }), $"iron takes three hits ({string.Join(",", survived)})");

    f = Bare();
    Place(f, 32, 22, 3, Mat.Ice);
    f.Step(fire);
    Run(f, 30);
    var shards = f.Rocks.Count;
    Check(shards == 3 && f.Rocks.All(r => r.Melt > 0), $"ice shatters into three melting shards ({shards})");
    Run(f, 500);
    Check(f.Rocks.Count == 0, $"and they melt away ({f.Rocks.Count} left)");

    f = Bare();
    Place(f, 32, 24, 2, Mat.Volt);
    Place(f, 22, 18, 2, Mat.Volt);
    Place(f, 12, 12, 2, Mat.Volt);
    Place(f, 50, 50, 3, Mat.Stone);
    var chains = 0;
    f.Step(fire);
    for (var i = 0; i < 80; i++) { f.Step(none); chains += f.Events.Count(e => e.Kind == FxKind.Chain); }
    Check(f.Rocks.Count(r => r.Mat == Mat.Volt) == 0 && chains >= 2 && f.Rocks.Count == 1,
        $"one volatile hit sets off the chain, and leaves the stone alone ({f.Rocks.Count(r => r.Mat == Mat.Volt)} volatile left, {chains} chain bolts)");

    f = Bare();
    var most = 0;
    var held = new[] { new ShipInput { Fire = true } };
    for (var i = 0; i < 200; i++) { f.Step(held); most = Math.Max(most, f.ShotsInFlight(0)); }
    Check(most == Field.MaxShots, $"holding Green keeps at most {Field.MaxShots} shots in flight ({most})");

    f = Bare();
    for (var i = 0; i < Field.OreFull; i++) f.Ores.Add(new Ore { X = 32 + i % 3 - 1, Y = 40, Life = 100 });
    Run(f, 5);
    Check(f.Ships[0].BreakerReady, $"twelve ore fill the meter ({f.Ships[0].Ore})");
    for (var i = 0; i < 6; i++) Place(f, 32 + MathF.Cos(i) * 14, 40 + MathF.Sin(i) * 14, 1, Mat.Stone);
    Place(f, 32, 12, 3, Mat.Stone);
    f.Ships[0].Inv = 999;
    f.Step(new[] { new ShipInput { Breaker = true } });
    Run(f, 40);
    Check(f.Ships[0].Ore == 0 && f.Rocks.Count(r => r.Tier == 1) == 0 && f.Rocks.Count(r => r.Tier == 2) == 2,
        $"the breaker shatters small rocks and splits big ones ({f.Rocks.Count(r => r.Tier == 1)} small left, {f.Rocks.Count(r => r.Tier == 2)} middle)");

    f = Bare();
    for (var i = 0; i < 3; i++) Place(f, 32, 34 - i * 4, 1, Mat.Stone);
    for (var i = 0; i < 40; i++) f.Step(new[] { new ShipInput { Fire = true } });
    Check(f.Ships[0].Heat == 3 && f.Ships[0].Score == 100 + 200 + 300 + 5 * f.Ships[0].Ore,
        $"quick breaks build heat: x1, x2, x3 ({f.Ships[0].Heat}, {f.Ships[0].Score} points)");

    f = Bare(sector: 8);
    var m = f.Mother!;
    (m.X, m.Y, m.Vx, m.Vy, m.Spin) = (32, 14, 0, 0, 0);
    f.Rocks.Clear();
    var aim = f.Ships[0];
    var plates = m.Plate.Sum();
    for (var i = 0; i < 200; i++) f.Step(new[] { new ShipInput { Fire = true } });
    Check(m.Plate.Sum() < plates && m.Core < m.CoreMax, $"shots break the plates in the way, then reach the core ({plates} to {m.Plate.Sum()} plate hp, core {m.Core}/{m.CoreMax})");
    for (var i = 0; i < 2000 && f.Mother != null; i++) { aim.Inv = 99; f.Step(new[] { new ShipInput { Fire = true } }); }
    Check(f.Mother == null && f.Rocks.Count >= 4, $"the core falls and the mother rock breaks up ({f.Rocks.Count} rocks)");

    f = Bare(FieldMode.Coop);
    var (a, b) = (f.Ships[0], f.Ships[1]);
    (b.X, b.Y, b.Inv) = (10, 10, 0);
    f.Hurt(b);
    Run(f, 10);
    (a.X, a.Y) = (10, 10);
    Run(f, 2);
    Check(b.Alive && f.TeamLives == Field.CoopLives, $"co-op: flying through a partner's beacon brings them back for free ({b.Alive}, {f.TeamLives} lives)");
    b.Inv = 0;
    f.Hurt(b);
    a.X = 40;
    Run(f, Field.BeaconTicks + Field.RespawnTicks + 300);
    Check(b.Alive && f.TeamLives == Field.CoopLives - 1, $"co-op: a beacon left to expire costs a shared life ({b.Alive}, {f.TeamLives} lives)");

    f = Bare(FieldMode.Duel);
    (a, b) = (f.Ships[0], f.Ships[1]);
    f.Rocks.Clear();
    (b.X, b.Y, b.Inv) = (32, 20, 0);
    f.Step(fire);
    Run(f, 30);
    var shieldHeld = a.Kills == 0 && b.Alive && !b.Shield;
    b.Inv = 0;
    a.Cool = 0;
    f.Step(fire);
    Run(f, 30);
    Check(shieldHeld && a.Kills == 1 && !b.Alive, $"duel: the first hit takes the shield, the second scores a kill ({shieldHeld}, {a.Kills})");

    f = Bare(sector: 12);
    f.Rocks.Clear();
    Place(f, 32, 20, 2, Mat.Stone);
    f.Ships[0].Inv = 9999;
    Run(f, 1200);
    Check(f.Swallowed == 1, $"the gravity well swallows a rock that drifts in ({f.Swallowed})");
}

// ---------- Speed: ticks follow the clock, not the frame count ----------
{
    double clock = 0;
    var game = new ShatterbeltGame(ShatterbeltMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// ---------- A computer pilot clears the sectors ----------
{
    var report = new List<string>();
    var lostEarly = 0;
    const int seeds = 5;
    for (var n = 1; n <= 16; n++)
    {
        int cleared = 0, deaths = 0;
        var secs = 0.0;
        for (var seed = 0; seed < seeds; seed++)
        {
            var f = new Field(FieldMode.Solo, new Random(seed * 31 + n));
            f.Ships[0].Lives = 99;
            f.Load(Sector.Get(n));
            var bot = new Bot(new Random(seed));
            var t = 0;
            for (; t < 60 * 60 * 3 && !f.Cleared; t++)
            {
                f.Step(new[] { bot.Decide(f, 0) });
                deaths += f.Events.Count(e => e.Kind == FxKind.ShipDown);
            }
            if (f.Cleared) { cleared++; secs += t / 60.0; }
        }
        if (n <= 8) lostEarly += seeds - cleared;
        report.Add($"{n}:{cleared}/{seeds}" + (cleared > 0 ? $"@{secs / cleared:0}s" : "") + $" d{deaths}");
    }
    Console.WriteLine($"     sectors (cleared/tries @ mean time, deaths): {string.Join("  ", report)}");
    Check(lostEarly <= 8 * seeds / 5, $"the bot clears sectors 1-8 at least 80% of the time ({lostEarly} lost of {8 * seeds})");
}

// ---------- What kills ships in the duel ----------
{
    int byShot = 0, byRock = 0, byBlast = 0, other = 0, ticks = 0;
    var seatDeaths = new int[2];
    for (var seed = 0; seed < 6; seed++)
    {
        var f = new Field(FieldMode.Duel, new Random(seed));
        f.Load(Sector.Get(1));
        var bots = new[] { new Bot(new Random(seed + 1), 0.1f), new Bot(new Random(seed + 2), 0.1f) };
        for (var t = 0; t < 60 * 60 * 10 && !f.Over; t++, ticks++)
        {
            var before = f.Shots.Select(s => (s.Owner, s.X, s.Y)).ToList();
            f.Step(new[] { bots[0].Decide(f, 0), bots[1].Decide(f, 1) });
            foreach (var e in f.Events.Where(e => e.Kind == FxKind.ShipDown))
            {
                seatDeaths[e.Owner]++;
                if (f.Rocks.Any(r => Field.Dist(r.X, r.Y, e.X, e.Y) < r.HitR + 2)) byRock++;
                else if (f.Waves.Any(w => !w.Breaker)) byBlast++;
                else if (before.Any(s => s.Owner != e.Owner && Field.Dist(s.X, s.Y, e.X, e.Y) < 3.5f)) byShot++;
                else other++;
            }
        }
    }
    Console.WriteLine($"     duel deaths over {ticks / 3600.0:0.0} min: shots {byShot}, rocks {byRock}, blasts {byBlast}, other {other}; seat 1 died {seatDeaths[0]}, seat 2 {seatDeaths[1]}");
}

// ---------- Whole games through the controllers ----------
var snapDir = Environment.GetEnvironmentVariable("SHATTERBELT_SNAP");
var runs = new List<(ShatterbeltMode Mode, int Seed)>();
for (var i = 0; i < games; i++) runs.Add((ShatterbeltMode.Solo, i));
for (var i = 0; i < 2; i++) runs.Add((ShatterbeltMode.Coop, 20 + i));
for (var i = 0; i < Math.Max(8, games + 5); i++) runs.Add((ShatterbeltMode.Duel, 50 + i));
int p1Wins = 0, p2Wins = 0;
var duelMinutes = new List<double>();
foreach (var (mode, seed) in runs)
{
    var clock = 0.0;
    var game = new ShatterbeltGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100)), new Pilot(game, 1, new Random(seed + 200)) };
    var display = new CheckingDisplay();
    var light = new PixelDisplay();
    int frames = 0, samples = 0;
    var level = 0.0;
    var specials = new HashSet<Special>();
    while (game.State == GameOverState.None && frames < 30 * 60 * 40)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        specials.Add(game.Field.Sector.Special);
        frames++;
        if (frames % 30 == 0)
        {
            game.Draw(light);
            level += light.Level();
            samples++;
        }
        if (snapDir != null && frames % 120 == 0 && frames <= 30 * 60 * 8)
        {
            Directory.CreateDirectory(snapDir);
            light.Save(Path.Combine(snapDir, $"{mode}-{seed}-{frames:00000}.ppm"));
        }
    }
    var name = $"{mode} game {seed}";
    var minutes = clock / 60000;
    var mean = level / Math.Max(1, samples);
    if (mode == ShatterbeltMode.Duel)
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, kills {game.Field.Ships[0].Kills}-{game.Field.Ships[1].Kills}, mean level {mean:0.0}");
        Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins or GameOverState.Draw, $"{name}: the match ends with a result ({game.State})");
        Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
        duelMinutes.Add(minutes);
        if (game.State == GameOverState.Player1Wins) p1Wins++;
        if (game.State == GameOverState.Player2Wins) p2Wins++;
    }
    else
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, sector {game.SectorNumber}, cleared {game.SectorsCleared}, score {game.FinalScore}, saw {string.Join("/", specials)}, mean level {mean:0.0}");
        Check(game.State == GameOverState.EndOfGame || frames >= 30 * 60 * 40, $"{name}: the game ends properly or is still going strong at 40 min ({game.State})");
        Check(game.FinalScore > 0 && game.SectorsCleared > 0, $"{name}: sectors are cleared and the score goes to the table ({game.FinalScore})");
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
    Check(mean < 30, $"{name}: the panel stays dim on average ({mean:0.0}/255)");
}
var avgDuel = duelMinutes.Average();
Check(avgDuel is > 1 and < 6, $"duels last a few minutes ({avgDuel:0.0} min on average)");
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
            SetPixel(x + i, y + j, fillColor ?? color);
    }

    /// <summary>The mean of every channel of every pixel, 0..255.</summary>
    public double Level()
    {
        double sum = 0;
        foreach (var c in pixels) sum += (c.R + c.G + c.B) / 3.0;
        return sum / 4096;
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
/// Flies one ship through its controller like a decent but fallible person: the computer pilot
/// decides, and this holds the stick and presses the buttons (Blue and Red as fresh presses).
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly ShatterbeltGame game;
    private readonly int id;
    private readonly Bot bot;
    private ShipInput plan;
    private bool blue, red;

    public Pilot(ShatterbeltGame game, int id, Random random)
    {
        this.game = game;
        this.id = id;
        bot = new Bot(random, blunderRate: 0.1f);
    }

    public JoystickDirection ReadJoystick()
    {
        if (id >= game.Field.Ships.Length)
        {
            plan = default;
            return JoystickDirection.None;
        }
        plan = bot.Decide(game.Field, id);
        var dir = JoystickDirection.None;
        if (plan.Turn < 0) dir |= JoystickDirection.Left;
        if (plan.Turn > 0) dir |= JoystickDirection.Right;
        if (plan.Thrust) dir |= JoystickDirection.Up;
        return dir;
    }

    public Buttons ReadButtons()
    {
        blue = plan.Blink && !blue;
        red = plan.Breaker && !red;
        var buttons = Buttons.None;
        if (plan.Fire) buttons |= Buttons.Green;
        if (blue) buttons |= Buttons.Blue;
        if (red) buttons |= Buttons.Red;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
