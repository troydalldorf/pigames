// dotnet run --project tests/LaserLabSim
// LASERLAB_SNAP=/tmp/lab saves 8x PNG snapshots of the real game frames.
// LASERLAB_FAST=1 skips the exhaustive per-chamber search (keeps everything else).
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using LaserLab;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off");
var data = Path.Combine(Path.GetTempPath(), "laserlab-sim-" + Guid.NewGuid().ToString("N")[..8]);
Environment.SetEnvironmentVariable("PIGAMES_DATA", data);
int failures = 0;
void Check(bool good, string message)
{
    Console.WriteLine($"{(good ? "ok  " : "FAIL")} {message}");
    if (!good) failures++;
}

var snaps = Environment.GetEnvironmentVariable("LASERLAB_SNAP");
var fast = Environment.GetEnvironmentVariable("LASERLAB_FAST") == "1";
if (snaps != null) Directory.CreateDirectory(snaps);
var frame = new Panel();
void Snapshot(LaserLabGame game, string name)
{
    frame.Clear();
    game.Draw(frame);
    if (snaps != null) Png.Save(Path.Combine(snaps, name + ".png"), frame.Pixels, 8);
}

// ---------- Optics rules ----------

foreach (var dir in Enum.GetValues<Direction>())
foreach (var back in new[] { false, true })
    Check(Optics.Reflect(Optics.Reflect(dir, back), back) == dir && Optics.Reflect(dir, back) != dir,
        $"reflection is reversible: {dir} {(back ? "backslash" : "slash")}");

LabLevel Bench(params string[] rows) => new("TEST", "", rows);
const string E = ".. .. .. .. .. .. .. .. ..";
{
    var wrong = Bench(">G .. .. r< .. .. .. .. ..", E, E, E, E, E, E);
    Check(!Optics.Trace(wrong, wrong.SolvedBench()).Solved, "a target given the wrong colour stays unsatisfied");
    var back = Bench("r< .. .. .. <R .. .. .. ..", E, E, E, E, E, E);
    Check(!Optics.Trace(back, back.SolvedBench()).Solved, "light on a target's back doesn't count: only its window");
    var mix = Bench(">R .. .. .. S/ .. .. .. y<", E, E, E, E, E, ".. .. .. .. ^G .. .. .. ..");
    var mixTrace = Optics.Trace(mix, mix.SolvedBench());
    Check(mixTrace.Solved && mixTrace.Rays.Any(r => r.Bands == (Bands.R | Bands.G)), "a splitter merges red and green into one yellow beam");
    var spoiled = Bench(">R .. .. .. S/ .. .. .. r<", E, E, E, E, E, ".. .. .. .. ^G .. .. .. ..");
    Check(!Optics.Trace(spoiled, spoiled.SolvedBench()).Solved, "extra light spoils a target (red target given yellow)");
    var filtered = Bench(">R .. .. .. S/ FG .. .. g<", E, E, E, E, E, ".. .. .. .. ^G .. .. .. ..");
    Check(Optics.Trace(filtered, filtered.SolvedBench()).Solved, "a green filter strips red out of a yellow beam");
    var sensor = Bench(">R .. !! .. r< .. .. .. ..", E, E, E, E, E, E);
    var st = Optics.Trace(sensor, sensor.SolvedBench());
    Check(!st.Solved && st.TrippedSensors.Count == 1, "a lit keep-dark sensor fails the bench and blocks the beam");
    var loop = Bench(".. M\\ .. .. M/ .. .. .. ..", ">R S/ .. .. .. .. .. .. r<", E, E, ".. M/ .. .. M\\ .. .. .. ..", E, E);
    Check(Optics.Trace(loop, loop.SolvedBench()).Rays.Count <= LabLevel.Cells * 4, "loops through a splitter terminate");
    var solved = Solver.Solve(mix);
    Check(solved.Complete && solved.Solutions == 1 && solved.MinParts == 1, "solver finds the one mix");
}

// ---------- Every chamber: solvable, stored solution minimal, difficulty ----------

var levels = LabCampaign.Levels;
var reports = new ConcurrentDictionary<int, (SolveReport Report, long Ms)>();
if (!fast)
{
    Parallel.For(0, levels.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
    {
        var sw = Stopwatch.StartNew();
        reports[i] = (Solver.Solve(levels[i], 400_000_000, 4), sw.ElapsedMilliseconds);
    });
}
Console.WriteLine();
Console.WriteLine("| # | Chamber | Lesson | Tray | Stored | Min parts | Solutions | At min | Search nodes |");
Console.WriteLine("|---|---|---|---|---|---|---|---|---|");
for (var i = 0; i < levels.Count; i++)
{
    var l = levels[i];
    var lab = LabCampaign.LabOf(i);
    var code = $"{lab}-{i - LabCampaign.FirstOf(lab) + 1}";
    var stored = Optics.Trace(l, l.SolvedBench()).Solved;
    var start = Optics.Trace(l, l.EmptyBench()).Solved;
    Check(stored && !start && l.TrayTotal >= l.Solution.Count, $"{code} {l.Name}: stored solution works, empty bench doesn't");
    if (fast) continue;
    var (r, ms) = reports[i];
    Check(r.Complete && r.Solutions >= 1 && r.MinParts == l.Solution.Count,
        $"{code} {l.Name}: search complete ({ms} ms), solvable, stored solution is a shortest ({r.MinParts} parts)");
    Console.WriteLine($"| {code} | {l.Name} | {l.Lesson} | {l.TrayTotal} | {l.Solution.Count} | {r.MinParts} | {r.Solutions} | {r.MinSolutions} | {r.Nodes:N0} |");
}
if (!fast)
{
    // The curve: the reactor needs big builds with few ways through.
    var last = LabCampaign.Labs.Count;
    for (var i = LabCampaign.FirstOf(last); i <= LabCampaign.LastOf(last); i++)
        Check(reports[i].Report.MinParts >= 6 && reports[i].Report.MinSolutions <= 2,
            $"{levels[i].Name}: late chamber needs 6+ parts ({reports[i].Report.MinParts}) with at most 2 shortest builds ({reports[i].Report.MinSolutions})");
    var firstNodes = Enumerable.Range(0, LabCampaign.Labs[0].Levels.Count).Average(i => (double)reports[i].Report.Nodes);
    var lastNodes = Enumerable.Range(LabCampaign.FirstOf(last), LabCampaign.Labs[last - 1].Levels.Count).Average(i => (double)reports[i].Report.Nodes);
    Check(lastNodes > 100 * firstNodes, $"search grows across the campaign (lab 1 mean {firstNodes:N0} nodes, lab {last} mean {lastNodes:N0})");
}
Console.WriteLine();

// ---------- Controls ----------

var c1 = new Pad(); var c2 = new Pad();
void Tick(LaserLabGame game, int steps = 1)
{
    for (var i = 0; i < steps; i++)
    {
        game.HandleInput(c1); game.Handle2PInput(c2); game.Update();
        frame.Clear(); game.Draw(frame);
    }
}
void Tap(LaserLabGame game, Pad pad, Buttons button)
{
    pad.Buttons = button; Tick(game);
    pad.Buttons = Buttons.None; Tick(game);
}
void Hold(LaserLabGame game, Pad pad, Buttons button, int steps)
{
    pad.Buttons = button; Tick(game, steps);
    pad.Buttons = Buttons.None; Tick(game);
}
void Move(LaserLabGame game, Cell target, int player)
{
    var pad = player == 1 ? c1 : c2;
    var guard = 0;
    while (game.Cursor(player) != target && guard++ < 60)
    {
        var c = game.Cursor(player);
        var direction = target.X > c.X ? JoystickDirection.Right : target.X < c.X ? JoystickDirection.Left :
            target.Y > c.Y ? JoystickDirection.Down : JoystickDirection.Up;
        if (player == 2) direction = direction switch
        {
            JoystickDirection.Right => JoystickDirection.Left, JoystickDirection.Left => JoystickDirection.Right,
            JoystickDirection.Up => JoystickDirection.Down, _ => JoystickDirection.Up
        };
        pad.Stick = direction; Tick(game); pad.Stick = JoystickDirection.None; Tick(game);
    }
    if (game.Cursor(player) != target) throw new Exception($"Cursor {player} didn't arrive");
}
void Select(LaserLabGame game, Part part, int player)
{
    var pad = player == 1 ? c1 : c2;
    var guard = 0;
    while (game.Selected(player) != part && guard++ < 6) Tap(game, pad, Buttons.Blue);
    if (game.Selected(player) != part) throw new Exception($"Couldn't select {part}");
}
void Build(LaserLabGame game, Placement p, int player)
{
    var pad = player == 1 ? c1 : c2;
    Move(game, Cell.At(p.Cell), player);
    Select(game, p.Piece.AsPart!.Value, player);
    Tap(game, pad, Buttons.Green);
    if (game.Bench[p.Cell].Back != p.Piece.Back) Tap(game, pad, Buttons.Green);
    if (game.Bench[p.Cell] != p.Piece) throw new Exception($"Placed {game.Bench[p.Cell]} not {p.Piece}");
}
var solo = new LaserLabGame();
Snapshot(solo, "00-briefing");
c1.Buttons = Buttons.Green; Tick(solo, 3);
Check(solo.Phase == LabPhase.Briefing, "a held launch button must be released first");
c1.Buttons = Buttons.None; Tick(solo); Tap(solo, c1, Buttons.Green);
Check(solo.Phase == LabPhase.Play && solo.LevelIndex == 0 && solo.Actions == 0, "Green starts lab 1 without acting");
Snapshot(solo, "01-chamber-card");
Tick(solo, 80);
Snapshot(solo, "02-first-light");
var first = solo.Level.Solution[0];
Move(solo, Cell.At(first.Cell), 1);
Tap(solo, c1, Buttons.Green);
Check(solo.Bench[first.Cell].Kind == Kind.Mirror && solo.TrayLeft[(int)Part.Mirror] == solo.Level.Tray[0] - 1, "Green places the selected part from the tray");
var wasBack = solo.Bench[first.Cell].Back;
Tap(solo, c1, Buttons.Green);
Check(solo.Bench[first.Cell].Back != wasBack, "Green on a placed mirror turns it");
Tap(solo, c1, Buttons.Red);
Check(solo.Bench[first.Cell].Kind == Kind.Empty && solo.TrayLeft[(int)Part.Mirror] == solo.Level.Tray[0], "Red lifts it back into the tray");
Move(solo, Cell.At(solo.Level.Emitters[0]), 1);
var before = solo.Actions;
Tap(solo, c1, Buttons.Green); Tap(solo, c1, Buttons.Red);
Check(solo.Actions == before && solo.Bench[solo.Level.Emitters[0]].Kind == Kind.Emitter, "fixtures can't be covered or lifted");
Hold(solo, c1, Buttons.Blue, LaserLabGame.HoldSteps + 2);
Check(solo.Hints == 1 && solo.Bench[first.Cell] == first.Piece, "holding Blue buys a hint that places the right part");
Tick(solo, 20);
Check(solo.Phase == LabPhase.Powered && solo.Score == solo.LastAward && solo.LastAward == 1000 - LaserLabGame.HintCost,
    $"a solved bench charges and scores with the hint cost ({solo.LastAward})");
Snapshot(solo, "03-charged");
Tick(solo, 30);
Snapshot(solo, "03b-charged-card");
Tick(solo, 70);
Check(solo.LevelIndex == 1 && solo.Phase == LabPhase.Play, "the next chamber follows");
Check(LaserLabGame.Award(2, 0, 4, 3) == 1200 && LaserLabGame.Award(0, 1, 30, 3) == 1000 - 250 - 150 && LaserLabGame.Award(0, 9, 0, 1) == 50,
    "scoring: spare parts add, hints and wasted actions cost, floor 50");

// Tray selection on a chamber with more than one kind of part.
{
    var many = Enumerable.Range(0, levels.Count).First(i => levels[i].Tray.Count(n => n > 0) >= 3);
    var g = new LaserLabGame(useSavedProgress: false);
    g.Warp(many);
    Tick(g, 80);
    var a = g.Selected(1);
    Tap(g, c1, Buttons.Blue);
    var b = g.Selected(1);
    Check(a != b && g.Hints == 0, $"a Blue tap picks the next tray part ({a} -> {b}), no hint");
    Snapshot(g, "04-tray-select");
    // Every chamber can be solved by hints alone, even from a bench with wrong parts on it.
    var hintsOk = true;
    var hintsUsed = 0;
    for (var i = 0; i < levels.Count; i++)
    {
        var h = new LaserLabGame(useSavedProgress: false);
        h.Warp(i);
        Tick(h, 80);
        // Clutter: a wrong part where the first beam leaves its emitter.
        var e = h.Level.Emitters[0];
        var near = Cell.At(e).Ahead(h.Bench[e].Facing);
        if (near.Inside && h.Bench[near.Index].Kind == Kind.Empty && h.Selected(1) is Part)
        {
            Move(h, near, 1);
            Tap(h, c1, Buttons.Green);
        }
        var guard = 0;
        while (h.Phase == LabPhase.Play && guard++ < 40)
        {
            if (h.Trace.Solved) { Tick(h, 20); continue; }
            Hold(h, c1, Buttons.Blue, LaserLabGame.HoldSteps + 2);
        }
        hintsUsed += h.Hints;
        if (h.Phase != LabPhase.Powered && h.LevelIndex == i) { hintsOk = false; Console.WriteLine($"     hints stuck on {h.Level.Name}"); }
    }
    Check(hintsOk, $"hints alone solve every chamber, even with a wrong part placed ({hintsUsed} hints)");
    var worst = 0.0;
    Solver.Solve(levels[^1], levels[^1].EmptyBench(), levels[^1].Tray, LaserLabGame.HintNodes, 16); // warm the JIT
    foreach (var l in levels)
    {
        var sw = Stopwatch.StartNew();
        Solver.Solve(l, l.EmptyBench(), l.Tray, LaserLabGame.HintNodes, 16);
        worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds);
    }
    Check(worst < 100, $"a hint's solver run is cheap: worst {worst:F1} ms here ({LaserLabGame.HintNodes:N0}-node cap)");
}

// ---------- Co-op seats ----------

var coop = new LaserLabGame(coop: true);
Tick(coop); Tap(coop, c2, Buttons.Green); Tick(coop, 80);
Check(coop.Phase == LabPhase.Play, "P2 can start co-op");
var aim = new Cell(2, 2);
Move(coop, aim, 2);
Check(coop.Cursor(2) == aim && coop.Cursor(1) != aim, "P2's turned stick moves its own cursor");
Build(coop, coop.Level.Solution[0], 2);
Tick(coop, 20);
Check(coop.Phase == LabPhase.Powered, "P2 can solve the shared bench");
Snapshot(coop, "05-coop");
Tick(coop, 100);
{
    // Both seats act on one cell in the same step: one action, not two that cancel.
    var p = coop.Level.Solution[0];
    Move(coop, Cell.At(p.Cell), 1); Move(coop, Cell.At(p.Cell), 2);
    Select(coop, p.Piece.AsPart!.Value, 1); Select(coop, p.Piece.AsPart!.Value, 2);
    var acts = coop.Actions;
    c1.Buttons = c2.Buttons = Buttons.Green; Tick(coop); c1.Buttons = c2.Buttons = Buttons.None; Tick(coop);
    Check(coop.Actions == acts + 1 && coop.Bench[p.Cell].IsPart, "simultaneous presses on one cell count once");
    Move(coop, Cell.At(p.Cell), 1); Tap(coop, c1, Buttons.Red);
}

// ---------- Whole campaign, scripted, in 1P and co-op ----------

foreach (var game in new[] { solo, coop })
{
    var loops = 0;
    while (game.State == GameOverState.None && loops++ < 2000)
    {
        if (game.Phase == LabPhase.Play)
        {
            var i = game.LevelIndex;
            Tick(game, 80); // let the chamber card go
            if (Environment.GetEnvironmentVariable("LASERLAB_DEBUG") == "1") Console.WriteLine($"   {game.HighScoreKey} room {i} score {game.Score}");
            if (snaps != null) Snapshot(game, $"room-{i + 1:00}-{game.HighScoreKey}-start");
            // Lift anything left over, then build the stored solution; co-op alternates seats.
            for (var cell = 0; cell < LabLevel.Cells; cell++)
                if (game.Bench[cell] is { IsPart: true, Fixed: false }) { Move(game, Cell.At(cell), 1); Tap(game, c1, Buttons.Red); }
            var n = 0;
            foreach (var p in game.Level.Solution)
            {
                if (snaps != null && n == game.Level.Solution.Count - 1) Snapshot(game, $"room-{i + 1:00}-{game.HighScoreKey}-almost");
                Build(game, p, game == coop && n++ % 2 == 1 ? 2 : 1);
                if (game == solo) n++;
            }
            Tick(game, 16);
            if (game.Phase != LabPhase.Powered) throw new Exception($"{game.Level.Name} didn't charge");
            Snapshot(game, $"room-{i + 1:00}-{game.HighScoreKey}-solved");
            Tick(game, 100);
        }
        else Tick(game, 30);
    }
    Snapshot(game, $"finish-{game.HighScoreKey}");
    Check(game.State == (game == solo ? GameOverState.ScoreComplete : GameOverState.TeamWins) && game.Score > 0,
        $"{game.HighScoreKey}: the whole campaign completes, score {game.Score}");
}

// ---------- Lab picker and saved progress ----------

{
    var next = new LaserLabGame();
    Check(next.UnlockedLab == LabCampaign.Labs.Count && next.LabChoice == LabCampaign.Labs.Count, $"finished labs unlock in the picker (lab {next.UnlockedLab})");
    Tick(next);
    c1.Stick = JoystickDirection.Left; Tick(next); c1.Stick = JoystickDirection.None; Tick(next);
    Snapshot(next, "06-lab-picker");
    Check(next.LabChoice == LabCampaign.Labs.Count - 1, "left picks an earlier lab");
    Tap(next, c1, Buttons.Green);
    Check(next.LevelIndex == LabCampaign.FirstOf(LabCampaign.Labs.Count - 1) && next.StartLab == LabCampaign.Labs.Count - 1, "Green starts at the picked lab");
    var fresh = new LaserLabGame(useSavedProgress: false);
    Check(fresh.UnlockedLab == 1, "without saved progress only lab 1 is open");
}

Check(frame.MaxBrightness < 85 && frame.AverageBrightness < 45,
    $"brightness stays in the cabinet budget (average {frame.AverageBrightness:F1}, peak {frame.MaxBrightness:F1}/255)");
try { Directory.Delete(data, true); } catch { }
Check(Core.Sounds.Audio.PlayCount("laser lab hum 1") > 0, "music: laser lab hum 1 plays");

Console.WriteLine(failures == 0 ? "ALL OK" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;

sealed class Pad : IPlayerConsole
{
    public Buttons Buttons;
    public JoystickDirection Stick;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

sealed class Panel : IDisplay
{
    public int Width => 64;
    public int Height => 64;
    public byte[] Pixels { get; } = new byte[64 * 64 * 3];
    private double maxBrightness, sumBrightness;
    private int frames;
    public double AverageBrightness => sumBrightness / Math.Max(1, frames);
    public double MaxBrightness => Math.Max(maxBrightness, Brightness);
    private double Brightness
    {
        get
        {
            double s = 0;
            for (var i = 0; i < 4096; i++) s += Math.Max(Pixels[3 * i], Math.Max(Pixels[3 * i + 1], Pixels[3 * i + 2]));
            return s / 4096;
        }
    }
    public void Clear() { var b = Brightness; if (b > 0) { maxBrightness = Math.Max(maxBrightness, b); sumBrightness += b; frames++; } Array.Clear(Pixels); }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color c)
    {
        if (x is < 0 or >= 64 || y is < 0 or >= 64) throw new Exception($"Out of bounds: {x},{y}");
        var i = (y * 64 + x) * 3;
        Pixels[i] = c.R; Pixels[i + 1] = c.G; Pixels[i + 2] = c.B;
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) => throw new NotSupportedException();
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => throw new NotSupportedException();
}

static class Png
{
    public static void Save(string path, byte[] rgb, int scale)
    {
        int w = 64 * scale, h = 64 * scale;
        var raw = new byte[h * (w * 3 + 1)];
        for (var y = 0; y < h; y++)
        {
            raw[y * (w * 3 + 1)] = 0;
            for (var x = 0; x < w; x++)
            {
                var s = ((y / scale) * 64 + x / scale) * 3;
                var d = y * (w * 3 + 1) + 1 + x * 3;
                raw[d] = rgb[s]; raw[d + 1] = rgb[s + 1]; raw[d + 2] = rgb[s + 2];
            }
        }
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, w); BE(ihdr, 4, h); ihdr[8] = 8; ihdr[9] = 2;
        Chunk(ms, "IHDR", ihdr);
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Fastest, true)) zs.Write(raw);
            Chunk(ms, "IDAT", z.ToArray());
        }
        Chunk(ms, "IEND", Array.Empty<byte>());
        File.WriteAllBytes(path, ms.ToArray());
    }
    private static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(td);
        var crc = new byte[4]; BE(crc, 0, (int)Crc(td)); s.Write(crc);
    }
    private static uint Crc(byte[] d)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in d)
        {
            c ^= b;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFF;
    }
}
