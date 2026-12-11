// Headless checks for Counterfire, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/CounterfireSim [matches]
// Checks each rule directly on the board (bursts, chains, city and silo hits, the crosshair's ramp,
// the far player's buttons, powers, rounds, sudden death and waves), then plays whole games through
// the controllers with computer players on both sticks: 2P duels, the CPU mode and Waves. Fails
// loudly if anything throws, a game never ends, or frames get too bright for the cabinet's supply.
// COUNTERFIRE_SNAP=<dir> saves PNG frames. "probe" prints a bot-vs-bot match every 10 s instead.
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Counterfire;
using Counterfire.Bits;

var failures = 0;
if (args.Length > 0 && args[0] == "probe")
{
    var pc = 0.0;
    var pg = new CounterfireGame(CounterfireMode.Versus, () => pc, 1);
    var b1 = new Bot(pg, 0, 1, 8);
    var b2 = new Bot(pg, 1, 1, 9);
    var swIn = new System.Diagnostics.Stopwatch(); var swUp = new System.Diagnostics.Stopwatch(); var swDr = new System.Diagnostics.Stopwatch();
    var pdisp = new PixelDisplay();
    for (var f = 0; f < 30 * 60 * 6 && pg.State == GameOverState.None; f++)
    {
        if (f == 3000 && args.Length > 1) { Console.WriteLine($"per frame: input {swIn.Elapsed.TotalMilliseconds / f:0.00} ms, update {swUp.Elapsed.TotalMilliseconds / f:0.00} ms, draw {swDr.Elapsed.TotalMilliseconds / f:0.00} ms"); return 0; }
        swIn.Start(); pg.HandleInput(b1); pg.Handle2PInput(b2); swIn.Stop(); pc += 1000.0 / 30; swUp.Start(); pg.Update(); swUp.Stop(); swDr.Start(); pg.Draw(pdisp); swDr.Stop();
        if (f % 300 == 0)
        {
            var pd = pg.Duel;
            Console.WriteLine($"{f / 30,4}s {pd.Phase} r{pd.Round} left {pd.RoundLeft / 60}s sudden {pd.Sudden} cities {pd.Sides[0].Cities}/{pd.Sides[1].Cities} ammo {pd.Sides[0].Ammo}/{pd.Sides[1].Ammo} missiles {pd.Missiles.Count} (strikes {pd.Missiles.Count(m => m.Strike)}) cur ({pd.Sides[0].Cx:0},{pd.Sides[0].Cy:0}) ({pd.Sides[1].Cx:0},{pd.Sides[1].Cy:0}) intercepts {pd.Intercepts}");
        }
    }
    return 0;
}
var matches = args.Length > 0 ? int.Parse(args[0]) : 6;
var snapDir = Environment.GetEnvironmentVariable("COUNTERFIRE_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

PlayerInput[] NoInput() => new[] { new PlayerInput(), new PlayerInput() };
Duel Playing(Mode mode, int seed = 1)
{
    var d = new Duel(mode, seed);
    var ev = new List<Ev>();
    while (d.Phase != Phase.Play) d.Step(NoInput(), ev);
    return d;
}
void Run(Duel d, int ticks, PlayerInput[]? inp = null, List<Ev>? ev = null)
{
    inp ??= NoInput();
    ev ??= new List<Ev>();
    for (var i = 0; i < ticks; i++) d.Step(inp, ev);
}

// An interceptor bursting in front of a strike knocks it down.
{
    var d = Playing(Mode.Versus);
    var s = d.Launch(1, true, 32, 6, Duel.StructX[2], Duel.Yk(0, 1), d.StrikeSpeed);
    s.Target = 2;
    Run(d, 200);
    d.Launch(0, false, 32, 57, s.X + s.Vx * 30, s.Y + s.Vy * 30, Duel.InterceptorSpeed);
    var ev = new List<Ev>();
    Run(d, 60, null, ev);
    Check(!d.Missiles.Contains(s) && d.Sides[0].City[1] && ev.Any(e => e.Kind == EvKind.Kill), "an interceptor's burst knocks down a strike and the city survives");
}

// One burst sets off a whole salvo.
{
    var d = Playing(Mode.Versus);
    for (var k = 0; k < 4; k++)
    {
        var m = d.Launch(1, true, 32, 6, 22 + k * 6, Duel.Yk(0, 1), d.StrikeSpeed);
        Run(d, 7);
    }
    Run(d, 150);
    var lead = d.Missiles[1];
    d.Launch(0, false, 32, 57, lead.X + lead.Vx * 30, lead.Y + lead.Vy * 30, Duel.InterceptorSpeed);
    Run(d, 120);
    Check(d.BestChain >= 3, $"one interceptor chains through most of a four-strike salvo (best chain {d.BestChain})");
}

// A strike that gets through flattens its city; one on a silo knocks it out, then it reloads.
{
    var d = Playing(Mode.Versus);
    var ev = new List<Ev>();
    d.Sides[0].Cx = Duel.StructX[4];
    d.Sides[0].Cy = 12;
    var fire = NoInput();
    fire[0].Fire[2] = true;
    d.Step(fire, ev);
    var strike = d.Missiles.Single();
    Check(strike.Strike && strike.Side == 0 && strike.Target == 4, "firing with the crosshair past the midline sends a strike at the structure under it");
    Run(d, 400, null, ev);
    Check(!d.Sides[1].City[2] && ev.Any(e => e.Kind == EvKind.CityHit && e.Side == 1), "a strike that gets through destroys its city");

    d.Sides[0].Cx = Duel.StructX[3];
    fire = NoInput();
    fire[0].Fire[1] = true;
    d.Step(fire, ev);
    Run(d, 400, null, ev);
    var q = d.Sides[1].Silos[1];
    Check(q.Down > 0 && q.Ammo == 0, "a strike on a silo knocks it out and empties it");
    Run(d, Duel.SiloDownTicks + Duel.ReloadTicks + 5);
    Check(q.Down == 0 && q.Ammo >= 1, $"a knocked-out silo comes back after 8 s and starts reloading ({q.Ammo} missiles)");

    d.Sides[0].Cy = 50;
    d.Sides[0].Cx = 20;
    fire = NoInput();
    fire[0].Fire[0] = true;
    d.Step(fire, ev);
    Check(d.Missiles.Any(m => !m.Strike && m.Side == 0), "firing with the crosshair on your own side sends an interceptor");
}

// The crosshair starts slow for fine aim and speeds up while held.
{
    var d = Playing(Mode.Versus);
    var inp = NoInput();
    inp[0].Dx = 1;
    d.Sides[0].Cx = 0;
    var x0 = d.Sides[0].Cx;
    Run(d, 1, inp);
    var first = d.Sides[0].Cx - x0;
    Run(d, 40, inp);
    var x1 = d.Sides[0].Cx;
    Run(d, 1, inp);
    var later = d.Sides[0].Cx - x1;
    Check(Math.Abs(first - 26f / 60) < 0.02f && Math.Abs(later - 72f / 60) < 0.05f, $"the crosshair ramps from 24 to 72 px/s ({first * 60:0} then {later * 60:0} px/s)");
    inp[0].Dy = -1;
    Run(d, 200, inp);
    Check(d.Sides[0].Cy <= 2.01f && d.Sides[0].Cx >= 47, $"the crosshair can reach right across the board ({d.Sides[0].Cx:0},{d.Sides[0].Cy:0})");
}

// The far player's buttons go by their own left and right.
Check(CounterfireGame.ScreenSilo(0, 0) == 0 && CounterfireGame.ScreenSilo(1, 0) == 2 && CounterfireGame.ScreenSilo(1, 2) == 0 && CounterfireGame.ScreenSilo(1, 1) == 1,
    "Red fires each player's own left silo (the far player's is on the right of the screen)");
{
    var game = new CounterfireGame(CounterfireMode.Versus, () => 0, 3);
    var d = game.Duel;
    var p2 = new Scripted { Stick = JoystickDirection.Left };
    var clock = 0.0;
    game = new CounterfireGame(CounterfireMode.Versus, () => clock, 3);
    d = game.Duel;
    var x0 = d.Sides[1].Cx;
    for (var i = 0; i < 20; i++) { game.HandleInput(new Scripted()); game.Handle2PInput(p2); clock += 33.4; game.Update(); }
    Check(d.Sides[1].Cx > x0 + 3, "the far player pushing their left moves their crosshair to their left (right on screen)");
}

// Split: the next strike splits into three at the midline.
{
    var d = Playing(Mode.Versus);
    d.Sides[0].SplitArmed = true;
    d.Sides[0].Cx = Duel.StructX[3];
    d.Sides[0].Cy = 10;
    var fire = NoInput();
    fire[0].Fire[1] = true;
    var ev = new List<Ev>();
    d.Step(fire, ev);
    Run(d, 200, null, ev);
    Check(d.Missiles.Count(m => m.Strike && m.Side == 0) == 3 && ev.Any(e => e.Kind == EvKind.SplitFired) && !d.Sides[0].SplitArmed, "a Split strike becomes three past the midline");
}

// Flak: five bursts go off over your skyline when a strike gets close.
{
    var d = Playing(Mode.Versus);
    d.Sides[0].FlakArmed = true;
    var s = d.Launch(1, true, 30, 6, Duel.StructX[2], Duel.Yk(0, 1), d.StrikeSpeed);
    s.Target = 2;
    var ev = new List<Ev>();
    Run(d, 400, null, ev);
    Check(ev.Any(e => e.Kind == EvKind.FlakFired) && d.Sides[0].City[1] && !d.Sides[0].FlakArmed, "Flak fires by itself and stops a strike before it lands");
}

// The drone: burst it to win a power.
{
    var d = Playing(Mode.Versus);
    var ev = new List<Ev>();
    Run(d, Duel.DroneEvery + 2, null, ev);
    Check(d.Drone != null, "a supply drone crosses the midline after 20 s");
    var dr = d.Drone!;
    var aim = dr.X + dr.Vx * 22;
    d.AddBlast(aim, Duel.MidY + 1.5f, 0, 3.6f, new Chain(), 0);
    Run(d, 40, null, ev);
    var got = ev.FirstOrDefault(e => e.Kind == EvKind.PowerUp);
    Check(d.Drone == null && got.Kind == EvKind.PowerUp && got.Side == 0 && (d.Sides[0].Armed != Power.None || (Power)got.N == Power.Rebuild), $"bursting the drone wins a power ({(Power)got.N})");
}

// Rebuild brings a lost city back.
{
    var d = Playing(Mode.Versus);
    var sd = d.Sides[0];
    sd.City[0] = sd.City[1] = false;
    var ev = new List<Ev>();
    var gotRebuild = false;
    for (var tries = 0; tries < 40 && !gotRebuild; tries++)
    {
        d.Drone = new Drone { X = 30, Vx = 0.2f };
        d.AddBlast(30, 33, 0, 3.6f, new Chain(), 0);
        Run(d, 3, null, ev);
        gotRebuild = ev.Any(e => e.Kind == EvKind.PowerUp && (Power)e.N == Power.Rebuild);
    }
    Check(gotRebuild && sd.Cities == 3 && sd.RebuildUsed, "Rebuild restores a lost city when you're down to two");
}

// Rounds: the first to lose four cities loses the round; two rounds win the match.
{
    var d = Playing(Mode.Versus);
    var ev = new List<Ev>();
    Array.Fill(d.Sides[1].City, false);
    Run(d, 1, null, ev);
    Check(ev.Any(e => e.Kind == EvKind.RoundWon && e.Side == 0) && d.Sides[0].Wins == 1 && d.Phase == Phase.Between, "losing all four cities loses the round");
    Run(d, Duel.BetweenTicks + 1, null, ev);
    Check(d.Round == 2 && d.Sides[1].Cities == 4 && d.Sides[0].Silos.All(q => q.Ammo == Duel.AmmoDuel), "the next round starts fresh");
    while (d.Phase != Phase.Play) d.Step(NoInput(), ev);
    Array.Fill(d.Sides[1].City, false);
    Run(d, 1, null, ev);
    Check(d.Over && d.Winner == 0 && ev.Any(e => e.Kind == EvKind.MatchWon), "two rounds win the match");
}

// Time up: more cities wins; level means sudden death, with faster reloads, and the next city lost decides it.
{
    var d = Playing(Mode.Versus);
    var ev = new List<Ev>();
    d.Sides[0].City[0] = false;
    d.RoundLeft = 2;
    Run(d, 3, null, ev);
    Check(ev.Any(e => e.Kind == EvKind.RoundWon && e.Side == 1), "when time runs out, the side with more cities wins the round");

    d = Playing(Mode.Versus);
    ev.Clear();
    d.RoundLeft = 2;
    Run(d, 3, null, ev);
    Check(d.Sudden && ev.Any(e => e.Kind == EvKind.SuddenDeath) && d.Phase == Phase.Play, "level on cities at time-up goes to sudden death");
    d.Sides[0].Silos[0].Ammo = 3;
    Run(d, Duel.ReloadTicks / 2 + 1);
    Check(d.Sides[0].Silos[0].Ammo == 4, "reloads are twice as fast in sudden death");
    d.Sides[1].City[3] = false;
    Run(d, 1, null, ev);
    Check(ev.Any(e => e.Kind == EvKind.RoundWon && e.Side == 0), "in sudden death the next city lost ends the round");
}

// Waves: a cleared wave pays a bonus and the next one is harder; losing every city ends the game.
{
    var d = Playing(Mode.Waves);
    var ev = new List<Ev>();
    Check(!d.Present(1) && d.Sides[0].Silos.All(q => q.Ammo == Duel.AmmoWaves), "Waves: one player, ten missiles a silo");
    d.Sides[0].Cy = 10;
    d.Sides[0].Cx = 30;
    var fire = NoInput();
    fire[0].Fire[1] = true;
    d.Step(fire, ev);
    Check(d.Missiles.Any(m => !m.Strike && m.Side == 0), "Waves: bursts can go anywhere, there's nothing to strike back at");
    var guard = 0;
    while (d.Phase != Phase.Tally && guard++ < 60 * 300)
    {
        foreach (var m in d.Missiles.Where(m => m.Side == 1 && m.Strike && m.Y > 30).ToList()) m.Dead = true;
        d.Missiles.RemoveAll(m => m.Dead);
        d.Step(NoInput(), ev);
    }
    var clear = ev.FirstOrDefault(e => e.Kind == EvKind.WaveClear);
    Check(clear.Kind == EvKind.WaveClear && clear.N >= 400, $"clearing a wave pays 100 a city and 5 a missile left ({clear.N})");
    var speed1 = d.StrikeSpeed;
    Run(d, Duel.TallyTicks + 1, null, ev);
    Check(d.Wave == 2 && d.StrikeSpeed > speed1 && d.Sides[0].Silos.All(q => q.Ammo == Duel.AmmoWaves), "the next wave refills the silos and comes in faster");
    while (d.Phase != Phase.Play) d.Step(NoInput(), ev);
    Array.Fill(d.Sides[0].City, false);
    Run(d, 1, null, ev);
    Check(d.Over && ev.Any(e => e.Kind == EvKind.GameOver), "Waves: losing every city ends the game");
}

// ---------- Whole games through the controllers ----------

var brightness = new List<double>();
var brightest = 0.0;
var drawMs = new List<double>();
var display = new PixelDisplay();

(CounterfireGame Game, double Minutes, int Frames) Play(CounterfireMode mode, int seed, int p1Level, int p2Level, string snapTag)
{
    var clock = 0.0;
    var game = new CounterfireGame(mode, () => clock, seed);
    var p1 = new Bot(game, 0, p1Level, seed * 7 + 1);
    IPlayerConsole p2 = mode == CounterfireMode.Versus ? new Bot(game, 1, p2Level, seed * 7 + 2) : new Scripted();
    var frames = 0;
    var sw = new System.Diagnostics.Stopwatch();
    while (game.State == GameOverState.None && clock < 40 * 60000)
    {
        game.HandleInput(p1);
        game.Handle2PInput(p2);
        clock += 1000.0 / 30;
        game.Update();
        sw.Restart();
        game.Draw(display);
        drawMs.Add(sw.Elapsed.TotalMilliseconds);
        frames++;
        var mean = display.Mean();
        brightness.Add(mean);
        if (frames > 30) brightest = Math.Max(brightest, display.MeanOver(30, mean));
        if (snapDir != null && seed == 1 && frames % 40 == 0 && frames < 4000)
            display.SavePng(Path.Combine(snapDir, $"{snapTag}-{frames:00000}.png"));
    }
    return (game, clock / 60000, frames);
}

var matchMinutes = new List<double>();
var roundsPlayed = new List<int>();
var p1Wins = 0;
for (var seed = 1; seed <= matches; seed++)
{
    var (game, minutes, _) = Play(CounterfireMode.Versus, seed, 1, 1, "duel");
    Console.Out.Flush();
    var d = game.Duel;
    matchMinutes.Add(minutes);
    roundsPlayed.Add(d.Round);
    if (d.Winner == 0) p1Wins++;
    Console.WriteLine($"     2P seed {seed}: {game.State} after {minutes:0.0} min, {d.Round} rounds ({d.Sides[0].Wins}-{d.Sides[1].Wins}), intercepts {d.Intercepts}, chains {d.Chains} (best {d.BestChain}), cities lost {d.CitiesLost}");
    Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins, $"2P seed {seed}: the match ends with a winner ({game.State})");
    Check(game.FinalScore == 0, $"2P seed {seed}: a duel puts nothing on the high-score table");
}
Check(matchMinutes.Average() is > 2 and < 8, $"a 2P match takes a few minutes (average {matchMinutes.Average():0.0} min)");
Check(p1Wins > 0 && p1Wins < matches || matches < 4, $"evenly matched players each win some matches (green {p1Wins} of {matches})");

var cpuWins = 0;
for (var seed = 1; seed <= Math.Max(3, matches / 2); seed++)
{
    var (game, minutes, _) = Play(CounterfireMode.Cpu, seed, 2, 1, "cpu");
    var d = game.Duel;
    if (d.Winner == 1) cpuWins++;
    Console.WriteLine($"     (the computer ended at level {game.CpuLevel})");
    Console.WriteLine($"     CPU seed {seed}: {game.State} after {minutes:0.0} min, {d.Sides[0].Wins}-{d.Sides[1].Wins}");
    Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins, $"CPU seed {seed}: the match against the computer ends ({game.State})");
}

var waveReached = new List<int>();
for (var seed = 1; seed <= Math.Max(3, matches / 2); seed++)
{
    var (game, minutes, _) = Play(CounterfireMode.Waves, seed, 2, 0, "waves");
    var d = game.Duel;
    waveReached.Add(d.Wave);
    Console.WriteLine($"     Waves seed {seed}: {game.State} after {minutes:0.0} min, wave {d.Wave}, score {d.Score}, best chain {d.BestChain}");
    Check(game.State == GameOverState.EndOfGame && game.FinalScore == d.Score && d.Score > 0, $"Waves seed {seed}: the game ends and the score goes to the table ({d.Score})");
}
Check(waveReached.Average() is >= 4 and <= 14, $"a good player gets several waves in, but not for ever (average wave {waveReached.Average():0.0})");

var avg = brightness.Average();
Check(avg < 55, $"frames stay dim enough for the supply: mean level {avg:0.0}/255, brightest second {brightest:0.0}");
Check(brightest < 110, $"no second-long stretch is too bright ({brightest:0.0})");
Check(display.OffScreen == 0, $"nothing drawn off screen ({display.OffScreen})");
drawMs.Sort();
Console.WriteLine($"     drawing a frame: median {drawMs[drawMs.Count / 2]:0.00} ms, 99th percentile {drawMs[(int)(drawMs.Count * 0.99)]:0.00} ms (on this Mac)");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class Scripted : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

/// <summary>
/// A computer player on a real controller: it decides with the game's own CPU logic, then pushes the
/// stick and presses buttons. The far player's stick and buttons are given as they'd be read from the
/// far seat, so the game's turning-round of them is tested too.
/// </summary>
class Bot : IPlayerConsole
{
    private readonly CounterfireGame game;
    private readonly int side;
    private readonly Cpu cpu;
    private readonly PlayerInput inp = new();
    private Buttons pending, last;

    public Bot(CounterfireGame game, int side, int level, int seed)
    {
        this.game = game;
        this.side = side;
        cpu = new Cpu(side, level, seed);
    }

    public JoystickDirection ReadJoystick()
    {
        cpu.Think(game.Duel, inp);
        for (var s = 0; s < 3; s++)
        {
            if (!inp.Fire[s]) continue;
            var button = Enumerable.Range(0, 3).First(b => CounterfireGame.ScreenSilo(side, b) == s);
            pending |= button switch { 0 => Buttons.Red, 1 => Buttons.Green, _ => Buttons.Blue };
        }
        int dx = inp.Dx, dy = inp.Dy;
        if (side == 1) { dx = -dx; dy = -dy; }
        var d = JoystickDirection.None;
        if (dx < 0) d |= JoystickDirection.Left;
        if (dx > 0) d |= JoystickDirection.Right;
        if (dy < 0) d |= JoystickDirection.Up;
        if (dy > 0) d |= JoystickDirection.Down;
        return d;
    }

    public Buttons ReadButtons()
    {
        // A button has to come up before it can go down again.
        if (last != Buttons.None) { last = Buttons.None; return Buttons.None; }
        last = pending;
        pending = Buttons.None;
        return last;
    }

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

