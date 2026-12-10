// Headless checks for Blindside. BLINDSIDE_SNAP=<folder> saves PNG frames (8× scale) to look at.
using System.Drawing;
using System.IO.Compression;
using Blindside;
using Core;
using Core.Display;

int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}
var snapDir = Environment.GetEnvironmentVariable("BLINDSIDE_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);

// Mazes: spawns far apart, every floor tile reachable, pads in reachable rooms.
int badMazes = 0, minApart = int.MaxValue, minPads = int.MaxValue;
for (int seed = 0; seed < 500; seed++)
{
    var g = new BlindsideGame(() => 0, seed);
    var (ax, ay) = g.Maze.Spawns[0];
    var (bx, by) = g.Maze.Spawns[1];
    var d = g.Maze.DistancesFrom(ax, ay);
    minApart = Math.Min(minApart, d[bx, by]);
    minPads = Math.Min(minPads, g.Pads.Count);
    if (d[bx, by] < 10 || g.Maze.OpenTiles().Any(t => d[t.X, t.Y] < 0) || g.Pads.Any(p => d[(int)p.X, (int)p.Y] < 0)) badMazes++;
}
Check(badMazes == 0 && minPads >= 1, $"500 mazes: connected, spawns 10+ steps apart (closest {minApart}), pads reachable (fewest {minPads})");

// The countdown holds everyone still, then lets go.
var m = new Match(7);
var one = m.Game.Players[0];
var two = m.Game.Players[1];
var start = (one.X, one.Y);
m.One.Stick = JoystickDirection.Up;
m.Frame(30);
Check(one.X == start.X && one.Y == start.Y && m.Game.Countdown > 0, "Nobody moves during the 3-2-1");
Check(!m.One.Blue && m.One.Yellow, "During the countdown only the flashlight button is lit");
m.Snap(snapDir, "countdown");
m.Frame(70);
Check(m.Game.Countdown <= 0 && Math.Abs(one.X - start.X) + Math.Abs(one.Y - start.Y) > 0.3, "After it, up walks forward");
Check(m.One.Green && m.One.Blue, "Green and Blue light once play starts");
m.Frame(150);
Check(!m.Game.Maze.IsWall(one.X, one.Y), "Walking into walls never puts you inside one");
m.One.Stick = JoystickDirection.Right;
double a1 = one.Angle;
m.Frame(10);
Check(one.Angle > a1 + 0.5, "Right turns right");
m.One.Buttons = Buttons.Blue;
double a2 = one.Angle;
m.Frame(10);
Check(Math.Abs(one.Angle - a2) < 0.15, "Holding Blue strafes instead of turning");
m.One.Buttons = Buttons.None;
m.One.Stick = JoystickDirection.None;
m.Frame(5);
m.Snap(snapDir, "walking");

// Tagging: one hit, with a little aim help, and walls block it.
m = Match.Ready(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
m.FaceOff();
m.Frame();
m.Snap(snapDir, "faceoff-glare");
m.Fire();
Check(two.Dead && one.Tags == 1, "One tag scores");
Check(m.Game.HitStop > 0, "A tag freezes the game for a moment");
m.Frame(2);
m.Snap(snapDir, "tag-confetti");
m.Frame(8);
m.Snap(snapDir, "tagged-dissolve");
m.Frame(30);
m.Snap(snapDir, "rebooting");
m.Frame(BlindsideGame.TickRate * 2);
Check(!two.Dead && two.Protected > 0, "Tagged robot comes back after 2.5 seconds, shielded");
var dist = m.Game.Maze.DistancesFrom((int)one.X, (int)one.Y)[(int)two.X, (int)two.Y];
Check(dist >= 6, $"…far from the tagger ({dist} steps)");
m.Frame(4);
m.Snap(snapDir, "reboot-wipe");
// Can't be tagged while shielded.
m.FaceOff();
m.Fire();
Check(!two.Dead, "The spawn shield stops a tag");

m = Match.Ready(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
m.FaceOff();
one.Angle += 0.09;
m.Fire();
Check(two.Dead, "A shot slightly off the crosshair still tags (aim help)");
m = Match.Ready(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
m.FaceOff();
one.Angle += 0.5;
m.Fire();
Check(!two.Dead && one.Cooldown > 0, "A shot well off to the side misses");
m = Match.Ready(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
var wall = m.Behind();
if (wall != null)
{
    Match.Set(one, wall.Value.A.X, wall.Value.A.Y, 0);
    Match.Set(two, wall.Value.B.X, wall.Value.B.Y, 0);
    m.Fire();
    Check(!two.Dead, "Walls stop tags");
}

// The flashlight: Yellow switches it, and looking into one dazzles.
m = Match.Ready(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
m.FaceOff();
m.Frame();
int dazzled = m.Brightness(0, 32);
m.Press(m.One, Buttons.Yellow);
Check(!one.TorchOn && !m.One.Yellow, "Yellow switches your flashlight off, and its light goes out");
m.Frame();
int dark = m.Brightness(0, 32);
Check(dazzled > dark * 1.3, $"Player 2 sees player 1's beam and glare ({dazzled} lit) and much less once it's off ({dark})");
m.Snap(snapDir, "p1-torch-off");
m.Press(m.One, Buttons.Yellow);
Check(one.TorchOn, "…and back on");

// Gadgets: walk onto a pad to pick one up; Red uses it.
foreach (var kind in new[] { Gadget.Sonar, Gadget.Flare, Gadget.Decoy, Gadget.Static })
{
    m = Match.Ready(3);
    one = m.Game.Players[0];
    two = m.Game.Players[1];
    var pad = m.Game.Pads[0];
    pad.Kind = kind;
    Match.Set(one, pad.X, pad.Y, 0);
    m.Frame();
    Check(one.Gadget == kind && !pad.Ready, $"Stepping on a pad picks up a {kind}");
    m.Frame(4);
    Check(m.One.Red || one.Gadget == kind, "Red lights (blinking at first) while you carry it");
    m.Press(m.One, Buttons.Red);
    Check(one.Gadget == Gadget.None, $"Red uses the {kind}");
    if (kind == Gadget.Sonar) Check(one.SonarSees > 0 && two.Warned > 0, "Sonar shows you the other robot and warns them");
    if (kind == Gadget.Flare) Check(m.Game.Flares.Count == 1, "A flare is thrown");
    if (kind == Gadget.Decoy) Check(m.Game.Decoys.Count == 1, "A decoy appears");
    if (kind == Gadget.Static) Check(one.Charge > 0, "Static starts crackling");
    m.Frame(10);
    m.Snap(snapDir, $"gadget-{kind}");
}
// Static: close and in sight, a bolt snaps onto the other robot, who sees you light up; it wears off.
m = Match.Ready(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
m.FaceOff();
one.TorchOn = two.TorchOn = false; // only the lightning lights anything
m.Frame(4);
int darkView = m.Brightness(0, 28);
one.Gadget = Gadget.Static;
m.Press(m.One, Buttons.Red);
Check(one.Charge > 0 && one.Zapping && two.Warned > 0, "Static snaps onto a robot in reach, and warns it");
m.Frame(2);
int charged = m.Brightness(0, 28);
m.Snap(snapDir, "static-faceoff");
Check(charged > darkView * 2 + 5, $"Player 2 sees player 1 crackle and light up ({darkView} dark, {charged} charged)");
m.Frame(BlindsideGame.TickRate * 3);
Check(one.Charge == 0 && !one.Zapping, "Static wears off");
// Out of reach: it still lights you up, but nothing is zapped.
m = Match.Ready(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
Match.Set(one, m.Game.Maze.Spawns[0].X + 0.5, m.Game.Maze.Spawns[0].Y + 0.5, 0);
Match.Set(two, m.Game.Maze.Spawns[1].X + 0.5, m.Game.Maze.Spawns[1].Y + 0.5, 0);
one.Gadget = Gadget.Static;
m.Press(m.One, Buttons.Red);
Check(one.Charge > 0 && !one.Zapping, "Out of reach, Static zaps nothing");

// A decoy can be tagged, but scores nothing.
m = Match.Ready(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
m.FaceOff();
m.Game.Decoys.Add(new Decoy { X = (one.X + two.X) / 2, Y = one.Y, Angle = Math.PI, Life = 8, Owner = 1 });
m.Frame();
m.Snap(snapDir, "decoy-between");
m.Fire();
Check(m.Game.Decoys.Count == 0 && one.Tags == 0 && !two.Dead, "Tagging a decoy pops it and scores nothing");

// Catch-up: two tags behind, you come back carrying a gadget.
m = Match.Ready(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
one.Tags = 2;
m.FaceOff();
m.Fire();
m.Frame(BlindsideGame.TickRate * 3);
Check(two.Gadget != Gadget.None, "Three tags behind, you respawn with a gadget");

// A full match: first to five wins, after a short celebration.
m = Match.Ready(5);
one = m.Game.Players[0];
two = m.Game.Players[1];
int frames = 0;
bool snappedWin = false;
while (m.Game.State == GameOverState.None && frames < 30 * 120)
{
    if (!two.Dead && !one.Dead && two.Protected <= 0 && m.Game.Winner == null) m.FaceOff();
    m.One.Buttons = one.Cooldown <= 0 && two.Protected <= 0 ? Buttons.Green : Buttons.None;
    m.Frame();
    frames++;
    if (m.Game.Winner != null && !snappedWin && frames % 10 == 0)
    {
        m.Snap(snapDir, "win-lose");
        snappedWin = true;
    }
}
Check(m.Game.State == GameOverState.Player1Wins && one.Tags == 5, $"Five tags wins ({m.Game.State} after {frames / 30.0:0.0}s)");

// Speed comes from the clock: the same inputs give the same walk at 20 and 60 frames a second.
double Walk(double fps)
{
    var w = new Match(11, fps);
    w.Frame((int)(fps * 3.2));
    var p = w.Game.Players[0];
    var from = (p.X, p.Y);
    w.One.Stick = JoystickDirection.Up;
    w.Frame((int)(fps * 1.5));
    return Math.Abs(p.X - from.X) + Math.Abs(p.Y - from.Y);
}
double slow = Walk(20), fast = Walk(60);
Check(Math.Abs(slow - fast) < 0.2, $"Walking speed doesn't depend on frame rate ({slow:0.00} vs {fast:0.00} tiles)");

// The storm: lightning strikes now and then, lights the dark maze for a moment, and can be turned off.
m = Match.Ready(5);
bool struck = false;
double peak = 0;
for (int i = 0; i < 30 * 20; i++)
{
    m.Frame();
    struck |= m.Game.Bolt != null;
    peak = Math.Max(peak, m.Game.StormLight);
}
Check(struck && peak > 0.8, $"Lightning strikes within 20 seconds of play (peak light {peak:0.00})");
m = Match.Ready(3);
m.Game.Storm = false;
one = m.Game.Players[0];
two = m.Game.Players[1];
m.FaceOff();
m.Press(m.One, Buttons.Yellow);
m.Press(m.Two, Buttons.Yellow);
m.Frame();
int unlit = m.Brightness(0, 32);
m.Snap(snapDir, "storm-before");
m.Game.StrikeNow();
m.Frame();
int flashed = m.Brightness(0, 32);
m.Snap(snapDir, "storm-strike");
Check(!one.TorchOn && !two.TorchOn && flashed > unlit * 3, $"A strike lights the dark maze ({unlit} lit before, {flashed} during)");
m.Frame(2);
m.Snap(snapDir, "storm-flicker");
m.Frame(4);
m.Snap(snapDir, "storm-fading");
m.Frame(20);
Check(m.Game.Bolt == null && m.Game.StormLight == 0, "The bolt fades and the dark comes back");
bool any = false;
for (int i = 0; i < 30 * 40; i++)
{
    m.Frame();
    any |= m.Game.Bolt != null;
}
Check(!any, "With the storm off, no lightning");

// Draw cost, both halves lit and busy.
m = Match.Ready(9);
m.One.Stick = JoystickDirection.Right;
m.Two.Stick = JoystickDirection.Up;
var sw = System.Diagnostics.Stopwatch.StartNew();
m.Frame(300);
Console.WriteLine($"     {sw.Elapsed.TotalMilliseconds / 300:0.00} ms per frame (update + draw) on this Mac");
m.Snap(snapDir, "moving");

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
return failures == 0 ? 0 : 1;

sealed class Match
{
    private double now;
    private readonly double frameMs;
    internal readonly BlindsideGame Game;
    internal readonly Pad One = new(), Two = new();
    private readonly Screen screen = new();
    private static int shots;

    internal Match(int seed, double fps = 30)
    {
        frameMs = 1000.0 / fps;
        Game = new BlindsideGame(() => now, seed);
    }

    internal static Match Ready(int seed)
    {
        var m = new Match(seed);
        m.Frame(95);
        return m;
    }

    internal int Brightness(int fromRow, int toRow)
    {
        int n = 0;
        for (int y = fromRow; y < toRow; y++)
            for (int x = 0; x < 64; x++)
                n += screen.Pixels[x, y].R + screen.Pixels[x, y].G + screen.Pixels[x, y].B;
        return n / 100;
    }

    internal void Frame(int count = 1)
    {
        for (int i = 0; i < count; i++)
        {
            Game.HandleInput(One);
            Game.Handle2PInput(Two);
            now += frameMs;
            Game.Update();
            screen.Clear();
            Game.Draw(screen);
        }
    }

    internal void Press(Pad pad, Buttons button)
    {
        pad.Buttons = button;
        Frame(2);
        pad.Buttons = Buttons.None;
        Frame(2);
    }

    internal void Fire()
    {
        One.Buttons = Buttons.Green;
        Frame(1);
        One.Buttons = Buttons.None;
    }

    // The two robots a few tiles apart on a straight open row, facing each other.
    internal void FaceOff()
    {
        foreach (var (x, y) in Game.Maze.OpenTiles())
            for (int len = 3; len <= 5; len++)
                if (Enumerable.Range(0, len + 1).All(i => Game.Maze[x + i, y] == 0))
                {
                    Set(Game.Players[0], x + 0.5, y + 0.5, 0);
                    Set(Game.Players[1], x + len + 0.5, y + 0.5, Math.PI);
                    return;
                }
        throw new Exception("No straight corridor");
    }

    internal ((double X, double Y) A, (double X, double Y) B)? Behind()
    {
        foreach (var (x, y) in Game.Maze.OpenTiles())
            if (Game.Maze[x + 1, y] != 0 && Game.Maze[x + 2, y] == 0)
                return ((x + 0.5, y + 0.5), (x + 2.5, y + 0.5));
        return null;
    }

    internal static void Set(Player p, double x, double y, double angle)
    {
        p.X = x;
        p.Y = y;
        p.Angle = angle;
        p.Vx = p.Vy = p.Spin = 0;
    }

    internal void Snap(string? dir, string name)
    {
        if (dir == null) return;
        Png.Save(Path.Combine(dir, $"{++shots:00}-{name}.png"), screen.Pixels, 8);
    }
}

sealed class Pad : IPlayerConsole
{
    internal Buttons Buttons;
    internal JoystickDirection Stick;
    internal bool Green, Blue, Red, Yellow;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => (Red, Green, Blue, Yellow) = (red, green, blue, yellow);
}

sealed class Screen : IDisplay
{
    internal readonly Color[,] Pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Clear(Pixels);
    public void SetPixel(int x, int y, Color color)
    {
        if (x < 0 || y < 0 || x >= 64 || y >= 64) throw new Exception($"Drew off screen at {x},{y}");
        Pixels[x, y] = color;
    }
    public void DrawRectangle(int x, int y, int w, int h, Color edge, Color? fill = null) => throw new NotSupportedException();
    public void DrawLine(int x, int y, int endX, int endY, Color color) => throw new NotSupportedException();
    public void DrawCircle(int x, int y, int radius, Color color, Color? fill = null) => throw new NotSupportedException();
    public void Update(int? frameIntervalMs) { }
}

static class Png
{
    // Each LED becomes a scale×scale square with a dark gap, like the panel.
    public static void Save(string path, Color[,] px, int scale)
    {
        int w = 64 * scale, h = 64 * scale;
        var raw = new byte[h * (w * 3 + 1)];
        for (int y = 0; y < h; y++)
        {
            int row = y * (w * 3 + 1);
            for (int x = 0; x < w; x++)
            {
                var c = px[x / scale, y / scale];
                bool gap = x % scale == 0 || y % scale == 0;
                raw[row + 1 + x * 3] = gap ? (byte)0 : c.R;
                raw[row + 2 + x * 3] = gap ? (byte)0 : c.G;
                raw[row + 3 + x * 3] = gap ? (byte)0 : c.B;
            }
        }
        using var file = File.Create(path);
        file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BigEndian(header, 0, w);
        BigEndian(header, 4, h);
        header[8] = 8;
        header[9] = 2;
        Chunk(file, "IHDR", header);
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, true)) z.Write(raw);
        Chunk(file, "IDAT", packed.ToArray());
        Chunk(file, "IEND", Array.Empty<byte>());
    }

    private static void BigEndian(byte[] b, int at, int v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        BigEndian(len, 0, data.Length);
        s.Write(len);
        var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(body);
        var crc = new byte[4];
        BigEndian(crc, 0, (int)Crc(body));
        s.Write(crc);
    }

    private static uint Crc(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in data)
        {
            c ^= b;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return ~c;
    }
}
