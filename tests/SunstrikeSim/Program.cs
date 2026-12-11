// Headless checks for Sunstrike, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/SunstrikeSim [games]
// Checks the projection, lock-on, missiles and the barrel roll directly, then flies whole stages with a
// computer pilot through the controllers, failing loudly if anything throws, never ends, or the frames
// get too bright for the cabinet's supply. SUNSTRIKE_SNAP=<dir> saves PNG frames.
using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Sunstrike;
using Sunstrike.Bits;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 8;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Sprites load (each row checked for width and colours).
{
    var ok = true;
    try { _ = Art.Jet.W + Art.Fighter.W + Art.Chaser.W + Art.Boat.W + Art.Bomber.W + Art.Tanker.W + Art.Rocks.Length + Art.Island.W; }
    catch (Exception e) { ok = false; Console.WriteLine("     " + (e.InnerException ?? e).Message); }
    Check(ok, "every sprite's rows are the same width and every colour is defined");
}

// The projection and the sea agree: a point on the sea projects to the pixel whose sea is that point.
{
    var f = new Flight(1);
    var worst = 0f;
    var rng = new Random(3);
    for (var i = 0; i < 500; i++)
    {
        f.X = (float)rng.NextDouble() * 100 - 50;
        f.Alt = 6 + (float)rng.NextDouble() * 28;
        f.Bank = (float)rng.NextDouble() * 1.2f - 0.6f;
        f.Va = (float)rng.NextDouble() - 0.5f;
        float wx = f.X + (float)rng.NextDouble() * 40 - 20, wz = f.T + 10 + (float)rng.NextDouble() * 150;
        if (!f.Project(wx, 0, wz, out var sx, out var sy, out _)) continue;
        var r = f.CameraRoll;
        float dx = sx - 32, dy = sy - f.HorizonY;
        var px = dx * MathF.Cos(r) - dy * MathF.Sin(r);
        var py = dx * MathF.Sin(r) + dy * MathF.Cos(r);
        var dz = f.Alt * Flight.F / py;
        var bx = f.X + px * dz / Flight.F;
        worst = Math.Max(worst, Math.Max(MathF.Abs(bx - wx), MathF.Abs(f.T + dz - wz) / 10));
    }
    Check(worst < 0.01f, $"projecting a point on the sea and reading the sea back under it agree (worst {worst:0.0000})");
}

// Lock-on and missiles: a fighter held in the gunsight locks, and a missile brings it down.
{
    var f = new Flight(2);
    f.Stage = Stage.WavesA;
    f.Things.Clear();
    var t = new Thing { Kind = Kind.Fighter, X = f.X, BaseX = f.X, Y = f.Alt - 1.2f, Z = f.T + 90, Vz = f.Speed, Hostile = true, Width = 7, Amp = 0 };
    f.Things.Add(t);
    var ev = new List<FlightEvent>();
    var lockedAt = -1;
    for (var i = 0; i < 30 && lockedAt < 0; i++) { f.Step(new FlightInput(), ev); if (t.Locked) lockedAt = i; }
    Check(lockedAt is > 4 and < 15, $"a fighter in the gunsight locks on within a quarter second ({lockedAt} ticks)");
    var before = f.Missiles;
    f.Step(new FlightInput { Missile = true }, ev);
    var killedAt = -1;
    for (var i = 0; i < 90 && killedAt < 0; i++) { f.Step(new FlightInput(), ev); if (t.Dead || !f.Things.Contains(t)) killedAt = i; }
    Check(before - f.Missiles == 1 && killedAt > 0, $"a missile at a locked fighter kills it ({killedAt} ticks)");
}

// The barrel roll beats a missile that a jet sitting still would take.
foreach (var roll in new[] { false, true })
{
    var f = new Flight(4);
    f.Stage = Stage.WavesA;
    f.Things.Clear();
    f.EnemyShots.Add(new Shot { X = f.X, Y = f.Alt - 1.2f, Z = f.T + 40, Vz = 0.6f, Missile = true, Life = 400 });
    var ev = new List<FlightEvent>();
    for (var i = 0; i < 60; i++) f.Step(new FlightInput { Roll = roll && i == 15 }, ev);
    var hit = ev.Any(e => e.Kind == Ev.PlayerHit);
    Check(hit != roll, roll ? $"a barrel roll shakes off a missile (hit: {hit})" : $"sitting still, the missile hits (hit: {hit})");
}

// A late swerve also beats one.
{
    var f = new Flight(5);
    f.Stage = Stage.WavesA;
    f.Things.Clear();
    f.EnemyShots.Add(new Shot { X = f.X, Y = f.Alt - 1.2f, Z = f.T + 60, Vz = 0.6f, Missile = true, Life = 400 });
    var ev = new List<FlightEvent>();
    for (var i = 0; i < 70; i++) f.Step(new FlightInput { Dx = f.EnemyShots.Any(s => s.Z - f.T < 30) ? 1 : 0 }, ev);
    Check(!ev.Any(e => e.Kind == Ev.PlayerHit), "swerving hard as the missile closes makes it miss");
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new SunstrikeGame(() => clock, 1);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Flight.Tick;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Flight.Tick - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Flight.Tick - at33})");
}

// A pilot who does nothing gets shot down: the stage has teeth.
{
    double clock = 0;
    var game = new SunstrikeGame(() => clock, 77);
    var idle = new Idle();
    var frames = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 6)
    {
        clock += 33;
        game.HandleInput(idle);
        game.Update();
        frames++;
    }
    Check(game.Flight.Stage == Stage.Lost, $"a pilot who never touches the controls is shot down ({game.Flight.Stage} after {frames / 30} s)");
}

// Whole stages with the computer pilot.
var snapDir = Environment.GetEnvironmentVariable("SUNSTRIKE_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var completed = 0;
var brightest = 0.0;
var brightness = new List<double>();
var drawMs = new List<double>();
var lengths = new List<double>();
var grades = new List<string>();
for (var seed = 0; seed < games; seed++)
{
    var clock = 0.0;
    var game = new SunstrikeGame(() => clock, 1000 + seed);
    var pilot = new Pilot(game, new Random(seed), blunder: 0.12);
    var display = new PixelDisplay();
    var frames = 0;
    var watch = new Stopwatch();
    while (game.State == GameOverState.None && frames < 30 * 60 * 8)
    {
        clock += 33 + frames % 3 * 2;
        game.HandleInput(pilot);
        game.Update();
        watch.Restart();
        game.Draw(display);
        drawMs.Add(watch.Elapsed.TotalMilliseconds);
        frames++;
        var mean = display.Mean();
        brightness.Add(mean);
        if (frames > 30) brightest = Math.Max(brightest, display.MeanOver(30, mean));
        if (snapDir != null && seed == 0 && (frames % 45 == 0 || game.Flight.Stage is Stage.Boss or Stage.Approach or Stage.Deck && frames % 15 == 0))
            display.SavePng(Path.Combine(snapDir, $"{frames:00000}-{game.Flight.Stage}.png"));
    }
    var f = game.Flight;
    var minutes = clock / 60000;
    var done = f.Stage == Stage.Done;
    if (done) { completed++; lengths.Add(minutes); grades.Add(f.Grade); }
    Console.WriteLine($"     seed {seed}: {f.Stage} after {minutes:0.0} min, score {f.Score}, kills {f.Kills}/{f.Spawned} ({f.KillRate}%), jets left {f.Lives}, " +
                      $"missiles {f.Missiles}, boss {(f.BossKilled ? "down" : f.BossEscaped ? "escaped" : "-")}, landing {f.Grade}");
    Check(game.State == GameOverState.EndOfGame, $"seed {seed}: the game ends properly ({game.State})");
    Check(game.FinalScore == f.Score && f.Score > 0, $"seed {seed}: the score goes to the high-score table ({game.FinalScore})");
    Check(display.OffScreen == 0, $"seed {seed}: nothing drawn off screen ({display.OffScreen})");
}
Check(completed >= games / 2, $"a decent computer pilot finishes the stage in at least half the runs ({completed}/{games})");
if (lengths.Count > 0)
    Check(lengths.Average() is > 2.3 and < 4.2, $"a finished stage takes about three minutes (average {lengths.Average():0.0} min)");
Check(grades.Count(g => g is "PERFECT" or "GOOD") >= grades.Count * 0.6, $"lining up on the deck usually lands well ({string.Join(", ", grades)})");
var avg = brightness.Average();
Check(avg < 55, $"frames stay dim enough for the supply: mean level {avg:0.0}/255, brightest second {brightest:0.0}");
Check(brightest < 110, $"no second-long stretch is too bright ({brightest:0.0})");
drawMs.Sort();
Console.WriteLine($"     drawing a frame: median {drawMs[drawMs.Count / 2]:0.00} ms, 99th percentile {drawMs[(int)(drawMs.Count * 0.99)]:0.00} ms (on this Mac)");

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
/// Flies through the controller like a decent but fallible player: chases the nearest target into the
/// gunsight, holds the trigger when it's lined up, fires missiles at locks, swerves or rolls away from
/// missiles closing in, and lines up on the carrier. Now and then it does the wrong thing for a moment.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly SunstrikeGame game;
    private readonly Random r;
    private readonly double blunder;
    private int dx, dy, blunderFor, lastMissile = -100, lastRoll = -100;
    private bool gun, missile, roll, greenDown, blueDown;

    public Pilot(SunstrikeGame game, Random r, double blunder)
    {
        this.game = game;
        this.r = r;
        this.blunder = blunder;
    }

    private void Decide()
    {
        var f = game.Flight;
        dx = dy = 0;
        gun = missile = roll = false;
        if (blunderFor > 0)
        {
            blunderFor--;
            return;
        }
        if (r.NextDouble() < blunder / 10)
        {
            blunderFor = 3 + r.Next(10);
            dx = r.Next(3) - 1;
            dy = r.Next(3) - 1;
            return;
        }
        if (!f.Flying) return;
        if (f.Stage == Stage.Approach)
        {
            var off = f.CarrierX - f.X;
            dx = off > 0.5f ? 1 : off < -0.5f ? -1 : 0;
            if (MathF.Abs(off) < 2 && MathF.Abs(f.Vx) > 0.3f) dx = -Math.Sign(f.Vx);
            return;
        }

        var threat = f.EnemyShots.Where(s => s.Z - f.T is > 0 and < 32 && MathF.Abs(s.X - f.X) < 4 && MathF.Abs(s.Y - (f.Alt - 1.2f)) < 4)
            .OrderBy(s => s.Z).FirstOrDefault();
        if (threat != null)
        {
            if (threat.Missile && f.RollCool == 0 && f.Tick - lastRoll > 20 && r.NextDouble() < 0.6) { roll = true; lastRoll = f.Tick; }
            dx = threat.X > f.X ? -1 : 1;
            return;
        }

        var target = f.Things.Where(t => t.Hostile && !t.Dead && t.Dying < 0 && !t.Escaping && t.Z - f.T is > 14 and < 140)
            .OrderBy(t => t.Locked ? 0 : 1).ThenBy(t => t.Kind == Kind.Bomber ? 0 : 1).ThenBy(t => t.Z - f.T).FirstOrDefault();
        if (target == null)
        {
            var home = f.Alt < 16 ? 1 : f.Alt > 22 ? -1 : 0;
            dy = home;
            return;
        }
        float ex = target.X - f.X, ey = target.Y - (f.Alt - 1.2f);
        dx = ex > 0.7f ? 1 : ex < -0.7f ? -1 : 0;
        if (target.Kind != Kind.Boat) dy = ey > 0.7f ? 1 : ey < -0.7f ? -1 : 0;
        else dy = f.Alt > 12 ? -1 : 0;
        gun = target.Kind != Kind.Boat && MathF.Abs(ex) < 3.5f && MathF.Abs(ey) < 2.6f;
        if (f.LockCount > 0 && f.Tick - lastMissile > 25 && (f.LockCount >= 2 || f.Things.Any(t => t.Locked && t.Z - f.T < 80)))
        {
            missile = true;
            lastMissile = f.Tick;
        }
    }

    public JoystickDirection ReadJoystick()
    {
        Decide();
        return (dx, dy) switch
        {
            (-1, 1) => JoystickDirection.UpAndLeft,
            (1, 1) => JoystickDirection.UpAndRight,
            (-1, -1) => JoystickDirection.DownAndLeft,
            (1, -1) => JoystickDirection.DownAndRight,
            (-1, _) => JoystickDirection.Left,
            (1, _) => JoystickDirection.Right,
            (_, 1) => JoystickDirection.Up,
            (_, -1) => JoystickDirection.Down,
            _ => JoystickDirection.None,
        };
    }

    public Buttons ReadButtons()
    {
        greenDown = missile && !greenDown;
        blueDown = roll && !blueDown;
        var b = Buttons.None;
        if (gun) b |= Buttons.Red;
        if (greenDown) b |= Buttons.Green;
        if (blueDown) b |= Buttons.Blue;
        return b;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
