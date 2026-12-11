// Headless checks for Fingerboard, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run -c Release --project tests/FingerboardSim
// Checks the physics (nothing leaves the board, momentum and bounces), that steps follow the clock,
// the controls and lights through real consoles, then plays whole matches computer against computer:
// turn-based at each level and level against level, Rush, every trick-shot puzzle with the perfect
// computer, and random button mashing in every mode. Fails loudly on a throw, a stall, a piece off
// the board, a pixel off the screen or a frame too bright. FB_SNAP=<folder> saves frames as PPM.
using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Sounds;
using Core.Display;
using Fingerboard;
using static Fingerboard.Table;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var snapDir = Environment.GetEnvironmentVariable("FB_SNAP");
var worstTickMs = 0.0;
var stepTimes = new List<double>();
var brightSum = 0.0;
var brightMax = 0.0;
var brightFrames = 0;
var escapes = 0;

bool OnBoard(FingerboardGame g)
{
    foreach (var b in g.Discs)
    {
        if (!double.IsFinite(b.X + b.Y + b.Vx + b.Vy)) return false;
        var over = Math.Max(Math.Max(Lo + b.R - b.X, b.X - (Hi - b.R)), Math.Max(Lo + b.R - b.Y, b.Y - (Hi - b.R)));
        if (b.In && over > 0.01) { Console.WriteLine($"     off by {over:F2}: {b.Kind} at ({b.X:F2},{b.Y:F2}) v=({b.Vx:F0},{b.Vy:F0}) fixed={b.Fixed} mode={g.Mode} step={g.Steps}"); return false; }
    }
    return true;
}

// Plays a game to its end (or the step cap), drawing every 4th frame. Returns the steps taken.
int Play(FingerboardGame g, int cap, Func<int, (Pad P1, Pad P2)>? pads = null, IPlayerConsole? c1 = null, IPlayerConsole? c2 = null)
{
    var display = new CheckingDisplay();
    var watch = new Stopwatch();
    var n = 0;
    while (g.State == GameOverState.None && n < cap)
    {
        if (c1 != null) g.HandleInput(c1);
        if (c2 != null) g.Handle2PInput(c2);
        watch.Restart();
        g.Tick();
        worstTickMs = Math.Max(worstTickMs, watch.Elapsed.TotalMilliseconds);
        stepTimes.Add(watch.Elapsed.TotalMilliseconds);
        if (!OnBoard(g)) escapes++;
        if (n % 4 == 0)
        {
            g.Draw(display);
            brightSum += g.LastBrightness;
            brightMax = Math.Max(brightMax, g.LastBrightness);
            brightFrames++;
        }
        n++;
    }
    if (display.OffScreen > 0) Check(false, $"drew {display.OffScreen} pixels off the screen");
    return n;
}

// ---------- Physics ----------
{
    var a = new Disc { Id = 0, Kind = Kind.Striker, X = 20, Y = 32, R = StrikerR, M = StrikerM, Vx = 120, Seat = 0, Flick = 1 };
    var b = new Disc { Id = 1, Kind = Kind.Cyan, X = 32, Y = 32, R = CoinR, M = CoinM };
    var list = new List<Disc> { a, b };
    var before = a.M * a.Vx;
    var hits = new List<Hit>();
    for (var i = 0; i < 30; i++) Step(list, hits, null);
    var after = a.M * a.Vx + b.M * b.Vx;
    Check(b.Vx > a.Vx && b.Vx > 100 && Math.Abs(b.Vy) < 1e-9, $"a head-on hit sends the coin on faster than the striker ({b.Vx:F0} vs {a.Vx:F0})");
    Check(after < before && after > before * 0.8, $"momentum carries through the hit, less friction ({before:F0} -> {after:F0})");
    Check(b.By == 0 && b.Flick == 1 && hits.Count == 1, "the striker marks the coin it hits as its own");

    var c = new Disc { Id = 0, Kind = Kind.Cyan, X = 50, Y = 32, R = CoinR, M = CoinM, Vx = 100 };
    var one = new List<Disc> { c };
    var steps = 0;
    while (c.Vx >= 0 && steps++ < 200) Step(one, null, null);
    Check(c.Vx < 0 && c.Vx > -100 * CushionBounce, $"a cushion bounces a coin back, slower ({c.Vx:F0})");
    while (one[0].Moving && steps++ < 5000) Step(one, null, null);
    Check(!c.Moving && steps < 5000, $"friction stops a coin ({steps} steps)");

    var pots = new List<Pot>();
    var d = new Disc { Id = 0, Kind = Kind.Queen, X = 20, Y = 20, R = CoinR, M = CoinM, Vx = -60, Vy = -60 };
    var q = new List<Disc> { d };
    for (var i = 0; i < 400 && pots.Count == 0; i++) Step(q, null, pots);
    Check(pots.Count == 1 && pots[0].Pocket == 0 && !d.In, "a coin rolled at a corner drops in its pocket");

    // A hundred random full-power breaks: nothing leaves the board or tunnels through.
    var bad = 0;
    var rng = new Random(1);
    for (var k = 0; k < 100; k++)
    {
        var g = new FingerboardGame(FingerboardMode.Versus, 2, random: new Random(k));
        var B = g.Discs.Select(x => x.Clone()).ToList();
        var S = B[0];
        S.In = true;
        S.Fixed = false;
        S.X = 14 + rng.NextDouble() * 36;
        var ang = -Math.PI / 2 + (rng.NextDouble() - 0.5) * 2.9;
        S.Vx = Math.Cos(ang) * MaxSpeed;
        S.Vy = Math.Sin(ang) * MaxSpeed;
        for (var i = 0; i < 2000; i++)
        {
            Step(B, null, null);
            foreach (var x in B)
                if (x.In && (x.X < Lo + x.R - 0.01 || x.X > Hi - x.R + 0.01 || x.Y < Lo + x.R - 0.01 || x.Y > Hi - x.R + 0.01 || !double.IsFinite(x.X))) bad++;
            for (var u = 0; u < B.Count; u++)
            for (var v = u + 1; v < B.Count; v++)
            {
                if (!B[u].In || !B[v].In) continue;
                var dd = Math.Sqrt((B[u].X - B[v].X) * (B[u].X - B[v].X) + (B[u].Y - B[v].Y) * (B[u].Y - B[v].Y));
                if (dd < (B[u].R + B[v].R) * 0.6) bad++;
            }
        }
    }
    Check(bad == 0, $"100 random full-power breaks: nothing leaves the board or passes through a coin ({bad} faults)");
}

// ---------- Clock ----------
{
    var now = 0.0;
    var g = new FingerboardGame(FingerboardMode.Versus, 2, () => now, new Random(1));
    for (var f = 0; f < 120; f++)
    {
        now += f % 3 == 0 ? 50 : 25;
        g.Update();
    }
    Check(Math.Abs(g.Steps - 60 * now / 1000) <= 2, $"steps follow the clock, not the frames ({g.Steps} steps in {now / 1000:F1} s over 120 frames)");
    var before = g.Steps;
    now += 5000;
    g.Update();
    Check(g.Steps - before <= 4, "a long stall doesn't make it race to catch up");
}

// ---------- Controls through the consoles ----------
{
    var p1 = new ScriptPad { Buttons = Buttons.Green };
    var p2 = new ScriptPad();
    var g = new FingerboardGame(FingerboardMode.VsComputer, null, random: new Random(3));
    void Run(int n) { for (var i = 0; i < n; i++) { g.HandleInput(p1); g.Handle2PInput(p2); g.Tick(); } }
    Run(5);
    Check(g.Phase == Phase.Pick, "against the computer, a level picker comes first; the Green that started the game doesn't pick");
    p1.Buttons = Buttons.None;
    p1.Stick = JoystickDirection.Down;
    Run(3);
    p1.Stick = JoystickDirection.None;
    Run(2);
    p1.Buttons = Buttons.Green;
    Run(2);
    p1.Buttons = Buttons.None;
    Check(g.Phase == Phase.Count && g.Level == 3, $"down then Green picks SHARP (level {g.Level})");
    Check(p1.LastLights.Green == false, "Green is dark during the countdown");
    Run(90);
    Check(g.Phase == Phase.Play && g.Turn == 0, "player 1 breaks first");
    Check(p1.LastLights.Green && p2.Reads == 0, "Green lights when player 1 can flick; player 2's controller isn't read against the computer");
    var x0 = g.Players[0].X;
    p1.Stick = JoystickDirection.Left;
    Run(20);
    Check(g.Players[0].X < x0 - 5, $"the stick slides the striker along the baseline ({x0:F1} -> {g.Players[0].X:F1})");
    p1.Stick = JoystickDirection.Up;
    Run(10);
    p1.Stick = JoystickDirection.None;
    Check(g.Players[0].Ang < Forward(0) - 0.1, "up swings the aim to the left");
    p1.Stick = JoystickDirection.Down;
    Run(10);
    p1.Stick = JoystickDirection.None;
    p1.Buttons = Buttons.Green;
    Run(20);
    var charging = g.Players[0].Charge >= 0 && g.Players[0].Pow > 0.4;
    p1.Buttons = Buttons.None;
    Run(1);
    Check(charging && g.Players[0].St == StrikerState.Out && g.Discs[0].Moving, "hold Green to charge, let go to flick");
    var passed = false;
    for (var i = 0; i < 900 && !passed && g.Score(0) == 0; i++)
    {
        Run(1);
        passed = g.Turn == 1;
    }
    Check(passed || g.Score(0) > 0, $"after the board settles, the turn passes unless player 1 sank one (passed {passed}, score {g.Score(0)})");

    // Player 2 in a two-player game: their stick is in their own view, so their right is the board's left.
    var v = new FingerboardGame(FingerboardMode.Versus, random: new Random(4));
    var a = new ScriptPad();
    var b = new ScriptPad();
    for (var i = 0; i < 90; i++) { v.HandleInput(a); v.Handle2PInput(b); v.Tick(); }
    // Pass the turn to player 2: player 1 lets the shot clock run out.
    for (var i = 0; i < ShotStepsPlus(); i++) { v.HandleInput(a); v.Handle2PInput(b); v.Tick(); }
    Check(v.Turn == 1, "the shot clock running out passes the turn");
    var bx = v.Players[1].X;
    b.Stick = JoystickDirection.Right;
    for (var i = 0; i < 20; i++) { v.HandleInput(a); v.Handle2PInput(b); v.Tick(); }
    Check(v.Players[1].X < bx - 5, "player 2's right slides their striker to the board's left (their right)");
    Check(b.LastLights.Green && !a.LastLights.Green, "only the shooter's Green is lit");

    // Trick Shots: Red asks for a hint, Blue skips.
    var t = new FingerboardGame(FingerboardMode.Tricks, random: new Random(5));
    var tp = new ScriptPad();
    for (var i = 0; i < 80; i++) { t.HandleInput(tp); t.Tick(); }
    Check(tp.LastLights.Red && tp.LastLights.Blue, "in Trick Shots, Red (hint) and Blue (skip) are lit");
    tp.Buttons = Buttons.Red;
    for (var i = 0; i < 2; i++) { t.HandleInput(tp); t.Tick(); }
    tp.Buttons = Buttons.None;
    for (var i = 0; i < 200; i++) { t.HandleInput(tp); t.Tick(); }
    Check(!tp.LastLights.Red, "Red asks for a hint, and goes dark once it's shown");
    tp.Buttons = Buttons.Blue;
    for (var i = 0; i < 2; i++) { t.HandleInput(tp); t.Tick(); }
    Check(t.Puzzle == 1, "Blue skips to the next puzzle");
}

static int ShotStepsPlus() => FingerboardGame.ShotSteps + 30;

// ---------- Turn-based matches, computer against computer ----------
var mins = new Dictionary<int, double>();
foreach (var level in new[] { 1, 2, 3 })
{
    var finished = 0;
    var steps = 0;
    var boards = 0;
    var flicks = 0;
    for (var seed = 0; seed < 6; seed++)
    {
        var g = new FingerboardGame(FingerboardMode.Versus, level, random: new Random(seed * 7 + level), autoplay: true);
        var n = Play(g, 60 * 60 * 30);
        if (g.State is GameOverState.Player1Wins or GameOverState.Player2Wins) finished++;
        steps += n;
        boards += g.Stats.Rounds.Count;
        flicks += g.Stats.Flicks[0] + g.Stats.Flicks[1];
    }
    mins[level] = steps / 6.0 / 3600;
    Check(finished == 6, $"turns, {FingerboardGame.LevelNames[level]}: {finished}/6 matches finish, {mins[level]:F1} min each, {flicks / (double)boards:F0} flicks a board");
}

foreach (var (hi, lo) in new[] { (3, 1), (3, 2), (2, 1) })
{
    var won = 0;
    for (var seed = 0; seed < 6; seed++)
    {
        var g = new FingerboardGame(FingerboardMode.Versus, 2, random: new Random(100 + seed), autoplay: true);
        var strong = seed % 2;
        g.SetSeatLevel(strong, hi);
        g.SetSeatLevel(1 - strong, lo);
        Play(g, 60 * 60 * 30);
        if (g.Winner == strong && g.State != GameOverState.None) won++;
    }
    Check(won >= 4, $"turns: {FingerboardGame.LevelNames[hi]} beats {FingerboardGame.LevelNames[lo]} in {won}/6 (seats alternate)");
}

// ---------- Rush ----------
{
    var finished = 0;
    var steps = 0;
    var pts = new int[2];
    for (var seed = 0; seed < 6; seed++)
    {
        var g = new FingerboardGame(FingerboardMode.Rush, 3, random: new Random(200 + seed), autoplay: true);
        steps += Play(g, 60 * 60 * 12);
        if (g.State != GameOverState.None) finished++;
        foreach (var r in g.Stats.Rounds) { pts[0] += r.P1; pts[1] += r.P2; }
    }
    Check(finished == 6, $"rush: {finished}/6 matches finish, {steps / 6.0 / 3600:F1} min each, points {pts[0]} vs {pts[1]}");
}

// ---------- Trick Shots ----------
{
    var solved = 0;
    for (var i = 0; i < Puzzles.All.Length; i++)
    {
        var g = new FingerboardGame(FingerboardMode.Tricks, 4, random: new Random(300 + i), autoplay: true, puzzle: i);
        var n = 0;
        while (g.Phase != Phase.Round && g.Phase != Phase.Fail && n++ < 60 * 60)
        {
            g.Tick();
            if (!OnBoard(g)) escapes++;
        }
        var ok = g.Phase == Phase.Round && g.Solved == 1;
        if (ok) solved++;
        Console.WriteLine($"     {i + 1} {Puzzles.All[i].Name,-12} par {Puzzles.All[i].Par}: {(ok ? "solved" : "FAILED")} in {n / 60.0:F1} s");
    }
    Check(solved == Puzzles.All.Length, $"the perfect computer solves every puzzle in par ({solved}/{Puzzles.All.Length})");

    var sharp = 0;
    for (var i = 0; i < Puzzles.All.Length; i++)
    for (var k = 0; k < 3; k++)
    {
        var g = new FingerboardGame(FingerboardMode.Tricks, 3, random: new Random(400 + i * 10 + k), autoplay: true, puzzle: i);
        var n = 0;
        while (g.Phase != Phase.Round && g.Phase != Phase.Fail && n++ < 60 * 60) g.Tick();
        if (g.Solved == 1) sharp++;
    }
    Console.WriteLine($"     sharp, with its aim error, solves {sharp}/{Puzzles.All.Length * 3}");

    // A whole run: skip every puzzle and the game ends.
    var run = new FingerboardGame(FingerboardMode.Tricks, random: new Random(6));
    var pad = new ScriptPad();
    for (var i = 0; i < 4000 && run.State == GameOverState.None; i++)
    {
        pad.Buttons = i % 90 == 85 ? Buttons.Blue : Buttons.None;
        run.HandleInput(pad);
        run.Tick();
    }
    Check(run.State == GameOverState.EndOfGame, "skipping past the last puzzle ends the run");
}

// ---------- Mashing ----------
{
    var thrown = 0;
    var runs = 0;
    foreach (var mode in Enum.GetValues<FingerboardMode>())
    for (var seed = 0; seed < 6; seed++)
    {
        var rng = new Random(500 + seed);
        var g = new FingerboardGame(mode, mode == FingerboardMode.VsComputer && seed % 2 == 0 ? null : 1 + seed % 3, random: new Random(seed));
        var a = new RandomPad(rng);
        var b = new RandomPad(rng);
        try { Play(g, 60 * 60 * 3, null, a, b); }
        catch (Exception e)
        {
            thrown++;
            Console.WriteLine($"     {mode} seed {seed}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
        }
        runs++;
    }
    Check(thrown == 0, $"{runs} runs of random mashing in every mode throw nothing");
}

{
    // What one look-ahead costs: the computer runs Budget of these a step.
    var g = new FingerboardGame(FingerboardMode.Versus, 2, random: new Random(1));
    var w = Stopwatch.StartNew();
    var rng = new Random(2);
    for (var i = 0; i < 300; i++) g.Simulate(0, 14 + rng.NextDouble() * 36, -Math.PI / 2 + (rng.NextDouble() - 0.5) * 2, rng.NextDouble());
    Console.WriteLine($"     one simulated flick from the full rack: {w.Elapsed.TotalMilliseconds / 300:F2} ms on this machine");
    var slow = stepTimes.Count(x => x > 8);
    Console.WriteLine($"     steps over 8 ms: {slow} of {stepTimes.Count}; 99.9th percentile {stepTimes.OrderBy(x => x).ElementAt((int)(stepTimes.Count * 0.999)):F2} ms");
}

Check(escapes == 0, $"no piece ever left the board or went NaN ({escapes})");
Check(brightMax < 80 && brightSum / brightFrames < 45, $"brightness: average {brightSum / brightFrames:F0}/255, peak {brightMax:F0}");
Console.WriteLine($"     slowest step on this machine: {worstTickMs:F1} ms (a frame is 33 ms; the Pi is several times slower)");

if (snapDir != null)
{
    Directory.CreateDirectory(snapDir);
    var g = new FingerboardGame(FingerboardMode.Versus, 3, random: new Random(9), autoplay: true);
    var shots = new[] { 100, 400, 900, 1600, 2600, 4000 };
    for (var n = 0; n <= shots[^1]; n++)
    {
        g.Tick();
        if (!shots.Contains(n)) continue;
        var px = new PixelDisplay();
        g.Draw(px);
        px.Save(Path.Combine(snapDir, $"turns_{n}.ppm"));
    }
    var p = new FingerboardGame(FingerboardMode.VsComputer, null, random: new Random(9));
    var pd = new PixelDisplay();
    p.Draw(pd);
    pd.Save(Path.Combine(snapDir, "pick.ppm"));
}

Check(Audio.PlayCount("fingerboard flick") > 0 && Audio.PlayCount("fingerboard pocket") > 0, "fingerboard plays flick and pocket sounds");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class ScriptPad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public int Reads;
    public (bool Red, bool Green, bool Blue, bool Yellow) LastLights;
    public JoystickDirection ReadJoystick() { Reads++; return Stick; }
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => LastLights = (red, green, blue, yellow);
}

/// <summary>Holds a random stick and buttons for a random few frames at a time. Never Yellow (pause).</summary>
class RandomPad : IPlayerConsole
{
    private readonly Random rng;
    private JoystickDirection stick;
    private Buttons buttons;
    private int hold;
    public RandomPad(Random rng) => this.rng = rng;

    public JoystickDirection ReadJoystick()
    {
        if (--hold <= 0)
        {
            hold = 1 + rng.Next(40);
            stick = (JoystickDirection)(rng.Next(16) & 15);
            buttons = (Buttons)(rng.Next(16) & ~(int)Buttons.Yellow);
        }
        return stick;
    }

    public Buttons ReadButtons() => buttons;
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
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }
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
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }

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
