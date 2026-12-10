// Headless checks for Salvo Rush, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/SalvoRushSim
// Checks the sea rules (placement, firing, sinking, sonar), the computer's gunnery at each level,
// that steps follow the clock, then plays whole matches through the controllers: versus, and
// against the computer at each level (one chosen on the picker). Fails loudly if anything throws,
// draws off the screen, stalls or ends wrongly. SALVO_SNAP=<folder> saves frames as PPM images.
using System.Drawing;
using Core;
using Core.Display;
using SalvoRush;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Placement: the right fleet, on the sea, never touching.
{
    var bad = 0;
    for (var g = 0; g < 400; g++)
    {
        var sea = new SalvoSea(new Random(g));
        var lengths = sea.Ships.Select(s => s.Length).OrderByDescending(l => l).ToArray();
        if (!lengths.SequenceEqual(SalvoSea.FleetLengths)) bad++;
        foreach (var a in sea.Ships)
        foreach (var (x, y) in a.Cells())
        {
            if (!SalvoSea.OnSea(x, y)) bad++;
            for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                if (sea.ShipAt(x + dx, y + dy) is { } b && b != a) bad++;
        }
    }
    Check(bad == 0, $"400 random fleets: 4-3-3-2-2, all on the sea, no two ships touching ({bad} faults)");
}

// Firing and sinking.
{
    var sea = new SalvoSea(new Ship(1, 1, 3, true), new Ship(6, 5, 2, false));
    Check(sea.Fire(0, 0, out _) == FireResult.Miss && sea[0, 0] == Cell.Miss, "fire: open water is a miss");
    Check(sea.Fire(0, 0, out _) == FireResult.Wasted && sea.ShotsFired == 1, "fire: the same cell again is wasted and not counted");
    Check(sea.Fire(1, 1, out var s1) == FireResult.Hit && s1!.Length == 3 && !s1.Sunk, "fire: a ship cell is a hit");
    sea.Fire(2, 1, out _);
    var cleared = new List<(int X, int Y)>();
    Check(sea.Fire(3, 1, out var s2, cleared) == FireResult.Sunk && s2!.Sunk, "fire: the last cell of a ship sinks it");
    Check(cleared.Count == 11 && sea[4, 2] == Cell.Clear && sea[0, 2] == Cell.Clear && !cleared.Contains((0, 0)),
        $"sinking clears the water round the ship, not cells already shot ({cleared.Count} cleared)");
    Check(sea.Fire(4, 1, out _) == FireResult.Wasted, "fire: cleared water can't be fired at");
    Check(!sea.AllSunk && sea.ShipsLeft == 1, "one ship left afloat");
    sea.Fire(6, 5, out _);
    Check(sea.Fire(6, 6, out _) == FireResult.Sunk && sea.AllSunk && sea.HitsTaken == 5, "all sunk once every ship cell is hit");
}

// Sonar.
{
    var sea = new SalvoSea(new Ship(1, 1, 3, true), new Ship(6, 5, 2, false));
    Check(sea.Sonar(2, 2) == 3, "sonar: counts the ship cells in the 3x3 round it");
    Check(sea.Sonar(6, 6) == 2 && sea.Sonar(0, 0) == 1, "sonar: works at the edge of the sea");
    var cleared = new List<(int X, int Y)>();
    Check(sea.Sonar(8, 1, cleared) == 0 && cleared.Count == 9 && sea[9, 0] == Cell.Clear, "sonar: an empty sweep clears its 3x3");
    Check(sea.Sonar(9, 9, cleared) == 0 && cleared.Count == 13, "sonar: an empty sweep in a corner clears only what's on the sea");
}

// The computer's gunnery: shots to sink a whole fleet, with no clock.
var avg = new Dictionary<string, double>();
{
    int Clear(Func<SalvoSea, (int, int)> choose, int seed)
    {
        var sea = new SalvoSea(new Random(seed));
        var shots = 0;
        while (!sea.AllSunk && shots < 200)
        {
            var (x, y) = choose(sea);
            if (sea.Fire(x, y, out _) != FireResult.Wasted) shots++;
            else shots += 1000;   // A wasted choice is a bug.
        }
        return shots;
    }
    const int games = 60;
    var rnd = new Random(5);
    avg["random"] = Enumerable.Range(0, games).Average(g => (double)Clear(sea =>
    {
        var open = Enumerable.Range(0, 100).Where(i => sea.CanFireAt(i % 10, i / 10)).ToList();
        var i = open[rnd.Next(open.Count)];
        return (i % 10, i / 10);
    }, g));
    foreach (var level in Enum.GetValues<SalvoLevel>())
    {
        var ai = new SalvoAi(level, new Random(9));
        avg[level.ToString()] = Enumerable.Range(0, games).Average(g => (double)Clear(ai.ChooseTarget, g));
    }
    Console.WriteLine($"     shots to sink a fleet: random {avg["random"]:0.0}, easy {avg["Easy"]:0.0}, normal {avg["Normal"]:0.0}, hard {avg["Hard"]:0.0}");
    Check(avg["Easy"] < avg["random"] - 5 && avg["Normal"] < avg["Easy"] - 5 && avg["Hard"] <= avg["Normal"] + 1,
        "the computer gets sharper with each level, and even Easy beats random fire");
    Check(avg["Hard"] < 55, $"hard sinks a fleet in well under 60 shots ({avg["Hard"]:0.0})");

    // Hard's sonar: pings only while hunting, over open water, and its soundings help.
    var hard = new SalvoAi(SalvoLevel.Hard, new Random(1));
    var sea = new SalvoSea(new Random(3));
    var spot = hard.SonarSpot(sea);
    Check(spot != null && spot.Value.X is >= 1 and <= 8 && spot.Value.Y is >= 1 and <= 8, "hard: picks somewhere to ping on an untouched sea");
    var ship = sea.Ships[0];
    sea.Fire(ship.X, ship.Y, out _);
    Check(hard.SonarSpot(sea) == null, "hard: doesn't ping while it has a ship to finish");
    Check(new SalvoAi(SalvoLevel.Normal).SonarSpot(new SalvoSea(new Random(4))) == null, "only Hard uses sonar");

    var watch = System.Diagnostics.Stopwatch.StartNew();
    for (var i = 0; i < 50; i++) hard.ChooseTarget(new SalvoSea(new Random(i)));
    Check(watch.ElapsedMilliseconds < 500, $"aiming is quick ({watch.ElapsedMilliseconds} ms for 50)");
}

// Speed: steps follow the clock, not the frame count.
{
    double clock = 0;
    var game = new SalvoRushGame(SalvoMode.Versus, clockMs: () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Steps;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Steps - at33 * 2) <= 2, $"steps follow the clock ({at33}, then {game.Steps - at33})");
}

// Reload and sonar timing through the controller.
{
    double clock = 0;
    var game = new SalvoRushGame(SalvoMode.Versus, clockMs: () => clock, random: new Random(1));
    var pad = new ScriptPad();
    var idle = new ScriptPad();
    void Frame() { clock += 1000.0 / 30; game.HandleInput(pad); game.Handle2PInput(idle); game.Update(); }
    while (game.Phase != SalvoPhase.Play) Frame();
    pad.Buttons = Buttons.Red; Frame(); pad.Buttons = Buttons.None; Frame();
    Check(game.ShotsFired(1) == 1 && !game.CanFire(1), "red fires, then the gun is reloading");
    pad.Buttons = Buttons.Red; Frame(); pad.Buttons = Buttons.None; Frame();
    Check(game.ShotsFired(1) == 1, "red while reloading does nothing");
    for (var i = 0; i < SalvoRushGame.ReloadSteps; i++) Frame();
    Check(game.CanFire(1), "the gun is ready again after 0.8 s");
    pad.Buttons = Buttons.Red; Frame(); pad.Buttons = Buttons.None; Frame();
    Check(game.ShotsFired(1) == 1, "firing at a cell already shot is refused, and costs no reload");
    pad.Stick = JoystickDirection.Right; Frame(); pad.Stick = JoystickDirection.None; Frame();
    Check(game.Cursor(1) == (5, 5), "the stick moves the crosshair a cell");
    pad.Buttons = Buttons.Blue; Frame(); pad.Buttons = Buttons.None; Frame();
    Check(!game.SonarReady(1) && pad.LastLights.Blue == false, "blue pings the sonar, which goes dark to recharge");
    Check(pad.LastLights.Red, "red is lit when the gun is ready");
    Check(idle.Reads > 0, "in versus both controllers are read");
}

// Whole matches through the controllers.
var snapDir = Environment.GetEnvironmentVariable("SALVO_SNAP");
var runs = new (SalvoMode Mode, SalvoLevel? Level, bool Picker)[]
{
    (SalvoMode.Versus, null, false),
    (SalvoMode.VsComputer, SalvoLevel.Easy, true),
    (SalvoMode.VsComputer, SalvoLevel.Normal, false),
    (SalvoMode.VsComputer, SalvoLevel.Hard, true),
    (SalvoMode.Versus, null, false),
};
var cpuWins = new Dictionary<SalvoLevel, int>();
for (var run = 0; run < runs.Length; run++)
{
    var (mode, level, usePicker) = runs[run];
    var clock = 0.0;
    var game = new SalvoRushGame(mode, usePicker ? null : level, () => clock, new Random(run));
    var pilots = new[] { null!, new Autopilot(game, 1, new Random(run + 10), (int)(level ?? 0)), new Autopilot(game, 2, new Random(run + 20), 0) };
    var display = new CheckingDisplay();
    int frames = 0, lastShots = 0, idle = 0, rounds = 0;
    var tag = $"{run + 1}-{mode}{(level != null ? "-" + level : "")}";
    var lastPhase = game.Phase;
    while (game.State == GameOverState.None && frames < 30 * 60 * 20)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[1]);
        game.Handle2PInput(pilots[2]);
        game.Update();
        game.Draw(display);
        frames++;
        rounds = Math.Max(rounds, game.Round);
        var shots = game.ShotsFired(1) + game.ShotsFired(2);
        if (shots == lastShots && game.Phase == SalvoPhase.Play) idle++; else idle = 0;
        lastShots = shots;
        if (idle > 30 * 20)
        {
            Console.WriteLine($"     STALL: phase {game.Phase}, cursors {game.Cursor(1)} {game.Cursor(2)}");
            break;
        }
        var phaseChanged = game.Phase != lastPhase;
        lastPhase = game.Phase;
        if (snapDir != null && (frames % 150 == 0 || phaseChanged || frames == 5 || game.Phase == SalvoPhase.RoundOver && frames % 10 == 0))
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{tag}-{frames:00000}-{game.Phase}.ppm"));
        }
    }
    Console.WriteLine($"     match {tag}{(usePicker ? " (picked)" : "")}: {game.State} after {frames / 30.0 / 60:0.0} min, " +
                      $"{rounds} round(s), wins {game.Wins(1)}-{game.Wins(2)}, shots {game.ShotsFired(1)}/{game.ShotsFired(2)}");
    if (level != null) Check(game.Level == level, $"match {tag}: plays the level that was picked");
    var expected = game.MatchWinner == 1 ? GameOverState.Player1Wins : GameOverState.Player2Wins;
    Check(game.MatchWinner != 0 && game.State == expected, $"match {tag}: ends with the right winner once someone has 2 rounds");
    Check(display.OffScreen == 0, $"match {tag}: nothing drawn off screen ({display.OffScreen})");
    Check(idle <= 30 * 20, $"match {tag}: never stalls");
    Check(pilots[1].Presses > 0 && (mode == SalvoMode.VsComputer ? pilots[2].Reads == 0 : pilots[2].Presses > 0),
        $"match {tag}: humans played through their controllers{(mode == SalvoMode.VsComputer ? "; the computer's seat is never read" : "")}");
    if (level != null) cpuWins[level.Value] = game.MatchWinner == 2 ? 1 : 0;
}

// Balance against a quick, sensible player (hunts round its hits, fires as soon as it can).
{
    foreach (var level in Enum.GetValues<SalvoLevel>())
    {
        var won = 0;
        const int matches = 6;
        for (var m = 0; m < matches; m++)
        {
            var clock = 0.0;
            var game = new SalvoRushGame(SalvoMode.VsComputer, level, () => clock, new Random(100 + m));
            var pilot = new Autopilot(game, 1, new Random(200 + m), 0);
            var none = new Autopilot(game, 2, new Random(1), 0);
            for (var f = 0; f < 30 * 60 * 20 && game.State == GameOverState.None; f++)
            {
                clock += 34;
                game.HandleInput(pilot);
                game.Handle2PInput(none);
                game.Update();
            }
            if (game.MatchWinner == 2) won++;
        }
        Console.WriteLine($"     {level}: the computer won {won} of {matches} against the autopilot");
        if (level == SalvoLevel.Easy) Check(won <= 2, "easy is beatable");
        if (level == SalvoLevel.Hard) Check(won >= 3, "hard beats a quick, sensible player at least half the time");
    }
}

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class ScriptPad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public int Reads;
    public (bool Red, bool Green, bool Blue, bool Yellow) LastLights;
    public JoystickDirection ReadJoystick() { Reads++; return Stick; }
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => LastLights = (red, green, blue, yellow);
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
    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            SetPixel(x0, y0, color);
            if (x0 == x1 && y0 == y1) break;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            if (fillColor != null || i == 0 || j == 0 || i == width - 1 || j == height - 1)
                SetPixel(x + i, y + j, fillColor ?? color);
    }

    /// <summary>Saves as a PPM, each LED an 8x8 square with a dark gap, like the panel.</summary>
    public void Save(string path)
    {
        using var f = File.Create(path);
        f.Write(System.Text.Encoding.ASCII.GetBytes("P6 512 512 255\n"));
        for (var y = 0; y < 512; y++)
        for (var x = 0; x < 512; x++)
        {
            var gap = x % 8 == 7 || y % 8 == 7;
            var c = gap ? Color.FromArgb(9, 9, 11) : pixels[x / 8, y / 8];
            if (!gap && c.R + c.G + c.B == 0) c = Color.FromArgb(20, 20, 25);
            f.WriteByte(c.R); f.WriteByte(c.G); f.WriteByte(c.B);
        }
    }
}

/// <summary>
/// Plays one seat like a quick, sensible person: on the picker, moves to its level and presses Red;
/// in play, picks a cell next to an open hit if there is one (else a random open cell), walks the
/// crosshair there and fires as soon as the gun is ready; pings the sonar now and then. Holds each
/// input for two frames and lets go for two. It reads only what a player can see.
/// </summary>
class Autopilot : IPlayerConsole
{
    private readonly SalvoRushGame game;
    private readonly int player;
    private readonly Random random;
    private readonly int wantPick;
    private (int X, int Y)? target;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    public int Presses, Reads;

    public Autopilot(SalvoRushGame game, int player, Random random, int wantPick)
    {
        this.game = game;
        this.player = player;
        this.random = random;
        this.wantPick = wantPick;
    }

    public JoystickDirection ReadJoystick()
    {
        Reads++;
        frame++;
        if (frame % 4 == 0) Decide();
        else if (frame % 4 == 2) { stick = JoystickDirection.None; buttons = Buttons.None; }
        return stick;
    }

    public Buttons ReadButtons() => buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private void Decide()
    {
        stick = JoystickDirection.None;
        buttons = Buttons.None;
        if (game.CanPick(player))
        {
            if (game.PickIndex < wantPick) stick = JoystickDirection.Down;
            else if (game.PickIndex > wantPick) stick = JoystickDirection.Up;
            else { buttons = Buttons.Red; Presses++; }
            return;
        }
        if (game.Phase != SalvoPhase.Play) { target = null; return; }
        var sea = game.Target(player);
        if (target is { } t && !sea.CanFireAt(t.X, t.Y)) target = null;
        if (target == null)
        {
            var near = new List<(int, int)>();
            foreach (var (hx, hy) in SalvoAi.OpenHits(sea))
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (sea.CanFireAt(hx + dx, hy + dy)) near.Add((hx + dx, hy + dy));
            if (near.Count > 0) target = near[random.Next(near.Count)];
            else
            {
                var open = Enumerable.Range(0, 100).Where(i => sea.CanFireAt(i % 10, i / 10)).ToList();
                if (open.Count == 0) return;
                var i = open[random.Next(open.Count)];
                target = (i % 10, i / 10);
            }
        }
        var (cx, cy) = game.Cursor(player);
        var (tx, ty) = target.Value;
        if (cx != tx || cy != ty)
        {
            var s = JoystickDirection.None;
            if (cx < tx) s |= JoystickDirection.Right; else if (cx > tx) s |= JoystickDirection.Left;
            if (cy < ty) s |= JoystickDirection.Down; else if (cy > ty) s |= JoystickDirection.Up;
            stick = s;
            return;
        }
        if (game.SonarReady(player) && random.NextDouble() < 0.15) { buttons = Buttons.Blue; Presses++; return; }
        if (game.CanFire(player) && !game.ShellInFlight(player)) { buttons = Buttons.Red; Presses++; }
    }
}
