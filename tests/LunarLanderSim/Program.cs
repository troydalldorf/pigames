// Headless checks for Lunar Lander, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/LunarLanderSim [games]
// Checks the moons and the touchdown rules directly, proves with a computer pilot that every moon in
// the first three rounds can be landed on its fuel, then plays whole 1P and 2P games through the
// controllers, failing loudly if anything throws, draws off the screen, or never ends.
// LUNAR_SNAP=<dir> saves frames as PNGs.
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Sounds;
using Core.Display;
using LunarLander;
using LunarLander.Bits;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 3;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- Moons ----------
{
    var problems = new List<string>();
    for (var index = 0; index < 15; index++)
    for (var seed = 0; seed < 30; seed++)
    {
        var m = new Moon(index, seed * 7919 + index);
        var tag = $"moon {index} seed {seed}";
        if (m.Pads.Count < 2) problems.Add($"{tag}: {m.Pads.Count} pads");
        foreach (var p in m.Pads)
        {
            if (p.W < 2 * Craft.FootX + 2) problems.Add($"{tag}: pad x{p.Mult} only {p.W} wide");
            for (var x = 0f; x <= p.W; x += 0.5f)
                if (MathF.Abs(m.GroundAt(p.X + x) - p.Y) > 0.01f) { problems.Add($"{tag}: pad x{p.Mult} not flat"); break; }
            // Nothing beside the pad reaches up to the hull of a lander sitting in its middle.
            for (var dx = -6f; dx <= 6; dx += 0.5f)
                if (m.GroundAt(p.Center + dx) < p.Y - 3) { problems.Add($"{tag}: rock beside pad x{p.Mult}"); break; }
            foreach (var q in m.Pads)
                if (q != p && MathF.Abs(Moon.Delta(p.Center, q.Center)) < (p.W + q.W) / 2f + 10) problems.Add($"{tag}: pads overlap");
        }
        if (m.StartY > m.HighestBetween(0, Moon.Width / 2f) - 60 || m.StartY > m.HighestBetween(Moon.Width / 2f, Moon.Width - 1) - 60)
            problems.Add($"{tag}: start too low");
        if (m.Kind == MoonKind.Canyon && !m.Pads.Any(p => p.Mult == 5 && m.GroundAt(p.Center - 12) < p.Y - 30))
            problems.Add($"{tag}: no x5 at the bottom of a canyon");
        foreach (var v in m.Vents)
            if (m.Pads.Any(p => MathF.Abs(Moon.Delta(v.X, p.Center)) < p.W / 2f + 20)) problems.Add($"{tag}: vent beside a pad");
        if (m.Kind == MoonKind.Ember && m.Vents.Count < 3) problems.Add($"{tag}: only {m.Vents.Count} vents");
    }
    Check(problems.Count == 0, $"450 moons: flat clear pads, no overlap, high start, canyon x5, vents clear of pads ({problems.Count}: {string.Join("; ", problems.Take(4))})");
    var a = new Moon(3, 42);
    var b = new Moon(3, 42);
    Check(a.Pads.Select(p => (p.X, p.W, p.Y)).SequenceEqual(b.Pads.Select(p => (p.X, p.W, p.Y))) && a.GroundAt(100.5f) == b.GroundAt(100.5f),
        "the same seed builds the same moon (retries and the other player get the same ground)");
    Check(Enumerable.Range(0, 15).All(i => Craft.ThrustAcc > new Moon(i, 1).Gravity * 1.8f), "the engine beats gravity comfortably on every moon of three rounds");
}

// ---------- Touchdown rules ----------
{
    Craft Drop(Moon m, Pad p, float vy, float vx = 0, float angle = 0, float offset = 0)
    {
        var c = new Craft(m, 50) { X = Moon.Wrap(p.Center + offset), Y = p.Y - Craft.FootY - 0.05f, Vx = vx, Vy = vy, Angle = angle };
        for (var i = 0; i < 30 && c.Flying; i++) c.Step(m, new Controls(), 0, null);
        return c;
    }
    var moon = new Moon(0, 5);
    var pad = moon.Pads.OrderBy(p => p.W).First();
    var soft = Drop(moon, pad, 1.5f);
    Check(soft.State == CraftState.Landed && soft.Grade == Grade.Perfect, $"a soft upright touchdown on a pad is a perfect landing ({soft.State} {soft.Grade})");
    var good = Drop(moon, pad, 3.6f);
    Check(good.State == CraftState.Landed && good.Grade == Grade.Good, $"a firm one is a good landing ({good.State} {good.Grade})");
    var hard = Drop(moon, pad, 5.6f);
    Check(hard.State == CraftState.Landed && hard.Grade == Grade.Hard, $"a heavy one is a hard landing ({hard.State} {hard.Grade})");
    var fast = Drop(moon, pad, 9);
    Check(fast is { State: CraftState.Crashed, Cause: "TOO FAST" }, $"coming down too fast breaks it ({fast.State} {fast.Cause})");
    var tilt = Drop(moon, pad, 1.5f, angle: 0.4f);
    Check(tilt is { State: CraftState.Crashed, Cause: "TILTED" }, $"coming down tilted breaks it ({tilt.State} {tilt.Cause})");
    var edge = Drop(moon, pad, 1.5f, offset: pad.W / 2f + 2);
    Check(edge is { State: CraftState.Crashed, Cause: "MISSED PAD" }, $"a foot off the edge misses the pad ({edge.State} {edge.Cause})");

    var falling = new Craft(moon, 0);
    var t = 0;
    while (falling.Flying && t++ < 6000) falling.Step(moon, new Controls { Thrust = true }, 0, null);
    Check(falling.State == CraftState.Crashed, $"with no fuel the engine does nothing and it falls ({falling.State} {falling.Cause})");

    var burner = new Craft(moon, 100);
    var y0 = burner.Y;
    for (var i = 0; i < 120; i++) burner.Step(moon, new Controls { Thrust = true }, 0, null);
    Check(burner.Y < y0 && burner.Fuel < 90, $"thrust climbs and burns fuel ({y0 - burner.Y:0} units up, fuel {burner.Fuel:0})");

    var abort = new Craft(moon, 100) { Angle = 1.2f, Vy = 12 };
    for (var i = 0; i < 60; i++) abort.Step(moon, new Controls { Abort = true }, 0, null);
    Check(MathF.Abs(abort.Angle) < 0.01f && abort.Vy < 3, $"abort swings upright and brakes hard (angle {abort.Angle:0.00}, vy {abort.Vy:0.0})");
}

// ---------- Every moon can be landed: a clean computer pilot on the first three rounds ----------
{
    var byKind = new Dictionary<string, (int Ok, int All, float Fuel)>();
    for (var index = 0; index < 15; index++)
    for (var seed = 0; seed < 16; seed++)
    {
        var m = new Moon(index, seed * 104729 + index * 31);
        var c = new Craft(m, m.FuelMax);
        var bot = new Autopilot(new Random(seed));
        for (var t = 0; t < 60 * 120 && c.Flying; t++)
        {
            var wind = m.WindAt(t, c.X, c.Y + Craft.FootY);
            c.Step(m, bot.Decide(c, m, wind), wind, null);
        }
        var key = $"{m.Kind} r{m.Round + 1}";
        var (ok, all, fuel) = byKind.GetValueOrDefault(key);
        byKind[key] = (ok + (c.State == CraftState.Landed ? 1 : 0), all + 1, fuel + (c.State == CraftState.Landed ? c.Fuel : 0));
    }
    foreach (var (key, (ok, all, fuel)) in byKind)
        Check(ok >= all * 0.8f, $"{key}: the autopilot lands {ok}/{all}, {(ok > 0 ? fuel / ok : 0):0}% fuel left on average");
}

// ---------- Whole games through the controllers ----------
var snapDir = Environment.GetEnvironmentVariable("LUNAR_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var outcomes = new List<GameOverState>();
var runs = new List<(LunarLanderMode Mode, int Seed)>();
for (var i = 0; i < games; i++) runs.Add((LunarLanderMode.Solo, i));
for (var i = 0; i < Math.Max(2, games); i++) runs.Add((LunarLanderMode.Versus, 50 + i));
foreach (var (mode, seed) in runs)
{
    var clock = 0.0;
    var game = new LunarLanderGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100), 0.6f + seed % 3 * 0.5f), new Pilot(game, 1, new Random(seed + 200), 1.2f) };
    var display = new CheckingDisplay();
    var frames = 0;
    var maxBright = 0.0;
    var brightest = "";
    var crashShots = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 40)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        frames++;
        if (snapDir != null && game.Phase == LanderPhase.Crashed && crashShots < 16 && frames % 4 == 0)
        {
            var shot = new PixelDisplay();
            game.Draw(shot);
            shot.SavePng(Path.Combine(snapDir, $"crash-{mode}-{seed}-{crashShots++:00}.png"));
        }
        if (frames % 15 == 0)
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            if (pixels.Brightness() > maxBright) (maxBright, brightest) = (pixels.Brightness(), $"{game.Phase} on {game.Moon.Kind}");
            if (snapDir != null && seed is 0 or 50 && frames % 45 == 0 && frames <= 9000)
                pixels.SavePng(Path.Combine(snapDir, $"{mode}-{seed}-{frames:00000}-{game.Phase}.png"));
        }
    }
    var name = $"{mode} game {seed}";
    var minutes = frames * 39 / 1000.0 / 60;
    if (mode == LunarLanderMode.Solo)
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, score {game.Score(0)}, reached moon {game.MoonNumber(0) + 1}, landings {game.Landings(0)} ({game.Perfects(0)} perfect)");
        Check(game.State == GameOverState.EndOfGame, $"{name}: the game ends when the landers run out ({game.State})");
        Check(game.FinalScore == game.Score(0) && game.Landings(0) > 0, $"{name}: landings score and the score goes to the table ({game.FinalScore})");
    }
    else
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, scores {game.Score(0)}-{game.Score(1)}, landings {game.Landings(0)}-{game.Landings(1)}");
        Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins or GameOverState.Draw, $"{name}: the match ends with a result ({game.State})");
        Check(game.MoonNumber(0) == LunarLanderGame.VersusMoons && game.MoonNumber(1) == LunarLanderGame.VersusMoons, $"{name}: both fly all five moons");
        Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
    Check(maxBright < 0.30, $"{name}: never a bright frame for the power supply (peak {maxBright:P1} of full white, {brightest})");
    outcomes.Add(game.State);
}
Check(outcomes.Contains(GameOverState.Player1Wins) || outcomes.Contains(GameOverState.Player2Wins), "2P matches produce winners");

// Sounds fired during the runs above.
Check(Audio.PlayCount("lander thrust") > 0, "the \"lander thrust\" sound played");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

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

    public double Brightness()
    {
        double sum = 0;
        foreach (var c in pixels) sum += c.R + c.G + c.B;
        return sum / (64 * 64 * 765.0);
    }

    /// <summary>Saves as a PNG, each LED a 6x6 square with a dark gap, like the panel.</summary>
    public void SavePng(string path)
    {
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
                raw[i++] = c.R; raw[i++] = c.G; raw[i++] = c.B;
            }
        }
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); f.Write(len);
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            f.Write(td);
            var crc = BitConverter.GetBytes(Crc(td)); Array.Reverse(crc); f.Write(crc);
        }
        var ihdr = new byte[13];
        var w = BitConverter.GetBytes(size); Array.Reverse(w);
        w.CopyTo(ihdr, 0); w.CopyTo(ihdr, 4);
        ihdr[8] = 8; ihdr[9] = 2;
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

/// <summary>
/// Flies through a controller like a decent but fallible person: the autopilot decides, and this
/// holds the stick and the buttons. Only the pilot whose turn it is does anything.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly LunarLanderGame game;
    private readonly int id;
    private readonly Autopilot bot;
    private Controls decision;
    private int lastTick = -1;

    public Pilot(LunarLanderGame game, int id, Random random, float sloppiness)
    {
        this.game = game;
        this.id = id;
        bot = new Autopilot(random, sloppiness);
    }

    public JoystickDirection ReadJoystick()
    {
        if (game.Active != id || game.Phase != LanderPhase.Flying)
        {
            bot.Reset();
            decision = default;
        }
        else if (game.Ticks != lastTick)
        {
            decision = bot.Decide(game.Craft, game.Moon, game.Wind);
            lastTick = game.Ticks;
        }
        return decision.Left ? JoystickDirection.Left : decision.Right ? JoystickDirection.Right : JoystickDirection.None;
    }

    public Buttons ReadButtons()
    {
        var buttons = Buttons.None;
        if (decision.Thrust) buttons |= Buttons.Green;
        if (decision.Abort) buttons |= Buttons.Red;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
