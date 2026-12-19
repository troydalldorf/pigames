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

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 4;
var bench = args.Contains("bench");
// Keep the stage unlocks this writes out of the real data.
var dataDir = Path.Combine(Path.GetTempPath(), "sunstrike-sim-" + Environment.ProcessId);
Environment.SetEnvironmentVariable("PIGAMES_DATA", dataDir);
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Sprites load (each row checked for width and colours).
{
    var ok = true;
    try { _ = Art.Jet.W + Art.Fighter.W + Art.Chaser.W + Art.Boat.W + Art.Bomber.W + Art.Tanker.W + Art.Rocks.Length + Art.Island.W + Art.Drone.W +
              Art.Gunship.W + Art.Train.W + Art.Battleship.W + Art.Icebreaker.W + Art.Fortress.W + Art.Sam.W + Art.Searchlight.W; }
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
    var game = new SunstrikeGame(() => clock, 1, offerPicker: false);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Flight.Tick;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Flight.Tick - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Flight.Tick - at33})");
}

// A pilot who does nothing gets shot down: the stage has teeth.
{
    double clock = 0;
    var game = new SunstrikeGame(() => clock, 77, offerPicker: false);
    var idle = new Idle();
    var frames = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 6)
    {
        clock += 33;
        game.HandleInput(idle);
        game.Update();
        frames++;
    }
    Check(game.Flight.Stage == Stage.Lost && game.State == GameOverState.EndOfGame,
        $"a pilot who never touches the controls is shot down, and with no continue the game ends ({game.Flight.Stage}, {game.State} after {frames / 30} s)");
}

// The canyon: its walls keep the jet in, an arch downs a jet flying high and pays one flying under.
{
    var f = new Flight(6, 2);
    f.Stage = Stage.WavesA;
    var ev = new List<FlightEvent>();
    var worst = float.MinValue;
    for (var i = 0; i < 600; i++)
    {
        f.Step(new FlightInput { Dx = 1 }, ev);
        worst = Math.Max(worst, MathF.Abs(f.X - Flight.CanyonX(f.T)) - Flight.CanyonHalf(f.T));
    }
    Check(worst < 0 && ev.Any(e => e.Kind == Ev.Scrape), $"holding right in the canyon scrapes the wall but never goes through it (worst {worst:0.0})");
    foreach (var low in new[] { false, true })
    {
        var g = new Flight(7, 2);
        g.Stage = Stage.WavesA;
        g.Things.Clear();
        g.Alt = low ? 8 : 26;
        var arch = new Thing { Kind = Kind.Arch, X = Flight.CanyonX(g.T + 40), Z = g.T + 40, Width = 30 };
        g.Things.Add(arch);
        var ev2 = new List<FlightEvent>();
        for (var i = 0; i < 40; i++) { g.X = Flight.CanyonX(g.T); g.Step(new FlightInput(), ev2); }
        var hit = ev2.Any(e => e.Kind == Ev.PlayerHit);
        Check(low ? !hit && ev2.Any(e => e.Kind == Ev.ArchPass) : hit, low ? "flying under an arch scores" : "flying into an arch downs the jet");
    }
}

// Searchlights: flying through a beam brings the flak.
{
    var f = new Flight(8, 3);
    f.Stage = Stage.WavesA;
    f.Things.Clear();
    var ev = new List<FlightEvent>();
    var spotted = false;
    for (var i = 0; i < 400 && !spotted; i++)
    {
        if (i % 60 == 0) f.Things.Add(new Thing { Kind = Kind.Light, X = f.X, Y = 0.5f, Z = f.T + 40, Hp = 1, Width = 4, Hostile = true, Phase = -1.57f });
        f.Invuln = 0;
        f.Step(new FlightInput(), ev);
        spotted = f.SpottedTicks > 0;
    }
    for (var i = 0; i < 60; i++) f.Step(new FlightInput(), ev);
    Check(spotted && ev.Any(e => e.Kind == Ev.Flak), $"a searchlight beam spots the jet and the flak comes up (spotted {spotted})");
}

// Icebergs stand in the way: flying low into one downs the jet.
{
    var f = new Flight(9, 4);
    f.Stage = Stage.WavesA;
    f.Things.Clear();
    f.Alt = 6;
    f.Things.Add(new Thing { Kind = Kind.Berg, X = f.X, Z = f.T + 30, Width = 14 });
    var ev = new List<FlightEvent>();
    for (var i = 0; i < 30; i++) f.Step(new FlightInput(), ev);
    Check(ev.Any(e => e.Kind == Ev.PlayerHit), "flying low into an iceberg downs the jet");
}

// The sortie: a landing moves on to the next stage with the score kept; a continue restarts the stage
// with the score it began with.
{
    var f = new Flight(10, 0);
    f.Score = 12345;
    f.BeginStage(1);
    Check(f.StageIndex == 1 && f.Score == 12345 && f.StageScoreStart == 12345 && f.Stage == Stage.Intro, "a new stage keeps the score");
    f.Score = 20000;
    f.Lives = 0;
    f.Continue();
    Check(f.Score == 12345 && f.Lives == Flight.StartLives && f.StageIndex == 1, $"a continue restarts the stage with its starting score ({f.Score})");
}

// Chains: kills close together multiply.
{
    var f = new Flight(11, 0);
    f.Stage = Stage.WavesA;
    f.Things.Clear();
    var ev = new List<FlightEvent>();
    for (var k = 0; k < 3; k++)
        f.Things.Add(new Thing { Kind = Kind.Fighter, X = f.X, BaseX = f.X, Y = f.Alt - 1.2f, Z = f.T + 30 + k * 8, Vz = -1, Hostile = true, Width = 9, Hp = 1, Lane = float.NaN });
    for (var i = 0; i < 80; i++) f.Step(new FlightInput { Gun = true }, ev);
    var kills = ev.Where(e => e.Kind == Ev.Kill).Select(e => e.Value).ToList();
    Check(kills.Count == 3 && kills[2] == 300, $"three quick kills chain up to x3 ({string.Join(",", kills)})");
}

// Each stage with the computer pilot, from its own start.
var snapDir = Environment.GetEnvironmentVariable("SUNSTRIKE_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var brightness = new List<double>();
var drawMs = new List<double>();
var brightest = 0.0;
for (var stage = 0; stage < Stages.All.Length; stage++)
{
    var cleared = 0;
    var lengths = new List<double>();
    var grades = new List<string>();
    var stageMs = new List<double>();
    var stageBright = new List<double>();
    var causes = new Dictionary<string, int>();
    for (var seed = 0; seed < games; seed++)
    {
        var clock = 0.0;
        var game = new SunstrikeGame(() => clock, 1000 + seed * 7 + stage, stage);
        var pilot = new Pilot(game, new Random(seed), blunder: 0.12);
        var display = new PixelDisplay();
        var frames = 0;
        var watch = new Stopwatch();
        var deaths = 0;
        string grade = "";
        while (game.State == GameOverState.None && frames < 30 * 60 * 6 && game.Flight.StageIndex == stage)
        {
            clock += 33 + frames % 3 * 2;
            var before = game.Flight.Lives;
            game.HandleInput(pilot);
            game.Update();
            if (game.Flight.Lives < before) { deaths++; causes[game.Flight.LastHitBy] = causes.GetValueOrDefault(game.Flight.LastHitBy) + 1; }
            if (game.Flight.Grade != "") grade = game.Flight.Grade;
            watch.Restart();
            game.Draw(display);
            var ms = watch.Elapsed.TotalMilliseconds;
            drawMs.Add(ms);
            stageMs.Add(ms);
            frames++;
            var mean = display.Mean();
            brightness.Add(mean);
            stageBright.Add(mean);
            if (frames > 30) brightest = Math.Max(brightest, display.MeanOver(30, mean));
            if (snapDir != null && seed == 0 && (frames % 60 == 0 || game.Flight.Stage is Stage.Boss or Stage.Finale && frames % 20 == 0))
                display.SavePng(Path.Combine(snapDir, $"s{stage + 1}-{frames:00000}-{game.Flight.Stage}.png"));
            if (bench && frames > 1800) break;
        }
        var f = game.Flight;
        var minutes = clock / 60000;
        var through = f.StageIndex > stage || f.Stage == Stage.Done;
        if (through) { cleared++; lengths.Add(minutes); grades.Add(grade); }
        Console.WriteLine($"     stage {stage + 1} seed {seed}: {(through ? "cleared" : f.Stage.ToString())} after {minutes:0.0} min, score {f.Score}, " +
                          $"jets lost {deaths}, boss {(f.BossKilled || through && grade != "" ? "down/escaped" : "-")}, landing {grade}");
        Check(display.OffScreen == 0, $"stage {stage + 1} seed {seed}: nothing drawn off screen ({display.OffScreen})");
        if (bench) break;
    }
    if (bench)
    {
        stageMs.Sort();
        Console.WriteLine($"     stage {stage + 1}: median {stageMs[stageMs.Count / 2]:0.00} ms, mean level {stageBright.Average():0.0}");
        continue;
    }
    stageMs.Sort();
    Console.WriteLine($"     stage {stage + 1} jets lost to: {string.Join(", ", causes.Select(c => $"{c.Key} {c.Value}"))}");
    Console.WriteLine($"     stage {stage + 1} {Stages.All[stage].Name}: draw median {stageMs[stageMs.Count / 2]:0.00} ms, mean level {stageBright.Average():0.0}/255");
    Check(cleared >= games / 2, $"stage {stage + 1}: a decent computer pilot gets through in at least half the runs ({cleared}/{games})");
    if (lengths.Count > 0) Check(lengths.Average() is > 2.0 and < 4.5, $"stage {stage + 1}: a stage takes about three minutes (average {lengths.Average():0.0} min)");
    if (stage < Stages.Last && grades.Count > 0)
        Check(grades.Count(g => g is "PERFECT" or "GOOD") >= grades.Count * 0.6, $"stage {stage + 1}: lining up on the deck usually lands well ({string.Join(", ", grades)})");
}
if (!bench)
{
    // One whole sortie, stage 1 to the finale, continuing if need be.
    var clock = 0.0;
    var game = new SunstrikeGame(() => clock, 4242, offerPicker: false);
    var pilot = new Pilot(game, new Random(42), blunder: 0.08) { Continue = true };
    var display = new PixelDisplay();
    var frames = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 60)
    {
        clock += 33;
        game.HandleInput(pilot);
        game.Update();
        if (frames % 2 == 0) game.Draw(display);
        frames++;
    }
    Console.WriteLine($"     whole sortie: {game.Flight.Stage} at stage {game.Flight.StageIndex + 1} after {clock / 60000:0.0} min, score {game.Flight.Score}");
    Check(game.Flight.Stage == Stage.Done && game.State == GameOverState.EndOfGame, "the whole sortie can be flown to the finale, which ends the game");
    var unlockFile = Path.Combine(dataDir, "sunstrike-stage.txt");
    Check(File.Exists(unlockFile) && File.ReadAllText(unlockFile).Trim() == "6", "reaching a stage unlocks it for the picker");
    var picker = new SunstrikeGame(() => clock, 1);
    Check(picker.Picking, "with stages unlocked, the game starts at the stage picker");
}
var avg = brightness.Average();
Check(avg < 100, $"frames' mean level {avg:0.0}/255 (lit; the cabinet can dim), brightest second {brightest:0.0}");
drawMs.Sort();
try { Directory.Delete(dataDir, true); } catch (Exception) { }
Console.WriteLine($"     drawing a frame: median {drawMs[drawMs.Count / 2]:0.00} ms, 99th percentile {drawMs[(int)(drawMs.Count * 0.99)]:0.00} ms (on this Mac)");

Check(Core.Sounds.Audio.PlayCount("sunstrike stage 1") > 0, "music: sunstrike stage 1 plays");
Check(Core.Sounds.Audio.PlayCount("sunstrike boss") > 0, "music: sunstrike boss plays");
Check(Core.Sounds.Audio.PlayCount("sunstrike landing") > 0, "music: sunstrike landing plays");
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
    /// <summary>Take the continue when it's offered.</summary>
    public bool Continue;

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
        if (game.OfferingContinue)
        {
            missile = Continue && f.Tick % 20 == 0;
            return;
        }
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

        // The canyon: keep off the walls, and get under any arch coming up.
        var canyon = f.CanyonAt(f.T + 30);
        var arch = f.Things.FirstOrDefault(t => t.Kind == Kind.Arch && !t.Passed && t.Z - f.T < 150);
        var berg = f.Things.FirstOrDefault(t => t.Kind == Kind.Berg && !t.Passed && t.Z - f.T is > 0 and < 70 && MathF.Abs(t.X - f.X) < t.Width * 0.6f);
        float Centre() => Flight.CanyonX(f.T + 25);
        if (canyon && MathF.Abs(f.X - Centre()) > Flight.CanyonHalf(f.T + 25) - 7)
        {
            dx = Centre() > f.X ? 1 : -1;
            dy = arch != null && f.Alt > Flight.ArchLow - 4 ? -1 : 0;
            return;
        }

        // Something about to ram: get out of its way.
        var ram = f.Things.FirstOrDefault(t => t.Hostile && t.Kind is Kind.Fighter or Kind.Drone or Kind.Crosser && t.Dying < 0 && t.Z - f.T is > 0 and < 45 &&
                                               MathF.Abs(t.X - f.X) < 4 && MathF.Abs(t.Y - f.Alt) < 3.5f);
        if (ram != null)
        {
            dy = ram.Y > f.Alt ? -1 : 1;
            if (f.Alt < Flight.MinAlt + 2) dy = 1;
            dx = ram.X > f.X ? -1 : 1;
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
            if (canyon) dx = Centre() > f.X + 1 ? 1 : Centre() < f.X - 1 ? -1 : 0;
        }
        else
        {
            float ex = target.X - f.X, ey = target.Y - (f.Alt - 1.2f);
            var low = target.Kind is Kind.Boat or Kind.Light || target.Kind == Kind.Bomber && target.Y < 3;
            dx = ex > 0.7f ? 1 : ex < -0.7f ? -1 : 0;
            if (!low) dy = ey > 0.7f ? 1 : ey < -0.7f ? -1 : 0;
            else dy = f.Alt > 12 ? -1 : 0;
            gun = !low && MathF.Abs(ex) < 3.5f && MathF.Abs(ey) < 2.6f;
        }
        if (arch != null && f.Alt > Flight.ArchUnder(arch, f.X) - 4) dy = -1;
        else if (arch != null && dy > 0) dy = 0;
        if (berg != null && f.Alt < berg.Width * 0.55f + 4) dy = 1;
        if (target == null) return;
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
