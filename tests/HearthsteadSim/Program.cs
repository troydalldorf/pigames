using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Hearthstead;
using Hearthstead.Bits;

// Plays Hearthstead without a cabinet: the well both ways, each game's balance with the computer on both
// sides, whole games through fake controllers, brightness, frame time, and pictures in out/.

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var outDir = Path.Combine(AppContext.BaseDirectory, "../../../out");
Directory.CreateDirectory(outDir);
string Spread(IEnumerable<double> v) => string.Join(" ", v.Select(x => $"{x:0}"));

Round Play(GameKind kind, int humans, int seed, Func<Round, Pad[]>? hands = null)
{
    var r = new Round(kind, humans, new Random(seed));
    for (var i = 0; i < 60 * 400 && r.Phase != RoundPhase.Done; i++)
    {
        r.Step(hands?.Invoke(r) ?? Array.Empty<Pad>());
        r.Skip();
    }
    return r;
}

// ---------- Falling through ----------
{
    int down = 0, up = 0;
    for (var seed = 0; seed < 20; seed++)
    {
        var r = new Round(GameKind.GoldRush, 1, new Random(seed));
        var p = r.Players[0];
        while (r.Phase != RoundPhase.Play) { r.Step(); r.Skip(); }
        // Walk to the well by hand, fall, then walk back and fall up again.
        bool Cross(int side)
        {
            for (var i = 0; i < 60 * 20; i++)
            {
                p.Pad = default;
                r.Drive(p, 24.5, 24.5, side);
                var pad = p.Pad;
                r.Step(pad);
                if (p.Side == side && p.Grounded && Math.Abs(Math.Cos(p.Roll) - side) < .01) return true;
            }
            return false;
        }
        if (Cross(-1)) down++;
        if (Cross(1)) up++;
    }
    Check(down == 20 && up == 20, $"the well works both ways ({down}/20 down, {up}/20 up)");
}

// ---------- Blue: a tap uses, a hold looks ----------
{
    Round At(GameKind kind, out Player p)
    {
        var r = new Round(kind, 2, new Random(4));
        while (r.Phase != RoundPhase.Play) { r.Step(); r.Skip(); }
        p = r.Players[0];
        return r;
    }
    void Hold(Round r, Pad pad, int ticks) { for (var i = 0; i < ticks; i++) r.Step(pad); }

    var r = At(GameKind.Paintball, out var p);
    r.Spawn(p, 24, 33, 1);
    p.Pitch = -.5;
    Hold(r, new Pad { Up = true }, 6);
    p.Pitch = -.5;
    Hold(r, new Pad { Up = true, Blue = true }, 6);
    Hold(r, new Pad { Up = true }, 2);
    Check(p.Items[0].Count == 9, "tapping blue on the move puts down a wall");
    var pitch = p.Pitch;
    Hold(r, new Pad { Up = true, Blue = true }, 40);
    Hold(r, default, 2);
    Check(p.Items[0].Count == 9 && p.Pitch > pitch + .3, "holding blue looks up and builds nothing");

    r = At(GameKind.HideAndSeek, out p);
    for (var i = 0; i < 200 && !p.Masked; i++)
    {
        Hold(r, new Pad { Up = true }, 4);
        Hold(r, new Pad { Up = true, Blue = true }, 5);
        Hold(r, new Pad { Up = true }, 1);
    }
    Hold(r, new Pad { Up = true }, 30);
    var kept = p.Masked;
    Hold(r, default, 5);
    Hold(r, new Pad { Up = true }, 2);
    Check(kept && !p.Masked, "a disguise survives the stick still being held, and a fresh push drops it");

    r = At(GameKind.NightRaid, out p);
    Hold(r, new Pad { Blue = true }, 20);
    Hold(r, new Pad { Blue = true, Right = true }, 5);
    Hold(r, default, 2);
    Check(p.Item!.Tool == Tool.Lamp && p.Items.Sum(i => i.Count) == 19, "holding blue and pushing sideways swaps to lanterns");
}

// ---------- Balance ----------
{
    var rounds = Enumerable.Range(0, 24).Select(s => Play(GameKind.GoldRush, 0, s)).ToArray();
    var done = rounds.Count(r => r.Winner >= 0 && r.Players[r.Winner].Banked.Sum() >= r.Order.Sum());
    var secs = rounds.Select(r => r.Result[0].StartsWith("IN") ? double.Parse(r.Result[0].Split(' ')[1]) : r.Length).Order().ToArray();
    Console.WriteLine($"     gold rush seconds: {Spread(secs)}; orders {Spread(rounds.Select(r => (double)r.Order.Sum()))}");
    Check(done >= 20, $"gold rush orders can be filled in time ({done}/24)");
    Check(secs[12] is > 40 and < 120, $"a computer takes a fair while to fill one (median {secs[12]:0} s)");
    var alone = Enumerable.Range(0, 200).Select(s => Play(GameKind.GoldRush, 1, s)).ToArray();
    Check(alone.Count(r => r.Players[1].Banked.Sum() == 0) == 0, $"the rival never gets stuck with nothing to show ({alone.Count(r => r.Result[0].StartsWith("IN"))}/200 orders filled)");
    Check(rounds.Count(r => r.Winner == 0) is > 5 and < 19, $"gold rush seats are even ({rounds.Count(r => r.Winner == 0)}/24 to player 1)");
}
{
    var rounds = Enumerable.Range(0, 24).Select(s => Play(GameKind.Paintball, 0, s)).ToArray();
    Console.WriteLine($"     paintball: {string.Join(" ", rounds.Select(r => r.Result[0].Replace(" ", "")))}");
    Check(rounds.All(r => r.Players.Sum(p => p.Points) >= 3), "every paintball round has hits");
    Check(rounds.Count(r => r.Winner == 0) is > 5 and < 19, $"paintball seats are even ({rounds.Count(r => r.Winner == 0)}/24 to player 1)");
    var idle = Enumerable.Range(0, 12).Select(s => (double)Play(GameKind.Paintball, 1, s).Players[1].Points).Order().ToArray();
    Console.WriteLine($"     computer against someone standing still: {Spread(idle)}");
    Check(idle[6] is >= 4 and <= 22, $"the computer can hit, but not every second (median {idle[6]})");
}
{
    // The same hiding three ways against the computer: out in the open, as a block, dug in.
    double[] Hide(int how) => Enumerable.Range(0, 24).Select(s =>
    {
        var r = new Round(GameKind.HideAndSeek, 1, new Random(s));
        var set = false;
        for (var i = 0; i < 60 * 70 && r.Phase != RoundPhase.Half; i++)
        {
            r.Skip();
            r.Step();
            if (r.Phase != RoundPhase.Play || set || r.Time < .5) continue;
            set = true;
            var p = r.Players[0];
            r.HideComputer(p);
            if (how == 1) continue;
            r.Unmask(p);
            if (how == 0) continue;
            // Two blocks down with a lid on.
            int x = (int)p.X, z = (int)p.Z, t = (int)Math.Floor(p.Y - p.Side * .6);
            for (var k = 1; k <= 3; k++) r.World.Set(World.At(x, t - k * p.Side, z), 0);
            p.Y -= 3 * p.Side;
            r.World.Set(World.At(x, t - p.Side, z), Blocks.Stone);
        }
        return r.Hid[0];
    }).Order().ToArray();
    double[] open = Hide(0), masked = Hide(1), dug = Hide(2);
    Console.WriteLine($"     hidden, open:     {Spread(open)}\n     hidden, as block: {Spread(masked)}\n     hidden, dug in:   {Spread(dug)}");
    Check(open.Average() < 24, $"standing in the open is found soon ({open.Average():0} s)");
    Check(masked.Average() is > 24 and < 42, $"a disguise is worth having ({masked.Average():0} s)");
    Check(dug.Average() is > 18 and < 42, $"digging in isn't unbeatable ({dug.Average():0} s)");
    var both = Enumerable.Range(0, 16).Select(s => Play(GameKind.HideAndSeek, 0, s)).ToArray();
    Check(both.All(r => r.Phase == RoundPhase.Done) && both.Any(r => r.Hid[0] < 45) && both.Any(r => r.Hid[1] < 45), $"both halves play ({string.Join(" ", both.Select(r => $"{r.Hid[0]:0}/{r.Hid[1]:0}"))})");
}
{
    // Defends about like a person: only notices what's within 12 blocks, rethinks every 1.5 s, and pauses for
    // half a second each time it does. Builds nothing.
    Func<Round, Pad[]> Guard()
    {
        var after = new Gloamer?[2];
        var next = new double[2];
        return r => r.Players.Select((p, n) =>
        {
            p.Pad = default;
            if (r.Time > next[n] || after[n] is { Hp: <= 0 })
            {
                next[n] = r.Time + 1.5;
                after[n] = r.Gloamers.Where(g => Round.Far(g.X - p.X, g.Z - p.Z) < 12 && g != after[1 - n]).MinBy(g => Round.Far(g.X - 24.5, g.Z - 24.5));
            }
            if (next[n] - r.Time > 1 || r.Phase != RoundPhase.Play) return default;
            if (after[n] is not { } near)
            {
                if (Round.Far(p.X - 24.5, p.Z - 24.5) > 4) r.Drive(p, 24.5, 24.5, 1);
                return p.Pad;
            }
            if (r.Drive(p, near.X, near.Z, 1) < 2.6) (p.Pad.Up, p.Pad.Green) = (false, true);
            return p.Pad;
        }).ToArray();
    }
    var idle = Enumerable.Range(0, 10).Select(s => Play(GameKind.NightRaid, 1, s)).ToArray();
    Check(idle.All(r => !r.Held), "an undefended hearth goes out");
    foreach (var humans in new[] { 1, 2 })
    {
        var raids = Enumerable.Range(0, 24).Select(s => Play(GameKind.NightRaid, humans, s, Guard())).ToArray();
        Console.WriteLine($"     raid with {humans}: flames {Spread(raids.Select(r => r.Held ? r.Flames : 0.0))}, popped {Spread(raids.Select(r => (double)r.Popped))}");
var left = raids.Average(r => r.Held ? r.Flames : 0);
        Check(left is > 1 and < 2.7, $"a plain defender with no walls is put to the test, {humans}P ({raids.Count(r => r.Held)}/24 held, {left:0.0} flames left)");
    }
}

// ---------- Whole games through the controls ----------
foreach (var (mode, choice) in new[]
         {
             (HearthsteadMode.Solo, 0), (HearthsteadMode.Solo, 1), (HearthsteadMode.Solo, 2), (HearthsteadMode.Solo, 3),
             (HearthsteadMode.Versus, 0), (HearthsteadMode.Versus, 1), (HearthsteadMode.Versus, 2), (HearthsteadMode.Versus, 3),
             (HearthsteadMode.Raid, 0), (HearthsteadMode.RaidTogether, 0),
         })
{
    double ms = 0, brightest = 0, worst = 0;
    var rng = new Random(5 + choice);
    var game = new HearthsteadGame(mode, () => ms, new Random(17 + choice));
    var pads = new[] { new Masher(game, choice, new Random(1)), new Masher(game, choice, new Random(2)) };
    var display = new PixelDisplay();
    var watch = new Stopwatch();
    var frames = 0;
    var shots = new HashSet<string>();
    while (game.State == GameOverState.None && ms < 1000 * 900)
    {
        game.HandleInput(pads[0]);
        game.Handle2PInput(pads[1]);
        game.Update();
        ms += 33;
        frames++;
        var r = game.Round;
        var key = game.Phase != HearthsteadPhase.Playing ? game.Phase.ToString()
            : $"{r!.Kind}-{r.Phase}" + (r.Phase == RoundPhase.Play ? (r.Kind == GameKind.NightRaid && r.Night ? "-night" : r.Seeking ? "-seek" : "") + $"-{(int)r.Time / 12}" + (r.Players[0].Side < 0 ? "-under" : "") : "");
        var fresh = !shots.Contains(key) && (r == null || r.Time > .9);
        if (!fresh && frames % 10 != 0) continue;
        watch.Start();
        var before = watch.Elapsed.TotalMilliseconds;
        game.Draw(display);
        watch.Stop();
        worst = Math.Max(worst, watch.Elapsed.TotalMilliseconds - before);
        brightest = Math.Max(brightest, Enumerable.Range(0, game.Humans).Average(s => game.SeatCanvas(s).Brightness()));
        if (fresh && shots.Add(key)) display.SavePng(Path.Combine(outDir, $"{mode}{choice}-{key}.png"));
    }
    var name = mode is HearthsteadMode.Solo or HearthsteadMode.Versus ? $"{mode} {HearthsteadGame.Choices[choice].Name}" : $"{mode}";
    Check(game.State != GameOverState.None, $"{name} plays to an ending ({game.State}, {ms / 1000:0} s, {game.RoundsPlayed} round(s))");
    Check(brightest <= .22, $"{name} stays dim enough for the supply ({brightest:P0})");
    Console.WriteLine($"     draw {watch.Elapsed.TotalMilliseconds / Math.Max(1, frames / 10):0.00} ms a frame here, worst {worst:0.0}");
}

// ---------- Pictures of set scenes ----------
{
    var renderer = new Renderer();
    void Snap(string name, Round r, Player p)
    {
        r.World.RelightNow();
        var c = new Canvas(64);
        renderer.Seat(r, p, c);
        var d = new PixelDisplay();
        c.CopyTo(d, 0, false);
        d.SavePng(Path.Combine(outDir, $"set-{name}.png"));
    }
    Round Started(GameKind kind, int seed)
    {
        var r = new Round(kind, 2, new Random(seed));
        while (r.Phase != RoundPhase.Play) { r.Step(); r.Skip(); }
        return r;
    }
    // Stands a player a few blocks from a spot, on the nearest ground with a clear view of it.
    bool Face(Round r, Player p, double x, double y, double z, int side, double from)
    {
        for (var a = 0; a < 48; a++)
        {
            var t = a / 48.0 * Math.Tau;
            if (!r.PutAt(p, (int)(x + Math.Cos(t) * from), (int)(z + Math.Sin(t) * from), side)) continue;
            double dx = x - p.X, dy = y - p.EyeY, dz = z - p.Z, d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (r.World.Cast(p.X, p.EyeY, p.Z, dx / d, dy / d, dz / d, d - .9) != null) continue;
            p.Yaw = Math.Atan2(dx, dz);
            p.Pitch = Math.Atan2(dy * side, Round.Far(dx, dz));
            return true;
        }
        return false;
    }
    foreach (var kind in new[] { GameKind.Paintball, GameKind.GoldRush })
    foreach (var (side, name) in new[] { (1, "top"), (-1, "under") })
    {
        var r = Started(kind, 4);
        Player p = r.Players[0], q = r.Players[1];
        r.Spawn(q, 24, 32, side);
        if (Face(r, p, q.X, q.Y, q.Z, side, 3.6)) { q.Yaw = p.Yaw + 2.6; Snap($"rival-{kind}-{name}", r, p); }
    }
    foreach (var ore in Blocks.Ores)
    {
        var r = Started(GameKind.GoldRush, 6);
        for (var i = 0; i < World.N; i++)
        {
            if (r.World.Cells[i] != ore) continue;
            var (x, y, z) = World.Where(i);
            if (Round.Far(x - 24, z - 24) > 14 || ore != Blocks.Crystal && r.World.TopAt(x, z) != y) continue;
            if (!Face(r, r.Players[0], x + .5, y + .5, z + .5, y > World.Core ? 1 : -1, 3)) continue;
            r.Step();
            Snap($"ore-{Blocks.OreName(ore)}", r, r.Players[0]);
            break;
        }
    }
    {
        var r = Started(GameKind.NightRaid, 4);
        var p = r.Players[0];
        while (r.Gloamers.Count < 4 && r.Phase == RoundPhase.Play) r.Step();
        for (var n = 0; n < 2; n++)
        {
            var g = r.Gloamers[n];
            if (Face(r, p, g.X, g.Y + .7, g.Z, 1, n == 0 ? 3 : 6)) { r.Step(); Snap($"gloamer-{n}", r, p); }
        }
        r.Spawn(p, 24, 33, 1);
        r.Step();
        Snap("night-home", r, p);
    }
    {
        var r = Started(GameKind.Paintball, 8);
        var p = r.Players[0];
        r.Spawn(p, 24, 33, 1);
        p.Pitch = -.25;
        for (var i = 0; i < 60 * 6; i++) { if (i > 200) p.Yaw += .004; r.Step(new Pad { Green = true }); }
        Snap("paint", r, p);
        p.Splat = .9;
        Snap("splatted", r, p);
    }
}

// Light gets worked out off the main thread; this is how long one takes.
{
    var w = new World(GameKind.GoldRush, new Random(3));
    var t = Stopwatch.StartNew();
    for (var i = 0; i < 20; i++) w.RelightNow();
    Console.WriteLine($"     one relight: {t.Elapsed.TotalMilliseconds / 20:0.0} ms");
}

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures;

/// <summary>A fake controller: picks the game on the title, then wanders, digs, jumps and uses blue at random.</summary>
class Masher : IPlayerConsole
{
    private readonly HearthsteadGame game;
    private readonly int choice;
    private readonly Random rng;
    private int frame;
    private JoystickDirection stick;
    private Buttons held;

    public Masher(HearthsteadGame game, int choice, Random rng) => (this.game, this.choice, this.rng) = (game, choice, rng);

    public JoystickDirection ReadJoystick()
    {
        frame++;
        if (game.Phase == HearthsteadPhase.Title) return game.Choice != choice && frame % 4 == 0 ? JoystickDirection.Down : JoystickDirection.None;
        if (frame % 12 == 0)
            stick = rng.Next(6) switch { 0 => JoystickDirection.Left, 1 => JoystickDirection.Right, 2 => JoystickDirection.Down, _ => JoystickDirection.Up };
        return stick;
    }

    public Buttons ReadButtons()
    {
        if (game.Phase != HearthsteadPhase.Playing) return (game.Phase != HearthsteadPhase.Title || game.Choice == choice) && frame % 40 == 0 ? Buttons.Green : Buttons.None;
        if (frame % 15 == 0) held = rng.Next(7) switch { 0 => Buttons.Blue, 1 => Buttons.Red, < 5 => Buttons.Green, _ => Buttons.None };
        return held;
    }

    public void LightButtons(bool red = false, bool green = false, bool blue = false, bool yellow = false) { }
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

    /// <summary>Saves as a PNG, each LED an 8×8 square with a dark gap, like the panel.</summary>
    public void SavePng(string path)
    {
        const int S = 512;
        var raw = new byte[S * (S * 3 + 1)];
        for (var y = 0; y < S; y++)
        {
            var row = y * (S * 3 + 1);
            for (var x = 0; x < S; x++)
            {
                var gap = x % 8 == 7 || y % 8 == 7;
                var c = gap ? Color.FromArgb(9, 9, 11) : pixels[x / 8, y / 8];
                raw[row + 1 + x * 3] = c.R;
                raw[row + 2 + x * 3] = c.G;
                raw[row + 3 + x * 3] = c.B;
            }
        }
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BigEndian(ihdr, 0, S);
        BigEndian(ihdr, 4, S);
        ihdr[8] = 8;
        ihdr[9] = 2;
        Chunk(f, "IHDR", ihdr);
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(raw);
        Chunk(f, "IDAT", ms.ToArray());
        Chunk(f, "IEND", Array.Empty<byte>());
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
        var head = new byte[8];
        BigEndian(head, 0, data.Length);
        for (var i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
        s.Write(head);
        s.Write(data);
        var crc = 0xffffffffu;
        foreach (var b in head.Skip(4).Concat(data))
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xedb88320u ^ crc >> 1 : crc >> 1;
        }
        var tail = new byte[4];
        BigEndian(tail, 0, (int)~crc);
        s.Write(tail);
    }
}
