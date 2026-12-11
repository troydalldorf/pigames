// Headless checks for Breachline, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/BreachlineSim [games]
// Checks the sector table and maps, the rules on hand-built situations, then plays whole solo,
// co-op and Firefight games through the controllers with computer soldiers, failing loudly if
// anything throws, draws off the screen, runs too bright, or never ends.
// BREACHLINE_SNAP=<dir> saves frames as PPM.
using System.Drawing;
using Core;
using Core.Display;
using Breachline;
using Breachline.Bits;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 4;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- The sector table and maps ----------
{
    var names = string.Join("/", Sector.All.Select(s => s.Name));
    Check(names == "GREEN FORD/FUEL YARD/NIGHT GORGE/IRON GATE", $"four sectors in order ({names})");
    Check(Sector.All.Count(s => s.Night) == 1 && Sector.All[2].Night, "only Night Gorge is dark");
    Check(Sector.All.Count(s => s.HasTrack) == 1 && Sector.All[1].HasTrack, "the half-track waits in Fuel Yard");
    Check(Sector.All.Count(s => s.HasGate) == 1 && Sector.All[3].HasGate, "the gate ends the run");

    foreach (var sec in Sector.All)
    {
        var a = new Field(FieldMode.Coop, new Random(1));
        a.LoadSector(sec.Index);
        var b = new Field(FieldMode.Solo, new Random(99));
        b.LoadSector(sec.Index);
        Check(a.Grid.SequenceEqual(b.Grid), $"{sec.Name}: the map is the same every run");

        // Flood the places a soldier fits, from the start, and see how far it reaches.
        var goal = a.Gate != null ? a.Gate.X - 3 : a.Length - 14;
        var seen = new bool[a.Length * 64];
        var queue = new Queue<(int X, int Y)>();
        var start = a.Soldiers[0];
        queue.Enqueue(((int)start.X, (int)start.Y));
        var far = 0;
        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            if (x < 1 || x >= a.Length - 1 || y < 2 || y > 61 || seen[x * 64 + y] || !a.BodyFree(x + 0.5f, y + 0.5f)) continue;
            seen[x * 64 + y] = true;
            far = Math.Max(far, x);
            queue.Enqueue((x + 1, y)); queue.Enqueue((x - 1, y)); queue.Enqueue((x, y + 1)); queue.Enqueue((x, y - 1));
        }
        Check(far >= goal, $"{sec.Name}: a soldier can walk from the start to the end ({far} of {goal})");
        Check(a.Rivers.All(r => Enumerable.Range(r.B, 8).All(y => a.At(r.X + 2, y) == Cell.Bridge)), $"{sec.Name}: every river has an 8-row bridge ({a.Rivers.Count} rivers)");
        Check(a.Bunkers.All(bk => a.Rivers.All(r => bk.X + 7 <= r.X - 12 || bk.X >= r.X + r.W + 18)), $"{sec.Name}: no bunker covers a bridge");
    }
}

// ---------- Rules on hand-built situations ----------
Field Bare(FieldMode mode = FieldMode.Solo, int sector = 0)
{
    var f = new Field(mode, new Random(1));
    f.LoadSector(sector);
    f.Enemies.Clear();
    foreach (var s in f.Soldiers) s.Inv = 0;
    return f;
}
SoldierInput[] Idle(Field f) => new SoldierInput[f.Soldiers.Length];
void Run(Field f, int ticks, SoldierInput[]? inp = null) { for (var i = 0; i < ticks; i++) f.Step(inp ?? Idle(f)); }
// Keeps the spawner quiet while a rule is checked.
void Hush(Field f) { f.Enemies.RemoveAll(e => e.Kind is EnemyKind.Rifle or EnemyKind.Grenadier or EnemyKind.Jeep); }
void RunQuiet(Field f, int ticks, SoldierInput[]? inp = null) { for (var i = 0; i < ticks; i++) { Hush(f); f.Step(inp ?? Idle(f)); } }

{
    var f = Bare();
    var s = f.Soldiers[0];
    (s.X, s.Y, s.Fx, s.Fy) = (20.5f, 30.5f, 1, 0);
    var e = new Enemy { Kind = EnemyKind.Rifle, X = 40.5f, Y = 30.5f, Cool = 999, Keep = 99 };
    f.Enemies.Add(e);
    var fire = new[] { new SoldierInput { Fire = true } };
    for (var i = 0; i < 40 && f.Enemies.Contains(e); i++) f.Step(fire);
    Check(!f.Enemies.Contains(e) && s.Score == 100, $"a burst of fire kills a rifleman for 100 ({s.Score})");
    Check(s.Fx == 1 && s.Fy == 0, "holding fire keeps the facing");
    var strafe = new[] { new SoldierInput { Fire = true, Dy = 1 } };
    Run(f, 10, strafe);
    Check(s.Fx == 1 && s.Fy == 0 && s.Y > 32, $"moving while firing strafes ({s.Fx},{s.Fy} at y {s.Y:0.0})");
}

{
    var f = Bare();
    var bk = f.Bunkers.First();
    f.Cam = Math.Max(0, bk.X - 30);
    var s = f.Soldiers[0];
    var (bx, by) = (bk.X + 3.5f, bk.Y + 3f);
    var ty = bk.Top ? by + 18 : by - 18;
    (s.X, s.Y) = f.FindFree(bx, ty);
    (s.Fx, s.Fy) = (0, bk.Top ? -1 : 1);
    var shoot = new[] { new SoldierInput { Fire = true } };
    RunQuiet(f, 90, shoot);
    Check(bk.Alive, "bullets don't hurt a bunker");
    (s.X, s.Y) = (bx, ty);
    s.GrenadeCool = 0;
    var before = s.Grenades;
    f.Step(new[] { new SoldierInput { Grenade = true } });
    RunQuiet(f, Field.GrenadeFlight + 2);
    Check(!bk.Alive && s.Grenades == before - 1 && s.Score >= 500, $"one grenade on target levels a bunker for 500 (alive {bk.Alive}, score {s.Score})");
    Check(f.At(bk.X + 3, bk.Y + 3) == Cell.Open, "the rubble can be walked over");
}

{
    var f = Bare();
    var c = f.Cages.First();
    f.Cam = Math.Max(0, c.X - 30);
    var s = f.Soldiers[0];
    (s.X, s.Y, s.Fx, s.Fy) = (c.X - 5.5f, c.Y + 2.5f, 1, 0);
    RunQuiet(f, 40, new[] { new SoldierInput { Fire = true } });
    Check(c.Open && s.Score >= 1000 && f.Pows.Count == 1, $"shooting a cage frees the prisoner for 1000 (open {c.Open}, {s.Score})");
    Check(s.Spread > 0, "the first prisoner leaves a spread gun");
}

{
    var f = Bare(FieldMode.Coop);
    var (a, b) = (f.Soldiers[0], f.Soldiers[1]);
    (a.X, a.Y, b.X, b.Y) = (20.5f, 30.5f, 40.5f, 30.5f);
    f.Hurt(a, -1);
    Check(a.Down > 0 && a.Lives == 3, "in co-op a hit puts you down without costing a life yet");
    RunQuiet(f, 20);
    Check(a.Revive == 0, "nobody near: no revive");
    (b.X, b.Y) = (24.5f, 30.5f);
    RunQuiet(f, Field.ReviveTicks + 2);
    Check(a.Down == 0 && a.Lives == 3 && a.Inv > 0, $"standing beside a downed partner gets them up (down {a.Down}, lives {a.Lives})");
    (b.X, b.Y) = (50.5f, 50.5f);
    a.Inv = 0;
    f.Hurt(a, -1);
    RunQuiet(f, Field.DownTicks + 2);
    Check(a.Down == 0 && a.Lives == 2 && !a.Out, $"left too long, you lose a life and come back ({a.Lives})");
}

{
    var f = Bare();
    var s = f.Soldiers[0];
    f.Hurt(s, -1);
    Check(s.Lives == 2 && s.Down == 0 && s.Inv > 0, "solo: a hit costs a life at once");
    s.Inv = 0;
    s.Armour = 1;
    f.Hurt(s, -1);
    Check(s.Lives == 2 && s.Armour == 0, "armour takes one hit for you");
    s.Inv = 0;
    f.Hurt(s, -1);
    s.Inv = 0;
    f.Hurt(s, -1);
    Run(f, 1);
    Check(s.Out && f.Over, "the last life ends the run");
    var g = Bare();
    g.Soldiers[0].Score = 10_000;
    Run(g, 1);
    Check(g.Soldiers[0].Lives == 4, $"10,000 points earns an extra life ({g.Soldiers[0].Lives})");
}

{
    var f = Bare(FieldMode.Coop, 1);
    var v = f.Vehicle!;
    f.Cam = v.X - 30;
    var (a, b) = (f.Soldiers[0], f.Soldiers[1]);
    (a.X, a.Y) = f.FindFree(v.X, v.Y - 6);
    (b.X, b.Y) = f.FindFree(v.X, v.Y + 6);
    var act = new[] { new SoldierInput { Action = true }, new SoldierInput() };
    f.Step(act);
    f.Step(new[] { new SoldierInput(), new SoldierInput { Action = true } });
    Check(v.Driver == 0 && v.Gunner == 1 && a.Riding == v && b.Riding == v, "the first in drives, the second takes the turret");
    var x0 = v.X;
    var drive = new[] { new SoldierInput { Dx = 1 }, new SoldierInput { Dx = 1, Dy = -1, Fire = true } };
    RunQuiet(f, 60, drive);
    Check(v.X > x0 + 10 && v.Fuel < 1 && f.Soldiers.All(s => s.X == v.X), $"the driver drives, burning fuel, and the crew ride along ({v.X - x0:0.0} px, fuel {v.Fuel:0.00})");
    Check(MathF.Abs(v.Turret - (-MathF.PI / 4)) < 0.1f, $"the gunner turns the turret with the stick ({v.Turret:0.00})");
    var bag = new Bag { X = (int)v.X + 6, Y = (int)v.Y - 1, W = 2, H = 3 };
    for (var i = 0; i < 2; i++) for (var j = 0; j < 3; j++) f.Grid[(bag.X + i) * 64 + bag.Y + j] = Cell.Bag;
    f.Bags.Add(bag);
    RunQuiet(f, 40, drive);
    Check(!bag.Alive && f.At(bag.X, bag.Y) == Cell.Open, "it rolls straight over sandbags");
    v.Fuel = 0.001f;
    RunQuiet(f, 3, drive);
    Check(v.Burn > 0, "out of fuel, it starts to burn");
    RunQuiet(f, Field.BurnTicks + 2, drive);
    Check(v.Dead && a.Riding == null && (a.Down > 0 || a.Lives < 3), "stay aboard till it blows and you're hurt");
}

{
    var f = Bare(FieldMode.Solo, 3);
    var g = f.Gate!;
    f.Cam = g.X - 44;
    var s = f.Soldiers[0];
    Check(!f.BodyFree(g.X + 2, 32), "the gate is shut to start with");
    g.GunHp = 40;
    foreach (var p in g.Ports) p.Hp = 1;
    g.Ports[0].Hp = 0;
    (s.X, s.Y, s.Fx, s.Fy) = (g.X - 12.5f, 21.5f, 1, 0);
    s.Inv = 9999;
    RunQuiet(f, 30, new[] { new SoldierInput { Fire = true } });
    Check(!g.Ports[1].Alive && !g.Open, "a port goes down; the gate holds while others stand");
    foreach (var p in g.Ports) p.Hp = 0;
    RunQuiet(f, 2);
    Check(g.Open && f.BodyFree(g.X + 2.5f, 31.5f), "with every port down the gate opens");
    (s.X, s.Y) = (g.X + 2.5f, 32.5f);
    RunQuiet(f, 60, new[] { new SoldierInput { Fire = true } });
    Check(g.GunHp < 40, $"once it's open the gun can be hurt ({g.GunHp})");
    g.GunHp = 1;
    RunQuiet(f, 20, new[] { new SoldierInput { Fire = true } });
    Check(f.Won && s.Score >= 5000, "the gun's fall wins the run");
}

{
    var f = new Field(FieldMode.Versus, new Random(3));
    f.LoadArena(0);
    var (a, b) = (f.Soldiers[0], f.Soldiers[1]);
    a.Inv = b.Inv = 0;
    Check(a.Armour == 1 && b.Armour == 1, "Firefight lives start with armour");
    var symmetric = true;
    for (var x = 0; x < 64; x++) for (var y = 0; y < 64; y++) if (f.At(x, y) != f.At(63 - x, 63 - y)) symmetric = false;
    Check(symmetric, "the arena is the same turned round");
    f.Hurt(b, 0);
    b.Inv = 0;
    f.Hurt(b, 0);
    Check(a.Kills == 1 && b.Down > 0, "two hits take a life and score a kill");
    a.Kills = 5;
    Run(f, 1);
    Check(f.Over, "five kills ends the match");
}

{
    // The camera only goes forward and never leaves anyone behind.
    var f = new Field(FieldMode.Coop, new Random(5));
    f.LoadSector(0);
    var bots = new[] { new Bot(new Random(1)), new Bot(new Random(2)) };
    var inp = new SoldierInput[2];
    var back = false;
    var behind = false;
    var last = 0f;
    for (var t = 0; t < 60 * 90; t++)
    {
        for (var i = 0; i < 2; i++) inp[i] = bots[i].Decide(f, i);
        f.Step(inp);
        if (f.Cam < last) back = true;
        last = f.Cam;
        if (f.Soldiers.Any(s => !s.Out && s.X < f.Cam + 1)) behind = true;
    }
    Check(!back && !behind && f.Cam > 200, $"the camera only moves forward and keeps both soldiers on screen (cam {f.Cam:0})");
}

// ---------- Whole games through the controllers ----------
var snapDir = Environment.GetEnvironmentVariable("BREACHLINE_SNAP");
var runs = new List<(BreachlineMode Mode, int Seed)>();
for (var i = 0; i < games; i++) runs.Add((BreachlineMode.Coop, i));
for (var i = 0; i < games; i++) runs.Add((BreachlineMode.Solo, 10 + i));
for (var i = 0; i < Math.Max(6, games + 2); i++) runs.Add((BreachlineMode.Firefight, 50 + i));
int p1Wins = 0, p2Wins = 0, coopWins = 0, coopRuns = 0;
var fightMinutes = new List<double>();
var runMinutes = new List<double>();
var sectorLevels = new Dictionary<int, List<double>>();
foreach (var (mode, seed) in runs)
{
    var clock = 0.0;
    var game = new BreachlineGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100)), new Pilot(game, 1, new Random(seed + 200)) };
    var display = new CheckingDisplay();
    var light = new PixelDisplay();
    var frames = 0;
    var levels = new Dictionary<int, (double Sum, int N)>();
    var boarded = false;
    while (game.State == GameOverState.None && frames < 60 * 60 * 30)
    {
        // The box reads the controllers every frame at about 60 a second; so does this.
        clock += 16 + frames % 3 * 0.5;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        frames++;
        if (game.Field.Soldiers.Any(s => s.Riding != null)) boarded = true;
        if (frames % 60 == 0)
        {
            game.Draw(light);
            var key = game.SectorIndex;
            var (sum, n) = levels.GetValueOrDefault(key);
            levels[key] = (sum + light.Level(), n + 1);
        }
        if (snapDir != null && frames % 300 == 0 && frames <= 60 * 60 * 12)
        {
            Directory.CreateDirectory(snapDir);
            light.Save(Path.Combine(snapDir, $"{mode}-{seed}-{frames:00000}.ppm"));
        }
    }
    var name = $"{mode} game {seed}";
    var minutes = clock / 60000;
    var levelText = string.Join(" ", levels.OrderBy(k => k.Key).Select(k => $"{(k.Key < 0 ? "arena" : Sector.All[k.Key].Name.Split(' ')[0].ToLower())} {k.Value.Sum / k.Value.N:0.0}"));
    foreach (var (k, v) in levels) { if (!sectorLevels.ContainsKey(k)) sectorLevels[k] = new(); sectorLevels[k].Add(v.Sum / v.N); }
    if (mode == BreachlineMode.Firefight)
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, kills {game.Field.Soldiers[0].Kills}-{game.Field.Soldiers[1].Kills}, level {levelText}");
        Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins, $"{name}: the match ends with a winner ({game.State})");
        Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
        fightMinutes.Add(minutes);
        if (game.State == GameOverState.Player1Wins) p1Wins++;
        if (game.State == GameOverState.Player2Wins) p2Wins++;
    }
    else
    {
        var won = game.State is GameOverState.TeamWins or GameOverState.Player1Wins;
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, reached {Sector.All[Math.Max(0, game.SectorIndex)].Name}, cleared {game.SectorsCleared}, score {game.FinalScore}, rode {boarded}, level {levelText}");
        Check(game.State != GameOverState.None, $"{name}: the run ends ({game.State})");
        Check(game.FinalScore > 0, $"{name}: the score goes to the table ({game.FinalScore})");
        if (mode == BreachlineMode.Coop)
        {
            Check(game.State is GameOverState.TeamWins or GameOverState.EndOfGame, $"{name}: co-op ends as a team win or game over");
            coopRuns++;
            if (won) { coopWins++; runMinutes.Add(minutes); }
        }
        else Check(game.State is GameOverState.Player1Wins or GameOverState.EndOfGame, $"{name}: solo ends as a win or game over");
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
}
foreach (var (k, v) in sectorLevels.OrderBy(k => k.Key))
{
    var label = k < 0 ? "Firefight arenas" : Sector.All[k].Name;
    Check(v.Max() < 25, $"{label}: the panel stays under 25/255 on average (worst game {v.Max():0.0})");
}
Check(fightMinutes.Average() is > 0.7 and < 5, $"Firefight matches last a minute or more ({fightMinutes.Average():0.0} min on average)");
Check(p1Wins > 0 && p2Wins > 0, $"both seats win Firefight matches ({p1Wins}-{p2Wins})");
Check(coopWins > 0, $"a pair of computer soldiers can take the gate ({coopWins} of {coopRuns})");
if (runMinutes.Count > 0) Console.WriteLine($"     a won co-op run took {runMinutes.Average():0.0} min on average");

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
/// Plays one seat through its controller like a decent but fallible person: the bot decides, and
/// this holds the stick and presses the buttons (Green and Blue as fresh presses). The far seat's
/// stick is reported the way that player would push it; the game turns it round.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly BreachlineGame game;
    private readonly int id;
    private readonly Bot bot;
    private SoldierInput plan;
    private bool green, blue;

    public Pilot(BreachlineGame game, int id, Random random)
    {
        this.game = game;
        this.id = id;
        bot = new Bot(random, blunder: 0.1f);
    }

    public JoystickDirection ReadJoystick()
    {
        if (id >= game.Field.Soldiers.Length)
        {
            plan = default;
            return JoystickDirection.None;
        }
        plan = bot.Decide(game.Field, id);
        int dx = plan.Dx, dy = plan.Dy;
        if (id == 1) (dx, dy) = (-dx, -dy);
        var dir = JoystickDirection.None;
        if (dx < 0) dir |= JoystickDirection.Left;
        if (dx > 0) dir |= JoystickDirection.Right;
        if (dy < 0) dir |= JoystickDirection.Up;
        if (dy > 0) dir |= JoystickDirection.Down;
        return dir;
    }

    public Buttons ReadButtons()
    {
        green = plan.Grenade && !green;
        blue = plan.Action && !blue;
        var buttons = Buttons.None;
        if (plan.Fire) buttons |= Buttons.Red;
        if (green) buttons |= Buttons.Green;
        if (blue) buttons |= Buttons.Blue;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
