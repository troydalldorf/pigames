// Headless checks for Kartwheel, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/KartwheelSim [quick]
// Builds every track and checks its road, tests the driving and every item directly, races eight
// computer karts round every track (each must finish, nobody may sit stuck, laps must land in a
// sensible band), then plays whole games of every mode through the controllers, failing loudly if
// anything throws, draws off the screen, or never ends. KARTWHEEL_SNAP=<dir> saves PNG frames.
using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Core.Sounds;
using Kartwheel;
using Kartwheel.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var quick = args.Contains("quick");
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}
var home = Path.Combine(Path.GetTempPath(), "kartwheel-sim-" + Environment.ProcessId);
Environment.SetEnvironmentVariable("KARTWHEEL_HOME", home);
var snapDir = Environment.GetEnvironmentVariable("KARTWHEEL_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);

// ---------- Tracks ----------
foreach (var def in Track.All.Append(Track.Bowl))
{
    var sw = Stopwatch.StartNew();
    var t = Track.Get(def);
    var ms = sw.ElapsedMilliseconds;
    var roadOk = Enumerable.Range(0, t.N).All(k => t.SurfaceAt(t.CX[k], t.CY[k]) is Surface.Road or Surface.Pad);
    var slots = def.Arena ? 4 : 8;
    var gridOk = Enumerable.Range(0, slots).All(s => { var g = t.Grid(s); return t.SurfaceAt(g.X, g.Y) is Surface.Road or Surface.Pad or Surface.Kerb; });
    var cratesOk = t.CrateSpots.All(c => t.SurfaceAt(c.X, c.Y) is Surface.Road or Surface.Pad);
    var gridApart = Enumerable.Range(0, slots).SelectMany(a => Enumerable.Range(a + 1, slots - 1 - a).Select(b => (a, b)))
        .All(p => { var (ga, gb) = (t.Grid(p.a), t.Grid(p.b)); return MathF.Sqrt((ga.X - gb.X) * (ga.X - gb.X) + (ga.Y - gb.Y) * (ga.Y - gb.Y)) > 2.9f; });
    Check(roadOk && gridOk && cratesOk && gridApart, $"{def.Name}: centre line, grid and crates all on the road, grid slots apart (built in {ms} ms, {t.Length:0} long, {t.CrateSpots.Count} crates, {t.Decor.Count} props)");
}
Check(Track.Get(Track.Tidewater).ShortcutLine != null && Track.Get(Track.Tidewater).Surf.Any(s => s == Surface.Shortcut), "Tidewater has its causeway shortcut");

if (Environment.GetEnvironmentVariable("KARTWHEEL_TRACE") is { } traceKey)
{
    // Where karts get stuck, and how often items land: KARTWHEEL_TRACE=<track key>.
    var def = Track.All.Append(Track.Bowl).First(d => d.Key == traceKey);
    var r = new Race(def, def.Arena ? RaceKind.Battle : RaceKind.Race, 0, def.Arena ? 4 : 8, 1, 1);
    var still = new int[8];
    while (!r.Over && r.Tick < 60 * 60 * 4)
    {
        r.Step(new KartInput[2]);
        foreach (var k in r.Karts)
        {
            still[k.Id] = r.Started && k.Speed < .05f && !k.Finished && !k.Out ? still[k.Id] + 1 : 0;
            if (still[k.Id] != 120) continue;
            var t = r.Track;
            Console.WriteLine($"  t={r.Tick / 60}s {k.Driver.Name} stuck at ({k.X:0.0},{k.Y:0.0}) ang {k.Ang:0.00} idx {k.Idx} centre ({t.CX[k.Idx]:0},{t.CY[k.Idx]:0}) track ang {t.CA[k.Idx]:0.00} on {t.SurfaceAt(k.X, k.Y)} dist {t.Dist[(int)k.Y * Track.Size + (int)k.X]:0.0}");
        }
        if (r.Tick % 1800 == 0) Console.WriteLine($"  t={r.Tick / 60}s hits {r.Karts.Sum(k => k.Hits)} lanterns {string.Join(",", r.Karts.Select(k => k.Lanterns))} items {string.Join(",", r.Karts.Select(k => k.Item))}");
    }
    Console.WriteLine($"  over {r.Over} at {r.Tick / 60}s");
    return 0;
}

// ---------- Driving and items, directly ----------
KartInput Gas(float steer = 0, bool drift = false, bool item = false) => new() { Gas = true, Steer = steer, Drift = drift, Item = item };
Race Fresh(int bots = 1, RaceKind kind = RaceKind.Race, TrackDef? def = null)
{
    var r = new Race(def ?? Track.Orchard, kind, 1, bots, 1, 3);
    while (!r.Started) r.Step(new KartInput[2]);
    return r;
}
void Put(Race r, Kart k, int idx, float lateral = 0)
{
    var (x, y) = r.Track.Side(idx, lateral);
    k.Place0(x, y, r.Track.CA[idx], idx);
}
{
    var r = new Race(Track.Orchard, RaceKind.Race, 1, 0, 1, 1);
    var me = r.Karts[0];
    while (!r.Started) r.Step(new[] { new KartInput { Gas = r.CountLeft <= 20 }, default });
    Check(me.Boost > 0, "pressing gas as the third light comes on gives a rocket start");
    r = new Race(Track.Orchard, RaceKind.Race, 1, 0, 1, 1);
    me = r.Karts[0];
    while (!r.Started) r.Step(new[] { new KartInput { Gas = r.CountLeft <= 120 }, default });
    Check(me.Stall > 0, "pressing it too early bogs the engine down");

    r = Fresh(0);
    me = r.Karts[0];
    for (var i = 0; i < 90; i++) r.Step(new[] { Gas(), default });
    var top = me.Speed;
    Check(top is > .95f and <= 1.01f, $"flat out on the road reaches top speed ({top:0.00} per tick)");
    // Drifting needs room to circle: the battle bowl is all road.
    r = Fresh(0, RaceKind.Race, Track.Bowl);
    me = r.Karts[0];
    me.Place0(200, 256, -MathF.PI / 2, 0);
    for (var i = 0; i < 60; i++) r.Step(new[] { Gas(), default });
    var level = 0;
    for (var i = 0; i < 160; i++)
    {
        r.Step(new[] { Gas(1, drift: true), default });
        level = Math.Max(level, me.DriftLevel);
    }
    r.Step(new[] { Gas(), default });
    Check(level == 3 && me.Boost > 90, $"a long drift charges to white sparks and boosts on release (level {level}, boost {me.Boost}, speed {me.Speed:0.00})");

    r = Fresh(1);
    me = r.Karts.First(k => k.IsHuman);
    var bot = r.Karts.First(k => !k.IsHuman);
    Put(r, me, 40);
    Put(r, bot, 46);
    me.Item = ItemKind.Fizz;
    for (var i = 0; i < 30; i++) r.Step(new[] { Gas(item: i == 0), default });
    Check(bot.Spin > 0 || bot.Invuln > 0, "a fizz shot spins out the kart ahead");

    r = Fresh(1);
    me = r.Karts.First(k => k.IsHuman);
    bot = r.Karts.First(k => !k.IsHuman);
    Put(r, me, 40);
    Put(r, bot, 46);
    bot.Shield = 400;
    bot.Item = ItemKind.None;
    me.Item = ItemKind.Fizz;
    for (var i = 0; i < 30; i++) r.Step(new[] { Gas(item: i == 0), default });
    Check(bot.Spin == 0 && bot.Shield == 0, "a bubble shield soaks up the hit");

    r = Fresh(1);
    me = r.Karts.First(k => k.IsHuman);
    bot = r.Karts.First(k => !k.IsHuman);
    Put(r, me, 40);
    Put(r, bot, 80);
    r.Step(new[] { Gas(), default });
    me.Item = ItemKind.Wasp;
    var hit = false;
    for (var i = 0; i < 300 && !hit; i++)
    {
        r.Step(new[] { Gas(item: i == 0), default });
        hit = bot.Spin > 0;
    }
    Check(hit, "a homing wasp chases down the kart one place ahead");

    r = Fresh(1);
    me = r.Karts.First(k => k.IsHuman);
    bot = r.Karts.First(k => !k.IsHuman);
    Put(r, me, 120);
    Put(r, bot, 60);
    r.Wasps.Add(new Wasp { X = me.X - 40 * MathF.Cos(me.Ang), Y = me.Y - 40 * MathF.Sin(me.Ang), Ang = me.Ang, Owner = bot, Target = me });
    var dodged = true;
    for (var i = 0; i < 200 && r.Wasps.Count > 0; i++)
    {
        var w = r.Wasps[0];
        var close = (w.X - me.X) * (w.X - me.X) + (w.Y - me.Y) * (w.Y - me.Y) < 90;
        r.Step(new[] { Gas(drift: close), default });
        if (me.Spin > 0) dodged = false;
    }
    Check(dodged && r.Wasps.Count == 0, "a hop timed at the last moment dodges a wasp");

    r = Fresh(1);
    me = r.Karts.First(k => k.IsHuman);
    bot = r.Karts.First(k => !k.IsHuman);
    Put(r, me, 40);
    Put(r, bot, 100);
    r.UpdateRanks();
    me.Item = ItemKind.Blackout;
    r.Step(new[] { Gas(item: true), default });
    Check(bot.Dark > 0 && me.Dark == 0, "a blackout darkens the karts ahead, not your own");

    r = Fresh(1);
    me = r.Karts.First(k => k.IsHuman);
    me.Item = ItemKind.Slick;
    r.Step(new[] { Gas(item: true), default });
    var dropped = r.Slicks.Count == 1;
    Put(r, me, 40);
    me.Speed = .8f;
    r.Slicks.Add(new Slick { X = me.X + MathF.Cos(me.Ang) * 8, Y = me.Y + MathF.Sin(me.Ang) * 8 });
    var spun = false;
    for (var i = 0; i < 60; i++)
    {
        r.Step(new[] { Gas(), default });
        spun |= me.Spin > 0;
    }
    Check(dropped && spun, "an oil slick drops behind you and spins out whoever drives over it");

    r = Fresh(0);
    me = r.Karts[0];
    for (var i = 0; i < 60; i++) r.Step(new[] { Gas(), default });
    var before = me.Speed;
    Put(r, me, 60, r.Track.HalfWidth + 14);
    me.Speed = before;
    for (var i = 0; i < 40; i++) r.Step(new[] { Gas(), default });
    Check(r.Track.SurfaceAt(me.X, me.Y) == Surface.Grass && me.Speed <= .51f && before > .9f, $"grass halves top speed ({before:0.00} to {me.Speed:0.00})");

    // Ice: the kart keeps sliding where it was going.
    r = Fresh(0, def: Track.Frostline);
    me = r.Karts[0];
    for (var i = 0; i < 90; i++) r.Step(new[] { Gas(), default });
    var speedNow = me.Speed;
    Put(r, me, 30);
    me.Speed = speedNow;
    for (var i = 0; i < 12; i++) r.Step(new[] { Gas(1), default });
    Check(Math.Abs(Track.Wrap(me.Ang - me.MoveAng)) > .05f, $"on ice the kart slides ({Track.Wrap(me.Ang - me.MoveAng):0.00} rad between nose and travel)");

    // Battle: hits put lanterns out, and the last kart lit wins.
    r = new Race(Track.Bowl, RaceKind.Battle, 2, 0, 1, 4);
    while (!r.Started) r.Step(new KartInput[2]);
    var victim = r.Karts[1];
    for (var i = 0; i < 3; i++)
    {
        victim.Invuln = 0;
        r.Hit(victim, r.Karts[0]);
    }
    r.Step(new KartInput[2]);
    Check(victim.Out && r.Over && r.Winner == r.Karts[0], "three hits put a kart out of the battle and the other wins");
}

// ---------- Every track, eight computer karts ----------
var allBestLaps = new List<(string, float)>();
foreach (var def in Track.All)
foreach (var seed in quick ? new[] { 1 } : new[] { 1, 2 })
{
    var r = new Race(def, RaceKind.Race, 0, 8, 1, seed);
    var still = new int[8];
    var worstStill = 0;
    var hits = 0;
    var shortcutUsed = false;
    while (!r.Over && r.Tick < 60 * 60 * 5)
    {
        r.Step(new KartInput[2]);
        if (!r.Started) continue;
        foreach (var k in r.Karts)
        {
            still[k.Id] = k.Speed < .05f && !k.Finished ? still[k.Id] + 1 : 0;
            worstStill = Math.Max(worstStill, still[k.Id]);
            if (r.Track.SurfaceAt(k.X, k.Y) == Surface.Shortcut) shortcutUsed = true;
        }
    }
    hits = r.Karts.Sum(k => k.Hits);
    var best = r.Karts.Where(k => k.BestLap > 0).Min(k => k.BestLap) / 60f;
    var winner = r.Karts.First(k => k.Place == 1);
    var raceTime = (winner.FinishTick - r.GoTick) / 60f;
    var finishers = r.Karts.Count(k => k.FinishTick > 0 && k.Lap > Race.Laps);
    allBestLaps.Add((def.Name, best));
    Check(r.Over && r.Karts.All(k => k.Place > 0), $"{def.Name} seed {seed}: the race ends with everyone placed ({finishers}/8 crossed the line, winner {winner.Driver.Name} in {raceTime:0.0}s)");
    Check(best is > 14 and < 50, $"{def.Name} seed {seed}: best lap {best:0.0}s is in the 14-50 s band");
    Check(worstStill < 300, $"{def.Name} seed {seed}: nobody sits stuck for 5 s (longest {worstStill / 60f:0.0}s), {hits} item hits");
    if (def == Track.Tidewater && seed == 1) Check(shortcutUsed, "Tidewater: computer karts take the causeway when the tide is out");
}

// ---------- Ticks follow the clock ----------
{
    double clock = 0;
    var game = new KartwheelGame(KartwheelMode.GrandPrix, () => clock, new Random(1));
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// ---------- Whole games through the controllers ----------
var runs = new List<(KartwheelMode Mode, int Seed, string Setup)>
{
    (KartwheelMode.GrandPrix, 10, ""),
    (KartwheelMode.TimeTrial, 11, ""),
    (KartwheelMode.TimeTrial, 12, "RRRRR"),
    (KartwheelMode.Versus, 13, ""),
    (KartwheelMode.Versus, 14, "LLL D"),
    (KartwheelMode.Battle, 15, ""),
    (KartwheelMode.Battle, 16, "D"),
    (KartwheelMode.Versus, 19, "L"),
};
if (!quick)
{
    runs.Add((KartwheelMode.GrandPrix, 17, "R UU"));
    runs.Add((KartwheelMode.Versus, 18, "LL"));
    runs.Add((KartwheelMode.TimeTrial, 11, ""));
}
var drawMs = new List<double>();
var p1Wins = 0;
var p2Wins = 0;
foreach (var (mode, seed, setup) in runs)
{
    var clock = 0.0;
    var game = new KartwheelGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, setup, new Random(seed + 100)), new Pilot(game, 1, "", new Random(seed + 200)) };
    var display = new CheckingDisplay();
    var frames = 0;
    var snaps = 0;
    var races = new HashSet<Race>();
    var lastPhase = game.Phase;
    var sw = new Stopwatch();
    while (game.State == GameOverState.None && frames < 30 * 60 * 25)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        sw.Restart();
        game.Draw(display);
        drawMs.Add(sw.Elapsed.TotalMilliseconds);
        frames++;
        if (game.Race != null) races.Add(game.Race);
        var newPhase = game.Phase != lastPhase;
        lastPhase = game.Phase;
        if (snapDir != null && (frames == 10 || frames % 450 == 120 && snaps < 8 || newPhase && game.Phase is KartPhase.Results or KartPhase.Final))
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.SavePng(Path.Combine(snapDir, $"{mode}-{seed}-{frames:00000}.png"));
            snaps++;
        }
    }
    var name = $"{mode} {(setup.Length > 0 ? "[" + setup + "] " : "")}seed {seed}";
    var minutes = frames * 39 / 1000.0 / 60;
    var r = game.Race;
    var me = game.KartOf(0);
    var summary = mode switch
    {
        KartwheelMode.GrandPrix => $"{races.Count} races, {game.FinalScore} points, places/spins/tows {string.Join(" ", races.Select(x => x.Karts.First(k => k.Human == 0)).Select(k => $"{k.Place}/{k.Spins}/{k.Tows}"))}",
        KartwheelMode.TimeTrial => $"laps {string.Join(" ", me!.LapTimes.Select(Records.Time))} on {r!.Track.Def.Name}, record {game.NewRecord}",
        KartwheelMode.Battle => $"{races.Count} rounds, {r!.Karts.Count} karts",
        _ => $"{races.Count} race(s) on {string.Join(", ", races.Select(x => x.Track.Def.Name))}, {r!.Karts.Count} karts",
    };
    Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min: {summary}");
    switch (mode)
    {
        case KartwheelMode.GrandPrix:
            Check(game.State == GameOverState.EndOfGame && races.Count == 4, $"{name}: a whole cup is raced and the game ends");
            Check(game.FinalScore > 0, $"{name}: the cup points go to the high-score table ({game.FinalScore}, {game.HighScoreKey})");
            break;
        case KartwheelMode.TimeTrial:
            Check(game.State == GameOverState.EndOfGame && me!.LapTimes.Count == Race.Laps, $"{name}: three laps timed and the game ends");
            Check(Records.BestLap(r!.Track.Def.Key) > 0, $"{name}: the best lap is saved as a ghost");
            break;
        default:
            Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins or GameOverState.Draw, $"{name}: the match ends with a result ({game.State})");
            Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
            if (game.State == GameOverState.Player1Wins) p1Wins++;
            if (game.State == GameOverState.Player2Wins) p2Wins++;
            break;
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
}
Check(p1Wins > 0 && p2Wins > 0, $"both seats win two-player matches ({p1Wins}-{p2Wins}): player 2's controls work the right way round");
drawMs.Sort();
Console.WriteLine($"     drawing a frame on this machine: median {drawMs[drawMs.Count / 2]:0.00} ms, 99th percentile {drawMs[drawMs.Count * 99 / 100]:0.00} ms");
foreach (var (n, b) in allBestLaps.DistinctBy(x => x.Item1)) Console.WriteLine($"     best computer lap: {n,-14} {b:0.0}s");

try { Directory.Delete(home, true); } catch { }
Check(Audio.PlayCount("beat") > 0 && Audio.PlayCount("go") > 0 && Audio.PlayCount("coin") > 0, $"races sound the lights and laps (beat {Audio.PlayCount("beat")}, go {Audio.PlayCount("go")}, lap {Audio.PlayCount("coin")})");

Check(Core.Sounds.Audio.PlayCount("kartwheel sunny") > 0, "music: kartwheel sunny plays");
Check(Core.Sounds.Audio.PlayCount("kartwheel seaside") > 0, "music: kartwheel seaside plays");
Check(Core.Sounds.Audio.PlayCount("kartwheel storm") > 0, "music: kartwheel storm plays");
Check(Core.Sounds.Audio.PlayCount("kartwheel night") > 0, "music: kartwheel night plays");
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

/// <summary>
/// Plays one seat through its controller like a decent person: on the mode screen it works through
/// <c>setup</c> (L/R/U/D stick pushes, a space to wait) then presses Green; while racing, the
/// computer driver decides and this turns that into a digital stick and buttons.
/// Player 2's controller isn't turned round: their half faces them, so left is left for them too.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly KartwheelGame game;
    private readonly int seat;
    private readonly Random rng;
    private string setup;
    private Race? race;
    private KartBot? bot;
    private int frame, setupWait;
    private KartInput last;

    public Pilot(KartwheelGame game, int seat, string setup, Random rng)
    {
        this.game = game;
        this.seat = seat;
        this.setup = setup;
        this.rng = rng;
    }

    public JoystickDirection ReadJoystick()
    {
        frame++;
        if (game.Phase == KartPhase.Select)
        {
            if (setup.Length == 0 || ++setupWait % 3 != 0) return JoystickDirection.None;
            var c = setup[0];
            setup = setup[1..];
            return c switch { 'L' => JoystickDirection.Left, 'R' => JoystickDirection.Right, 'U' => JoystickDirection.Up, 'D' => JoystickDirection.Down, _ => JoystickDirection.None };
        }
        if (game.Phase != KartPhase.Racing || game.Race == null) return JoystickDirection.None;
        if (race != game.Race)
        {
            race = game.Race;
            bot = new KartBot(race, rng);
        }
        var k = game.KartOf(seat);
        if (k == null || !race.Started || k.Finished) { last = default; return JoystickDirection.None; }
        last = bot!.Decide(k);
        // A person on a digital stick: full lock for a big correction, a tap now and then for a small one.
        var s = last.Steer;
        var push = Math.Abs(s) > .3f || Math.Abs(s) > .08f && frame % 3 == 0;
        return !push ? JoystickDirection.None : s > 0 ? JoystickDirection.Right : JoystickDirection.Left;
    }

    public Buttons ReadButtons()
    {
        if (game.Phase != KartPhase.Racing) return setup.Length == 0 && frame % 8 == 0 ? Buttons.Green : Buttons.None;
        var b = Buttons.None;
        if (last.Gas) b |= Buttons.Green;
        if (last.Brake) b |= Buttons.Blue;
        if (last.Item && frame % 2 == 0) b |= Buttons.Yellow;
        // Waiting on the grid: on the gas as the third light comes on, for a rocket start.
        if (game.Race is { Started: false } r && r.CountLeft < 24) b |= Buttons.Green;
        return b;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
