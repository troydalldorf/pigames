// Headless checks for Cinderdeep, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/CinderdeepSim [seeds]
// Checks the grain rules on small test boxes, proves that every generated cave can be dug through from
// the start to the portal, then plays whole games through the controllers with a path-finding
// computer tinker that digs with sparks: solo caves and a full race. Fails loudly if anything throws,
// draws off the screen or never ends. CINDERDEEP_SNAP=<dir> saves frames as PNGs.
using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using Cinderdeep;
using Cinderdeep.Bits;
using Core;
using Core.Display;

var failures = 0;
var seeds = args.Length > 0 ? int.Parse(args[0]) : 12;
var snapDir = Environment.GetEnvironmentVariable("CINDERDEEP_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- Grain rules, in an empty walled box ----------

Grid Box()
{
    var g = new Grid(5);
    for (var y = 0; y < Grid.H; y++)
    for (var x = 0; x < Grid.W; x++)
        g.M[Grid.Idx(x, y)] = x < 2 || y < 2 || x > Grid.W - 3 || y > Grid.H - 3 ? Mat.Rock : Mat.Empty;
    return g;
}
void Fill(Grid g, int x0, int y0, int w, int h, Mat m)
{
    for (var y = y0; y < y0 + h; y++)
    for (var x = x0; x < x0 + w; x++)
        g.Put(Grid.Idx(x, y), m);
}
{
    var g = Box();
    Fill(g, 90, 10, 10, 6, Mat.Water);
    for (var i = 0; i < 400; i++) g.Step();
    Check(g.Count(Mat.Water) == 60, $"water falls and spreads without being lost ({g.Count(Mat.Water)} of 60)");
    var rows = Enumerable.Range(0, Grid.H).Where(y => Enumerable.Range(0, Grid.W).Any(x => g.M[Grid.Idx(x, y)] == Mat.Water)).ToList();
    Check(rows.Min() >= Grid.H - 4, $"and it ends in a layer on the floor, not hanging in the air (rows {rows.Min()}-{rows.Max()})");

    g = Box();
    Fill(g, 40, 90, 20, 4, Mat.Lava);
    Fill(g, 40, 60, 20, 4, Mat.Water);
    for (var i = 0; i < 300; i++) g.Step();
    Check(g.Count(Mat.Stone) > 5, $"water on lava turns it to stone ({g.Count(Mat.Stone)} grains)");

    g = Box();
    Fill(g, 20, 96, 40, 1, Mat.Rock);
    Fill(g, 20, 95, 40, 1, Mat.Powder);
    g.Ignite(Grid.Idx(20, 95));
    for (var i = 0; i < 20; i++) g.Step();
    Check(g.Count(Mat.Powder) == 0, $"one spark sets off a whole gunpowder vein ({g.Count(Mat.Powder)} left)");

    g = Box();
    Fill(g, 50, 50, 12, 1, Mat.Wood);
    g.Ignite(Grid.Idx(50, 50));
    for (var i = 0; i < 900; i++) g.Step();
    Check(g.Count(Mat.Wood) == 0 && g.Count(Mat.Fire) == 0, $"a lit plank burns away and goes out ({g.Count(Mat.Wood)} wood left)");

    g = Box();
    Fill(g, 50, 80, 10, 18, Mat.Dirt);
    Fill(g, 50, 76, 10, 3, Mat.Acid);
    for (var i = 0; i < 400; i++) g.Step();
    Check(g.Count(Mat.Dirt) < 170, $"acid eats into dirt ({180 - g.Count(Mat.Dirt)} grains eaten)");

    g = Box();
    Fill(g, 60, 80, 1, 18, Mat.Rock);
    Fill(g, 67, 80, 1, 18, Mat.Rock);
    Fill(g, 61, 70, 6, 6, Mat.Oil);
    Fill(g, 61, 60, 6, 6, Mat.Water);
    for (var i = 0; i < 400; i++) g.Step();
    int topOil = 99, bottomWater = 0;
    for (var y = 0; y < Grid.H; y++)
    for (var x = 61; x < 67; x++)
    {
        if (g.M[Grid.Idx(x, y)] == Mat.Oil) topOil = Math.Min(topOil, y);
        if (g.M[Grid.Idx(x, y)] == Mat.Water) bottomWater = Math.Max(bottomWater, y);
    }
    var oilRows = Enumerable.Range(0, Grid.H).Where(y => Enumerable.Range(61, 6).Any(x => g.M[Grid.Idx(x, y)] == Mat.Oil)).ToList();
    Check(oilRows.Count > 0 && oilRows.Max() < bottomWater, $"oil poured under water rises to float on it (oil rows {oilRows.FirstOrDefault()}-{oilRows.LastOrDefault()}, water to {bottomWater})");
}

// ---------- Caves ----------

{
    var a = new Grid(1);
    var b = new Grid(2);
    var la = Cave.Generate(a, 4242, 1);
    var lb = Cave.Generate(b, 4242, 1);
    Check(a.M.SequenceEqual(b.M) && la.PortalX == lb.PortalX && la.Mites.Count == lb.Mites.Count, "one seed makes the same cave twice, settling included (the race needs this)");

    var open = 0;
    var bad = new List<int>();
    var mites = 0;
    var sw = Stopwatch.StartNew();
    for (var s = 1; s <= 100; s++)
    {
        var g = new Grid(s);
        var l = Cave.Generate(g, World.CaveSeed(s, 1 + s % 4), 1 + s % 4);
        mites += l.Mites.Count;
        if (Reachable(g, l.SpawnX, l.SpawnY, l.PortalX, l.PortalY)) open++;
        else bad.Add(s);
        if (!Cave.Free(g, l.SpawnX, l.SpawnY, 3, 5)) bad.Add(-s);
    }
    Check(open == 100 && bad.Count == 0, $"100 caves can all be dug from the start to the portal, starting clear ({string.Join(",", bad)})");
    Check(mites > 300, $"caves have mites ({mites / 100.0:0.0} per cave)");
    Console.WriteLine($"     generating a cave takes {sw.ElapsedMilliseconds / 100.0:0} ms");
}

// ---------- Solo games through the controllers ----------

{
    var cleared = 0;
    var deaths = 0;
    var tickMs = new List<double>();
    var drawMs = new List<double>();
    var offScreen = 0;
    var maxBright = 0f;
    var causes = new Dictionary<string, int>();
    for (var s = 1; s <= seeds; s++)
    {
        var clock = 0.0;
        var game = new CinderdeepGame(CinderdeepMode.Solo, () => clock, s * 97);
        var pilot = new Pilot(game, 0, new Random(s));
        var display = new CheckingDisplay();
        var w0 = game.WorldOf(0);
        var died = false;
        for (var f = 0; f < 30 * 180 && game.State == GameOverState.None && game.WorldOf(0).CavesCleared == 0; f++)
        {
            game.HandleInput(pilot);
            clock += 1000.0 / 30;
            var t0 = Stopwatch.GetTimestamp();
            game.Update();
            tickMs.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            if (game.WorldOf(0).P.Dead && !died)
            {
                deaths++;
                causes[game.WorldOf(0).P.Cause] = causes.GetValueOrDefault(game.WorldOf(0).P.Cause) + 1;
            }
            died = game.WorldOf(0).P.Dead;
            if (f % 3 == 0)
            {
                t0 = Stopwatch.GetTimestamp();
                game.Draw(display);
                drawMs.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                maxBright = Math.Max(maxBright, game.ViewOf(0).LastBrightness);
            }
            if (Environment.GetEnvironmentVariable("CINDERDEEP_TRACE") == s.ToString() && f % 150 == 0)
            {
                var tw = game.WorldOf(0);
                Console.WriteLine($"     t{f / 30}s at ({tw.P.X:0.0},{tw.P.Y:0.0}) ground {tw.P.Grounded} liquid {tw.P.InLiquid} fuel {tw.P.Fuel:0.00} hp {tw.P.Hp:0} portal ({tw.PortalX},{tw.PortalY}) {pilot.Debug}");
            }
            if (snapDir != null && s <= 2 && f % 150 == 75)
            {
                var px = new PixelDisplay();
                game.Draw(px);
                px.SavePng(Path.Combine(snapDir, $"solo{s}-{f / 30:000}s.png"));
            }
        }
        offScreen += display.OffScreen;
        var w = game.WorldOf(0);
        if (w.CavesCleared > 0) cleared++;
        Console.WriteLine($"     seed {s}: {(w.CavesCleared > 0 ? "cleared" : "not cleared")} in {w.Ticks / 30}s, gold {w.Gold}, mites killed {w.MitesKilled}, lives left {game.Lives}");
    }
    Console.WriteLine("     deaths: " + string.Join(", ", causes.Select(c => $"{c.Key} {c.Value}")));
    Check(cleared * 10 >= seeds * 6, $"the computer tinker clears at least 60% of first caves ({cleared}/{seeds}, {deaths} deaths)");
    Check(offScreen == 0, $"nothing draws off the screen ({offScreen})");
    tickMs.Sort();
    drawMs.Sort();
    Console.WriteLine($"     tick: median {tickMs[tickMs.Count / 2]:0.00} ms, 99th {tickMs[tickMs.Count * 99 / 100]:0.00} ms; draw: median {drawMs[drawMs.Count / 2]:0.00} ms; brightest frame before the ceiling {maxBright:0}");
    Check(tickMs[tickMs.Count * 99 / 100] < 8, "a tick takes well under a frame on the Mac (the Pi 4 is roughly 5x slower)");
}

// A game with no one playing still ends: the mites and the cave get you, three times.
{
    var clock = 0.0;
    var game = new CinderdeepGame(CinderdeepMode.Solo, () => clock, 3);
    var idle = new IdlePad();
    var f = 0;
    for (; f < 30 * 600 && game.State == GameOverState.None; f++)
    {
        // Press green now and then so deaths are retried, and walk into trouble.
        idle.Buttons = f % 40 < 2 ? Buttons.Green : Buttons.None;
        idle.Stick = JoystickDirection.Right;
        game.HandleInput(idle);
        // Hurry it along: drop the tinker in lava every so often.
        var w = game.WorldOf(0);
        if (!w.P.Dead && f % 300 == 299)
            for (var y = 0; y < 5; y++) w.Grid.Put(Grid.Idx((int)w.P.X + 1, (int)w.P.Y + y), Mat.Lava);
        clock += 1000.0 / 30;
        game.Update();
    }
    Check(game.State == GameOverState.EndOfGame && game.Lives == 0, $"three deaths end a solo game ({f / 30}s, lives {game.Lives})");
    Check(game.FinalScore == CinderdeepGame.Score(game.WorldOf(0)), $"its score is gold plus 100 per cave ({game.FinalScore})");
}

// ---------- A race ----------

{
    var clock = 0.0;
    var game = new CinderdeepGame(CinderdeepMode.Race, () => clock, 777);
    var p1 = new Pilot(game, 0, new Random(1));
    var p2 = new Pilot(game, 1, new Random(2));
    var display = new CheckingDisplay();
    Check(game.WorldOf(0).Grid.M.SequenceEqual(game.WorldOf(1).Grid.M), "both racers start in the same cave");
    var f = 0;
    for (; f < 30 * 900 && game.State == GameOverState.None; f++)
    {
        game.HandleInput(p1);
        game.Handle2PInput(p2);
        clock += 1000.0 / 30;
        game.Update();
        if (f % 4 == 0) game.Draw(display);
        if (snapDir != null && f % 300 == 150)
        {
            var px = new PixelDisplay();
            game.Draw(px);
            px.SavePng(Path.Combine(snapDir, $"race-{f / 30:000}s.png"));
        }
    }
    Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins,
        $"a race ends with a winner ({game.State} after {f / 30}s; caves {game.WorldOf(0).CavesCleared} v {game.WorldOf(1).CavesCleared})");
    Check(display.OffScreen == 0, "the split screen stays on its halves");
}

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

// Spawn to portal through anything but rock: what sparks alone can dig.
static bool Reachable(Grid g, int sx, int sy, int px, int py)
{
    bool Fits(int x, int y)
    {
        for (var v = 0; v < 5; v++)
        for (var u = 0; u < 3; u++)
            if (g.At(x + u, y + v) == Mat.Rock) return false;
        return true;
    }
    var seen = new bool[Grid.N];
    var stack = new Stack<(int, int)>();
    stack.Push((sx, sy));
    while (stack.Count > 0)
    {
        var (x, y) = stack.Pop();
        if (x + 3 > px && x < px + 5 && y + 5 > py && y < py + 7) return true;
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            int a = x + dx, b = y + dy;
            if (a < 0 || b < 0 || a > Grid.W - 3 || b > Grid.H - 5 || seen[b * Grid.W + a]) continue;
            seen[b * Grid.W + a] = true;
            if (Fits(a, b)) stack.Push((a, b));
        }
    }
    return false;
}

/// <summary>
/// A computer tinker that plays through the controller. Every few ticks it finds the cheapest way to
/// the portal for its 3×5 body (open grains cheap, dirt and planks dearer since they must be blasted,
/// rock and gunpowder impossible, lava and acid very dear), then walks, jumps and hovers along it, and
/// aims sparks at whatever blocks the way. It shoots mites that come close and presses green to retry.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly CinderdeepGame game;
    private readonly int seat;
    private readonly Random random;
    private List<(int X, int Y)> path = new();
    private int planAt = -99, stuckTicks, lastBuilds = -1;
    private int bestRemaining = int.MaxValue, stuckBuilds = -1;
    private bool jumpHeld;
    private JoystickDirection stick;
    private Buttons buttons;

    public Pilot(CinderdeepGame game, int seat, Random random)
    {
        this.game = game;
        this.seat = seat;
        this.random = random;
    }

    public JoystickDirection ReadJoystick()
    {
        Decide();
        return stick;
    }

    public Buttons ReadButtons() => buttons;
    public string Debug = "";
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private void Decide()
    {
        var w = game.WorldOf(seat);
        var p = w.P;
        stick = JoystickDirection.None;
        buttons = Buttons.None;
        if (p.Dead)
        {
            jumpHeld = !jumpHeld;
            if (jumpHeld) buttons = Buttons.Green;
            return;
        }
        if (w.Builds != lastBuilds || w.Ticks - planAt > 8)
        {
            lastBuilds = w.Builds;
            planAt = w.Ticks;
            path = Plan(w);
        }
        var cx = (int)MathF.Round(p.X);
        var cy = (int)MathF.Round(p.Y);
        var at = 0;
        var best = int.MaxValue;
        for (var i = 0; i < path.Count; i++)
        {
            var d = Math.Abs(path[i].X - cx) + Math.Abs(path[i].Y - cy);
            if (d < best) { best = d; at = i; }
        }
        var target = path.Count == 0 ? (w.PortalX, w.PortalY) : path[Math.Min(path.Count - 1, at + 4)];
        var dx = target.Item1 - p.X;
        var dy = target.Item2 - p.Y;

        // Stuck: the way left to go hasn't shrunk for a while (bobbing up and down doesn't count).
        var remaining = path.Count - at;
        if (remaining < bestRemaining - 1 || w.Builds != stuckBuilds)
        {
            bestRemaining = remaining;
            stuckBuilds = w.Builds;
            stuckTicks = 0;
        }
        else stuckTicks++;

        var right = dx > .4f;
        var left = dx < -.4f;
        var jump = false;
        if (dy < -.6f || (stuckTicks > 10 && (left || right)))
        {
            // Up: a fresh press from the ground, then keep holding to hover.
            jump = p.Grounded ? !jumpHeld : true;
        }
        if (p.InLiquid && dy < 0) jump = true;

        // Dig: the first solid grain along the next few steps of the path.
        (int X, int Y)? block = null;
        for (var i = at; i < Math.Min(path.Count, at + 6) && block == null; i++)
        {
            var (bx, by) = path[i];
            for (var v = 0; v < 5 && block == null; v++)
            for (var u = 0; u < 3; u++)
                if (Materials.Blocks(w.Grid.At(bx + u, by + v))) { block = (bx + u, by + v); break; }
        }
        var spark = false;
        int ax = 0, ay = 0;
        if (block is { } bl)
        {
            var ex = bl.X - p.CenterX;
            var ey = bl.Y - p.CenterY;
            ax = Math.Abs(ex) > .4f ? Math.Sign(ex) : 0;
            ay = Math.Abs(ey) > .4f ? Math.Sign(ey) : 0;
            spark = true;
        }
        foreach (var m in w.Mites)
        {
            var mx = m.X + 1.5f - p.CenterX;
            var my = m.Y + 1 - p.CenterY;
            if (Math.Abs(mx) < 12 && Math.Abs(my) < 4)
            {
                ax = Math.Sign(mx);
                ay = 0;
                spark = true;
            }
        }
        if (stuckTicks > 60 && random.NextDouble() < .3)
        {
            spark = true;
            ax = random.Next(3) - 1;
            ay = random.Next(3) - 1;
        }
        if (spark)
        {
            // Aiming sets the walk direction too; aim straight up or down by holding only the stick's up or down.
            right = ax > 0 || (ax == 0 && ay == 0 && right);
            left = ax < 0 || (ax == 0 && ay == 0 && left);
            if (ax == 0 && ay != 0) right = left = false;
        }
        Debug = $"path {path.Count} at {at} target ({target.Item1},{target.Item2}) block {block} stuck {stuckTicks} spark {spark} jump {jump} aim ({ax},{ay})";
        if (right) stick |= JoystickDirection.Right;
        if (left) stick |= JoystickDirection.Left;
        if (ay < 0) stick |= JoystickDirection.Up;
        if (ay > 0) stick |= JoystickDirection.Down;
        jumpHeld = jump;
        if (jump) buttons |= Buttons.Green;
        if (spark) buttons |= Buttons.Blue;
    }

    /// <summary>Dijkstra over body positions to the portal.</summary>
    private static List<(int, int)> Plan(World w)
    {
        const int Wd = Grid.W, Ht = Grid.H;
        var g = w.Grid;
        var cost = new int[Grid.N];
        for (var y = 0; y <= Ht - 5; y++)
        for (var x = 0; x <= Wd - 3; x++)
        {
            var c = 1;
            for (var v = 0; v < 5 && c >= 0; v++)
            for (var u = 0; u < 3; u++)
            {
                var m = g.At(x + u, y + v);
                if (m is Mat.Rock or Mat.Powder) { c = -1; break; }
                if (m is Mat.Lava or Mat.Acid) c += 60;
                else if (m == Mat.Fire) c += 8;
                else if (Materials.KindOf[(int)m] is Kind.Solid or Kind.Powder) c += 4;
            }
            cost[y * Wd + x] = c;
        }
        var dist = new int[Grid.N];
        var prev = new int[Grid.N];
        Array.Fill(dist, int.MaxValue);
        Array.Fill(prev, -1);
        int sx = Math.Clamp((int)MathF.Round(w.P.X), 0, Wd - 3), sy = Math.Clamp((int)MathF.Round(w.P.Y), 0, Ht - 5);
        var start = sy * Wd + sx;
        dist[start] = 0;
        var queue = new PriorityQueue<int, int>();
        queue.Enqueue(start, 0);
        var goal = -1;
        while (queue.TryDequeue(out var i, out var d))
        {
            if (d > dist[i]) continue;
            int x = i % Wd, y = i / Wd;
            if (x + 3 > w.PortalX && x < w.PortalX + 5 && y + 5 > w.PortalY && y < w.PortalY + 7) { goal = i; break; }
            for (var k = 0; k < 4; k++)
            {
                int a = x + (k == 0 ? 1 : k == 1 ? -1 : 0), b = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                if (a < 0 || b < 0 || a > Wd - 3 || b > Ht - 5) continue;
                var j = b * Wd + a;
                if (cost[j] < 0) continue;
                var nd = d + cost[j] + (k == 3 ? 1 : 0);
                if (nd >= dist[j]) continue;
                dist[j] = nd;
                prev[j] = i;
                queue.Enqueue(j, nd);
            }
        }
        var result = new List<(int, int)>();
        for (var i = goal; i >= 0; i = prev[i]) result.Add((i % Wd, i / Wd));
        result.Reverse();
        return result;
    }
}

class IdlePad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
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
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }

    /// <summary>Saves as a PNG, each LED a 6x6 square with a dark gap, like the panel.</summary>
    public void SavePng(string path)
    {
        const int S = 6, N = 64 * S;
        var raw = new MemoryStream();
        for (var y = 0; y < N; y++)
        {
            raw.WriteByte(0);
            for (var x = 0; x < N; x++)
            {
                var gap = x % S == S - 1 || y % S == S - 1;
                var c = gap ? Color.FromArgb(8, 8, 10) : pixels[x / S, y / S];
                raw.WriteByte(c.R);
                raw.WriteByte(c.G);
                raw.WriteByte(c.B);
            }
        }
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, true)) raw.WriteTo(z);
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        WriteInt(header, 0, N);
        WriteInt(header, 4, N);
        header[8] = 8;
        header[9] = 2;
        Chunk(f, "IHDR", header);
        Chunk(f, "IDAT", packed.ToArray());
        Chunk(f, "IEND", Array.Empty<byte>());
    }

    private static void WriteInt(byte[] b, int at, int v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteInt(len, 0, data.Length);
        s.Write(len);
        var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(body);
        var crc = 0xffffffffu;
        foreach (var x in body)
        {
            crc ^= x;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xedb88320u ^ (crc >> 1) : crc >> 1;
        }
        var c = new byte[4];
        WriteInt(c, 0, (int)~crc);
        s.Write(c);
    }
}
