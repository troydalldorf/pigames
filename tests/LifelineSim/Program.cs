// Headless checks for Lifeline, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/LifelineSim [games]
// Checks landing, the ladder, unloading and crashes directly, then flies whole nights with a computer
// pilot through the controllers, failing loudly if anything throws, never ends, or the frames get too
// bright for the cabinet's supply. LIFELINE_SNAP=<dir> saves PNG frames.
using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Lifeline;
using Lifeline.Bits;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 10;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}
var ev = new List<NightEvent>();
Night Quiet(int seed = 1)
{
    var n = new Night(seed);
    n.Tanks.Clear();
    return n;
}
void Run(Night n, int ticks, NightInput input) { for (var i = 0; i < ticks; i++) n.Step(input, ev); }

// Landing on prisoners loses them; landing beside them takes them aboard.
{
    var n = Quiet();
    n.X = 200; n.Y = Night.Ground(200) - 8; n.Landed = false; n.Vy = 1;
    n.Prisoners.Add(new Prisoner { X = 200 });
    n.Prisoners.Add(new Prisoner { X = 212 });
    Run(n, 200, new NightInput { Dy = 1 });
    var dropped = (n.Lost, n.Carry);
    n = Quiet();
    n.X = 200; n.Y = Night.Ground(200) - 16; n.Landed = false;
    n.Prisoners.Add(new Prisoner { X = 201 });
    Run(n, 400, new NightInput());
    Check(dropped == (1, 1) && n.Lost == 0 && n.Carry == 1,
        $"dropping onto a prisoner loses them and the one beside runs aboard {dropped}; settling slowly, they step aside ({n.Lost}, {n.Carry})");
}
// A hard landing hurts.
{
    var n = Quiet();
    n.X = 200; n.Y = Night.Ground(200) - 8; n.Landed = false; n.Vx = 1.4f;
    Run(n, 40, new NightInput { Dx = 1, Dy = 1 });
    var hard = n.Hp;
    n = Quiet();
    n.X = 200; n.Y = Night.Ground(200) - 20; n.Landed = false;
    Run(n, 60, new NightInput { Dy = 1 });
    Check(hard == Night.MaxHp - 1 && n.Hp == Night.MaxHp && n.Landed, $"touching down at speed damages the helicopter, coming straight down doesn't (hp {hard}, {n.Hp})");
}
// The ladder: hover low and hold Blue, prisoners within reach climb aboard; too high, nothing.
{
    var n = Quiet();
    n.X = 300; n.Y = Night.Ground(300) - 25; n.Landed = false;
    for (var i = 0; i < 3; i++) n.Prisoners.Add(new Prisoner { X = 297 + i * 3 });
    Run(n, 60, new NightInput { Ladder = true, Dy = -1 });
    var high = n.Carry;
    n.Y = Night.Ground(300) - 10; n.Vy = 0;
    for (var i = 0; i < 200; i++) { n.Step(new NightInput { Ladder = true, Dy = n.Y > Night.Ground(n.X) - 9 ? -1 : 0 }, ev); }
    Check(high == 0 && n.Carry == 3 && !n.Landed, $"the ladder only works low, and then picks up everyone nearby (high {high}, low {n.Carry})");
}
// Landing on the pad unloads; they walk to the hangar and count as rescued.
{
    var n = Quiet();
    n.Carry = 5;
    Run(n, 400, new NightInput());
    Check(n.Rescued == 5 && n.Carry == 0 && n.Score == 500, $"on the pad everyone gets off and walks home (rescued {n.Rescued}, score {n.Score})");
}
// A crash loses everyone aboard and costs a helicopter; the last crash ends the night.
{
    var n = Quiet();
    n.X = 200; n.Y = 30; n.Landed = false; n.Carry = 4; n.Hp = 1;
    n.Shells.Add(new Shell { X = 200, Y = 30, Missile = true });
    Run(n, 1, new NightInput());
    Check(n.Lost == 4 && n.Carry == 0 && n.Lives == 2 && n.Dead > 0, $"a crash loses the passengers and a helicopter (lost {n.Lost}, lives {n.Lives})");
    Run(n, Night.DeadTicks + 2, new NightInput());
    Check(n.Flying && n.OnPad && n.Hp == Night.MaxHp, "the next helicopter starts on the pad");
    n.Lives = 0; n.Hp = 1; n.X = 200; n.Y = 30; n.Landed = false;
    n.Shells.Add(new Shell { X = 200, Y = 30, Missile = true });
    Run(n, Night.DeadTicks + 5, new NightInput());
    Check(n.Over && !n.Won, "losing the last helicopter ends the night");
}
// Shooting a hut three times frees six prisoners and raises the alarm.
{
    var n = Quiet();
    var h = n.Huts[0];
    n.X = h.X - 16; n.Y = Night.Ground(h.X) - 6; n.Landed = false;
    for (var i = 0; i < 200 && !h.Open; i++) n.Step(new NightInput { Fire = true, Dy = n.Y > Night.Ground(h.X) - 6 ? -1 : 0 }, ev);
    Check(h.Open && n.Alarm && n.Prisoners.Count == Night.PrisonersPerHut, $"three hits open a hut and its prisoners come out ({n.Prisoners.Count})");
}
// Speed follows the clock, not the frame rate.
{
    var c1 = 0.0; var g1 = new LifelineGame(() => c1, 5);
    var c2 = 0.0; var g2 = new LifelineGame(() => c2, 5);
    for (var i = 0; i < 300; i++) { c1 += 1000.0 / 30; g1.HandleInput(new Idle()); g1.Update(); }
    for (var i = 0; i < 150; i++) { c2 += 1000.0 / 15; g2.HandleInput(new Idle()); g2.Update(); }
    Check(Math.Abs(g1.Night.Tick - 600) <= 4 && Math.Abs(g2.Night.Tick - 600) <= 4, $"ten seconds is 600 ticks at 30 or 15 fps ({g1.Night.Tick}, {g2.Night.Tick})");
}

// Whole nights with the computer pilot.
var snapDir = Environment.GetEnvironmentVariable("LIFELINE_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var won = 0;
var brightest = 0.0;
var brightness = new List<double>();
var drawMs = new List<double>();
var lengths = new List<double>();
var savedShare = new List<double>();
for (var seed = 0; seed < games; seed++)
{
    var clock = 0.0;
    var game = new LifelineGame(() => clock, 1000 + seed);
    var pilot = new Pilot(game, new Random(seed), blunder: 0.1);
    var display = new PixelDisplay();
    var frames = 0;
    var watch = new Stopwatch();
    while (game.State == GameOverState.None && frames < 30 * 60 * 10)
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
        if (snapDir != null && seed == 0 && frames % 60 == 0)
            display.SavePng(Path.Combine(snapDir, $"{frames:00000}-{pilot.Mode}.png"));
    }
    var n = game.Night;
    var minutes = clock / 60000;
    if (n.Won) { won++; lengths.Add(minutes); }
    savedShare.Add(n.Rescued / (double)Night.Total);
    Console.WriteLine($"     seed {seed}: {(n.Won ? "won" : n.Over ? "lost" : "unfinished")} after {minutes:0.0} min, score {n.Score}, home {n.Rescued}/{Night.Total}, lost {n.Lost}, " +
                      $"helicopters left {n.Lives}, tanks {n.TanksDowned} (shots {n.TankShots}), jets {n.JetsDowned}, lost to {string.Join(" ", n.LostTo.Select(kv => kv.Key + ":" + kv.Value))}, hit by {string.Join(" ", n.HitBy.Select(kv => kv.Key + ":" + kv.Value))}");
    Check(game.State == GameOverState.EndOfGame, $"seed {seed}: the game ends properly ({game.State})");
    Check(game.FinalScore == n.Score, $"seed {seed}: the score goes to the high-score table ({game.FinalScore})");
    Check(display.OffScreen == 0, $"seed {seed}: nothing drawn off screen ({display.OffScreen})");
}
Check(won >= games / 2, $"a decent computer pilot finishes the night in at least half the runs ({won}/{games})");
Check(savedShare.Average() > 0.5, $"it brings most prisoners home (average {savedShare.Average():P0})");
if (lengths.Count > 0)
    Check(lengths.Average() is > 1.2 and < 6, $"a finished night takes a few minutes (average {lengths.Average():0.0} min)");
var avg = brightness.Average();
Check(avg < 40, $"frames stay dim enough for the supply: mean level {avg:0.0}/255, brightest second {brightest:0.0}");
Check(brightest < 90, $"no second-long stretch is too bright ({brightest:0.0})");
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
/// Flies through the controller like a decent but fallible player: breaks the nearest hut open from a
/// hover, lands beside the prisoners (or drops the ladder now and then), flies home high when the seats
/// are full or the camp is empty, climbs or dives when a jet comes in, and shoots tanks that get close
/// when no prisoner is in the way. Now and then it does the wrong thing for a moment.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly LifelineGame game;
    private readonly Random rng;
    private readonly double blunder;
    private int blunderFor, bdx, bdy, dodge;
    private bool useLadder, greenDown, wantTurn;
    public string Mode = "start";

    public Pilot(LifelineGame game, Random rng, double blunder)
    {
        this.game = game;
        this.rng = rng;
        this.blunder = blunder;
        useLadder = rng.NextDouble() < 0.4;
    }

    private int dx, dy;
    private bool fire, ladder;

    private void Think()
    {
        var n = game.Night;
        dx = dy = 0;
        fire = ladder = false;
        wantTurn = false;
        if (!n.Flying) { Mode = "wait"; return; }
        var g = Night.Ground(n.X);
        float targetX, targetY;
        var face = n.Face;

        var waiting = n.Prisoners.Where(p => p.State != PrisonerState.Home).OrderBy(p => MathF.Abs(p.X - n.X)).FirstOrDefault();
        var hut = n.Huts.Where(h => !h.Open).OrderBy(h => h.X).FirstOrDefault();
        if (n.Carry > 0 && (n.Carry >= Night.Seats || waiting == null))
        {
            Mode = "home";
            targetX = 20;
            targetY = MathF.Abs(n.X - 20) > 14 ? 28 : g - 3;
            face = -1;
        }
        else if (waiting != null)
        {
            Mode = useLadder ? "ladder" : "pickup";
            var side = n.X < waiting.X ? -1 : 1;
            var group = n.Prisoners.Where(p => p.State != PrisonerState.Home && MathF.Abs(p.X - waiting.X) < 20).Select(p => p.X).ToList();
            var edge = side < 0 ? group.Min() : group.Max();
            targetX = useLadder ? waiting.X : edge + side * 8;
            var far = MathF.Abs(n.X - targetX) > 10;
            targetY = far ? 30 : useLadder ? Night.Ground(targetX) - 9 : Night.Ground(targetX) - 3;
            face = MathF.Sign(waiting.X - n.X) is 0 ? n.Face : (int)MathF.Sign(waiting.X - n.X);
            ladder = useLadder && !far;
            if (n.Landed && !n.Prisoners.Any(p => p.State == PrisonerState.Run) && n.Tick % 300 == 0) useLadder = rng.NextDouble() < 0.4;
        }
        else if (hut != null)
        {
            Mode = "hut";
            targetX = hut.X - 16;
            targetY = MathF.Abs(n.X - targetX) > 20 ? 28 : Night.Ground(hut.X) - 6;
            face = 1;
            fire = MathF.Abs(n.X - targetX) < 4 && MathF.Abs(n.Y - targetY) < 2;
        }
        else
        {
            Mode = "idle";
            targetX = 20;
            targetY = g - 3;
        }

        // A tank near where it's going, and nobody near the tank: stand off, hover and shoot down at it.
        var goal = targetX;
        var tank = Mode == "home" ? null : n.Tanks.Where(t => t.Alive && MathF.Abs(t.X - goal) < 60 && !n.Prisoners.Any(p => p.State != PrisonerState.Home && MathF.Abs(p.X - t.X) < 8))
            .OrderBy(t => MathF.Abs(t.X - n.X)).FirstOrDefault();
        if (tank != null)
        {
            Mode = "tank";
            var from = n.X < tank.X ? -1 : 1;
            targetX = tank.X + from * 26;
            targetY = MathF.Abs(n.X - targetX) > 20 ? 28 : Night.Ground(tank.X) - 10;
            face = -from;
            ladder = false;
            if (face == n.Face && MathF.Abs(n.X - targetX) < 5 && MathF.Abs(n.Y - targetY) < 3) { fire = true; dy = 1; }
        }

        // Jets: change height.
        if (n.JetInbound && dodge == 0) dodge = 40;
        if (dodge > 0)
        {
            dodge--;
            targetY = n.Y > 30 ? 16 : 44;
            if (targetY > g - 8) targetY = 16;
        }

        if (face != n.Face) wantTurn = true;
        var ex = targetX - n.X;
        dx = MathF.Abs(ex) < 1.5f ? 0 : ex > 0 ? 1 : -1;
        if (MathF.Abs(ex) < 12 && MathF.Abs(n.Vx) > 0.5f && MathF.Sign(n.Vx) == MathF.Sign(ex)) dx = 0;
        if (MathF.Abs(n.Vx) > 0.4f && MathF.Abs(ex) < 3) dx = -MathF.Sign(n.Vx) is > 0 ? 1 : -1;
        var ey = targetY - n.Y;
        if (dy == 0) dy = ey < -1.5f ? -1 : ey > 1.5f && n.Vy < (g - n.Y < 8 ? 0.3f : 0.8f) ? 1 : 0;
        // Land only when slow.
        if (g - 3 - n.Y < 5 && MathF.Abs(n.Vx) > 0.7f && dy > 0) dy = -1;
    }

    public JoystickDirection ReadJoystick()
    {
        Think();
        if (blunderFor > 0) { blunderFor--; dx = bdx; dy = bdy; }
        else if (rng.NextDouble() < blunder / 30)
        {
            blunderFor = 10 + rng.Next(20);
            bdx = rng.Next(3) - 1;
            bdy = rng.Next(3) - 1;
        }
        return (dx, dy) switch
        {
            (0, -1) => JoystickDirection.Up, (0, 1) => JoystickDirection.Down, (-1, 0) => JoystickDirection.Left, (1, 0) => JoystickDirection.Right,
            (-1, -1) => JoystickDirection.UpAndLeft, (1, -1) => JoystickDirection.UpAndRight, (-1, 1) => JoystickDirection.DownAndLeft, (1, 1) => JoystickDirection.DownAndRight,
            _ => JoystickDirection.None,
        };
    }

    public Buttons ReadButtons()
    {
        var b = Buttons.None;
        if (fire) b |= Buttons.Red;
        if (ladder) b |= Buttons.Blue;
        greenDown = wantTurn && !greenDown;
        if (greenDown) b |= Buttons.Green;
        return b;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
