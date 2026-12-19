// Headless checks for Round 42, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/Round42Sim
// 1. Same game: with the two extras off, the relit game and the original (Reference/, from main)
//    are fed the same inputs and must agree on every step: round, phase, score, lives, charges,
//    ship, fleet and shots. Draw runs every step too, so drawing can't change anything.
// 2. Plays with the extras on, from the start and from each boss, drawing every frame: nothing
//    throws, and the panel's average brightness stays inside the brownout budget.
// 3. Attract mode starts on its own and Green starts a clean game.
// ROUND42_SNAP=<folder> saves PNG frames of the big moments.
using System.Drawing;
using System.IO.Compression;
using System.Numerics;
using System.Reflection;
using Core;
using Core.Display;
using Round42;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}
var snapDir = Environment.GetEnvironmentVariable("ROUND42_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);

const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
object? Get(object o, string name) => o.GetType().GetField(name, Any)?.GetValue(o) ?? o.GetType().GetProperty(name, Any)?.GetValue(o);
void Set(object o, string name, object value) => o.GetType().GetField(name, Any)!.SetValue(o, value);
void StepOf(object o) => o.GetType().GetMethod("Step", Any)!.Invoke(o, null);
string Snapshot(object o)
{
    var fleet = (System.Collections.IList)Get(o, "fleet")!;
    var shots = (System.Collections.IList)Get(o, "shots")!;
    var aliens = string.Join(";", fleet.Cast<object>().Select(a => $"{Get(a, "Pos")}/{Get(a, "Hp")}/{Get(a, "DiveTime")}"));
    var bolts = string.Join(";", shots.Cast<object>().Select(s => $"{Get(s, "Pos")}"));
    return $"r{Get(o, "round")} {Get(o, "phase")} a{Get(o, "age")} s{Get(o, "FinalScore")} l{Get(o, "lives")} c{Get(o, "charges")} " +
           $"ship{Get(o, "ship")} inv{Get(o, "invulnerable")} [{aliens}] [{bolts}] {Get(o, "State")}";
}

// ---------- 1. Same game ----------
var baseline = new Dictionary<string, (double Sum, int Frames)>();
foreach (var (startRound, seed) in new[] { (0, 1), (0, 2), (3, 3), (11, 4), (25, 5), (40, 6), (7, 7) })
{
    var relit = new Round42Game(() => 0) { Extras = false };
    var original = new Round42Reference.Round42Game();
    Set(relit, "round", startRound);
    Set(original, "round", startRound);
    var random = new Random(seed);
    var display = new PixelDisplay();
    var originalDisplay = new PixelDisplay();
    string? mismatch = null;
    int steps = 0, reached = 0;
    var console = new ScriptedConsole();
    for (; steps < 30000; steps++)
    {
        if (steps == 0) console.Set(JoystickDirection.None, true, false);
        else
        {
            var (stick, fire, phasor) = relit.PilotInput();
            // Shake the pilot up now and then so the run wanders into hits and misses too.
            if (random.Next(40) == 0) stick = (JoystickDirection)(1 << random.Next(4));
            console.Set(stick, fire || random.Next(9) == 0, phasor || random.Next(120) == 0);
        }
        relit.HandleInput(console);
        original.HandleInput(console);
        StepOf(relit);
        StepOf(original);
        relit.Draw(display);
        originalDisplay.Clear();
        original.Draw(originalDisplay);
        var o = baseline.GetValueOrDefault(Scene(relit));
        baseline[Scene(relit)] = (o.Sum + originalDisplay.Mean(), o.Frames + 1);
        string a = Snapshot(relit), b = Snapshot(original);
        reached = Math.Max(reached, relit.Round);
        if (a != b)
        {
            mismatch = $"step {steps}:\n   relit    {a}\n   original {b}";
            break;
        }
        if (relit.State != GameOverState.None) break;
    }
    Check(mismatch == null, $"from round {startRound + 1}: plays the same as the original for {steps} steps (reached round {reached}, score {relit.FinalScore}, {relit.State}){(mismatch == null ? "" : "\n   " + mismatch)}");
}

// ---------- 2. Plays with extras on, within the power budget ----------
var budget = 22.0;
var byScene = new Dictionary<string, (double Sum, int Frames, double Peak)>();
foreach (var startRound in new[] { 0, 3, 12, 26, 41 })
{
    double clock = 0;
    var game = new Round42Game(() => clock) { Autopilot = true };
    Set(game, "round", startRound);
    var display = new PixelDisplay();
    var input = new ScriptedConsole();
    var snaps = 0;
    var lastPhase = "";
    var died = 0;
    Exception? error = null;
    try
    {
        for (var i = 0; i < 9000 && game.State == GameOverState.None; i++)
        {
            clock += 1000.0 / 30;
            game.HandleInput(input);
            game.Update();
            display.Clear();
            game.Draw(display);
            var scene = Scene(game);
            var mean = display.Mean();
            var s = byScene.GetValueOrDefault(scene);
            byScene[scene] = (s.Sum + mean, s.Frames + 1, Math.Max(s.Peak, mean));
            if (snapDir != null)
            {
                var phase = game.PhaseName;
                var moment = phase != lastPhase || game.Steps % 211 == 0;
                if (moment && snaps < 40) display.SavePng(Path.Combine(snapDir, $"r{startRound + 1:00}-{snaps++:00}-{game.Round:00}-{phase}.png"));
                lastPhase = phase;
            }
            if (game.Lives < 3 - died) died++;
        }
    }
    catch (Exception e) { error = e; }
    Check(error == null, $"from round {startRound + 1} with effects on: reached round {game.Round}, score {game.FinalScore}, {game.State}{(error == null ? "" : "\n   " + error)}");
    Check(display.OffScreen == 0, $"   nothing drawn off the panel ({display.OffScreen})");
}
foreach (var (scene, (sum, frames, peak)) in byScene.OrderBy(k => k.Key))
{
    var mean = sum / frames;
    var was = baseline.TryGetValue(scene, out var bl) ? $" (original {bl.Sum / bl.Frames:0.0})" : "";
    Check(mean <= budget, $"brightness {scene,-8}: average {mean:0.0}/255{was} over {frames} frames, brightest {peak:0.0}");
}

// Showcase (with ROUND42_SNAP): an invulnerable pilot through each boss to its death, for the eye.
if (snapDir != null)
    foreach (var bossRound in new[] { 3, 12, 26, 41 })
    {
        double clock = 0;
        var game = new Round42Game(() => clock) { Autopilot = true };
        Set(game, "round", bossRound);
        var display = new PixelDisplay();
        var input = new ScriptedConsole();
        var deadAt = -1;
        for (var i = 0; i < 4000 && game.State == GameOverState.None; i++)
        {
            clock += 1000.0 / 30;
            game.HandleInput(input);
            Set(game, "invulnerable", 2);
            game.Update();
            display.Clear();
            game.Draw(display);
            var fleet = (System.Collections.IList)Get(game, "fleet")!;
            if (deadAt < 0 && game.PhaseName is "Cleared" or "Won") deadAt = i;
            var tag = deadAt >= 0 ? i - deadAt : -1;
            if (game.Round == bossRound + 1 && ((i < (bossRound == 3 ? 200 : 60) && i % 6 == 0) || (tag >= 0 && tag < 90 && tag % 5 == 0) || (deadAt < 0 && i % 97 == 0)))
                display.SavePng(Path.Combine(snapDir, $"boss{bossRound + 1}-{i:0000}.png"));
            if (deadAt >= 0 && i - deadAt > 100) break;
        }
        Console.WriteLine($"     showcase round {bossRound + 1}: boss down at step {deadAt}");
    }

// ---------- 3. Attract mode ----------
{
    double clock = 0;
    var game = new Round42Game(() => clock);
    var display = new PixelDisplay();
    var idle = new ScriptedConsole();
    for (var i = 0; i < 300; i++) { clock += 1000.0 / 30; game.HandleInput(idle); game.Update(); game.Draw(display); }
    Check(game.InDemo && game.PhaseName != "Title", $"the demo starts after 8 idle seconds ({game.PhaseName}, round {game.Round})");
    for (var i = 0; i < 400; i++) { clock += 1000.0 / 30; game.HandleInput(idle); game.Update(); game.Draw(display); }
    Check(game.State == GameOverState.None, "the demo never ends the game");
    var green = new ScriptedConsole();
    green.Set(JoystickDirection.None, true, false);
    game.HandleInput(green);
    Check(!game.InDemo && game.Round == 1 && game.FinalScore == 0 && game.Lives == 3, $"Green starts a clean game (round {game.Round}, score {game.FinalScore})");
}

Check(Core.Sounds.Audio.PlayCount("round 42 rounds") > 0, "music: round 42 rounds plays");
Check(Core.Sounds.Audio.PlayCount("round 42 boss") > 0, "music: round 42 boss plays");
Console.WriteLine(failures == 0 ? "All good." : $"{failures} failed.");
return failures == 0 ? 0 : 1;

static string Scene(Round42Game g)
{
    var round = g.Round;
    if (g.PhaseName == "Title") return "title";
    if (round is 13 or 27 or 42) return "boss";
    if (round % 4 == 0) return "warp";
    return "fleet";
}

class ScriptedConsole : IPlayerConsole
{
    private JoystickDirection stick;
    private Buttons buttons;
    public void Set(JoystickDirection s, bool green, bool blue)
    {
        stick = s;
        buttons = (green ? Buttons.Green : 0) | (blue ? Buttons.Blue : 0);
    }
    public JoystickDirection ReadJoystick() => stick;
    public Buttons ReadButtons() => buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Clear(pixels);
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color;
        else OffScreen++;
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            if (x0 is >= 0 and < 64 && y0 is >= 0 and < 64) pixels[x0, y0] = color;
            if (x0 == x1 && y0 == y1) break;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
        {
            int px = x + i, py = y + j;
            if (px is < 0 or > 63 || py is < 0 or > 63) continue;
            var edge = i == 0 || j == 0 || i == width - 1 || j == height - 1;
            if (fillColor != null || edge) pixels[px, py] = fillColor != null && !edge ? fillColor.Value : color;
        }
    }

    /// <summary>Average of all channels of all pixels, 0..255: the panel's power draw, roughly.</summary>
    public double Mean()
    {
        long sum = 0;
        foreach (var c in pixels) sum += c.R + c.G + c.B;
        return sum / (64.0 * 64 * 3);
    }

    /// <summary>Saves a PNG with each LED as a round-ish 8x8 dot, like the panel.</summary>
    public void SavePng(string path)
    {
        const int size = 512;
        var raw = new byte[size * (size * 3 + 1)];
        for (var y = 0; y < size; y++)
        {
            raw[y * (size * 3 + 1)] = 0;
            for (var x = 0; x < size; x++)
            {
                int lx = x % 8, ly = y % 8;
                var lit = (lx - 3.5) * (lx - 3.5) + (ly - 3.5) * (ly - 3.5) < 12;
                var c = pixels[x / 8, y / 8];
                var o = y * (size * 3 + 1) + 1 + x * 3;
                if (!lit) continue;
                raw[o] = Math.Max(c.R, (byte)14); raw[o + 1] = Math.Max(c.G, (byte)16); raw[o + 2] = Math.Max(c.B, (byte)20);
            }
        }
        using var file = File.Create(path);
        file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        WriteInt(header, 0, size); WriteInt(header, 4, size);
        header[8] = 8; header[9] = 2;
        Chunk(file, "IHDR", header);
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(raw);
            Chunk(file, "IDAT", ms.ToArray());
        }
        Chunk(file, "IEND", Array.Empty<byte>());
    }

    private static void WriteInt(byte[] b, int at, int v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteInt(len, 0, data.Length);
        s.Write(len);
        var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(td);
        var crc = new byte[4];
        WriteInt(crc, 0, (int)Crc(td));
        s.Write(crc);
    }

    private static uint Crc(byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            c ^= b;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFFu;
    }
}
