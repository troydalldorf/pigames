using System.Drawing;
using System.IO.Compression;
using Brinkrun;
using Brinkrun.Bits;
using Core;
using Core.Display;

// Brinkrun simulation: the route, the rules, long autopilot runs, whole games through the
// controllers, the race, and the picture. BRINKRUN_SNAP=<dir> saves frames as PNGs.
var storage = Directory.CreateTempSubdirectory("brinkrun-sim-");
Environment.SetEnvironmentVariable("PIGAMES_DATA", storage.FullName);
var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
    if (!ok) failures++;
}

try
{
    // ---- The route
    {
        var crossings = 0;
        var badRot = 0;
        var segments = 0;
        foreach (var seed in new uint[] { 1, 2, 3, 99, 12345, 777777 })
        {
            var g = Segment.Start(seed);
            var path = new List<Segment>();
            for (var i = 0; i < 80; i++)
            {
                path.Add(g);
                if (g.Rot is < -1 or > 1) badRot++;
                g.Ensure(1);
                g = g.KidFor(g.Opts[i % g.Opts.Length]);
            }
            segments += path.Count;
            // Deck footprints (each straight plus its corner tile) never overlap, except neighbours at their shared corner.
            var boxes = path.Select(Footprint).ToList();
            for (var a = 0; a < boxes.Count; a++)
            for (var b = a + 2; b < boxes.Count; b++)
                if (Overlap(boxes[a], boxes[b])) crossings++;
        }
        Check(crossings == 0 && badRot == 0, $"the route never crosses itself ({segments} segments over 6 seeds, either branch at forks)");

        var x = Segment.Start(4242);
        var y = Segment.Start(4242);
        x.Ensure(2000);
        y.Ensure(300);
        y.Ensure(2000);
        Check(Describe(x, 2000) == Describe(y, 2000), "the same seed builds the same course however it's explored");

        var first = Segment.Start(5);
        Check(first.Items.All(i => i.S >= 30 || i.Kind == ItemKind.Spark) && first.Gaps.All(g => g.A >= 30),
            "the first 30 m are clear, to find your feet");
    }

    // ---- The rules
    {
        var r = TurnAt(2.0f);
        Check(r.Events.Contains(RunEvent.Perfect) || r.Combo == 2, "a turn in the last 3.2 m is PERFECT and raises the multiplier");
        r = TurnAt(8.0f);
        Check(r.Combo == 1 && r.Seg.First == false, "an early press waits for the corner and turns without the bonus");
        r = TurnAt(-1);
        Check(r.Lives == 2 && r.Cause == "FELL", "missing the corner runs you off the end and costs a lamp");
        Check(r.Seg.First == false && r.Cover > 0, "after a missed corner you start again round it, with cover");

        var idle = new Run(77);
        var crashes = 0;
        for (var t = 1; t < 60 * 300 && !idle.Out; t++)
        {
            idle.Tick(t, default);
            crashes += idle.Events.Count(e => e == RunEvent.Crash);
        }
        Check(idle.Out && crashes == 4, $"a runner who does nothing loses all four lamps (3 + the last) and is out ({crashes} crashes)");

        // Two lightning strikes in the centre lane, two seconds apart, on a cleared first stretch.
        var heat = new Run(3);
        heat.Seg.Items.Clear();
        heat.Seg.Gaps.Clear();
        heat.Seg.Beams.Clear();
        heat.Seg.Items.Add(new Item { Kind = ItemKind.Bolt, Lane = 0, S = 34 });
        heat.Seg.Items.Add(new Item { Kind = ItemKind.Bolt, Lane = 0, S = 52 });
        var stumbles = 0;
        var firstWasStumble = false;
        for (var t = 1; t < 60 * 6 && !heat.Dying; t++)
        {
            heat.Tick(t, default);
            stumbles += heat.Events.Count(e => e == RunEvent.Stumble);
            firstWasStumble |= stumbles == 1 && heat.Heat > 0 && heat.Lives == 3;
        }
        Check(firstWasStumble, "the first lightning strike is a stumble, not a crash");
        Check(stumbles == 1 && heat.Cause == "CAUGHT" && heat.Lives == 2, "a second stumble while the dark is close: CAUGHT, and a lamp lost");
    }

    // ---- Long autopilot runs: every course can be run, at every speed
    {
        var worst = double.MaxValue;
        var crashTotal = 0;
        var perfects = 0;
        var maxDistrict = 0;
        var kinds = new HashSet<ItemKind>();
        foreach (var seed in new uint[] { 11, 22, 33, 44, 55, 66 })
        {
            var r = new Run(seed, endless: true);
            for (var t = 1; t <= 60 * 360; t++)
            {
                r.Tick(t, Autopilot.Decide(r, t));
                crashTotal += r.Events.Count(e => e == RunEvent.Crash);
                perfects += r.Events.Count(e => e == RunEvent.Perfect);
                foreach (var it in r.Seg.Items) kinds.Add(it.Kind);
            }
            worst = Math.Min(worst, r.Dist);
            maxDistrict = Math.Max(maxDistrict, r.District);
        }
        Check(worst > 4500, $"the autopilot covers at least 4.5 km in 6 minutes on every seed (worst {worst:0} m)");
        Check(crashTotal <= 12, $"and crashes rarely: {crashTotal} in 36 minutes, with {perfects} perfect turns");
        var missing = string.Join(", ", Enum.GetValues<ItemKind>().Except(kinds));
        Check(maxDistrict >= 7 && kinds.Count == Enum.GetValues<ItemKind>().Length,
            $"it reaches the second loop (district {maxDistrict + 1}) and meets every kind of thing on the deck{(missing.Length > 0 ? " (missing " + missing + ")" : "")}");
    }

    // ---- Whole games through the controllers
    {
        var now = 0.0;
        var game = new BrinkrunGame(BrinkrunMode.Solo, () => now, seed: 8);
        var pad = new Pad();
        game.Update();
        var t0 = game.Ticks;
        game.Update();
        Check(game.Ticks == t0, "nothing moves unless the clock does");
        var frames = 0;
        var display = new PixelDisplay(snapDir: Environment.GetEnvironmentVariable("BRINKRUN_SNAP"));
        double light = 0, peak = 0;
        while (game.State == GameOverState.None && frames < 60 * 60 * 10)
        {
            game.HandleInput(pad);
            now += 1000.0 / 30;
            game.Update();
            if (frames % 3 == 0)
            {
                game.Draw(display);
                if (game.Playing)
                {
                    var b = game.SceneOf(0).Brightness();
                    light += b;
                    peak = Math.Max(peak, b);
                    display.Count++;
                }
                if (frames % 90 == 0) display.Snap($"solo-{frames:00000}");
            }
            frames++;
        }
        Check(game.State == GameOverState.EndOfGame && game.FinalScore > 0,
            $"an idle 1P game runs out of lamps and ends with a score ({game.FinalScore}, {frames / 30} s)");
        Check(display.OffScreen == 0, "nothing is drawn off the panel");
        Check(light / Math.Max(1, display.Count) < 0.22 && peak < 0.5, $"the panel stays dim for the power supply (average {light / Math.Max(1, display.Count):0.00}, peak {peak:0.00})");
        Check(pad.Lights.Any(l => l.Green) && pad.Lights.All(l => !l.Blue && !l.Yellow), "Green lights for the prompts; Blue and Yellow stay dark");

        now = 0;
        game = new BrinkrunGame(BrinkrunMode.Solo, () => now, seed: 8);
        game.SetAutopilot(0, true);
        var flareLit = false;
        for (var f = 0; f < 30 * 240; f++)
        {
            game.HandleInput(pad);
            now += 1000.0 / 30;
            game.Update();
            flareLit |= pad.Lights.Count > 0 && pad.Lights[^1].Red && game.RunOf(0).FlareReady;
            if (f % 4 == 0) game.Draw(display);
            if (f % 300 == 0) display.Snap($"auto-{f:00000}");
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 300; i++) game.Draw(display);
        Console.WriteLine($"     (a frame takes {watch.Elapsed.TotalMilliseconds / 300:0.00} ms to draw here)");
        Check(game.State == GameOverState.None && game.RunOf(0).District >= 2, $"the autopilot plays a real game through the clock ({game.RunOf(0).Dist:0} m, district {game.RunOf(0).District + 1})");
        Check(flareLit, "Red lights when the flare is ready");

        now = 0;
        var race = new BrinkrunGame(BrinkrunMode.Race, () => now, seed: 21);
        race.SetAutopilot(0, true);
        var pad2 = new Pad();
        var brownout = false;
        for (var f = 0; f < 30 * 60 * 8 && race.State == GameOverState.None; f++)
        {
            race.HandleInput(pad);
            race.Handle2PInput(pad2);
            now += 1000.0 / 30;
            race.Update();
            brownout |= race.SceneOf(1).Brownout > 0;
            if (f % 4 == 0) race.Draw(display);
            if (f % 600 == 0) display.Snap($"race-{f:00000}");
        }
        Check(race.State == GameOverState.Player1Wins && race.RunOf(0).District >= BrinkrunGame.RaceGates,
            $"in a race the runner who reaches gate 3 first wins ({race.RunOf(0).Dist:0} m against {race.RunOf(1).Dist:0} m)");
        Check(race.RunOf(1).Lives == 3 && !race.RunOf(1).Out, "a race has no running out of lamps: falls only cost time");
        Check(brownout, "a flare in a race browns out the rival's half");
        Check(display.OffScreen == 0, "both halves stay on the panel");
    }
}
finally
{
    storage.Delete(true);
}

Console.WriteLine(failures == 0 ? "Brinkrun simulation passed." : $"{failures} check(s) failed.");
return failures == 0 ? 0 : 1;

// Runs straight down the first segment and presses the corner's turn this many metres before it (-1: never).
static Run TurnAt(float before)
{
    var r = new Run(31);
    var corner = r.Seg;
    var pressed = before < 0;
    for (var t = 1; t < 60 * 20; t++)
    {
        var input = new RunInput();
        if (r.Seg == corner)
        {
            foreach (var (a, _) in corner.Gaps)
                if (a - r.S is > 0 and < 1.4f && r.OnGround) input.Jump = true;
            foreach (var it in corner.Items)
                if (it.Kind == ItemKind.Pipe && it.S - r.S is > 0 and < 2.5f && r.SlideLeft == 0) input.Slide = true;
            // Stay in a lane with nothing in it.
            var blocked = corner.Items.Any(i => i.Kind == ItemKind.Block && i.Lane == r.Lane && i.S - r.S is > -1 and < 12);
            if (blocked)
            {
                var free = new[] { -1, 0, 1 }.FirstOrDefault(l => !corner.Items.Any(i => i.Kind == ItemKind.Block && i.Lane == l && i.S - r.S is > -1 and < 12), 9);
                if (free != 9 && free != r.Lane) { if (free < r.Lane) input.Left = true; else input.Right = true; }
            }
        }
        if (!pressed && r.Seg == corner && r.S >= corner.Len - before)
        {
            pressed = true;
            if (corner.Opts[0] < 0) input.Left = true;
            else input.Right = true;
            input.Jump = input.Slide = false;
        }
        r.Tick(t, input);
        if (r.Events.Contains(RunEvent.Perfect) || r.Events.Contains(RunEvent.Turn)) return r;
        if (r.Seg != corner && !r.Dying && before < 0) return r;
    }
    return r;
}

static (float X0, float Z0, float X1, float Z1) Footprint(Segment g)
{
    var (ax, az) = g.World(Segment.Half, 0);
    var (bx, bz) = g.World(g.Len + Segment.Half, 0);
    var pad = Segment.Half - 0.1f;
    return (MathF.Min(ax, bx) - pad, MathF.Min(az, bz) - pad, MathF.Max(ax, bx) + pad, MathF.Max(az, bz) + pad);
}

static bool Overlap((float X0, float Z0, float X1, float Z1) a, (float X0, float Z0, float X1, float Z1) b) =>
    a.X0 < b.X1 && b.X0 < a.X1 && a.Z0 < b.Z1 && b.Z0 < a.Z1;

static string Describe(Segment g, float metres)
{
    var parts = new List<string>();
    void Walk(Segment s, float left)
    {
        parts.Add($"{s.X},{s.Z},{s.Dir},{s.Len},{string.Join(';', s.Items.Select(i => $"{i.Kind}{i.Lane}@{i.S}"))},{string.Join(';', s.Gaps)},{string.Join(';', s.Beams)}");
        if (left <= 0 || s.Kids == null) return;
        foreach (var (_, k) in s.Kids) Walk(k, left - k.Len);
    }
    Walk(g, metres);
    return string.Join('|', parts);
}

internal sealed class Pad : IPlayerConsole
{
    public readonly List<(bool Red, bool Green, bool Blue, bool Yellow)> Lights = new();
    public JoystickDirection ReadJoystick() => JoystickDirection.None;
    public Buttons ReadButtons() => Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Lights.Add((red, green, blue, yellow));
}

internal sealed class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    private readonly string? snapDir;
    public int OffScreen, Count;

    public PixelDisplay(string? snapDir)
    {
        this.snapDir = snapDir;
        if (snapDir != null) Directory.CreateDirectory(snapDir);
    }

    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color)
    {
        if (x is < 0 or > 63 || y is < 0 or > 63)
        {
            OffScreen++;
            return;
        }
        pixels[x, y] = color;
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }

    /// <summary>Saves the panel as a PNG, each LED a 6x6 square with a dark gap.</summary>
    public void Snap(string name)
    {
        if (snapDir == null) return;
        const int cell = 6, size = 64 * cell;
        var raw = new byte[size * (size * 3 + 1)];
        var i = 0;
        for (var y = 0; y < size; y++)
        {
            raw[i++] = 0;
            for (var x = 0; x < size; x++)
            {
                var gap = x % cell == cell - 1 || y % cell == cell - 1;
                var c = gap ? Color.FromArgb(9, 9, 11) : pixels[x / cell, y / cell];
                raw[i++] = c.R;
                raw[i++] = c.G;
                raw[i++] = c.B;
            }
        }
        using var f = File.Create(Path.Combine(snapDir, name + ".png"));
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length);
            Array.Reverse(len);
            f.Write(len);
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            f.Write(td);
            var crc = BitConverter.GetBytes(Crc(td));
            Array.Reverse(crc);
            f.Write(crc);
        }
        var ihdr = new byte[13];
        var w = BitConverter.GetBytes(size);
        Array.Reverse(w);
        w.CopyTo(ihdr, 0);
        w.CopyTo(ihdr, 4);
        ihdr[8] = 8;
        ihdr[9] = 2;
        Chunk("IHDR", ihdr);
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(raw);
        Chunk("IDAT", ms.ToArray());
        Chunk("IEND", Array.Empty<byte>());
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
