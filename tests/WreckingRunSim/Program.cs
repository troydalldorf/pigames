// Headless checks for Wrecking Run, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/WreckingRunSim [games]
// Checks the rules on hand-built situations, then plays whole solo and co-op games through the
// controllers with computer drivers, failing loudly if anything throws, draws off the screen, runs
// too bright, or never ends. WRECKING_SNAP=<dir> saves frames as PPM.
using System.Drawing;
using Core;
using Core.Display;
using WreckingRun;
using WreckingRun.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off");
var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 6;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- Rules on hand-built situations ----------
Yard Bare(int raid = 0, bool solo = false)
{
    var y = new Yard(solo, new Random(1), raid);
    y.Foes.Clear();
    foreach (var d in y.Drivers) d.Inv = 0;
    return y;
}
void Run(Yard y, int ticks, DriverInput a = default, DriverInput b = default)
{
    var held = new[] { a, b };
    for (var i = 0; i < ticks; i++)
    {
        y.Foes.RemoveAll(f => f.Kind == FoeKind.Troop && f.X < 21.5f && f.Y is < 14 or > 49);
        y.Step(held);
        held[0].Charge = held[1].Charge = held[0].Swap = held[1].Swap = false;
    }
}
var down = MathF.PI / 2;
void Place(Yard y, int id, float x, float row, float aim) { var d = y.Drivers[id]; (d.X, d.Y, d.Aim) = (x, y.Row((int)row), y.Flipped ? -aim : aim); }
var fire = new DriverInput { Fire = true };

for (var raid = 0; raid < 2; raid++)
{
    var name = raid == 0 ? "the base" : "the mirrored base";
    var y = Bare(raid);
    Check(y.Drivers.All(d => y.Fits(d.X, d.Y, 2)), $"{name}: both buggies start in the clear");
    Place(y, 0, 41, 21, down);
    var chimney = y[BuildingKind.Chimney];
    Run(y, 900, fire);
    Check(chimney.Dead && y.Won, $"{name}: breaking the chimney's east posts drops it on the radar");

    y = Bare(raid);
    Place(y, 0, 38, 42, 0);
    Run(y, 900, fire);
    Check(y.Won && !y[BuildingKind.Chimney].Dead, $"{name}: the fuel takes the radar's near posts once the blast wall is open");

    y = Bare(raid);
    Place(y, 0, 49, 19, down);
    Run(y, 800, fire);
    Check(!y.Won && !y[BuildingKind.Radar].Dead, $"{name}: one post down leaves the radar standing");
    Place(y, 0, 58, 19, down);
    Run(y, 1200, fire);
    Check(y.Won, $"{name}: the cannon alone can bring the radar down");

    y = Bare(raid);
    Place(y, 0, 27, 41, down);
    Run(y, 60, fire);
    var prison = y[BuildingKind.Prison];
    Check(prison.Breach != null && !prison.Dead, $"{name}: a hole between the posts opens the prison without dropping it");
    Run(y, 400);
    Place(y, 0, 27, 43, down);
    Run(y, 300);
    Check(y.Saved == 4 && y.Lost == 0, $"{name}: all four prisoners climb aboard ({y.Saved} saved)");
}

{
    var y = Bare();
    var b = y[BuildingKind.Barracks];
    Place(y, 1, 60, 60, 0);
    y.Boom(b.X + 0.5f, b.Y + 0.5f, 2.6f, 9, 0, true, false);
    Check(!b.Dead && b.Posts[0] == 0 && b.Posts[1] > 0, "a blast only hurts the post it reaches");
    y.Boom(b.X + b.W - 1.5f, b.Y + b.H - 1.5f, 2.6f, 9, 0, true, false);
    var f = y.Falls.Single();
    Check(b.Dead && f.Dx == 0 && f.Dy == 0, "opposite corners drop it where it stands");
    Run(y, 80);
    Check(y.Grid[(b.Y + 5) * 64 + b.X + 5] == Cell.Rubble && y.Fits(b.X + 5, b.Y + 5, 2), "rubble can be driven over");
}

{
    var y = Bare();
    var p = y[BuildingKind.Prison];
    foreach (var (dx, dy) in new[] { (0.5f, 0.5f), (9.5f, 0.5f) }) y.Boom(p.X + dx, p.Y + dy, 1, 9, 0, true, false);
    Check(p.Dead && y.Falls.Single() is { Dx: 0, Dy: -1 }, "both top posts gone, it falls up the panel");
    Run(y, 90);
    Check(y.Lost + y.Saved <= 4 && y.Prisoners.Count(q => q.Gone) == y.Lost + y.Saved, $"prisoners under a fall are lost ({y.Lost})");
}

{
    var y = Bare();
    var d = y.Drivers[0];
    Place(y, 0, 6, 45, 0);
    Place(y, 1, 60, 60, 0);
    for (var i = 0; i < 8; i++) { y.Harm(d, 1); d.Inv = 0; }
    Check(d.OnFoot && y.Spares == Yard.StartSpares - 1 && y.Pads.Count == 1, "eight hits cost the buggy and send a spare");
    Run(y, Yard.LandTicks + 5);
    (d.X, d.Y) = (y.Pads[0].X, y.Pads[0].Y);
    Run(y, 2);
    Check(!d.OnFoot && d.Armour == Yard.MaxArmour && y.Pads.Count == 0, "reach it and you're driving again");
    y.Spares = 0;
    d.Inv = 0;
    y.Harm(d, 8);
    d.Inv = 0;
    Check(d.OnFoot && y.Pads.Count == 0, "with no spares you fight on foot");
    y.Harm(d, 1); d.Inv = 0; y.Harm(d, 1);
    Run(y, 1);
    Check(d.Out && !y.Over, "then you're out, but your partner plays on");
    var e = y.Drivers[1];
    e.Inv = 0; y.Harm(e, 8); e.Inv = 0; y.Harm(e, 1); e.Inv = 0; y.Harm(e, 1);
    Run(y, 1);
    Check(y.Over, "both out ends the game");
}

{
    var y = Bare(solo: true);
    var (me, bot) = (y.Drivers[0], y.Drivers[1]);
    y.Harm(bot, 8);
    Check(y.Spares == Yard.StartSpares && y.Pads.Count == 1, "alone, your partner's buggies don't use up yours");
    y.Spares = 0;
    y.Harm(me, 8); me.Inv = 0; y.Harm(me, 1); me.Inv = 0; y.Harm(me, 1);
    Run(y, 1);
    Check(y.Over, "alone, the game ends with you");
}

{
    var y = Bare();
    Run(y, 1, new DriverInput { Swap = true });
    Check(y.Drivers[0].FastGun && !y.Drivers[1].FastGun, "Blue swaps the guns");
    Place(y, 0, 27, 20, -down);
    var posts = y[BuildingKind.Barracks].Posts.Sum();
    Run(y, 300, fire);
    Check(y[BuildingKind.Barracks].Posts.Sum() == posts, "the fast gun can't hurt a post");
    var held = y.Drivers[0].Aim;
    Run(y, 5, new DriverInput { Fire = true, Dx = 1 });
    Check(y.Drivers[0].Aim == held, "holding fire keeps your aim while you drive");
    Place(y, 0, 6, 10, 0);
    y.Drivers[0].Inv = 0;
    Run(y, Yard.ChargeFuse + 2, new DriverInput { Charge = true });
    Check(y.Drivers[0].Charges == Yard.MaxCharges - 1 && y.Drivers[0].Armour < Yard.MaxArmour, "a charge goes off, and hurts you if you stay");
}

{
    var y = Bare();
    y[BuildingKind.Barracks].Dead = true;
    foreach (var d in y.Drivers) d.Inv = int.MaxValue;
    Run(y, Yard.LevelOf(0).ReinforceAfter + 1300);
    Check(y.Foes.Count >= 5, $"sit a raid out and troops come looking ({y.Foes.Count})");
}

// The first raid is for learning: it has to forgive people who are still working out the controls.
{
    var lost = new List<int>();
    for (var seed = 0; seed < 8; seed++)
    {
        var y = new Yard(false, new Random(seed));
        for (var row = 28; row <= 35; row++) for (var x = 14; x <= 15; x++) y.Grid[row * 64 + x] = Cell.Open;
        for (var i = 0; i < 2; i++) (y.Drivers[i].X, y.Drivers[i].Y) = (19, i == 0 ? 35 : 29);
        while (y.Spares == Yard.StartSpares && y.RaidTicks < 180 * 60) Run(y, 60);
        lost.Add(y.RaidTicks / 60);
    }
    Check(lost.Min() >= 30, $"raid 1: parked inside the gate, doing nothing, the first buggy lasts {lost.Average():0} s (worst {lost.Min()})");
    var foes = Enumerable.Range(0, 6).Select(r => Yard.LevelOf(r)).Select(l => l.Turrets.Length * 2 + l.Troops.Length + l.Tanks.Length * 3).ToList();
    Check(foes.Zip(foes.Skip(1)).All(p => p.First <= p.Second) && foes[0] < foes[2] / 2, $"raids start light and build up ({string.Join(" ", foes)})");
    Check(Enumerable.Range(0, 12).Select(r => new Yard(false, new Random(1), r)).All(y => y.Foes.All(f => y.Fits(f.X, f.Y, f.Half))), "every foe starts in the clear, in every raid");
}

// The first raid points at the gate, then the chimney, then stops once the radar's going.
{
    var clock = 0.0;
    var game = new WreckingRunGame(WreckingRunMode.Coop, () => clock, new Random(3));
    var pilots = new[] { new Pilot(game, 0), new Pilot(game, 1) };
    var light = new PixelDisplay();
    var steps = new List<WreckingRunGame.Step>();
    while (game.RaidsCleared == 0 && clock < 4 * 60000)
    {
        clock += 33;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(light);
        if (steps.Count > 0 && steps[^1] == game.GuideStep) continue;
        steps.Add(game.GuideStep);
    }
    Check(string.Join(",", steps) == "Gate,Chimney,None", $"the guide goes {string.Join(", ", steps)}");
}

// ---------- Whole games through the controllers ----------
var snapDir = Environment.GetEnvironmentVariable("WRECKING_SNAP");
var worstMean = 0.0;
var worstFrame = 0.0;
var raidsBy = new Dictionary<WreckingRunMode, List<int>> { [WreckingRunMode.Solo] = new(), [WreckingRunMode.Coop] = new() };
// Each game has its own clock and dice, so they can all play at once; results are reported in order.
var results = new (WreckingRunMode Mode, WreckingRunGame Game, double Minutes, double Mean, double Worst, int OffScreen, string Trace)[games * 2];
Parallel.For(0, games * 2, n =>
{
    var mode = n % 2 == 0 ? WreckingRunMode.Coop : WreckingRunMode.Solo;
    var clock = 0.0;
    var game = new WreckingRunGame(mode, () => clock, new Random(n));
    var pilots = new[] { new Pilot(game, 0), new Pilot(game, 1) };
    var display = new CheckingDisplay();
    var light = new PixelDisplay();
    var (frames, sum, worst) = (0, 0.0, 0.0);
    var trace = "";
    while (game.State == GameOverState.None && frames < 30 * 60 * 30)
    {
        clock += 33 + frames % 3 * 0.5;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        frames++;
        var mean = game.MeanLevel() * 255;
        sum += mean;
        worst = Math.Max(worst, mean);
        if (frames % 150 == 0 && game.Yard.Raid > 0)
        {
            var y = game.Yard;
            trace += $"\n       raid {y.Raid + 1} {y.RaidTicks / 60}s spares {y.Spares} foes {string.Join("", y.Foes.Select(f => f.Kind.ToString()[1]))} " +
                string.Join(" | ", y.Drivers.Select(d => $"{d.X:0},{d.Y:0} {(d.FastGun ? "gun" : "cannon")} {(d.Out ? "OUT" : d.OnFoot ? "foot" : d.Armour)}")) + $" down: {string.Join(",", y.Buildings.Where(b => b.Dead).Select(b => b.Kind))}";
        }
        if (snapDir == null || n > 1 || frames > 3600 || frames % 45 != 0) continue;
        Directory.CreateDirectory(snapDir);
        game.Draw(light);
        light.Save(Path.Combine(snapDir, $"{mode}-{frames:00000}.ppm"));
    }
    results[n] = (mode, game, clock / 60000, sum / frames, worst, display.OffScreen, trace);
});
for (var n = 0; n < results.Length; n++)
{
    var (mode, game, minutes, mean, worst, off, trace) = results[n];
    worstMean = Math.Max(worstMean, mean);
    worstFrame = Math.Max(worstFrame, worst);
    raidsBy[mode].Add(game.RaidsCleared);
    Check(game.State == GameOverState.EndOfGame && game.FinalScore > 0, $"{mode} game {n}: ends after {minutes:0.0} min, {game.RaidsCleared} raids, score {game.FinalScore}, level {mean:0.0}");
    Check(off == 0, $"{mode} game {n}: nothing drawn off screen ({off})");
    if (Environment.GetEnvironmentVariable("WRECKING_TRACE") != null) Console.WriteLine(trace);
}
foreach (var (m, r) in raidsBy) Check(r.Average() >= 1, $"{m}: computer drivers clear a raid or more ({r.Average():0.0} on average, best {r.Max()})");
Check(worstMean < 25, $"the panel averages under 25/255 (worst game {worstMean:0.0})");
Check(worstFrame < 50, $"no frame passes 50/255 ({worstFrame:0.0})");

// An idle player has to lose in the end, not sit there for ever.
{
    var clock = 0.0;
    var game = new WreckingRunGame(WreckingRunMode.Coop, () => clock, new Random(5));
    var idle = new Idle();
    while (game.State == GameOverState.None && clock < 20 * 60000) { clock += 33; game.HandleInput(idle); game.Handle2PInput(idle); game.Update(); }
    Check(game.State == GameOverState.EndOfGame, $"left alone, the game ends by itself ({clock / 60000:0.0} min)");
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

/// <summary>Plays one seat through its controller; the far seat pushes its stick the way that player would.</summary>
class Pilot : IPlayerConsole
{
    private readonly WreckingRunGame game;
    private readonly int id;
    private readonly Bot bot = new();
    private DriverInput plan;
    private bool green, blue;

    public Pilot(WreckingRunGame game, int id) => (this.game, this.id) = (game, id);

    public JoystickDirection ReadJoystick()
    {
        plan = game.Playing ? bot.Decide(game.Yard, id) : default;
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
        (green, blue) = (plan.Charge && !green, plan.Swap && !blue);
        var buttons = Buttons.None;
        if (plan.Fire) buttons |= Buttons.Red;
        if (green) buttons |= Buttons.Green;
        if (blue) buttons |= Buttons.Blue;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

class Idle : IPlayerConsole
{
    public JoystickDirection ReadJoystick() => JoystickDirection.None;
    public Buttons ReadButtons() => Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
