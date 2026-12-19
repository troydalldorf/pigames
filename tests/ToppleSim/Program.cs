// Headless checks for Topple, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/ToppleSim [games]
// Checks hugging, climbing, the cut-and-topple, chains, transformers, crumbling, dawn and timing
// directly, then plays whole games with a computer player through the controllers, failing loudly if
// anything throws, never ends, or the frames get too bright for the cabinet's supply.
// TOPPLE_SNAP=<dir> saves PNG frames.
using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Topple;
using Topple.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 10;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}
var ev = new List<CityEvent>();
City Quiet(int seed = 1)
{
    var c = new City(seed);
    c.Ape.HurtT = 0;
    return c;
}
// Steps with no army: spawns are cleared every tick.
void Run(City c, int ticks, Func<int, CityInput> input)
{
    for (var i = 0; i < ticks; i++)
    {
        c.Step(input(i), ev);
        c.Units.Clear();
        c.Shots.Clear();
    }
}
CityInput In(int dx = 0, int dy = 0, bool punch = false, bool jump = false, bool roar = false) => new() { Dx = dx, Dy = dy, Punch = punch, Jump = jump, Roar = roar };

// Walking into a tower: Ridgeback grabs the corner and hugs it, overlapping the wall.
{
    var c = Quiet();
    var t = c.Towers[0];
    Run(c, 40, _ => In(dx: 1));
    var a = c.Ape;
    Check(a.State == ApeState.Climb && a.Wx == t.X && Math.Abs(a.X + Ape.W - t.X - City.Hug) < 0.01f,
        $"walking into a tower grabs and hugs its corner ({a.State}, overlap {a.X + Ape.W - t.X:0.0} px)");
    var top = t.Top(0)!.Value;
    Run(c, 200, _ => In(dy: -1));
    Check(a.State == ApeState.Ground && Math.Abs(a.Y + Ape.H - top) < 0.01f && a.X >= t.X, $"climbing up pulls onto the roof (feet {a.Y + Ape.H:0.0}, roof {top})");
    Run(c, 60, _ => In(dx: -1));
    Run(c, 80, _ => In());
    Check(a.State == ApeState.Ground && Math.Abs(a.Y + Ape.H - City.Ground) < 0.01f, $"walking off the roof drops to the street ({a.State}, feet {a.Y + Ape.H:0.0})");
}
// Punching a whole floor out from the left topples the rest to the right.
{
    var c = Quiet();
    var t = c.Towers[0];
    var rows = t.Rows;
    Run(c, 40, _ => In(dx: 1));
    var punches = 0;
    for (var i = 0; i < 400 && c.Slabs.Count == 0; i++) { c.Step(In(punch: i % 2 == 0), ev); c.Units.Clear(); c.Shots.Clear(); if (i % 2 == 0) punches++; }
    var s = c.Slabs.FirstOrDefault();
    Check(s != null && s.Dir == 1 && s.From == t && s.Cells.Count == (rows - 1) * t.Cols,
        $"cutting the bottom floor from the left topples the {rows - 1} floors above to the right ({s?.Cells.Count} blocks, dir {s?.Dir})");
    Check(c.Punches <= 3 * t.Cols + 2, $"the foundation takes three punches a block ({c.Punches} punches for {t.Cols} blocks)");
    var before = c.Towers[1].Intact;
    Run(c, 200, _ => In());
    Check(c.Slabs.Count == 0 && t.Intact == 0, "the top lands and shatters, leaving nothing of the tower");
    Check(c.Towers[1].Intact < before && c.Towers[1].Intact > 0, $"it smashes blocks of the next tower on the way down, but doesn't flatten it ({before} -> {c.Towers[1].Intact})");
}
// A top falling through a neighbour can cut a floor out of it and topple it too: a chain.
{
    var c = Quiet();
    var t0 = c.Towers[0];
    while (t0.Rows < 10) t0.Cells.Add(new[] { 2, 2, 2 });
    var t1 = c.Towers[1];
    while (t1.Rows > 6) t1.Cells.RemoveAt(t1.Rows - 1);
    for (var k = 0; k < t1.Cols; k++) t1.Cells[0][k] = 1;
    t0.Cells[0][0] = t0.Cells[0][1] = t0.Cells[0][2] = 1;
    Run(c, 40, _ => In(dx: 1));
    for (var i = 0; i < 400 && c.Topples == 0; i++) { c.Step(In(punch: i % 2 == 0), ev); c.Units.Clear(); c.Shots.Clear(); }
    Run(c, 200, _ => In());
    Check(c.BestChain >= 2 && t1.Intact == 0, $"a falling top landing on a tower with a cracked base knocks it over too: a chain (best chain {c.BestChain}, topples {c.Topples})");
}
// A transformer: punching it from the roof restores glow and blacks the tower out.
{
    var c = Quiet();
    var t = c.Towers[1];
    var a = c.Ape;
    var top = t.Top(t.Tr)!.Value;
    a.X = t.X + t.Tr * City.B + 1.5f - 3; a.Y = top - Ape.H; a.State = ApeState.Ground; a.Glow = 40;
    Run(c, 20, i => In(dy: 1, punch: i == 0));
    Check(!t.Powered && a.Glow >= 70 && c.Blackouts == 1, $"punching the transformer blacks out the tower and gives 30 glow ({a.Glow:0})");
}
// A tower knocked down to 30% crumbles all at once.
{
    var c = Quiet();
    var t = c.Towers[2];
    var total = t.Rows * t.Cols;
    var m = (int)(total * 0.3f);
    foreach (var row in t.Cells) Array.Fill(row, 0);
    for (var r = 0; r < m; r++) t.Cells[r][1] = 2;
    t.Cells[0][0] = 1;
    var a = c.Ape;
    a.X = t.X - Ape.W + City.Hug; a.Wx = t.X; a.Face = 1; a.State = ApeState.Climb; a.Y = City.Ground - Ape.H;
    Run(c, 20, i => In(punch: i == 0));
    Check(c.Crumbles == 1 && t.Intact == 0, $"dropping to 30% or less crumbles the tower ({m + 1} of {total} -> {t.Intact} left)");
}
// The night runs out: sunrise ends the game. Losing all glow ends it too.
{
    var c = Quiet();
    c.NightLeft = 2;
    Run(c, 5, _ => In());
    Check(c.Over && c.Dawned, "sunrise ends the run");
    c = Quiet();
    c.Ape.Glow = 5;
    c.Shots.Add(new Shot { X = c.Ape.Cx, Y = c.Ape.Cy, Damage = 6 });
    c.Step(In(), ev);
    Check(c.Over && !c.Dawned, "losing the last glow ends the run");
}
// Flattening the block pays the dawn bonus and brings the next block.
{
    var c = Quiet();
    foreach (var t in c.Towers) foreach (var row in t.Cells) Array.Fill(row, 0);
    var score = c.Score;
    Run(c, 1, _ => In());
    var bonus = c.Score - score;
    Run(c, City.ClearTicks + 2, _ => In());
    Check(bonus > 0 && c.Block == 2 && c.IntactLeft > 0, $"a flattened block pays the dawn bonus ({bonus}) and the next block rises (block {c.Block})");
}
// Speed follows the clock, not the frame rate.
{
    var c1 = 0.0; var g1 = new ToppleGame(() => c1, 5);
    var c2 = 0.0; var g2 = new ToppleGame(() => c2, 5);
    for (var i = 0; i < 300; i++) { c1 += 1000.0 / 30; g1.HandleInput(new Idle()); g1.Update(); }
    for (var i = 0; i < 150; i++) { c2 += 1000.0 / 15; g2.HandleInput(new Idle()); g2.Update(); }
    Check(Math.Abs(g1.City.Tick - 600) <= 4 && Math.Abs(g2.City.Tick - 600) <= 4, $"ten seconds is 600 ticks at 30 or 15 fps ({g1.City.Tick}, {g2.City.Tick})");
}

// Whole games with the computer player.
var snapDir = Environment.GetEnvironmentVariable("TOPPLE_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var brightest = 0.0;
var brightness = new List<double>();
var drawMs = new List<double>();
var cleared = new List<int>();
var firstClear = new List<double>();
for (var seed = 0; seed < games; seed++)
{
    var clock = 0.0;
    var game = new ToppleGame(() => clock, 1000 + seed);
    var bot = new Bot(game, new Random(seed), blunder: 0.08);
    var display = new PixelDisplay();
    var frames = 0;
    var watch = new Stopwatch();
    var firstAt = -1.0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 20)
    {
        clock += 33 + frames % 3 * 2;
        game.HandleInput(bot);
        game.Update();
        watch.Restart();
        game.Draw(display);
        drawMs.Add(watch.Elapsed.TotalMilliseconds);
        frames++;
        var mean = display.Mean();
        brightness.Add(mean);
        if (frames > 30) brightest = Math.Max(brightest, display.MeanOver(30, mean));
        if (firstAt < 0 && game.City.Block > 1) firstAt = clock / 1000;
        if (snapDir != null && seed == 0 && frames % 45 == 0)
            display.SavePng(Path.Combine(snapDir, $"{frames:00000}-{bot.Mode}.png"));
    }
    var c = game.City;
    cleared.Add(c.Block - 1);
    if (firstAt > 0) firstClear.Add(firstAt);
    Console.WriteLine($"     seed {seed}: {(c.Dawned ? "dawn" : c.Over ? "down" : "unfinished")} on block {c.Block} after {clock / 60000:0.0} min, score {c.Score}, " +
                      $"topples {c.Topples} (best chain {c.BestChain}), crumbles {c.Crumbles}, blackouts {c.Blackouts}, kills {c.Kills}, glow {c.Ape.Glow:0}, " +
                      $"first block {(firstAt > 0 ? $"{firstAt:0}s" : "-")}, hit by {string.Join(" ", c.HitBy.Select(kv => kv.Key + ":" + kv.Value))}");
    Check(game.State == GameOverState.EndOfGame, $"seed {seed}: the game ends properly ({game.State})");
    Check(game.FinalScore == c.Score, $"seed {seed}: the score goes to the high-score table ({game.FinalScore})");
    Check(display.OffScreen == 0, $"seed {seed}: nothing drawn off screen ({display.OffScreen})");
}
var clearedShare = cleared.Count(n => n > 0) / (double)games;
Check(clearedShare >= 0.6, $"a decent computer player flattens block 1 in most games ({clearedShare:P0}, blocks cleared {string.Join(",", cleared)})");
if (firstClear.Count > 0)
    Check(firstClear.Average() is > 15 and < 140, $"block 1 takes a while but fits in the night (average {firstClear.Average():0} s of 150)");
var avg = brightness.Average();
Check(avg < 40, $"frames stay dim enough for the supply: mean level {avg:0.0}/255, brightest second {brightest:0.0}");
Check(brightest < 90, $"no second-long stretch is too bright ({brightest:0.0})");
drawMs.Sort();
Console.WriteLine($"     drawing a frame: median {drawMs[drawMs.Count / 2]:0.00} ms, 99th percentile {drawMs[(int)(drawMs.Count * 0.99)]:0.00} ms (on this Mac)");

Check(Core.Sounds.Audio.PlayCount("topple stomp") > 0, "music: topple stomp plays");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class Idle : IPlayerConsole
{
    public JoystickDirection ReadJoystick() => JoystickDirection.None;
    public Buttons ReadButtons() => Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

class PixelDisplay : IDisplay
{
    private readonly Color[] pixels = new Color[64 * 64];
    private readonly Queue<double> recent = new();
    private double recentSum;
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x is < 0 or > 63 || y is < 0 or > 63) { OffScreen++; return; }
        pixels[y * 64 + x] = color;
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => SetPixel(x, y, color);
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => SetPixel(x, y, color);

    public double Mean() => pixels.Average(p => (p.R + p.G + p.B) / 3.0);

    public double MeanOver(int frames, double latest)
    {
        recent.Enqueue(latest);
        recentSum += latest;
        if (recent.Count > frames) recentSum -= recent.Dequeue();
        return recentSum / recent.Count;
    }

    /// <summary>Saves the frame as a PNG, each LED a 7×7 dot with a dark gap, like the panel.</summary>
    public void SavePng(string path)
    {
        const int s = 8, size = 64 * s;
        var raw = new byte[size * (size * 3 + 1)];
        for (var y = 0; y < size; y++)
        {
            var row = y * (size * 3 + 1);
            raw[row] = 0;
            for (var x = 0; x < size; x++)
            {
                var gap = x % s == s - 1 || y % s == s - 1;
                var c = gap ? Color.FromArgb(8, 8, 10) : pixels[y / s * 64 + x / s];
                raw[row + 1 + x * 3] = c.R; raw[row + 2 + x * 3] = c.G; raw[row + 3 + x * 3] = c.B;
            }
        }
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var hdr = new byte[13];
        BE(hdr, 0, size); BE(hdr, 4, size); hdr[8] = 8; hdr[9] = 2;
        Chunk(f, "IHDR", hdr);
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(raw);
            Chunk(f, "IDAT", ms.ToArray());
        }
        Chunk(f, "IEND", Array.Empty<byte>());
    }

    private static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        BE(len, 0, data.Length);
        s.Write(len);
        var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(td);
        var crc = Crc(td);
        var cb = new byte[4];
        BE(cb, 0, (int)crc);
        s.Write(cb);
    }

    private static uint Crc(byte[] d)
    {
        var c = 0xffffffffu;
        foreach (var b in d)
        {
            c ^= b;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320u ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xffffffffu;
    }
}



/// <summary>
/// Plays through the controller like a decent but fallible player: picks the tallest tower, comes at it
/// from the side that drops it onto another tower, hugs the corner at street level and punches the
/// floor out; climbs up for a transformer when the glow runs low; punches tanks that come close and
/// helicopters overhead, and roars when crowded. Now and then it does the wrong thing for a moment.
/// </summary>
class Bot : IPlayerConsole
{
    private readonly ToppleGame game;
    private readonly Random rng;
    private readonly double blunder;
    private int blunderFor, bdx, bdy, lastTick = -1, stuck, lastIntact, wander;
    private bool red, green, blue, redWas;
    private int dx, dy;
    public string Mode = "start";

    public Bot(ToppleGame game, Random rng, double blunder)
    {
        this.game = game;
        this.rng = rng;
        this.blunder = blunder;
    }

    private void Tap() { red = !redWas; }

    private void Think()
    {
        var c = game.City;
        var a = c.Ape;
        dx = dy = 0;
        red = green = blue = false;
        if (c.Over || c.Clearing) { Mode = "wait"; return; }
        if (blunderFor > 0) { blunderFor--; dx = bdx; dy = bdy; Mode = "blunder"; return; }
        if (rng.NextDouble() < blunder / 60) { blunderFor = rng.Next(10, 40); bdx = rng.Next(-1, 2); bdy = rng.Next(-1, 2); }

        var intact = c.IntactLeft;
        if (intact != lastIntact) { lastIntact = intact; stuck = 0; } else stuck++;
        if (stuck > 900) { wander = 120; stuck = 0; }
        if (wander > 0) { wander--; Mode = "wander"; dx = wander / 40 % 2 == 0 ? 1 : -1; green = wander % 30 == 0; return; }

        // Roar when crowded.
        var near = c.Units.Count(u => u.Kind != UnitKind.Gunner && MathF.Abs(u.X - a.Cx) < 13 && MathF.Abs(u.Y - a.Cy) < 13)
                   + c.Shots.Count(s => MathF.Abs(s.X - a.Cx) < 9 && MathF.Abs(s.Y - a.Cy) < 9);
        if (near >= 2 && a.RoarCd <= 0 && a.Glow > 45) { blue = true; Mode = "roar"; return; }

        // Tanks close by on the street: let go of the wall, face and punch.
        if (a.Y + Ape.H >= City.Ground - 0.5f)
        {
            var tank = c.Units.FirstOrDefault(u => u.Kind == UnitKind.Tank && MathF.Abs(u.X - a.Cx) < 12);
            if (tank != null)
            {
                Mode = "tank";
                var f = tank.X > a.Cx ? 1 : -1;
                if (a.State == ApeState.Climb) { if (f == a.Face) Tap(); else dy = 1; return; }
                if (a.Face != f || MathF.Abs(tank.X - a.Cx) > 8) dx = f;
                else Tap();
                return;
            }
        }
        // A helicopter overhead while on a roof: punch up.
        if (a.State == ApeState.Ground && a.Y + Ape.H < City.Ground - 1)
        {
            var heli = c.Units.FirstOrDefault(u => u.Kind == UnitKind.Heli && MathF.Abs(u.X - (a.X + 3)) < 5 && u.Y > a.Y - 9 && u.Y < a.Y);
            if (heli != null) { Mode = "heli"; dy = -1; Tap(); return; }
        }

        // Low on glow: go and eat a transformer.
        var power = c.Towers.Where(t => t.HasTransformer).OrderBy(t => MathF.Abs(t.X + t.W / 2f - a.Cx)).FirstOrDefault();
        if (a.Glow < 50 && power != null) { Refuel(c, a, power); return; }

        // Wreck: the tallest tower, from the side that drops it onto another.
        var target = c.Towers.Where(t => t.Intact > 0).OrderByDescending(t => t.Intact * 10 - MathF.Abs(t.X + t.W / 2f - a.Cx)).FirstOrDefault();
        if (target == null) { Mode = "idle"; return; }
        var rightOf = c.Towers.Any(t => t != target && t.Intact > 0 && t.X > target.X);
        var leftOf = c.Towers.Any(t => t != target && t.Intact > 0 && t.X < target.X);
        var side = rightOf ? -1 : leftOf ? 1 : (a.Cx < target.X + target.W / 2f ? -1 : 1);
        if (side < 0 && target.X < Ape.W + 1) side = 1;
        if (side > 0 && target.X + target.W > 64 - Ape.W - 1) side = -1;
        var edge = side < 0 ? target.X : target.X + target.W - 1;

        if (a.State == ApeState.Climb)
        {
            if (a.Wx == edge)
            {
                Mode = "cut";
                if (a.Y + Ape.H < City.Ground - 0.5f) dy = 1;
                Tap();
                return;
            }
            Mode = "letgo";
            dx = -a.Face;
            return;
        }
        Mode = "walk";
        var standX = side < 0 ? target.X - Ape.W - 1 : target.X + target.W + 1;
        var onRoof = a.Y + Ape.H < City.Ground - 1;
        if (onRoof) { dx = standX > a.X ? 1 : -1; return; }
        if (MathF.Abs(a.X - standX) > 1.5f) { dx = standX > a.X ? 1 : -1; if (stuck % 200 == 199) green = true; return; }
        dx = -side;
    }

    private void Refuel(City c, Ape a, Tower t)
    {
        Mode = "refuel";
        var tx = t.X + t.Tr * City.B + 1.5f;
        var onIt = a.State == ApeState.Ground && c.TowerAt(a.Cx) == t && a.Y + Ape.H < City.Ground - 1;
        if (onIt)
        {
            var want = tx - 3;
            if (MathF.Abs(a.X - want) > 1) { dx = want > a.X ? 1 : -1; return; }
            dy = 1;
            Tap();
            return;
        }
        if (a.State == ApeState.Climb)
        {
            if (c.TowerAt(a.Wx) == t) { dy = -1; return; }
            dx = -a.Face;
            return;
        }
        var side = a.Cx < t.X + t.W / 2f ? -1 : 1;
        if (side < 0 && t.X < Ape.W + 1) side = 1;
        if (side > 0 && t.X + t.W > 64 - Ape.W - 1) side = -1;
        var standX = side < 0 ? t.X - Ape.W - 1 : t.X + t.W + 1;
        if (a.Y + Ape.H < City.Ground - 1 && c.TowerAt(a.Cx) != t) { dx = t.X > a.X ? 1 : -1; return; }
        if (MathF.Abs(a.X - standX) > 1.5f) { dx = standX > a.X ? 1 : -1; return; }
        dx = -side;
    }

    private void Update()
    {
        var tick = game.City.Tick;
        if (tick == lastTick) return;
        lastTick = tick;
        Think();
        redWas = red;
    }

    public JoystickDirection ReadJoystick()
    {
        Update();
        var d = JoystickDirection.None;
        if (dx < 0) d |= JoystickDirection.Left;
        if (dx > 0) d |= JoystickDirection.Right;
        if (dy < 0) d |= JoystickDirection.Up;
        if (dy > 0) d |= JoystickDirection.Down;
        return d;
    }

    public Buttons ReadButtons()
    {
        Update();
        var b = Buttons.None;
        if (red) b |= Buttons.Red;
        if (green) b |= Buttons.Green;
        if (blue) b |= Buttons.Blue;
        return b;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
