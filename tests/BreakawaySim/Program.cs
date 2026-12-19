// Headless checks for Breakaway, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/BreakawaySim -c Release [quick]
// Builds the three tracks, races six computer cars round each in 1P and 2P layouts (nobody may fall
// off on their own, everyone must finish, races should take about two minutes), renders frames as it
// goes to measure the panel's mean brightness (it must stay at or under 22%: the cabinet's supply
// browns out on bright frames) and the time a frame takes, forces a takedown to check the replay
// camera, then plays whole 1P and 2P games through the controllers with a fake clock.
// PNG snapshots go to tests/BreakawaySim/out (or $BREAKAWAY_SNAP).
using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using Breakaway;
using Breakaway.Bits;
using Core;
using Core.Display;
using Core.Sounds;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var quick = args.Contains("quick");
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}
var snapDir = Environment.GetEnvironmentVariable("BREAKAWAY_SNAP")
    ?? (Directory.Exists("tests/BreakawaySim") ? "tests/BreakawaySim/out" : "out");
Directory.CreateDirectory(snapDir);
var renderer = new Renderer();

void SaveRace(Race r, string name, Frame[] frames)
{
    var px = new PixelDisplay();
    if (r.Players == 1)
    {
        renderer.Render(r, 0, frames[0]);
        frames[0].CopyTo(px, 0, false);
    }
    else
    {
        renderer.Render(r, 1, frames[2]);
        frames[2].CopyTo(px, 0, true);
        renderer.Render(r, 0, frames[1]);
        frames[1].CopyTo(px, 32, false);
    }
    px.SavePng(Path.Combine(snapDir, name + ".png"));
}

// ---------- Tracks ----------
foreach (var key in Track.Keys)
{
    var t = Track.Build(key);
    var groups = string.Join(" ", t.Groups.Select(g => g.Side + (g.Tower != null ? "T" : "") + g.N));
    var lowest = t.Segs.Min(s => Math.Min(s.Y0, s.Y1));
    var highest = t.Segs.Max(s => Math.Max(s.Y0, s.Y1));
    var loop = Math.Abs(t.Segs[^1].Y1 - t.Segs[0].Y0) < 0.01;
    Check(loop && t.Len is > 1700 and < 2600, $"{key}: {t.N} slices, lap {t.Len:0} m, closes on itself, deck {lowest:0.0}..{highest:0.0} m, groups {groups}, {t.Blds.Sum(b => b.Count)} roadside props"
        + (key == "island" ? $", sea at {t.SeaY:0.0} m" : ""));
}

// ---------- Bot races on every track, 1P and 2P layouts ----------
var summary = new List<string>();
foreach (var key in Track.Keys)
foreach (var players in new[] { 1, 2 })
foreach (var seed in quick ? new[] { 1 } : new[] { 1, 2 })
{
    var r = new Race(key, players, null, seed);
    var frames = new[] { new Frame(64), new Frame(32), new Frame(32) };
    var bright = new List<double>();
    var ms = new List<double>();
    var sw = new Stopwatch();
    var snaps = key == "island" && players == 1 ? new[] { 150, 400, 950, 1250, 1750, 2600, 5200 } : new[] { 400, 2600, 5200 };
    var fallsBefore = new int[6];
    while (r.Cars.Any(c => !c.Finished) && r.RaceT < 400)
    {
        r.Update(null);
        foreach (var c in r.Cars)
        {
            if (c.Falls == fallsBefore[c.Id]) continue;
            fallsBefore[c.Id] = c.Falls;
            var s = r.T.SegAt(c.D);
            Console.WriteLine($"     fall: {key} {players}P car{c.Id} ({c.Kind.Name}) at slice {s.I} lap {(int)(c.D / r.T.Len) + 1}, x {c.X:0.00} side {c.Side}, speed {c.Speed:0.0}, air {c.AirT:0.00}s, fallL {s.FallL:0.0} fallR {s.FallR:0.0}, group {(s.Grp >= 0 ? r.T.Groups[s.Grp].Side + " " + r.T.Groups[s.Grp].State : "-")}, ramp {s.Ramp} edge {s.Edge} split {s.Split}, spinT {c.SpinT:0.00} hover {c.Hovering}");
        }
        if (r.Frame % 6 == 0)
        {
            sw.Restart();
            double b;
            if (players == 1)
            {
                renderer.Render(r, 0, frames[0]);
                b = frames[0].Brightness();
            }
            else
            {
                renderer.Render(r, 0, frames[1]);
                renderer.Render(r, 1, frames[2]);
                b = (frames[1].Brightness() + frames[2].Brightness()) / 2;
            }
            ms.Add(sw.Elapsed.TotalMilliseconds);
            bright.Add(b);
        }
        if (seed == 1 && snaps.Contains(r.Frame)) SaveRace(r, $"{key}-{players}p-{r.Frame:00000}", frames);
    }
    var falls = r.Cars.Sum(c => c.Falls);
    var wreckFalls = r.Cars.Sum(c => c.WreckFalls);
    var wrecks = r.Cars.Sum(c => c.Wrecks);
    var tds = r.Cars.Sum(c => c.Takedowns);
    var win = r.Cars.Where(c => c.Finished).OrderBy(c => c.FinishPlace).FirstOrDefault();
    var last = r.Cars.Where(c => c.Finished).Select(c => c.FinishT).DefaultIfEmpty(0).Max();
    ms.Sort();
    var mean = bright.Average();
    var line = $"{key,-6} {players}P seed {seed}: falls {falls}, wreck-falls {wreckFalls}, wrecks {wrecks}, takedowns {tds}, winner {win?.FinishT:0.0}s, last {last:0.0}s, brightness mean {mean * 100:0.0}% max {bright.Max() * 100:0.0}%, frame {ms[ms.Count / 2]:0.00} ms (p99 {ms[ms.Count * 99 / 100]:0.00})";
    summary.Add(line);
    Check(r.Cars.All(c => c.Finished), $"{key} {players}P seed {seed}: all six cars finish ({r.Cars.Count(c => c.Finished)}/6)");
    Check(falls == 0, $"{key} {players}P seed {seed}: no computer car falls off on its own ({falls}; {string.Join(",", r.Cars.Where(c => c.Falls > 0).Select(c => $"car{c.Id}x{c.Falls}"))})");
    Check(win != null && win.FinishT is > 80 and < 170, $"{key} {players}P seed {seed}: the race takes about two minutes ({win?.FinishT:0.0}s)");
    Check(mean <= 0.22, $"{key} {players}P seed {seed}: mean brightness {mean * 100:0.0}% is at or under 22%");
}

// ---------- Pick screen, takedown camera and slow motion ----------
{
    var r = new Race("neon", 1, new[] { true }, 7);
    var frames = new[] { new Frame(64), new Frame(32), new Frame(32) };
    CarInput?[] Inp(CarInput i) => new CarInput?[] { i };
    for (var i = 0; i < 30; i++) r.Update(Inp(default));
    SaveRace(r, "pick-car", frames);
    r.Update(Inp(new CarInput { Steer = 1 }));
    r.Update(Inp(default));
    var kind = r.Cars[0].Kind.Name;
    r.Update(Inp(new CarInput { Drift = true }));
    r.Update(Inp(default));
    for (var i = 0; i < 20; i++) r.Update(Inp(default));
    SaveRace(r, "pick-power", frames);
    r.Update(Inp(new CarInput { Steer = -1 }));
    r.Update(Inp(default));
    var power = r.Cars[0].Pw.Name;
    r.Update(Inp(new CarInput { Power = true }));
    Check(r.Phase == RacePhase.Count && kind == "TANK" && power == "HOVER", $"the pick screen browses and chooses a car and a power-up ({kind}, {power}, now {r.Phase})");
    while (r.Phase != RacePhase.Race) r.Update(Inp(default));
    for (var i = 0; i < 240; i++) r.Update(Inp(default));
    var me = r.Cars[0];
    var victim = r.Cars.Where(c => c != me && c.Crash <= 0 && c.Falling <= 0).OrderBy(c => Math.Abs(c.D - me.D)).First();
    victim.D = me.D + 5;
    victim.X = me.X;
    victim.Inv = 0;
    me.SetKind(me.Ki, 2); // shock
    me.Pc = 1;
    r.Update(Inp(new CarInput { Power = true }));
    Check(victim.Crash > 0 && me.Takedowns == 1 && r.TCam != null && r.Slow > 0, $"a shock ring next to a car wrecks it, scores a takedown and cuts to the slow-motion replay (tcam {(r.TCam != null)}, slow {r.Slow:0.00})");
    for (var i = 0; i < 12; i++) r.Update(Inp(default));
    SaveRace(r, "takedown-cam", frames);
    while (r.TCam != null) r.Update(Inp(default));
    Check(me.Inv > 0, "the replay ends and hands the car back, briefly untouchable");
}

// ---------- Ticks follow the clock ----------
{
    double clock = 0;
    var game = new BreakawayGame(BreakawayMode.Solo, () => clock, new Random(1));
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// ---------- Whole games through the controllers ----------
var drawMs = new List<double>();
var gameBright = new List<double>();
foreach (var (mode, seed, setup) in new[] { (BreakawayMode.Solo, 21, ""), (BreakawayMode.Solo, 22, "R R"), (BreakawayMode.Versus, 23, "L"), (BreakawayMode.Versus, 24, "") })
{
    var clock = 0.0;
    var game = new BreakawayGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, setup, new Random(seed + 100)), new Pilot(game, 1, "", new Random(seed + 200)) };
    var display = new CheckingDisplay();
    var frames = 0;
    var seen = new HashSet<string>();
    var sw = new Stopwatch();
    var name = $"{mode} seed {seed}{(setup.Length > 0 ? " [" + setup + "]" : "")}";
    var slowSeen = false;
    while (game.State == GameOverState.None && frames < 30 * 60 * 8)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        sw.Restart();
        game.Draw(display);
        drawMs.Add(sw.Elapsed.TotalMilliseconds);
        frames++;
        if (game.Phase == BreakawayPhase.Racing && game.Race!.Phase == RacePhase.Race)
            gameBright.Add(mode == BreakawayMode.Solo ? game.SeatFrame(0).Brightness() : (game.SeatFrame(0).Brightness() + game.SeatFrame(1).Brightness()) / 2);
        slowSeen |= game.Race is { Slow: > 0 };
        var tag = game.Phase switch
        {
            BreakawayPhase.Title => frames == 12 ? "title" : null,
            BreakawayPhase.Racing when game.Race!.Phase == RacePhase.Pick => game.Race.Pick[0]?.Stage == 0 ? "pick" : null,
            BreakawayPhase.Racing when game.Race!.Phase == RacePhase.Count => "count",
            BreakawayPhase.Racing when game.Race!.RaceT is > 40 and < 40.05 => "race40",
            BreakawayPhase.Racing when game.Race!.TCam != null => "replay",
            BreakawayPhase.Results => game.Ticks % 200 == 100 || frames % 90 == 45 ? "results" : null,
            _ => null,
        };
        if (tag != null && seed % 2 == 1 && seen.Add(tag))
        {
            var px = new PixelDisplay();
            game.Draw(px);
            px.SavePng(Path.Combine(snapDir, $"game-{mode}-{seed}-{tag}.png"));
        }
    }
    var me = game.Race!.Cars[0];
    Console.WriteLine($"     {name}: {game.State} after {frames * 35 / 1000.0 / 60:0.0} min on {Track.Names[game.TrackIndex]}, P1 place {game.PlaceOf(me)} kind {me.Kind.Name} power {me.Pw.Name}, takedowns {me.Takedowns}, wrecked {me.Wrecks}, score {game.FinalScore}{(slowSeen ? ", slow motion seen" : "")}");
    if (mode == BreakawayMode.Solo)
    {
        Check(game.State == GameOverState.EndOfGame, $"{name}: the race is run and the game ends ({game.State})");
        var expect = BreakawayGame.Score(game.PlaceOf(me), me.Takedowns, me.FinishT);
        Check(game.FinalScore > 0 && game.FinalScore == expect && game.HighScoreKey == "breakaway-1p", $"{name}: the score goes to the table ({game.FinalScore} = {expect})");
    }
    else
    {
        Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins or GameOverState.Draw, $"{name}: the match ends with a result ({game.State})");
        Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
}
drawMs.Sort();
Console.WriteLine($"     drawing a game frame on this machine: median {drawMs[drawMs.Count / 2]:0.00} ms, 99th percentile {drawMs[drawMs.Count * 99 / 100]:0.00} ms");
Check(gameBright.Average() <= 0.22, $"games through the controllers: mean race brightness {gameBright.Average() * 100:0.0}%");
Check(Audio.PlayCount("beat") > 0 && Audio.PlayCount("go") > 0 && Audio.PlayCount("score") > 0,
    $"races sound the countdown and the finish (beat {Audio.PlayCount("beat")}, go {Audio.PlayCount("go")}, finish {Audio.PlayCount("score")}); also: " +
    string.Join(", ", Audio.PlayCounts.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value}")));

Console.WriteLine("\nBot races:");
foreach (var s in summary) Console.WriteLine("  " + s);
Console.WriteLine($"Snapshots in {Path.GetFullPath(snapDir)}");
Check(Core.Sounds.Audio.PlayCount("breakaway neon") > 0, "music: breakaway neon plays");
Check(Core.Sounds.Audio.PlayCount("breakaway storm") > 0, "music: breakaway storm plays");
Check(Core.Sounds.Audio.PlayCount("breakaway island") > 0, "music: breakaway island plays");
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
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }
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
/// Plays one seat through its controller: on the title screen it works through <c>setup</c> (L/R
/// pushes, a space to wait) then presses Green; on the pick screen it browses once and taps Red twice;
/// while racing the computer driver decides and this turns that into a digital stick and buttons;
/// on the results it presses Green.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly BreakawayGame game;
    private readonly int seat;
    private readonly Random rng;
    private string setup;
    private int frame, setupWait;
    private CarInput last;

    public Pilot(BreakawayGame game, int seat, string setup, Random rng)
    {
        this.game = game;
        this.seat = seat;
        this.setup = setup;
        this.rng = rng;
    }

    private Car? Me => game.Race is { } r && seat < r.Players ? r.Cars[seat] : null;

    public JoystickDirection ReadJoystick()
    {
        frame++;
        if (game.Phase == BreakawayPhase.Title)
        {
            if (setup.Length == 0 || ++setupWait % 3 != 0) return JoystickDirection.None;
            var c = setup[0];
            setup = setup[1..];
            return c switch { 'L' => JoystickDirection.Left, 'R' => JoystickDirection.Right, _ => JoystickDirection.None };
        }
        if (game.Phase != BreakawayPhase.Racing || Me is not { } me) return JoystickDirection.None;
        var race = game.Race!;
        if (race.Phase == RacePhase.Pick) return frame % 12 == 5 && rng.Next(3) == 0 ? JoystickDirection.Right : JoystickDirection.None;
        if (race.Phase != RacePhase.Race || me.Finished) { last = default; return JoystickDirection.None; }
        last = race.BotInput(me);
        // A person on a digital stick: full lock for a big correction, a tap now and then for a small one.
        var s = last.Steer;
        var push = Math.Abs(s) > .3 || Math.Abs(s) > .08 && frame % 3 == 0;
        return !push ? JoystickDirection.None : s > 0 ? JoystickDirection.Right : JoystickDirection.Left;
    }

    public Buttons ReadButtons()
    {
        switch (game.Phase)
        {
            case BreakawayPhase.Title:
            case BreakawayPhase.Results:
                return setup.Length == 0 && frame % 8 == 0 ? Buttons.Green : Buttons.None;
        }
        var race = game.Race!;
        if (race.Phase == RacePhase.Pick) return frame % 30 == 20 ? Buttons.Red : Buttons.None;
        var b = Buttons.None;
        if (last.Boost || Me is { Nitro: >= 0.9 }) b |= Buttons.Yellow;
        if (last.Power) b |= Buttons.Blue;
        return b;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
