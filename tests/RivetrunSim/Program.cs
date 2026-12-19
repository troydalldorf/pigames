// Headless checks for Rivetrun, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/RivetrunSim [wandering games]
// Checks the act's layout, the clock, Overdrive, rust walls, springs and belts on small test strips, then lets
// a bot play the whole act through the controller (it must reach the exit sign) and lets random wanderers
// play, failing loudly if anything throws or draws off the screen. RIVETRUN_SNAP=<dir> saves PNGs along the
// bot's run; BOTTRACE=<from>-<to> prints the bot's state between those columns.
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Core.Sounds;
using Rivetrun;
using Rivetrun.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var wanderers = args.Length > 0 ? int.Parse(args[0]) : 6;
var snapDir = Environment.GetEnvironmentVariable("RIVETRUN_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// The act.
{
    var y = Yard.ScrapyardSprint();
    Check(y.Checkpoints.All(c => Enumerable.Range(0, Yard.Rows).Any(r => y.Solid(c, r))), "every checkpoint stands on ground");
    Check(y.ExitX < y.Width - 2 && y.Solid(y.ExitX, Yard.Rows - 1), "the exit sign is inside the act, on ground");
    Check(y.Count(Tile.BoltCrate) >= 1 && y.Count(Tile.SpreadCrate) == 1 && y.Count(Tile.BounceCrate) == 1, "a bolt crate, a Spread crate and a Bounce crate");
    Check(y.Count(Tile.Rust) == 3 * 2 * 7, $"three rust walls, each 2 by 7 ({y.Count(Tile.Rust)} blocks)");
    Check(y.Count(Tile.Bolt) >= 60, $"plenty of bolts to collect ({y.Count(Tile.Bolt)})");
    // Every rust wall can be gone round by the high road: there's a spring before it and planks or metal over it.
    var walls = Enumerable.Range(0, y.Width).Where(x => y[x, 8] == Tile.Rust && y[x - 1, 8] != Tile.Rust).ToList();
    Check(walls.All(w => Enumerable.Range(w - 20, 20).Any(x => Enumerable.Range(0, Yard.Rows).Any(r => y[x, r] == Tile.Spring))
                         && (y[w, 4] is Tile.Plank or Tile.Metal)), $"every rust wall has a spring before it and a high road over it ({walls.Count} walls)");
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new RivetrunGame(() => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// Overdrive: about 2.5 s at top speed fills it, a rust wall gives way to it, and stopping drains it.
{
    var y = Yard.Blank("TEST", 160);
    y.Ground(0, 160, 2);
    y.Col(120, 5, 11, Tile.Rust);
    y.Col(121, 5, 11, Tile.Rust);
    var run = new Runner(y);
    run.Until(() => run.Game.Phase == Phase.Play, 200, Runner.Idle);
    var ticks = run.Until(() => run.Game.Nib.Over, 400, new Input(JoystickDirection.Right));
    Check(run.Game.Nib.Over && ticks is > 130 and < 200, $"Overdrive after {ticks / 60.0:0.0} s of running");
    Check(run.Game.Nib.Vx > RivetrunGame.MaxSpeed + .2f || run.Until(() => run.Game.Nib.Vx > RivetrunGame.MaxSpeed + .2f, 60, new Input(JoystickDirection.Right)) < 60,
        "and top speed goes up");
    run.Until(() => run.Game.Nib.X > 124 * 4, 300, new Input(JoystickDirection.Right));
    Check(run.Game.Nib.X > 124 * 4 && run.Game.Yard.Count(Tile.Rust) == 0 && run.Game.Count("SMASH") == 1, "a rust wall gives way to Overdrive");
    var stop = run.Until(() => !run.Game.Nib.Over, 200, Runner.Idle);
    Check(!run.Game.Nib.Over && stop < 60, $"letting go drains it within a second ({stop} ticks)");
}

// Without Overdrive a rust wall stops you, and dashing doesn't break it; dashing does break crates.
{
    var y = Yard.Blank("TEST", 60);
    y.Ground(0, 60, 2);
    y[14, 11] = Tile.BoltCrate;
    y.Col(30, 5, 11, Tile.Rust);
    var run = new Runner(y);
    run.Until(() => run.Game.Phase == Phase.Play, 200, Runner.Idle);
    run.Until(() => run.Game.Nib.X > 10 * 4, 200, new Input(JoystickDirection.Right));
    run.Until(() => false, 1, new Input(JoystickDirection.Right, Buttons.Red));
    run.Until(() => false, 30, new Input(JoystickDirection.Right));
    Check(run.Game.Yard[14, 11] == Tile.Empty && run.Game.Bolts == 5, "a dash breaks a bolt crate and pays 5 bolts");
    run.Until(() => false, 120, new Input(JoystickDirection.Right));
    run.Until(() => false, 1, new Input(JoystickDirection.Right, Buttons.Red));
    run.Until(() => false, 40, new Input(JoystickDirection.Right));
    Check(run.Game.Nib.X + 4 <= 30 * 4 + .01f && run.Game.Yard.Count(Tile.Rust) == 7, $"a rust wall stops a plain run and a dash (x {run.Game.Nib.X / 4:0.0})");
}

// A spring launches you, and pressing jump as you land on it doesn't cut the launch short.
{
    float Peak(bool pressJump)
    {
        var y = Yard.Blank("TEST", 40);
        y.Ground(0, 40, 2);
        y[10, 11] = Tile.Spring;
        var run = new Runner(y);
        run.Until(() => run.Game.Phase == Phase.Play, 200, Runner.Idle);
        var top = 99f;
        var sprung = false;
        for (var i = 0; i < 200; i++)
        {
            var g = run.Game;
            if (g.Count("SPRING") > 0) sprung = true;
            var b = pressJump && sprung && i % 2 == 0 ? Buttons.Green : Buttons.None;
            run.Frame(new Input(g.Nib.X < 10 * 4 ? JoystickDirection.Right : JoystickDirection.None, b));
            top = MathF.Min(top, g.Nib.Y);
        }
        return 48 - 6 - top;
    }
    var plain = Peak(false);
    var mashed = Peak(true);
    Check(plain > 36, $"a spring lifts Nib about 40 px ({plain:0.0})");
    Check(mashed >= plain - .5f, $"mashing jump on a spring doesn't shorten it ({mashed:0.0})");
}

// Belts push against you but don't stop you.
{
    var y = Yard.Blank("TEST", 60);
    y.Ground(0, 60, 2);
    y.Row(10, 40, 12, Tile.BeltLeft);
    var run = new Runner(y);
    run.Until(() => run.Game.Phase == Phase.Play, 200, Runner.Idle);
    var t = run.Until(() => run.Game.Nib.X > 42 * 4, 400, new Input(JoystickDirection.Right));
    Check(run.Game.Nib.X > 42 * 4 && t > 110, $"crossing 30 blocks of belt takes longer than open ground ({t / 60.0:0.0} s)");
}

// The bot plays the whole act through the controller.
{
    var run = new Runner() { SnapDir = snapDir };
    var bot = new Bot(run.Game);
    var trace = Environment.GetEnvironmentVariable("BOTTRACE")?.Split('-').Select(int.Parse).ToArray();
    var brightness = 0f;
    var frames = 0;
    var nextSnap = 0;
    while (run.Game.State == GameOverState.None && frames < 60 * 240)
    {
        var g = run.Game;
        var input = bot.Next();
        if (trace != null && g.Nib.X / 4 >= trace[0] && g.Nib.X / 4 <= trace[1])
            Console.WriteLine($"       t {g.Ticks} {g.Phase} x {g.Nib.X / 4:0.00} y {g.Nib.Y / 4:0.00} vx {g.Nib.Vx:0.00} vy {g.Nib.Vy:0.00} ground {g.Nib.Ground} {input.Stick} {input.Buttons} od {g.Nib.Od:0.00} hearts {g.Nib.Hearts}");
        run.Frame(input);
        brightness += g.LastBrightness;
        frames++;
        if (snapDir != null && g.Nib.X / 4 >= nextSnap && g.Phase == Phase.Play)
        {
            run.Snap($"run-{nextSnap:000}");
            nextSnap += 20;
        }
        if (snapDir != null && g.Phase == Phase.Clear && frames % 60 == 0) run.Snap("clear");
    }
    var game = run.Game;
    Console.WriteLine($"     bot: {game.Phase} in {game.ClockTicks / 60.0:0.0} s, deaths at [{string.Join(", ", game.Deaths)}], score {game.Score}, bolts {game.Bolts}, " +
                      $"kills {game.Count("KILL")}, crates {game.Count("CRATE")}, overdrive {game.Count("OVERDRIVE")}, smashes {game.Count("SMASH")}, springs {game.Count("SPRING")}");
    Check(game.Count("CLEAR") == 1, "the bot reaches the exit sign");
    Check(game.Deaths.Count <= 1, $"losing at most one life ({game.Deaths.Count})");
    Check(game.Count("OVERDRIVE") >= 1, "hitting Overdrive on the way");
    Check(Audio.PlayCount("rivetrun rivet") > 0 && Audio.PlayCount("rivetrun overdrive") >= 1 && Audio.PlayCount("die") == game.Deaths.Count, "the rivet gun, Overdrive and deaths make sounds");
    Check(game.Count("KILL") >= 5 && game.Count("CRATE") >= 2, "shooting foes and opening crates");
    Check(game.State == GameOverState.EndOfGame && game.FinalScore > 2000, $"the game ends with a score for the table ({game.State}, {game.FinalScore})");
    Check(run.OffScreen == 0, $"nothing drawn off screen ({run.OffScreen})");
    var mean = brightness / Math.Max(1, frames);
    Check(mean < 45, $"frames stay dim for the power supply (mean {mean:0.0} of 255)");
}

// Random wanderers: nothing throws, nothing goes off screen, and every game ends.
for (var i = 0; i < wanderers; i++)
{
    var run = new Runner();
    var random = new Random(100 + i);
    var stick = JoystickDirection.None;
    var frames = 0;
    try
    {
        while (run.Game.State == GameOverState.None && frames < 60 * 60 * 5)
        {
            if (frames % 20 == 0)
                stick = new[] { JoystickDirection.Right, JoystickDirection.Right, JoystickDirection.UpAndRight, JoystickDirection.Left, JoystickDirection.None }[random.Next(5)];
            var b = Buttons.None;
            if (random.Next(8) == 0) b |= Buttons.Green;
            if (random.Next(3) == 0) b |= Buttons.Blue;
            if (random.Next(40) == 0) b |= Buttons.Red;
            run.Frame(new Input(stick, b));
            frames++;
        }
        var g = run.Game;
        Check(g.State == GameOverState.EndOfGame && run.OffScreen == 0,
            $"wanderer {i}: ended ({g.Phase}) at block {g.Deaths.LastOrDefault()} after {frames / 60} s, score {g.Score}, nothing off screen ({run.OffScreen})");
    }
    catch (Exception e)
    {
        Check(false, $"wanderer {i} threw at frame {frames}: {e}");
    }
}

Check(Core.Sounds.Audio.PlayCount("rivetrun sprint") > 0, "music: rivetrun sprint plays");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

record struct Input(JoystickDirection Stick, Buttons Buttons = Buttons.None);

/// <summary>Plays a game frame by frame through a controller, one tick a frame.</summary>
class Runner
{
    public static readonly Input Idle = new(JoystickDirection.None);
    private readonly Pad pad = new();
    private readonly CheckingDisplay display = new();
    private double clock;

    public Runner(Yard? yard = null) => Game = new RivetrunGame(() => clock, yard);

    public RivetrunGame Game { get; }
    public string? SnapDir { get; init; }
    public int OffScreen => display.OffScreen;

    public void Frame(Input input)
    {
        pad.Now = input;
        Game.HandleInput(pad);
        clock += 1000.0 / RivetrunGame.TicksPerSecond;
        Game.Update();
        Game.Draw(display);
    }

    /// <summary>Feeds the same input until <paramref name="done"/> holds, at most <paramref name="max"/> frames; returns the frames used.</summary>
    public int Until(Func<bool> done, int max, Input input)
    {
        for (var i = 0; i < max; i++)
        {
            if (done()) return i;
            Frame(input);
        }
        return max;
    }

    public void Snap(string name)
    {
        var pixels = new PixelDisplay();
        Game.Draw(pixels);
        pixels.SavePng(Path.Combine(SnapDir!, name + ".png"));
    }
}

/// <summary>
/// Runs right with the gun on, jumps at walls, gaps, spikes and turrets, dashes into crates and snails,
/// and aims up at bees overhead. It plays only through the controls a player has.
/// </summary>
class Bot
{
    private readonly RivetrunGame game;
    private bool greenWas, redWas;
    private int frame;

    public Bot(RivetrunGame game) => this.game = game;

    public Input Next()
    {
        frame++;
        var g = game;
        var n = g.Nib;
        var y = g.Yard;
        var buttons = frame % 10 < 5 ? Buttons.Blue : Buttons.None;
        var up = false;
        bool green = false, red = false;
        if (g.Phase == Phase.Play)
        {
            var front = n.X + n.W;
            var ahead = (int)MathF.Floor((front + 5) / 4);
            int top = (int)MathF.Floor(n.Y / 4), bottom = (int)MathF.Floor((n.Y + n.H - 1) / 4);
            var wall = false;
            var crate = false;
            for (var ty = top; ty <= bottom; ty++)
            {
                var t = y[ahead, ty];
                if (Tile.IsCrate(t)) crate = true;
                else if (Tile.IsSolid(t) && !(t == Tile.Rust && n.Over)) wall = true;
            }
            var footRow = (int)MathF.Floor((n.Y + n.H + 1) / 4);
            bool GapAt(int c)
            {
                for (var r = footRow; r < Yard.Rows; r++)
                {
                    var t = y[c, r];
                    if (t == Tile.Spikes) return true;
                    if (Tile.IsSolid(t) || t == Tile.Plank) return false;
                }
                return true;
            }
            var gap = GapAt((int)MathF.Floor((front + 3) / 4));
            var turret = g.Foes.Any(f => f.Alive && f.Active && f.Kind == FoeKind.Turret && f.X > n.X && f.X - n.X < 13 && MathF.Abs(f.Y - n.Y) < 8);
            var snail = g.Foes.Any(f => f.Alive && f.Kind == FoeKind.Snail && f.X > n.X && f.X - n.X < 7 && MathF.Abs(f.Y - n.Y) < 6);
            if (n.Ground && (wall || gap || turret)) green = !greenWas;
            else if (!n.Ground && n.Vy < 0) green = true;
            if ((crate || snail) && n.DashCd == 0) red = !redWas;
            up = g.Foes.Any(f => f.Alive && f.Active && f.Kind == FoeKind.Bee && f.X > n.X && f.X - n.X < 30 && f.Y < n.Y - 3);
        }
        else if (g.Phase is Phase.Clear or Phase.Over) green = frame % 30 == 0;
        greenWas = green;
        redWas = red;
        if (green) buttons |= Buttons.Green;
        if (red) buttons |= Buttons.Red;
        return new Input(up ? JoystickDirection.UpAndRight : JoystickDirection.Right, buttons);
    }
}

class Pad : IPlayerConsole
{
    public Input Now = new(JoystickDirection.None);
    public JoystickDirection ReadJoystick() => Now.Stick;
    public Buttons ReadButtons() => Now.Buttons;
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
        var tail = new byte[4];
        WriteInt(tail, 0, (int)(crc ^ 0xffffffffu));
        s.Write(tail);
    }
}
