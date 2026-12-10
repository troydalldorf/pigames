// Headless checks for Loosestone, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/LoosestoneSim [minutes]
// Checks the clock, that every cave generates with its lift and enough gems reachable, each rule on a
// hand-built patch of cave, then lets a bot play 1P and two bots race through the controllers, and random
// wanderers mash about, failing loudly if anything throws or draws off the screen.
// LOOSESTONE_SNAP=<dir> saves PNGs of the screen at a few moments.
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Loosestone;
using Loosestone.Bits;

var failures = 0;
var minutes = args.Length > 0 ? int.Parse(args[0]) : 20;
var snapDir = Environment.GetEnvironmentVariable("LOOSESTONE_SNAP");
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new LoosestoneGame(LoosestoneMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// Generation.
{
    foreach (var spec in CaveSpec.Solo.Concat(CaveSpec.Race))
    {
        var c = Cave.Build(spec, spec.Seed);
        Console.WriteLine($"     {spec.Name}: {c.W}x{c.H}, tries {c.Tries}, reach {c.Reachability}, quota {spec.Quota}");
        Check(c.Valid, $"{spec.Name} generates with the lift and enough gems reachable");
        var bad = 0;
        for (var s = 1; s <= 60; s++) if (!Cave.Build(spec, s * 101).Valid) bad++;
        Check(bad == 0, $"{spec.Name}: 60 other seeds all generate ({bad} failed)");
    }
    var a = Cave.Build(CaveSpec.Race[1], 4242);
    var b = Cave.Build(CaveSpec.Race[1], 4242);
    Check(a.G.SequenceEqual(b.G), "the same seed makes the same cave (both racers dig the same one)");
}

// The rules, each on a patch of dirt cut into a real cave.
Cave Patch()
{
    var c = Cave.Build(CaveSpec.Solo[0], 11);
    for (var y = 4; y < 18; y++)
    for (var x = 2; x < 20; x++)
        c.Poke(x, y, Cell.Dirt);
    c.Poke(10, 12, Cell.Miner);
    c.Arrive();
    return c;
}
void Steps(Cave c, int n) { for (var i = 0; i < n; i++) c.Step(); }
{
    var c = Patch();
    c.Poke(10, 8, Cell.Stone, falling: true);
    for (var y = 9; y < 12; y++) c.Poke(10, y, Cell.Empty);
    Steps(c, 5);
    Check(c.Dead && c.Why == "CRUSHED", $"a falling stone crushes the miner ({c.Why})");

    c = Patch();
    c.Poke(10, 11, Cell.Stone);
    Steps(c, 5);
    Check(!c.Dead && c[10, 11] == Cell.Stone, "a stone resting on the miner's head stays put");
    c.WantDir = 1;
    c.Step();
    Steps(c, 2);
    Check(!c.Dead && c[10, 12] == Cell.Stone && c.MinerX == 11, "and drops into the cell he walks out of");

    c = Patch();
    c.Poke(5, 10, Cell.Stone);
    c.Poke(5, 11, Cell.Stone);
    c.Poke(4, 10, Cell.Empty);
    c.Poke(4, 11, Cell.Empty);
    Steps(c, 3);
    Check(c[5, 10] == Cell.Empty && c[4, 11] == Cell.Stone, "a stone rolls off another into a gap at the side");

    c = Patch();
    c.Poke(11, 12, Cell.Stone);
    c.Poke(12, 12, Cell.Empty);
    c.WantDir = 1;
    c.Step();
    var first = c[11, 12] == Cell.Stone;
    c.WantDir = 1;
    c.Step();
    Check(first && c[12, 12] == Cell.Stone && c.MinerX == 11, "leaning on a stone for two steps pushes it");

    c = Patch();
    c.Poke(5, 10, Cell.Prop);
    c.Poke(5, 9, Cell.Stone);
    c.Poke(5, 11, Cell.Empty);
    Steps(c, 6);
    Check(c[5, 9] == Cell.Stone && c[5, 10] == Cell.Prop, "a prop holds the stone on it");
    c.PropPress = true;   // Facing right (the default): the prop goes into the dirt there.
    c.Step();
    Check(c[11, 12] == Cell.Prop && c.Props == 2, $"the miner sets a prop in the cell he faces ({c.Props} left)");
    c.Reach = true;
    c.WantDir = 1;
    c.Step();
    c.Reach = false;
    Check(c[11, 12] == Cell.Empty && c.Props == 3, "and reaching takes it back");

    c = Patch();
    c.Poke(5, 10, Cell.Charge);
    c.Poke(6, 10, Cell.Brick);
    c.Poke(4, 10, Cell.Charge);
    c.Poke(3, 9, Cell.Brick);
    Steps(c, Cave.FuseSteps);
    Check(c[5, 10] == Cell.Boom && c[3, 9] == Cell.Boom, "a charge blasts 3x3 and sets off the charge next to it");
    Steps(c, Cave.BoomSteps + 1);
    Check(c[6, 10] == Cell.Empty && c[3, 9] == Cell.Empty, "and the blast clears to empty, brick included");

    c = Patch();
    for (var y = 6; y < 11; y++) c.Poke(5, y, Cell.Empty);
    c.Poke(5, 10, Cell.Bug);
    c.Poke(5, 6, Cell.Stone, falling: true);
    Steps(c, 4);
    Steps(c, Cave.BoomSteps + 1);
    var gems = 0;
    for (var y = 4; y < 18; y++) for (var x = 2; x < 20; x++) if (c[x, y] == Cell.Gem) gems++;
    Check(gems >= 6, $"a stone dropped on a bug turns it into gems ({gems})");

    c = Patch();
    c.Poke(10, 9, Cell.Gem, falling: true);
    c.Poke(10, 10, Cell.Empty);
    c.Poke(10, 11, Cell.Empty);
    Steps(c, 4);
    Check(!c.Dead && c.Gems == 1, "a gem falling on the miner is caught, not fatal");

    c = Patch();
    c.Poke(11, 12, Cell.Empty);
    c.Poke(12, 12, Cell.Bug);
    Steps(c, 3);
    Check(c.Dead && c.Why == "BITTEN", $"a glowbug next to the miner kills him ({c.Why})");

    c = Patch();
    c.Reach = true;
    c.WantDir = 1;
    c.Step();
    Check(c.MinerX == 10 && c[11, 12] == Cell.Empty, "reaching digs the next cell without stepping into it");

    c = Patch();
    for (var y = 5; y < 12; y++) c.Poke(10, y, Cell.Empty);
    c.Rockfall();
    Steps(c, 6);
    Check(c.Dead && c.Why == "CRUSHED", "a rival's rockfall can land on you");
}

// Giving up: Green held with the stick centred.
{
    var run = new Run(LoosestoneMode.Solo, null);
    run.Until(() => run.Game.PhaseOf(0) == "Play", 200, _ => Input.Idle);
    run.Until(() => run.Game.CaveOf(0).Dead, LoosestoneGame.GiveUpTicks + 20, _ => new Input(JoystickDirection.None, Buttons.Green));
    Check(run.Game.Count("GAVE UP") == 1, "holding Green still gives up the cave");
    run.Until(() => run.Game.PhaseOf(0) == "Play", 400, _ => Input.Idle);
    Check(run.Game.LivesOf(0) == LoosestoneGame.Lives - 1 && run.Game.CaveNumber(0) == 0, "costing a life and restarting the cave");
}

// A bot plays 1P through the controller.
{
    var run = new Run(LoosestoneMode.Solo, snapDir);
    var g = run.Game;
    var bot = new Bot(new Random(1));
    var frames = 0;
    var snapped = 0;
    while (!g.Ended && frames++ < minutes * 3600)
    {
        var was = g.CaveOf(0).Dead;
        run.Frame(bot.Next(g.CaveOf(0)), Input.Idle);
        if (!was && g.CaveOf(0).Dead && Environment.GetEnvironmentVariable("BOTDEBUG") != null) bot.Dump(g.CaveOf(0));
        if (snapDir == null) continue;
        if (snapped == 0 && g.CaveOf(0).Gems == 4) { run.Snap("solo-dig"); snapped++; }
        if (snapped == 1 && g.CaveNumber(0) == 1 && g.CaveOf(0).Gems == 3) { run.Snap("solo-bugs"); snapped++; }
        if (snapped == 2 && g.Count("BOOM") + g.Count("BUGGEM") > 0 && g.PhaseOf(0) == "Play") { run.Snap("solo-blast"); snapped++; }
        if (snapped == 3 && g.CaveNumber(0) == 3 && g.PhaseOf(0) == "Intro") { run.Snap("solo-intro"); snapped++; }
    }
    Console.WriteLine($"     bot: {frames / 3600.0:0.0} min, cave {g.CaveNumber(0) + 1}, lives {g.LivesOf(0)}, score {g.ScoreOf(0)}, "
                      + string.Join(" ", new[] { "EXIT", "GEM", "CRUSHED", "BITTEN", "BLOWN UP", "OUT OF TIME", "LAND", "DIG" }.Select(n => $"{n.ToLower()} {g.Count(n)}")));
    Check(g.Count("EXIT") >= 4, $"the bot clears all four caves ({g.Count("EXIT")} cleared)");
    Check(run.OffScreen == 0, $"nothing drawn off screen ({run.OffScreen})");
    Check(run.Lights1 < frames / 15 + 10, $"button lights written only when they change ({run.Lights1} writes in {frames} frames)");
}

// Two bots race.
{
    var run = new Run(LoosestoneMode.Race, snapDir, seed: 7);
    var g = run.Game;
    Bot b1 = new(new Random(2)), b2 = new(new Random(3));
    var frames = 0;
    var snapped = false;
    while (g.State == GameOverState.None && frames++ < minutes * 3600)
    {
        run.Frame(b1.Next(g.CaveOf(0)), b2.Next(g.CaveOf(1)));
        if (snapDir != null && !snapped && g.CaveOf(0).Gems + g.CaveOf(1).Gems >= 6) { run.Snap("race"); snapped = true; }
    }
    Console.WriteLine($"     race: {frames / 3600.0:0.0} min, rounds {g.Round}, wins {g.WinsOf(0)}-{g.WinsOf(1)}, {g.State}, "
                      + string.Join(" ", new[] { "EXIT", "CRUSHED", "BITTEN", "TIME UP", "BUGGEM", "ROCKFALL" }.Select(n => $"{n.ToLower()} {g.Count(n)}")));
    Check(g.State is GameOverState.Player1Wins or GameOverState.Player2Wins && Math.Max(g.WinsOf(0), g.WinsOf(1)) == 2, $"the race ends best of three ({g.State})");
    Check(run.OffScreen == 0, $"nothing drawn off screen ({run.OffScreen})");
    var pixels = new PixelDisplay();
    g.Draw(pixels);
    var line = pixels[63 - 5, 63 - (LoosestoneGame.Top - 1)];
    Check(line.R == 0x3a && line.G == 0x24, $"player 2's window is turned round (their HUD line is at their end: {line})");
}

// Wanderers: random play, start to finish.
for (var i = 0; i < 6; i++)
{
    var mode = i % 2 == 0 ? LoosestoneMode.Solo : LoosestoneMode.Race;
    var run = new Run(mode, null, seed: i);
    var g = run.Game;
    Wanderer w1 = new(new Random(i)), w2 = new(new Random(100 + i));
    var frames = 0;
    while (g.State == GameOverState.None && frames++ < 60 * 60 * 10) run.Frame(w1.Next(), w2.Next());
    Console.WriteLine($"     wanderer {i} ({mode}): {g.State} after {frames / 3600.0:0.0} min; "
                      + string.Join(" ", new[] { "DIG", "GEM", "PROP", "CHARGE", "TAKE", "PUSH", "BOOM", "CRUSHED", "BLOWN UP", "BITTEN", "GAVE UP", "OUT OF TIME", "TIME UP" }.Where(n => g.Count(n) > 0).Select(n => $"{n.ToLower()} {g.Count(n)}")));
    Check(run.OffScreen == 0, $"wanderer {i}: nothing drawn off screen ({run.OffScreen})");
    if (mode == LoosestoneMode.Solo) Check(g.State == GameOverState.EndOfGame && g.FinalScore == g.ScoreOf(0), $"wanderer {i}: the game ends and the score goes to the table ({g.State})");
}

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

record struct Input(JoystickDirection Stick, Buttons Buttons = Buttons.None)
{
    public static readonly Input Idle = new(JoystickDirection.None);
}

/// <summary>Plays a game frame by frame through both controllers, one tick a frame.</summary>
class Run
{
    private readonly Pad pad1 = new(), pad2 = new();
    private readonly CheckingDisplay display = new();
    private readonly string? snapDir;
    private double clock;

    public Run(LoosestoneMode mode, string? snapDir, int seed = 1)
    {
        Game = new LoosestoneGame(mode, () => clock, seed);
        this.snapDir = snapDir;
    }

    public LoosestoneGame Game { get; }
    public int OffScreen => display.OffScreen;
    public int Lights1 => pad1.Writes;

    public void Frame(Input p1, Input p2)
    {
        pad1.Now = p1;
        pad2.Now = p2;
        Game.HandleInput(pad1);
        Game.Handle2PInput(pad2);
        clock += 1000.0 / LoosestoneGame.TicksPerSecond;
        Game.Update();
        Game.Draw(display);
    }

    public void Until(Func<bool> done, int max, Func<int, Input> input)
    {
        for (var i = 0; i < max && !done(); i++) Frame(input(i), Input.Idle);
    }

    public void Snap(string name)
    {
        var pixels = new PixelDisplay();
        Game.Draw(pixels);
        pixels.SavePng(Path.Combine(snapDir!, name + ".png"));
    }
}

/// <summary>Greedy: walks the shortest dig to the nearest gem (the lift once it's open), keeping out from under
/// falling stones and away from bugs. Wanders a little when nothing is reachable.</summary>
class Bot
{
    private readonly Random random;
    public Bot(Random random) => this.random = random;
    private static readonly JoystickDirection[] Sticks = { JoystickDirection.Up, JoystickDirection.Right, JoystickDirection.Down, JoystickDirection.Left };

    private readonly Queue<string> trail = new();
    private string[] last = Array.Empty<string>();
    private int lastStep = -1, lastLogged = -1;

    /// <summary>For BOTDEBUG: the cells round the miner one step before he died, and his last moves.</summary>
    public void Dump(Cave c)
    {
        Console.WriteLine($"       died {c.Why} at {c.MinerX},{c.MinerY}; last moves: {string.Join(" ", trail)}");
        foreach (var line in last) Console.WriteLine("       " + line);
    }

    public Input Next(Cave c)
    {
        if (c.Steps != lastStep && !c.Dead)
        {
            lastStep = c.Steps;
            var rows = new List<string>();
            for (var y = c.MinerY - 4; y <= c.MinerY + 2; y++)
                rows.Add(string.Concat(Enumerable.Range(c.MinerX - 4, 9).Select(x => x == c.MinerX && y == c.MinerY ? 'M' : c[x, y] switch
                {
                    Cell.Empty => '.', Cell.Dirt => ':', Cell.Stone => c.Fall[y * c.W + x] ? 'O' : 'o', Cell.Gem => '*', Cell.Steel => '#',
                    Cell.Brick => '=', Cell.Bug => 'b', Cell.Boom => 'x', _ => '?',
                })));
            last = rows.ToArray();
        }
        var r = NextInner(c);
        if (c.Steps != lastLogged)
        {
            lastLogged = c.Steps;
            trail.Enqueue(r.Stick.ToString());
            if (trail.Count > 6) trail.Dequeue();
        }
        return r;
    }

    private Input NextInner(Cave c)
    {
        if (c.Dead || c.Hidden) return Input.Idle;
        int W = c.W, n = c.W * c.H;
        bool Danger(int j)
        {
            int x = j % W, y = j / W;
            var above = c[x, y - 1];
            if (above is Cell.Stone && (c.Fall[j - W] || c.G[j] == Cell.Empty)) return true;
            if (y >= 2 && c[x, y - 2] == Cell.Stone && c.Fall[j - 2 * W] && above == Cell.Empty) return true;
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
                if (Math.Abs(dx) + Math.Abs(dy) <= 2 && c[x + dx, y + dy] == Cell.Bug) return true;
            return false;
        }
        // A stone coming down overhead: step out from under it first.
        int mx = c.MinerX, my = c.MinerY;
        bool Falling(int x, int y) => c[x, y] == Cell.Stone && c.Fall[y * W + x];
        if (Falling(mx, my - 1) || (c[mx, my - 1] == Cell.Empty && Falling(mx, my - 2)) || (c[mx, my - 1] == Cell.Stone && c[mx, my] == Cell.Empty))
        {
            foreach (var k in random.Next(2) == 0 ? new[] { 1, 3, 2 } : new[] { 3, 1, 2 })
            {
                var (dx, dy) = Cave.Dirs[k];
                var j = c.Mi + dx + dy * W;
                if (c.G[j] is Cell.Empty or Cell.Dirt or Cell.Gem && !Danger(j)) return new Input(Sticks[k]);
            }
        }
        var from = new int[n];
        Array.Fill(from, -1);
        var order = Enumerable.Range(0, 4).OrderBy(_ => random.Next()).Select(k => Cave.Dirs[k]).ToArray();
        var q = new Queue<int>();
        q.Enqueue(c.Mi);
        from[c.Mi] = c.Mi;
        var goal = -1;
        while (q.Count > 0 && goal < 0)
        {
            var i = q.Dequeue();
            foreach (var (dx, dy) in order)
            {
                var j = i + dx + dy * W;
                if (from[j] >= 0) continue;
                var cell = c.G[j];
                if (cell == Cell.Exit && c.Open) { from[j] = i; goal = j; break; }
                if (cell is not (Cell.Empty or Cell.Dirt or Cell.Gem) || Danger(j)) continue;
                from[j] = i;
                if (cell == Cell.Gem && !c.Open) { goal = j; break; }
                q.Enqueue(j);
            }
        }
        if (goal < 0) return random.Next(3) == 0 ? new Input(Sticks[random.Next(4)]) : Input.Idle;
        var step = goal;
        while (from[step] != c.Mi) step = from[step];
        var d = step - c.Mi;
        return new Input(d == -W ? Sticks[0] : d == 1 ? Sticks[1] : d == W ? Sticks[2] : Sticks[3]);
    }
}

/// <summary>Random play: wanders the stick, reaches now and then, uses the odd prop and charge.</summary>
class Wanderer
{
    private readonly Random random;
    private JoystickDirection stick;
    private int hold, greenHold;

    public Wanderer(Random random) => this.random = random;

    public Input Next()
    {
        if (--hold <= 0)
        {
            stick = new[] { JoystickDirection.Left, JoystickDirection.Right, JoystickDirection.Down, JoystickDirection.Down, JoystickDirection.Up, JoystickDirection.None }[random.Next(6)];
            hold = 10 + random.Next(60);
            greenHold = random.Next(8) == 0 ? 20 + random.Next(250) : 0;
        }
        var b = Buttons.None;
        if (greenHold-- > 0) b |= Buttons.Green;
        if (random.Next(300) == 0) b |= Buttons.Red;
        if (random.Next(300) == 0) b |= Buttons.Blue;
        return new Input(stick, b);
    }
}

class Pad : IPlayerConsole
{
    public Input Now = Input.Idle;
    public int Writes;
    public JoystickDirection ReadJoystick() => Now.Stick;
    public Buttons ReadButtons() => Now.Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Writes++;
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
    public Color this[int x, int y] => pixels[x, y];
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
