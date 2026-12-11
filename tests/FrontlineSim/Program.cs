// Headless checks for Frontline, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/FrontlineSim
// Generates hundreds of maps and checks each, checks the rules directly, pits the computer against
// a player who gives random orders, then plays whole matches through the controllers (player 2's
// stick turned round, as on the box): two people, and one against the computer chosen on the
// picker. Fails loudly if anything throws, draws off the screen, stalls or ends wrongly.
// FL_SNAP=<folder> saves frames as images.
using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Sounds;
using Core.Display;
using Frontline;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---- Maps
{
    var bad = new List<string>();
    var attempts = new List<int>();
    var areas = new List<int>();
    var sw = Stopwatch.StartNew();
    const int maps = 300;
    for (var seed = 0; seed < maps; seed++)
    {
        var m = FrontMap.Generate(seed);
        attempts.Add(m.Attempts);
        string? why = null;
        for (var x = 0; x < 64 && why == null; x++)
        for (var y = FrontMap.Top; y <= FrontMap.Bottom && why == null; y++)
        {
            var (mx, my) = FrontMap.MirrorPoint(x, y);
            if (m[x, y] < 0) why = "unassigned pixel";
            else if (m[mx, my] != FrontMap.Mirror(m[x, y])) why = $"not symmetric at {x},{y}";
        }
        for (var k = 0; k < FrontMap.Count && why == null; k++)
        {
            areas.Add(m.Area[k]);
            if (m.Area[k] < FrontMap.MinArea) why = $"territory {k} too small";
            var (lx, ly) = m.Label[k];
            for (var j = -1; j < FrontMap.LabelH - 1 && why == null; j++)
            for (var i = -1; i < FrontMap.LabelW - 1 && why == null; i++)
                if (m[lx + i, ly + j] != k || m.IsBorder(lx + i, ly + j)) why = $"label of {k} not inside it";
            foreach (var n in m.Neighbours(k))
            {
                if (!m.Neighbours(n).Contains(k)) why = "neighbours not mutual";
                var (gx, gy) = m.Gate(k, n);
                if (m[gx, gy] != k && m[gx, gy] != n) why = $"gate {k}-{n} off their border";
            }
            if (m.Hops(m.Capital1, k) < 0) why = $"territory {k} unreachable";
        }
        if (why == null && m.Hops(m.Capital1, m.Capital2) < 3) why = "capitals too close";
        if (why == null && m.Label[m.Capital1].Y < 32) why = "player 1's capital not at their end";
        if (why != null) bad.Add($"seed {seed}: {why}");
    }
    Check(bad.Count == 0, $"{maps} maps: symmetric, connected, every territory big enough with room for its count ({string.Join("; ", bad.Take(3))})");
    Console.WriteLine($"     {sw.ElapsedMilliseconds / (double)maps:0.0} ms a map, {attempts.Average():0.0} tries on average (most {attempts.Max()}), territories {areas.Min()}..{areas.Max()} pixels");
    Check(sw.ElapsedMilliseconds / (double)maps < 250, "a map takes well under a second");
    var shapes = Enumerable.Range(0, 20).Select(s => FrontMap.Generate(s).Capital1 * 1000 + FrontMap.Generate(s).Area[0]).Distinct().Count();
    Check(shapes > 15, "maps differ from game to game");
}

// ---- Rules
{
    var m = FrontMap.Generate(7);
    var w = new FrontWorld(m, new Random(1));
    var c1 = m.Capital1;
    Check(w.Owner(c1) == 1 && w.Owner(m.Capital2) == 2 && w.Troops(c1) == FrontWorld.StartCapital, "each side starts with a capital of 20");
    Check(Enumerable.Range(0, FrontMap.Count).All(k => w.Troops(k) == w.Troops(FrontMap.Mirror(k))), "both sides face the same garrisons");
    var next = m.Neighbours(c1)[0];
    var far = Enumerable.Range(0, FrontMap.Count).First(k => m.Hops(c1, k) == 2);
    Check(w.Route(c1, next) != null && w.Route(c1, far) == null, "you can send next door, not across land you don't hold");
    var sent = w.Send(c1, next, all: false);
    Check(sent == 10 && w.Troops(c1) == 10, "red sends half");
    var defenders = w.Troops(next);
    var step = 0;
    while (w.Units.Count > 0 || w.Marching(1) > 0) w.Step(++step);
    Check(defenders < 10 ? w.Owner(next) == 1 && w.Troops(next) == 10 - defenders : w.Owner(next) == 0,
        $"soldiers trade one for one and the last ones in take it ({defenders} defenders, now {w.Owner(next)}:{w.Troops(next)})");

    var g = new FrontWorld(m, new Random(2));
    g.Set(c1, 1, 10);
    for (var s = 1; s <= 30; s++) g.Step(s);
    Check(g.Troops(c1) == 12, "a capital grows two a second");

    var all = new FrontWorld(m, new Random(3));
    all.Set(c1, 1, 20);
    Check(all.Send(c1, next, all: true) == 19 && all.Troops(c1) == 1, "green sends all but one");

    // Columns meeting head on fight.
    var clash = new FrontWorld(m, new Random(4));
    var (a, b) = (c1, next);
    clash.Set(a, 1, 21);
    clash.Set(b, 2, 21);
    clash.Send(a, b, all: false);
    clash.Send(b, a, all: false);
    var clashes = 0;
    for (var s = 1; s < 400; s++) clashes += clash.Step(s).Clashes.Count;
    Check(clashes >= 5, $"two columns meeting fight on the way ({clashes} clashes)");

    var cap = new FrontWorld(m, new Random(5));
    var n2 = m.Neighbours(m.Capital2)[0];
    cap.Set(n2, 1, 60);
    cap.Set(m.Capital2, 2, 3);
    cap.Send(n2, m.Capital2, all: true);
    for (var s = 1; s < 600 && cap.CapitalFallenBy == 0; s++) cap.Step(s);
    Check(cap.CapitalFallenBy == 1, "taking the enemy capital wins");

    var lead = new FrontWorld(m, new Random(6));
    lead.Set(next, 1, 1);
    Check(lead.Leader() == 1, "on the clock, more land leads");
}

// ---- The computer against random orders, without the controllers
foreach (var level in new[] { FrontLevel.Easy, FrontLevel.Normal, FrontLevel.Hard })
{
    var wins = 0;
    var games = 12;
    var lengths = new List<double>();
    for (var g = 0; g < games; g++)
    {
        var rnd = new Random(1000 + g);
        var w = new FrontWorld(FrontMap.Generate(500 + g), rnd);
        var ai = new FrontAi(level, new Random(g));
        var next = 20;
        var s = 0;
        for (; s < 5 * 60 * 30 && w.CapitalFallenBy == 0; s++)
        {
            if (s % 30 == 0)
            {
                var mine = Enumerable.Range(0, FrontMap.Count).Where(t => w.Owner(t) == 1 && w.Troops(t) >= 2).ToList();
                if (mine.Count > 0)
                {
                    var from = mine[rnd.Next(mine.Count)];
                    var targets = Enumerable.Range(0, FrontMap.Count).Where(t => t != from && w.Route(from, t) != null).ToList();
                    if (targets.Count > 0) w.Send(from, targets[rnd.Next(targets.Count)], rnd.Next(2) == 0);
                }
            }
            if (s >= next)
            {
                next = s + ai.ThinkSteps;
                var o = ai.Decide(w, 2, s);
                if (o != null) w.Send(o.From, o.To, o.All);
            }
            w.Step(s);
        }
        var winner = w.CapitalFallenBy != 0 ? w.CapitalFallenBy : w.Leader();
        if (winner == 2) wins++;
        lengths.Add(s / 30.0 / 60);
    }
    Console.WriteLine($"     {level}: beat random orders {wins}/{games}, games {lengths.Average():0.0} min on average");
    Check(wins >= (level == FrontLevel.Easy ? 7 : 10), $"the {level} computer beats a player giving random orders");
}

// ---- Fairness: the same general on both sides should win about as often from either end.
{
    var wins = new int[3];
    var lengths = new List<double>();
    for (var g = 0; g < 24; g++)
    {
        var w = new FrontWorld(FrontMap.Generate(900 + g), new Random(g));
        var ais = new[] { null!, new FrontAi(FrontLevel.Normal, new Random(g * 3)), new FrontAi(FrontLevel.Normal, new Random(g * 3 + 1)) };
        var next = new[] { 0, 20, 20 };
        var s = 0;
        for (; s < 5 * 60 * 30 && w.CapitalFallenBy == 0; s++)
        {
            for (var p = 1; p <= 2; p++)
            {
                if (s < next[p]) continue;
                next[p] = s + ais[p].ThinkSteps;
                var o = ais[p].Decide(w, p, s);
                if (o != null) w.Send(o.From, o.To, o.All);
            }
            w.Step(s);
        }
        wins[w.CapitalFallenBy != 0 ? w.CapitalFallenBy : w.Leader()]++;
        lengths.Add(s / 30.0 / 60);
    }
    Console.WriteLine($"     Normal v Normal: near end {wins[1]}, far end {wins[2]}, draws {wins[0]}; {lengths.Average():0.0} min on average");
    Check(Math.Abs(wins[1] - wins[2]) <= 8, "neither end has the advantage");
}

// ---- Whole matches through the controllers
var snapDir = Environment.GetEnvironmentVariable("FL_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var outcomes = new List<string>();
var many = Environment.GetEnvironmentVariable("FL_MANY") != null;    // FL_MANY=1: 18 matches against the computer, for tuning
for (var run = 0; run < (many ? 18 : 6); run++)
{
    var vsComputer = many || run % 2 == 1;
    var seed = 200 + run;
    var clock = 0.0;
    var game = new FrontlineGame(vsComputer ? FrontlineMode.VsComputer : FrontlineMode.Versus, () => clock, new Random(seed),
        gameSeconds: run < 4 ? 5 * 60 : 90);
    var wantLevel = many ? run % 3 : run / 2 % 3;
    var pilots = new[] { null!, new Pilot(game, 1, new Random(seed * 7), wantLevel), new Pilot(game, 2, new Random(seed * 13), wantLevel) };
    var display = new CheckingDisplay();
    var frames = 0;
    var idle = 0;
    var lastSends = 0;
    var tag = vsComputer ? $"cpu{run}" : $"duo{run}";
    while (game.State == GameOverState.None && frames < 30 * 60 * 9)
    {
        clock += 40;
        game.HandleInput(pilots[1]);
        game.Handle2PInput(pilots[2]);
        game.Update();
        game.Draw(display);
        frames++;
        if (game.Sends == lastSends && game.Phase == FrontPhase.Play) idle++; else idle = 0;
        lastSends = game.Sends;
        if (idle > 30 * 30) { Console.WriteLine($"     STALL in {tag}"); break; }
        if (snapDir != null && run < 2 && (frames % 120 == 0 || game.Phase != FrontPhase.Play && frames % 12 == 0 || game.Phase == FrontPhase.Pick || game.World.Units.Count > 25 && frames % 30 == 0))
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{tag}-{frames:00000}-{game.Phase}.ppm"));
        }
    }
    var line = $"{tag}: {game.State} after {frames * 40 / 1000.0 / 60:0.0} min{(vsComputer ? $" at {game.Level}" : "")}, land {game.World.Land(1)} v {game.World.Land(2)}, " +
               $"strength {game.World.Strength(1)} v {game.World.Strength(2)}, sends {game.Sends}, captures {game.Captures}, clashes {game.Clashes}";
    Console.WriteLine("     " + line + $", presses {pilots[1].Presses}/{pilots[2].Presses}, give-ups {pilots[1].GiveUps}/{pilots[2].GiveUps}");
    outcomes.Add(game.State.ToString());
    var expected = game.Winner switch { 1 => GameOverState.Player1Wins, 2 => GameOverState.Player2Wins, _ => GameOverState.Draw };
    Check(game.State == expected, $"{tag}: ends with the declared winner");
    Check(display.OffScreen == 0, $"{tag}: nothing drawn off screen ({display.OffScreen})");
    Check(idle <= 30 * 30, $"{tag}: never goes 30 s without an order");
    Check(game.Captures > 0 && game.Sends > 5, $"{tag}: troops march and territory changes hands");
    Check(!vsComputer || game.Level == (FrontLevel)wantLevel, $"{tag}: plays the level picked");
    Check(pilots[1].Presses > 0 && (vsComputer ? pilots[2].Reads == 0 : pilots[2].Presses > 0), $"{tag}: humans play through their controllers; the computer's is never read");
}
Check(outcomes.Distinct().Count() > 1, $"matches don't all end the same way ({string.Join(", ", outcomes)})");

Check(Audio.PlayCount("whoosh") > 0 && Audio.PlayCount("score") + Audio.PlayCount("power down") > 0, "frontline plays send and capture sounds");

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
                SetPixel(x + i, y + j, fillColor ?? color);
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
/// Plays one seat like a person: on the picker, pushes the stick to its level and presses Red; in
/// play, takes an order from its own Normal-level general (or, now and then, a random one), walks
/// the cursor to the source, presses Red, walks it to the target and presses Red or Green. Pushes
/// for one read and lets go for one. Player 2's stick is turned round by the game, so this pushes
/// the opposite way to move on screen.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly FrontlineGame game;
    private readonly int player;
    private readonly Random random;
    private readonly int wantLevel;
    private readonly FrontAi brain;
    private Order? order;
    private int stage;
    private int pushes;
    private int frame;
    private int waitUntil;
    private JoystickDirection stick;
    private Buttons buttons;
    public int Presses;
    public int Reads;
    public int GiveUps;

    public Pilot(FrontlineGame game, int player, Random random, int wantLevel)
    {
        this.game = game;
        this.player = player;
        this.random = random;
        this.wantLevel = wantLevel;
        brain = new FrontAi(FrontLevel.Normal, new Random(random.Next()));
    }

    public JoystickDirection ReadJoystick()
    {
        Reads++;
        frame++;
        if (frame % 2 == 0) { stick = JoystickDirection.None; buttons = Buttons.None; }
        else Decide();
        return stick;
    }

    public Buttons ReadButtons() => buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private void Decide()
    {
        stick = JoystickDirection.None;
        buttons = Buttons.None;
        if (game.CanPick(player))
        {
            if (game.PickIndex < wantLevel) stick = JoystickDirection.Down;
            else if (game.PickIndex > wantLevel) stick = JoystickDirection.Up;
            else Press(Buttons.Red);
            return;
        }
        if (!game.CanCommand(player) || frame < waitUntil) return;
        if (order == null || pushes > 30)
        {
            if (pushes > 30) GiveUps++;
            if (game.Source(player) >= 0) { Press(Buttons.Blue); order = null; pushes = 0; return; }
            order = random.Next(5) == 0 ? RandomOrder() : brain.Decide(game.World, player, game.Steps);
            stage = 0;
            pushes = 0;
            if (order == null) { waitUntil = frame + 20; return; }
        }
        var goal = stage == 0 ? order.From : order.To;
        if (game.Cursor(player) != goal) { Steer(goal); return; }
        if (stage == 0)
        {
            if (game.World.Owner(goal) != player || game.World.Troops(goal) < 2) { order = null; return; }
            Press(Buttons.Red);
            stage = 1;
            pushes = 0;
        }
        else
        {
            Press(order.All ? Buttons.Green : Buttons.Red);
            order = null;
            waitUntil = frame + random.Next(6, 30);
        }
    }

    private Order? RandomOrder()
    {
        var w = game.World;
        var mine = Enumerable.Range(0, FrontMap.Count).Where(t => w.Owner(t) == player && w.Troops(t) >= 2).ToList();
        if (mine.Count == 0) return null;
        var from = mine[random.Next(mine.Count)];
        var targets = Enumerable.Range(0, FrontMap.Count).Where(t => t != from && w.Route(from, t) != null).ToList();
        return targets.Count == 0 ? null : new Order(from, targets[random.Next(targets.Count)], random.Next(2) == 0);
    }

    private void Steer(int goal)
    {
        pushes++;
        var (cx, cy) = game.Map.Heart(game.Cursor(player));
        var (gx, gy) = game.Map.Heart(goal);
        float dx = gx - cx, dy = gy - cy;
        var s = JoystickDirection.None;
        if (MathF.Abs(dx) > MathF.Abs(dy) * 0.5f) s |= dx > 0 ? JoystickDirection.Right : JoystickDirection.Left;
        if (MathF.Abs(dy) > MathF.Abs(dx) * 0.5f) s |= dy > 0 ? JoystickDirection.Down : JoystickDirection.Up;
        if (player == 2) s = Flip(s);
        stick = s;
    }

    private static JoystickDirection Flip(JoystickDirection s)
    {
        var f = JoystickDirection.None;
        if (s.IsUp()) f |= JoystickDirection.Down;
        if (s.IsDown()) f |= JoystickDirection.Up;
        if (s.IsLeft()) f |= JoystickDirection.Right;
        if (s.IsRight()) f |= JoystickDirection.Left;
        return f;
    }

    private void Press(Buttons b)
    {
        buttons = b;
        Presses++;
    }
}
