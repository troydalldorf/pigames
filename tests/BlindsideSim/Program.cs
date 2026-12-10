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

// Mazes: spawns far apart, every floor tile reachable from both.
int badMazes = 0, minApart = int.MaxValue;
for (int seed = 0; seed < 500; seed++)
{
    var g = new BlindsideGame(() => 0, seed);
    var (ax, ay) = g.Maze.Spawns[0];
    var (bx, by) = g.Maze.Spawns[1];
    var d = g.Maze.DistancesFrom(ax, ay);
    minApart = Math.Min(minApart, d[bx, by]);
    if (d[bx, by] < 10 || g.Maze.OpenTiles().Any(t => d[t.X, t.Y] < 0)) badMazes++;
}
Check(badMazes == 0, $"500 mazes: all floor connected, spawns at least 10 steps apart (closest {minApart})");

// Both halves draw, and player 2's half is player 2's view turned round.
var m = new Match(7);
m.Frame();
Check(m.Lit(0, 32) > 1500 && m.Lit(32, 64) > 1500, $"Both halves draw ({m.Lit(0, 32)} top, {m.Lit(32, 64)} bottom)");
var again = new Screen();
new BlindsideGame(() => 0, 7).Draw(again);
bool same = true;
for (int y = 0; y < 64; y++)
    for (int x = 0; x < 64; x++)
        if (again.Pixels[x, y] != m.Pixel(x, y)) same = false;
Check(same, "Frames are deterministic for a seed");
Check(m.Pixel(31, 32 + 13) != Color.Empty && m.Pixel(63 - 31, 31 - 13) != Color.Empty, "Each half has its crosshair, P2's mirrored to face them");
m.Snap(snapDir, "start");

// Movement: forward moves, walls stop you, turning turns.
m = new Match(11);
var one = m.Game.Players[0];
double x0 = one.X, y0 = one.Y, a0 = one.Angle;
m.One.Stick = JoystickDirection.Up;
m.Frame(15);
Check(Math.Abs(one.X - x0) + Math.Abs(one.Y - y0) > 0.3, "Up walks forward");
m.Frame(150);
Check(!m.Game.Maze.IsWall(one.X, one.Y), "Walking into walls never puts you inside one");
m.One.Stick = JoystickDirection.Right;
var a1 = one.Angle;
m.Frame(10);
Check(one.Angle > a1 + 0.5, "Right turns right");
m.One.Stick = JoystickDirection.Right;
m.One.Buttons = Buttons.Blue;
var a2 = one.Angle;
m.Frame(10);
Check(Math.Abs(one.Angle - a2) < 1e-9, "Holding Blue strafes instead of turning");
m.One.Buttons = Buttons.None;
m.One.Stick = JoystickDirection.None;
m.Snap(snapDir, "walked");

// Shooting: face the other player in the open, three hits wrecks them, they respawn far away.
m = new Match(3);
one = m.Game.Players[0];
var two = m.Game.Players[1];
FaceOff(m.Game, one, two);
m.Frame();
m.Snap(snapDir, "faceoff");
m.One.Buttons = Buttons.Green;
m.Frame(1);
Check(two.Health == 2, "A shot on target takes one health");
m.Frame(1);
Check(!m.One.Green, "Green goes dark while reloading");
m.Frame(13);
Check(two.Health == 1, "Holding Green keeps firing at the reload rate");
m.Frame(14);
Check(two.Dead && one.Frags == 1, "Third hit wrecks them and scores");
m.One.Buttons = Buttons.None;
m.Snap(snapDir, "wrecked");
m.Frame(BlindsideGame.TickRate * 2 + 2);
Check(!two.Dead && two.Health == 3, "Wrecked player comes back after two seconds");
var dist = m.Game.Maze.DistancesFrom((int)one.X, (int)one.Y)[(int)two.X, (int)two.Y];
Check(dist >= 6, $"…far from the shooter ({dist} steps)");

// Missing: aim off to the side, or a wall in the way.
m = new Match(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
FaceOff(m.Game, one, two);
SetAngle(one, one.Angle + 0.5);
m.One.Buttons = Buttons.Green;
m.Frame();
Check(two.Health == 3, "A shot off to the side misses");
m = new Match(3);
one = m.Game.Players[0];
two = m.Game.Players[1];
var wall = Behind(m.Game);
if (wall != null)
{
    Set(one, wall.Value.A.X, wall.Value.A.Y, wall.Value.Angle);
    Set(two, wall.Value.B.X, wall.Value.B.Y, 0);
    m.One.Buttons = Buttons.Green;
    m.Frame();
    Check(two.Health == 3, "Walls stop shots");
}

// A full match: the first to five wrecks wins, after a short pause.
m = new Match(5);
one = m.Game.Players[0];
two = m.Game.Players[1];
int frames = 0;
while (m.Game.State == GameOverState.None && frames < 30 * 120)
{
    if (!two.Dead && !one.Dead) FaceOff(m.Game, one, two);
    m.One.Buttons = one.Cooldown <= 0 ? Buttons.Green : Buttons.None;
    m.Frame();
    frames++;
}
Check(m.Game.State == GameOverState.Player1Wins && one.Frags == 5, $"Five wrecks wins the match ({m.Game.State} after {frames / 30.0:0.0}s)");

// Speed comes from the clock: the same inputs give the same walk at 20 and 60 frames a second.
double Walk(double fps)
{
    var w = new Match(11, fps);
    w.One.Stick = JoystickDirection.Up;
    w.Frame((int)(fps * 1.5));
    var pl = w.Game.Players[0];
    return Math.Abs(pl.X - w.Start.X) + Math.Abs(pl.Y - w.Start.Y);
}
double slow = Walk(20), fast = Walk(60);
Check(Math.Abs(slow - fast) < 0.15, $"Walking speed doesn't depend on frame rate ({slow:0.00} vs {fast:0.00} tiles)");

// Draw cost: two views a frame.
m = new Match(9);
var sw = System.Diagnostics.Stopwatch.StartNew();
m.One.Stick = JoystickDirection.Right;
m.Two.Stick = JoystickDirection.Up;
m.Frame(300);
Console.WriteLine($"     300 frames in {sw.ElapsedMilliseconds} ms on this Mac");
m.Snap(snapDir, "moving");

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
return failures == 0 ? 0 : 1;

// Put the two players a few tiles apart on a straight open line, facing each other.
static void FaceOff(BlindsideGame g, Player a, Player b)
{
    foreach (var (x, y) in g.Maze.OpenTiles())
        for (int len = 3; len <= 5; len++)
        {
            if (Enumerable.Range(0, len + 1).All(i => g.Maze[x + i, y] == 0))
            {
                Set(a, x + 0.5, y + 0.5, 0);
                Set(b, x + len + 0.5, y + 0.5, Math.PI);
                return;
            }
        }
    throw new Exception("No straight corridor");
}

// Two tiles with a wall between them, on one row.
static ((double X, double Y) A, (double X, double Y) B, double Angle)? Behind(BlindsideGame g)
{
    foreach (var (x, y) in g.Maze.OpenTiles())
        if (g.Maze[x + 1, y] != 0 && g.Maze[x + 2, y] == 0)
            return ((x + 0.5, y + 0.5), (x + 2.5, y + 0.5), 0);
    return null;
}

static void Set(Player p, double x, double y, double angle)
{
    p.X = x;
    p.Y = y;
    p.Angle = angle;
}

static void SetAngle(Player p, double angle) => p.Angle = angle;

sealed class Match
{
    private double now;
    private readonly double frameMs;
    internal readonly BlindsideGame Game;
    internal readonly Pad One = new(), Two = new();
    internal readonly (double X, double Y) Start;
    private readonly Screen screen = new();
    private int shots;

    internal Match(int seed, double fps = 30)
    {
        frameMs = 1000.0 / fps;
        Game = new BlindsideGame(() => now, seed);
        Start = (Game.Players[0].X, Game.Players[0].Y);
    }

    internal Color Pixel(int x, int y) => screen.Pixels[x, y];

    internal int Lit(int fromRow, int toRow)
    {
        int n = 0;
        for (int y = fromRow; y < toRow; y++)
            for (int x = 0; x < 64; x++)
                if (screen.Pixels[x, y].ToArgb() != 0 && (screen.Pixels[x, y].R | screen.Pixels[x, y].G | screen.Pixels[x, y].B) != 0) n++;
        return n;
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
