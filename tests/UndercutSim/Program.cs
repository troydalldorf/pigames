// Headless checks for Undercut, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/UndercutSim
// Checks the pit crew directly, then drives whole races through the controllers with a computer
// driver on each circuit (flawless and fallible), in rain, and in two-player versus. Fails loudly
// if anything throws, draws off the screen, stalls, or never ends. UNDERCUT_SNAP=<folder> saves frames as PNGs;
// UNDERCUT_TRACE="<race label>" (e.g. "HARBOURSIDE flawless") prints that race every five seconds.
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Core.Sounds;
using Undercut;
using Undercut.Bits;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}
var snapDir = Environment.GetEnvironmentVariable("UNDERCUT_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);

// ---------- The pit crew ----------
{
    var crew = new PitCrew(Compound.Medium, new Random(1));
    crew.Step(1 / 30f, Buttons.Green);
    Check(crew.Wheels[0].Stage == 1 && crew.Wheels[1].Stage == 0, "Green loosens the front-left wheel only");
    for (var i = 0; i < 13; i++) crew.Step(1 / 30f, Buttons.None);
    Check(crew.Wheels[0].Stage == 2, "after the loosening time the gun waits to tighten");
    var w = crew.Wheels[0];
    while (w.Marker >= w.Window - .02f && w.Marker <= w.Window + PitCrew.WindowWidth + .02f) crew.Step(1 / 30f, Buttons.None);
    var missed = crew.Step(1 / 30f, Buttons.Green);
    Check(missed && w.Penalty > 0 && w.Stage == 2, "a press outside the window cross-threads it");
    var guard = 0;
    while (!w.InWindow && guard++ < 300) crew.Step(1 / 30f, Buttons.None);
    crew.Step(1 / 30f, Buttons.Green);
    Check(w.Stage == 3, "a press inside the window locks the wheel on");
    Check(!crew.Ready, "the stop isn't ready with one wheel on");
}

// ---------- Whole races ----------
var results = new List<string>();
for (var c = 0; c < Circuit.All.Length; c++)
{
    var name = Circuit.All[c].Name;
    var flawless = Race(UndercutMode.Solo, c, new[] { Skill.Flawless }, rain: false, seed: 10 + c, $"{name} flawless");
    Check(flawless.Finished[0] && flawless.Stops[0] == 1, $"{name}: a flawless driver finishes with one stop (P{flawless.Pos[0]}, {flawless.Time[0]:0.0}s)");
    var noStop = Race(UndercutMode.Solo, c, new[] { Skill.NeverStops }, rain: false, seed: 20 + c, $"{name} no stop");
    Check(noStop.Time[0] < 0 || noStop.Time[0] > flawless.Time[0] + 15,
        $"{name}: never stopping is much slower ({(noStop.Time[0] < 0 ? "DNF" : $"{noStop.Time[0]:0.0}s")}, P{noStop.Pos[0]})");
    var places = new List<int>();
    for (var g = 0; g < 4; g++)
    {
        var sloppy = Race(UndercutMode.Solo, c, new[] { Skill.Fallible }, rain: false, seed: 100 + 10 * c + g, null);
        Check(sloppy.Finished[0], $"{name}: a fallible driver finishes (P{sloppy.Pos[0]}, {sloppy.Time[0]:0.0}s, stop {sloppy.StopTime[0]:0.0}s)");
        places.Add(sloppy.Pos[0]);
    }
    results.Add($"{name}: flawless P{flawless.Pos[0]} {flawless.Time[0]:0.0}s; fallible {string.Join(",", places.Select(p => "P" + p))}; rivals {string.Join(" ", flawless.RivalTimes.Select(x => x.ToString("0")))}");
}

// Rain: arrives, makes slicks slide, and sends rivals and the driver in for wets.
{
    var wet = Race(UndercutMode.Solo, 3, new[] { Skill.Flawless }, rain: true, seed: 7, "ALPINE rain");
    Check(wet.Rained, "rain arrives at the Alpine Loop when forced");
    Check(wet.RivalsOnWets > 0, $"rivals change to wets ({wet.RivalsOnWets} of 5)");
    Check(wet.Finished[0], $"the driver finishes in the rain (P{wet.Pos[0]}, {wet.Stops[0]} stops)");
    Check(Tires.Grip(Compound.Medium, 1) < .6f && Tires.Grip(Compound.Wet, 1) > 1, "slicks lose grip in the rain; wets keep it");
}

// Versus: two drivers, player 2 through the far controller.
{
    var vs = Race(UndercutMode.Versus, 0, new[] { Skill.Flawless, Skill.Fallible }, rain: false, seed: 3, "VERSUS");
    Check(vs.Finished[0] && vs.Finished[1], $"versus: both players finish (P{vs.Pos[0]} and P{vs.Pos[1]})");
    Check(vs.State is GameOverState.Player1Wins or GameOverState.Player2Wins, $"versus ends with a winner ({vs.State})");
    var vs2 = Race(UndercutMode.Versus, 2, new[] { Skill.Fallible, Skill.Flawless }, rain: true, seed: 4, "VERSUS rain");
    Check(vs2.State is GameOverState.Player1Wins or GameOverState.Player2Wins, $"versus in the rain ends with a winner ({vs2.State})");
}

// Co-op: player 1 drives, player 2 is the crew chief who calls the stop and works the front guns.
{
    var co = Race(UndercutMode.Coop, 0, new[] { Skill.Flawless, Skill.Flawless }, rain: false, seed: 8, "COOP",
        new[] { Role.Driver, Role.Chief });
    Check(co.Finished[0] && co.Stops[0] == 1, $"co-op: the chief calls one stop and the car finishes (P{co.Pos[0]}, {co.Time[0]:0.0}s, stop {co.StopTime[0]:0.0}s)");
    Check(co.State == GameOverState.ScoreComplete, $"co-op ends like a solo race ({co.State})");
    var coWet = Race(UndercutMode.Coop, 3, new[] { Skill.Fallible, Skill.Fallible }, rain: true, seed: 9, "COOP rain",
        new[] { Role.Driver, Role.Chief });
    Check(coWet.Finished[0], $"co-op in the rain finishes (P{coWet.Pos[0]}, {coWet.Stops[0]} stops)");
    var alone = Race(UndercutMode.Coop, 0, new[] { Skill.Flawless, Skill.Flawless }, rain: false, seed: 8, "COOP driver alone",
        new[] { Role.Driver, Role.Idle });
    Check(alone.Stops[0] == 0, "co-op: the driver's own Yellow doesn't call a stop");
}

// The circuit picker.
{
    var clock = 0.0;
    var game = new UndercutGame(clockMs: () => clock, random: new Random(5));
    var con = new FakeConsole();
    void Frame(JoystickDirection s, Buttons b)
    {
        con.Stick = s;
        con.Buttons = b;
        game.HandleInput(con);
        clock += 1000.0 / 30;
        game.Update();
    }
    Frame(JoystickDirection.None, Buttons.None);
    Frame(JoystickDirection.Right, Buttons.None);
    Frame(JoystickDirection.None, Buttons.None);
    Frame(JoystickDirection.Right, Buttons.None);
    Frame(JoystickDirection.None, Buttons.Green);
    Check(game.Circuit.Name == "NEON QUARTER" && game.Phase == RacePhase.Grid, $"right twice and Green picks the third circuit ({game.Circuit.Name}, {game.Phase})");
}

Console.WriteLine();
foreach (var line in results) Console.WriteLine(line);
Check(Audio.PlayCount("beat") > 0 && Audio.PlayCount("go") > 0 && Audio.PlayCount("coin") > 0, $"races sound the lights and laps (beat {Audio.PlayCount("beat")}, go {Audio.PlayCount("go")}, lap {Audio.PlayCount("coin")})");
Console.WriteLine(failures == 0 ? "\nall ok" : $"\n{failures} FAILED");
return failures == 0 ? 0 : 1;

RaceResult Race(UndercutMode mode, int circuit, Skill[] skills, bool rain, int seed, string? label, Role[]? roles = null)
{
    var clock = 0.0;
    var rng = new Random(seed);
    var game = new UndercutGame(mode, () => clock, new Random(seed), circuit, rain);
    var consoles = skills.Select(_ => new FakeConsole()).ToArray();
    var bots = skills.Select((s, i) => new Bot(s, i, new Random(seed * 31 + i), roles?[i] ?? Role.Solo)).ToArray();
    var display = new RecordingDisplay();
    var offScreen = 0;
    var stopTimes = new float[skills.Length];
    var snaps = 0;
    for (var frame = 0; frame < 30 * 600 && game.State == GameOverState.None; frame++)
    {
        for (var i = 0; i < skills.Length; i++)
        {
            bots[i].Drive(game, consoles[i], frame);
            if (i == 0) game.HandleInput(consoles[i]);
            else game.Handle2PInput(consoles[i]);
            var car = game.Racers[Math.Min(i, game.Racers.Count - 1)];
            if (car.Crew != null) stopTimes[Math.Min(i, game.Racers.Count - 1)] = car.Crew!.Time;
        }
        clock += 1000.0 / 30;
        game.Update();
        if (label != null && Environment.GetEnvironmentVariable("UNDERCUT_TRACE") == label && frame % 150 == 0)
        {
            var r0 = game.Racers[0];
            Console.WriteLine($"  t={frame / 30} {game.Phase} D={r0.D:0} X={r0.X:0.00} V={r0.V:0.0} fuel={r0.Fuel:0.00} wear={r0.Wear:0.00} " +
                              $"box={r0.Box} pit={r0.PitLane} crew={r0.Crew != null} P{(r0.Finished ? r0.FinishPos : 0)} stick={consoles[0].Stick} btn={consoles[0].Buttons}");
        }
        if (frame % 7 == 0 || game.Racers.Any(r => r.Crew != null) && frame % 3 == 0)
        {
            display.Clear();
            game.Draw(display);
            offScreen += display.OffScreen;
            display.OffScreen = 0;
            if (snapDir != null && label != null && (frame % 300 == 0 || game.Racers[0].Crew != null && frame % 45 == 0) && snaps < 40)
                display.SavePng(Path.Combine(snapDir, $"{label.Replace(' ', '-')}-{frame:00000}.png"), snaps++);
        }
    }
    if (offScreen > 0) Check(false, $"{label ?? "race"}: {offScreen} pixels drawn off the screen");
    if (game.State == GameOverState.None) Check(false, $"{label ?? "race"}: never ended (phase {game.Phase}, D {game.Racers[0].D:0})");
    var lightsPerSecond = consoles.Max(c => c.LightWrites) / Math.Max(1, game.RaceTime + 4);
    if (lightsPerSecond > 6) Check(false, $"{label ?? "race"}: {lightsPerSecond:0.0} button-light writes a second");
    return new RaceResult(
        game.Racers.Select(r => r.Finished && r.FinishTime > 0).ToArray(),
        game.Racers.Select(r => r.FinishPos).ToArray(),
        game.Racers.Select(r => r.FinishTime).ToArray(),
        game.Racers.Select(r => r.Stops).ToArray(),
        stopTimes,
        game.Raining,
        game.Rivals.Count(v => v.OnWets),
        game.State,
        game.Rivals.Select(v => v.FinishTime).OrderBy(x => x).ToArray());
}

record RaceResult(bool[] Finished, int[] Pos, float[] Time, int[] Stops, float[] StopTime, bool Rained, int RivalsOnWets, GameOverState State, float[] RivalTimes);

enum Skill { Flawless, Fallible, NeverStops }

/// <summary>Solo does everything; in co-op the driver drives and works the rear guns, the chief runs strategy and the front guns.</summary>
enum Role { Solo, Driver, Chief, Idle }

/// <summary>Drives one car through its controller, the way a player would.</summary>
sealed class Bot
{
    private readonly Skill skill;
    private readonly int id;
    private readonly Random random;
    private readonly Dictionary<Buttons, int> lastTap = new();
    private int lastPush = -10;
    private bool boxed;
    private float wobble;
    private int mistakeUntil = -1, mistakeDir;

    private readonly Role role;

    public Bot(Skill skill, int id, Random random, Role role = Role.Solo)
    {
        this.skill = skill;
        this.id = id;
        this.random = random;
        this.role = role;
    }

    private bool Tap(Buttons b, int frame)
    {
        if (lastTap.TryGetValue(b, out var at) && frame - at < 2) return false;
        lastTap[b] = frame;
        return true;
    }

    public void Drive(UndercutGame game, FakeConsole con, int frame)
    {
        var r = game.Racers[role is Role.Chief or Role.Idle ? 0 : id];
        var c = game.Circuit;
        var stick = JoystickDirection.None;
        var buttons = Buttons.None;
        var drives = role is Role.Solo or Role.Driver;
        var plans = role is Role.Solo or Role.Chief;

        if (role == Role.Idle)
        {
            // An idle chief only ever taps Yellow and Blue, which should do nothing for the driver.
        }
        else if (game.Phase == RacePhase.Over)
        {
            var home = game.Rivals.All(v => v.FinishTime >= 0) || game.RaceTime > r.FinishTime + 60;
            if (home && frame % 4 == 0) buttons = Buttons.Green;
        }
        else if (r.Crew != null)
        {
            var crew = r.Crew;
            for (var i = 0; i < 4; i++)
            {
                if (role == Role.Driver && i < 2 || role == Role.Chief && i >= 2) continue;
                var w = crew.Wheels[i];
                var b = PitCrew.WheelButtons[i];
                if (w.Stage == 0 && (skill == Skill.Flawless || random.NextDouble() < .25) && Tap(b, frame)) buttons |= b;
                if (w.Stage == 2 && w.Penalty <= 0)
                {
                    var early = skill == Skill.Fallible && random.NextDouble() < .04;
                    var centre = Math.Abs(w.Marker - (w.Window + PitCrew.WindowWidth / 2)) < PitCrew.WindowWidth * .35f;
                    if ((centre && (skill == Skill.Flawless || random.NextDouble() < .35) || early) && Tap(b, frame)) buttons |= b;
                }
            }
            var laps = (UndercutGame.Laps * c.Length - r.D) / c.Length;
            var want = game.Wetness > .4f ? Compound.Wet : laps <= 1.6f ? Compound.Soft : laps <= 2.6f ? Compound.Medium : Compound.Hard;
            var needed = Math.Min(1, (UndercutGame.Laps * c.Length - r.D) / Racer.TankUnits + .03f);
            if (frame - lastPush >= 2)
            {
                if (crew.Pick != want && plans)
                {
                    stick = JoystickDirection.Right;
                    lastPush = frame;
                }
                else if (crew.Ready && r.Fuel >= needed && drives)
                {
                    stick = JoystickDirection.Up;
                    lastPush = frame;
                }
            }
        }
        else
        {
            // Look a little ahead and lift if the bend needs more grip than the tires have.
            var grip = r.Wear >= 1 ? .3f : Tires.Grip(r.Tires, game.Wetness) * (1 - .6f * MathF.Pow(r.Wear, 1.5f));
            var curve = Math.Max(Math.Abs(c.CurveAt(r.D)), Math.Abs(c.CurveAt(r.D + r.V * .6f)));
            var margin = skill == Skill.Fallible ? 1.12f : .92f;
            var need = curve *  r.V * r.V * UndercutGame.Drift;
            var throttle = need < 1.5f * grip * margin;
            var brake = need > 1.5f * grip * margin * 1.15f;

            var target = 0f;
            foreach (var v in game.Rivals)
            {
                var gap = RoadView.Gap(r.D, v.D, c.Length);
                if (gap > 0 && gap < 8 && Math.Abs(v.X - r.X) < .55f) target = v.X > 0 ? -.5f : .5f;
            }
            if (skill == Skill.Fallible)
            {
                wobble += ((float)random.NextDouble() - .5f) * .2f;
                wobble = Math.Clamp(wobble, -.4f, .4f);
                target += wobble;
            }
            // The fallible driver now and then runs wide for half a second.
            if (skill == Skill.Fallible && frame > mistakeUntil && random.NextDouble() < .004)
            {
                mistakeUntil = frame + 15;
                mistakeDir = random.Next(2) * 2 - 1;
            }
            if (frame <= mistakeUntil) target = mistakeDir * 1.3f;
            // Steer against the drift the bend is about to apply.
            var drift = c.CurveAt(r.D) *  r.V * r.V * UndercutGame.Drift;
            var aim = target - r.X - drift * .2f;
            if (!drives) aim = 0;
            if (aim > .06f) stick |= JoystickDirection.Right;
            if (aim < -.06f) stick |= JoystickDirection.Left;
            if (throttle && drives) stick |= JoystickDirection.Up;
            if (brake && drives) stick |= JoystickDirection.Down;
            if (r.Battery > .5f && curve < .006f && throttle && drives) buttons |= Buttons.Green;

            // Decide on the approach to the pit entry: stop if the fuel won't last another lap, the
            // tires are past halfway, or it's raining on slicks.
            var remaining = UndercutGame.Laps * c.Length - r.D;
            var pos = c.Mod(r.D);
            var approach = game.Phase == RacePhase.Race && pos >= c.PitIn - 150 && pos < c.PitIn - 20 && remaining > c.Length * .5f;
            var toEntry = c.PitIn - pos;
            var wantStop = skill != Skill.NeverStops && (plans || role == Role.Driver) && approach && !r.PitLane && !r.Box &&
                           (r.Range < Math.Min(remaining, toEntry + c.Length + 40) || r.Wear > .55f && remaining > c.Length * .9f
                            || game.Wetness > .5f && r.Tires != Compound.Wet);
            if (wantStop && !boxed && Tap(Buttons.Yellow, frame))
            {
                buttons |= Buttons.Yellow;
                boxed = true;
            }
            if (r.PitLane) boxed = false;
        }
        con.Stick = stick;
        con.Buttons = buttons;
    }
}

sealed class FakeConsole : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public int LightWrites;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => LightWrites++;
}

/// <summary>A 64 by 64 frame in memory that counts anything drawn outside it.</summary>
sealed class RecordingDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Clear(pixels);
    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color)
    {
        if (x < 0 || y < 0 || x >= 64 || y >= 64) OffScreen++;
        else pixels[x, y] = color;
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => SetPixel(x, y, color);

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        var n = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (var i = 0; i <= n; i++) SetPixel(x0 + (n == 0 ? 0 : (x1 - x0) * i / n), y0 + (n == 0 ? 0 : (y1 - y0) * i / n), color);
    }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
        {
            var edge = i == 0 || j == 0 || i == width - 1 || j == height - 1;
            if (edge || fillColor != null) SetPixel(x + i, y + j, edge ? color : fillColor!.Value);
        }
    }

    /// <summary>Writes the frame as a PNG, each LED as a 6 by 6 block, without System.Drawing's native library.</summary>
    public void SavePng(string path, int index)
    {
        const int s = 6, w = 64 * s;
        var raw = new byte[(w * 3 + 1) * w];
        for (var y = 0; y < w; y++)
        {
            raw[y * (w * 3 + 1)] = 0;
            for (var x = 0; x < w; x++)
            {
                var gap = x % s == s - 1 || y % s == s - 1;
                var c = pixels[x / s, y / s];
                var o = y * (w * 3 + 1) + 1 + x * 3;
                raw[o] = gap ? (byte)(c.R / 3) : c.R;
                raw[o + 1] = gap ? (byte)(c.G / 3) : c.G;
                raw[o + 2] = gap ? (byte)(c.B / 3) : c.B;
            }
        }
        using var file = File.Create(path);
        file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length);
            Array.Reverse(len);
            file.Write(len);
            var t = System.Text.Encoding.ASCII.GetBytes(type);
            file.Write(t);
            file.Write(data);
            var crc = Crc(t.Concat(data).ToArray());
            var cb = BitConverter.GetBytes(crc);
            Array.Reverse(cb);
            file.Write(cb);
        }
        var ihdr = new byte[13];
        var wb = BitConverter.GetBytes(w);
        Array.Reverse(wb);
        Array.Copy(wb, 0, ihdr, 0, 4);
        Array.Copy(wb, 0, ihdr, 4, 4);
        ihdr[8] = 8;
        ihdr[9] = 2;
        Chunk("IHDR", ihdr);
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(raw);
            Chunk("IDAT", ms.ToArray());
        }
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
