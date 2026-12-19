using System.Diagnostics;
using System.IO.Compression;
using Core;
using Core.Display;
using MetroRush;
using MetroRush.Bits;

// Metro Rush sim: the rules one by one, then the autopilot on long runs (it must never be trapped),
// then frame cost and panel brightness. METRO_SNAP=<dir> also saves PNG snapshots along a run.
Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var storage = Directory.CreateTempSubdirectory("metro-rush-sim-");
Environment.SetEnvironmentVariable("PIGAMES_DATA", storage.FullName);
try
{
    if (args.Contains("bench"))
    {
        // Frame cost only (for timing on the cabinet): 30 s of autopilot play.
        var b = new Pilot(seed: 7);
        b.Frame(green: true);
        b.Game.Autopilot = true;
        var nd = new NullDisplay();
        var times = new List<double>();
        var clock = new Stopwatch();
        for (var f = 0; f < 60 * 30; f++)
        {
            b.Frame();
            clock.Restart();
            b.Game.Draw(nd);
            clock.Stop();
            if (f > 120) times.Add(clock.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        Console.WriteLine($"Draw: mean {times.Average():0.00} ms, median {times[times.Count / 2]:0.00} ms, p99 {times[(int)(times.Count * 0.99)]:0.00} ms.");
        return;
    }

    // ----- rules -----
    Check(Lives(Kind.Hurdle, act: false) == 2, "Running into a hurdle costs a life.");
    Check(Lives(Kind.Hurdle, act: true) == 3, "Jumping a hurdle clears it.");
    Check(Lives(Kind.Gate, act: false) == 2, "Standing up under a gate costs a life.");
    Check(Lives(Kind.Gate, act: true) == 3, "Sliding under a gate clears it.");
    {
        var r = Bare();
        r.Things.Add(new Thing { K = Kind.Train, Lane = 0, S0 = 12, Len = 12, W = 1.15f, Y0 = 0.12f, Y1 = 2.75f });
        RunTo(r, 14);
        Check(r.Lives == 2 && r.Lane != 0, "Hitting a parked train costs a life and knocks you into a clear lane.");
    }
    {
        var r = Bare();
        for (var i = 0; i < 9; i++) r.Things.Add(new Thing { K = Kind.Coin, Lane = 0, S0 = 10 + i * 2.5f, Y = 0.6f });
        RunTo(r, 40);
        Check(r.Coins == 9 && r.Bonus == 7 * 10 + 2 * 20 && r.Mult == 2, "Nine coins in a row: from the eighth on, coins pay double.");
    }
    {
        var r = Bare();
        r.Things.Add(new Thing { K = Kind.Train, Lane = 0, S0 = 20, Len = 12, W = 1.15f, Y0 = 0.12f, Y1 = 2.75f });
        while (r.Dist < 20 - r.Speed * 0.25f) r.Tick(1f / 60, default);
        r.Tick(1f / 60, new RunInput { Right = true });
        RunTo(r, 24);
        Check(r.Lives == 3 && r.NearMisses == 1 && r.Bonus == Run.NearBonus, "Leaving a lane just before a train pays a near miss.");
    }
    {
        var r = Bare();
        r.Things.Add(new Thing { K = Kind.Train, Lane = 0, S0 = 20, Len = 12, W = 1.15f, Y0 = 0.12f, Y1 = 2.75f });
        r.Tick(1f / 60, new RunInput { Right = true });
        RunTo(r, 24);
        Check(r.Lives == 3 && r.NearMisses == 0, "An early dodge is safe but pays nothing extra.");
    }
    {
        var r = new Run(5);
        var dice = new Random(5);
        while (r.Dist < 3000 && !r.Out) r.Tick(1f / 60, Autopilot.Decide(r, dice));
        Check(r.Speed > 21.9f, "The run speeds up to 22 m/s.");
        Check(r.Things.Where(o => o.K == Kind.Train && !o.Hit).GroupBy(o => o.S0).All(g => g.Count() < 3), "No row is ever three trains wide.");
    }

    // ----- the game shell -----
    {
        var pilot = new Pilot(seed: 3);
        pilot.Frame();
        Check(!pilot.Game.Playing, "The game waits on its title screen.");
        pilot.Frame(green: true);
        pilot.Frame();
        Check(pilot.Game.Playing, "Green starts the run.");
        pilot.Game.Autopilot = true;
        pilot.Game.Fumble = 1;
        var frames = 0;
        while (pilot.Game.State == GameOverState.None && frames++ < 60 * 600) pilot.Frame();
        Check(pilot.Game.Run.Out && pilot.Game.State == GameOverState.EndOfGame, $"A run that hits everything ends after 3 hits ({pilot.Game.Run.Dist:0} m) and hands its score to the cabinet.");
    }

    // ----- the autopilot proves every row has a way through -----
    var crashes = 0;
    double metres = 0;
    for (var seed = 1; seed <= 12; seed++)
    {
        var r = new Run(seed);
        var dice = new Random(seed);
        for (var t = 0; t < 60 * 60 * 5 && !r.Out; t++) r.Tick(1f / 60, Autopilot.Decide(r, dice));
        crashes += r.Crashes;
        metres += r.Dist;
    }
    Console.WriteLine($"Autopilot: {crashes} crashes in {metres / 1000:0.0} km over 12 five-minute runs.");
    Check(crashes <= 2, "The autopilot (no fumbles) gets through practically every row: no traps.");

    // ----- frame cost, brightness, snapshots -----
    var snapDir = Environment.GetEnvironmentVariable("METRO_SNAP");
    if (snapDir != null) Directory.CreateDirectory(snapDir);
    var game = new Pilot(seed: 7, sound: false);
    game.Frame(green: true);
    game.Game.Autopilot = true;
    game.Game.Fumble = 0.04;
    var display = new NullDisplay();
    var brightness = new List<double>();
    var drawMs = new List<double>();
    var sw = new Stopwatch();
    for (var f = 1; f <= 60 * 240 && game.Game.State == GameOverState.None; f++)
    {
        game.Frame();
        sw.Restart();
        game.Game.Draw(display);
        sw.Stop();
        if (f > 120) drawMs.Add(sw.Elapsed.TotalMilliseconds);
        if (f % 10 == 0) brightness.Add(game.Game.View.Brightness());
        if (snapDir != null && f % 600 == 0) Png(Path.Combine(snapDir, $"metro-{f / 60:000}s.png"), game.Game.View.Rgb());
    }
    drawMs.Sort();
    brightness.Sort();
    Console.WriteLine($"Draw: mean {drawMs.Average():0.00} ms, p99 {drawMs[(int)(drawMs.Count * 0.99)]:0.00} ms on this machine.");
    Console.WriteLine($"Brightness: mean {brightness.Average() * 100:0.0}%, p99 {brightness[(int)(brightness.Count * 0.99)] * 100:0.0}%, max {brightness[^1] * 100:0.0}%.");
    Console.WriteLine($"Demo run: {game.Game.Run.Dist:0} m, {game.Game.Run.Coins} coins, {game.Game.Run.NearMisses} near misses, {game.Game.Run.Crashes} crashes, score {game.Game.Run.Score}.");
    Check(brightness.Average() < 0.3, "The panel averages under 30% brightness.");
    Check(Core.Sounds.Audio.PlayCount("metro groove") > 0, "The music plays.");
    Console.WriteLine("Metro Rush simulation passed.");
}
finally { storage.Delete(true); }

static Run Bare()
{
    // Rows start 55 m out, so the first 50 m are ours to stage things on.
    var r = new Run(99);
    r.Tick(1f / 60, default);
    r.Things.RemoveAll(o => o.S0 < 50);
    return r;
}

static void RunTo(Run r, float dist)
{
    while (r.Dist < dist && !r.Out) r.Tick(1f / 60, default);
}

static int Lives(Kind kind, bool act)
{
    var r = Bare();
    r.Things.Add(kind == Kind.Hurdle
        ? new Thing { K = Kind.Hurdle, Lane = 0, S0 = 15, Len = 0.3f, W = 1.05f, Y1 = 0.85f }
        : new Thing { K = Kind.Gate, Lane = 0, S0 = 15, Len = 0.3f, W = 1.2f, Y0 = 1, Y1 = 1.5f });
    while (r.Dist < 15 - r.Speed * 0.25f) r.Tick(1f / 60, default);
    r.Tick(1f / 60, new RunInput { Jump = act && kind == Kind.Hurdle, Slide = act && kind == Kind.Gate });
    RunTo(r, 18);
    return r.Lives;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAILED: " + message);
    Console.WriteLine(message);
}

static void Png(string path, byte[] rgb)
{
    const int w = 64, h = 64, s = 4;
    var raw = new MemoryStream();
    for (var y = 0; y < h * s; y++)
    {
        raw.WriteByte(0);
        for (var x = 0; x < w * s; x++)
        {
            var k = ((y / s) * w + x / s) * 3;
            raw.Write(rgb, k, 3);
        }
    }
    var z = new MemoryStream();
    using (var zs = new ZLibStream(z, CompressionLevel.Optimal, true)) raw.WriteTo(zs);
    using var f = File.Create(path);
    f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    Chunk(f, "IHDR", [.. Be(w * s), .. Be(h * s), 8, 2, 0, 0, 0]);
    Chunk(f, "IDAT", z.ToArray());
    Chunk(f, "IEND", []);

    static byte[] Be(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
    static void Chunk(Stream f, string type, byte[] data)
    {
        f.Write(Be(data.Length));
        var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        f.Write(td);
        f.Write(Be((int)Crc(td)));
    }
    static uint Crc(byte[] d)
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

internal class Pilot : IPlayerConsole
{
    private double now;
    private Buttons buttons;
    public MetroRushGame Game { get; }
    public Pilot(int seed, bool sound = false) => Game = new MetroRushGame(sound, () => now, seed);
    public void Frame(bool green = false)
    {
        buttons = green ? Buttons.Green : Buttons.None;
        Game.HandleInput(this);
        now += 1000.000001 / 60;
        Game.Update();
    }
    public JoystickDirection ReadJoystick() => JoystickDirection.None;
    public Buttons ReadButtons() => buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

internal class NullDisplay : IDisplay
{
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, System.Drawing.Color color) { }
    public void DrawCircle(int x, int y, int radius, System.Drawing.Color color, System.Drawing.Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, System.Drawing.Color color) { }
    public void DrawRectangle(int x, int y, int width, int height, System.Drawing.Color color, System.Drawing.Color? fillColor = null) { }
}
