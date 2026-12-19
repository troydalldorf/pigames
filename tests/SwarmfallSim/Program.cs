// Headless checks for Swarmfall, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/SwarmfallSim [games]
// Checks pieces directly, then plays whole games in every mode with a computer pilot on each
// controller (player 2's stick turned round, as on the box), and fails loudly if anything
// throws, draws off the screen, stalls, or never ends. SWARMFALL_SNAP=<folder> saves frames.
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using Swarmfall;
using Swarmfall.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 3;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Bunkers chip away where they're hit, and only there.
{
    var b = new Bunkers();
    b.Add(10, 40, 0);
    var full = b.Count;
    Check(b.Hit(10, 40) && b.Count < full, $"a shot chips a bunker ({full} -> {b.Count} pixels)");
    Check(!b.Hit(30, 30), "a shot in empty space hits nothing");
    b.Rebuild(0);
    Check(b.Count == full, "a patch rebuilds it");
}

// The boss: segments shield the core; breaking the ones in front opens it up.
{
    var boss = new Boss(5, middle: false);
    var core = boss.CoreRect;
    var shotX = core.X + 2;
    var frontY = boss.Top + boss.Height - 1;
    var first = boss.Hit(shotX, frontY);
    Check(first == Boss.HitResult.Segment, $"a shot from below hits the front segment first ({first})");
    var broke = Boss.HitResult.Segment;
    for (var i = 0; i < 10 && broke != Boss.HitResult.SegmentBroken; i++) broke = boss.Hit(shotX, frontY);
    var next = boss.Hit(shotX, frontY - 4);
    Check(broke == Boss.HitResult.SegmentBroken && next == Boss.HitResult.Core, $"once that segment breaks, shots reach the core ({next})");
    var side = boss.Hit(boss.Left + 2, frontY - 4);
    Check(side == Boss.HitResult.Armour, $"the carapace away from the core just absorbs shots ({side})");
    var hp = boss.CoreHp;
    while (boss.Hit(shotX, frontY - 4) != Boss.HitResult.Killed) { }
    Check(boss.Dead && hp > 20, $"the core takes {hp} hits to kill");
    var middle = new Boss(5, middle: true);
    Check(middle.Segments.Count(s => s.Facing < 0) == 8 && middle.Segments.Count(s => s.Facing > 0) == 8, "in 2P it has a row of segments facing each player");
}

// Speed: steps follow the clock, not the frame count.
{
    double clock = 0;
    var game = new SwarmfallGame(SwarmfallMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Steps;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Steps - at33 * 2) <= 2, $"steps follow the clock ({at33}, then {game.Steps - at33})");
}

// Nova: discharges as radial lightning from the ship, with a bolt to each enemy it kills; it all fades.
{
    double clock = 0;
    var game = new SwarmfallGame(SwarmfallMode.Solo, () => clock, new Random(3));
    var display = new CheckingDisplay();
    void Steps(int n) { for (var i = 0; i < n; i++) { clock += 1000.0 / 30; game.Update(); display.Clear(); game.Draw(display); } }
    var ship = game.Ships[0];
    ship.Invulnerable = 10000; // the test only watches the nova
    while (game.Enemies.Count == 0 || game.Steps < 60) Steps(1);
    Steps(60); // past the wave banner
    // Bring three enemies down near the ship, as divers would.
    foreach (var (e, i) in game.Enemies.Take(3).Select((e, i) => (e, i)))
    {
        e.State = EnemyState.Free; e.Vx = 0; e.Vy = 0;
        e.X = 14 + i * 14; e.Y = 40;
    }
    ship.Nova = Ship.NovaCharge;
    ship.PendingNova = true;
    var kills = game.Kills;
    var most = 0;
    for (var i = 0; i < 30; i++) { Steps(1); most = Math.Max(most, game.NovaLightning); }
    Check(game.Kills > kills && most >= 2, $"nova discharges as lightning ({game.Kills - kills} kills, up to {most} bolts at once)");
    Steps(30);
    Check(game.NovaLightning == 0, "nova lightning fades");
    Check(display.OffScreen == 0, "nova lightning draws on screen");
}

// Whole games.
var snapDir = Environment.GetEnvironmentVariable("SWARMFALL_SNAP");
var runs = new List<(SwarmfallMode Mode, int Start, int Seed)>();
for (var i = 0; i < games; i++) runs.Add((SwarmfallMode.Solo, 1, i));
runs.Add((SwarmfallMode.Solo, 5, 50));        // Straight into the Hive Mother.
runs.Add((SwarmfallMode.Coop, 1, 60));
runs.Add((SwarmfallMode.Coop, 5, 61));
runs.Add((SwarmfallMode.Versus, 1, 70));
runs.Add((SwarmfallMode.Versus, 1, 71));
var bosses = 0;
var maxWave = 0;
foreach (var (mode, start, seed) in runs)
{
    var clock = 0.0;
    var game = new SwarmfallGame(mode, () => clock, new Random(seed), start);
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100)), new Pilot(game, 1, new Random(seed + 200)) };
    var display = new CheckingDisplay();
    int frames = 0, lastKills = 0, idle = 0, maxEnemies = 0;
    var name = $"{mode} from wave {start}";
    while (game.State == GameOverState.None && frames < 30 * 60 * 25)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        frames++;
        maxEnemies = Math.Max(maxEnemies, game.Enemies.Count);
        if (game.Kills == lastKills) idle++; else idle = 0;
        lastKills = game.Kills;
        if (idle > 30 * 90) break;
        if (snapDir != null && frames % 600 == 0 && frames <= 6000)
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{mode}-{start}-{frames:00000}.ppm"));
        }
    }
    bosses += game.BossesBeaten;
    maxWave = Math.Max(maxWave, game.Wave);
    var score = mode == SwarmfallMode.Coop ? game.TeamScore : game.Ships.Max(s => s.Score);
    Console.WriteLine($"     {name}: {game.State} after {frames * 39 / 1000.0 / 60:0.0} min, wave {game.Wave}, {game.Kills} kills, " +
                      $"bosses {game.BossesBeaten}, score {score}" + (mode == SwarmfallMode.Versus ? $", rounds {game.Wins(0)}-{game.Wins(1)}" : ""));
    var expected = mode == SwarmfallMode.Versus
        ? game.State is GameOverState.Player1Wins or GameOverState.Player2Wins
        : game.State == GameOverState.EndOfGame;
    Check(expected, $"{name}: the game ends properly ({game.State})");
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
    Check(idle <= 30 * 90, $"{name}: kills never stop for 90 seconds");
    Check(maxEnemies <= 40, $"{name}: the swarm never balloons ({maxEnemies} enemies at most)");
    Check(game.FinalScore == (mode == SwarmfallMode.Versus ? 0 : score), $"{name}: the right score goes to the high-score table");
}
Check(maxWave >= 3, $"pilots get past the first waves (best wave {maxWave})");
Check(bosses >= 1, $"the Hive Mother can be beaten ({bosses} beaten)");
Check(Audio.PlayCount("shoot") > 0, "firing makes a sound");
Check(Audio.PlayCount("die") > 0, "losing a ship makes a sound");

Check(Core.Sounds.Audio.PlayCount("swarmfall waves") > 0, "music: swarmfall waves plays");
Check(Core.Sounds.Audio.PlayCount("swarmfall boss") > 0, "music: swarmfall boss plays");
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
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            if (fillColor != null || i == 0 || j == 0 || i == width - 1 || j == height - 1)
                SetPixel(x + i, y + j, fillColor != null && i > 0 && j > 0 && i < width - 1 && j < height - 1 ? fillColor.Value : color);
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
/// Flies one ship like a decent player: lines up under the nearest enemy (or the boss's core),
/// sidesteps shots heading its way, holds fire, and uses the nova and shield now and then.
/// Player 2's stick is turned round by the game, so this pushes the opposite way for them.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly SwarmfallGame game;
    private readonly int id;
    private readonly Random random;
    private int frame;
    private float aimX = 30;

    public Pilot(SwarmfallGame game, int id, Random random)
    {
        this.game = game;
        this.id = id;
        this.random = random;
    }

    private Ship? Me => id < game.Ships.Count ? game.Ships[id] : null;

    public JoystickDirection ReadJoystick()
    {
        frame++;
        var me = Me;
        if (me == null || !me.Alive) return JoystickDirection.None;
        if (frame % 8 == 0) aimX = PickAim(me);
        var threat = game.Shots.FirstOrDefault(s => s.Owner < 0 && Math.Abs(s.X - me.CentreX) < 4 &&
                                                    (me.Facing < 0 ? s.Y > me.Y - 14 && s.Y < me.Y : s.Y < me.Y + 16 && s.Y > me.Y));
        var want = threat != null ? (threat.X < me.CentreX ? me.CentreX + 8 : me.CentreX - 8) : aimX;
        var direction = want < me.CentreX - 1 ? -1 : want > me.CentreX + 1 ? 1 : 0;
        if (id == 1) direction = -direction;
        return direction < 0 ? JoystickDirection.Left : direction > 0 ? JoystickDirection.Right : JoystickDirection.None;
    }

    private float PickAim(Ship me)
    {
        var boss = game.CurrentBoss;
        if (boss != null)
        {
            var core = boss.CoreRect;
            return core.X + 2 + random.Next(6);
        }
        var target = game.Enemies.Where(e => !e.Dead)
            .OrderBy(e => Math.Abs(e.CentreY - me.CentreY) * 0.3f + Math.Abs(e.CentreX - me.CentreX))
            .FirstOrDefault();
        return target?.CentreX + random.Next(-1, 2) ?? 32;
    }

    public Buttons ReadButtons()
    {
        var me = Me;
        if (me == null || !me.Alive) return Buttons.None;
        var buttons = frame % 20 < 17 ? Buttons.Green : Buttons.None;
        var incoming = game.Shots.Count(s => s.Owner < 0 && Math.Abs(s.CentreDistance(me)) < 14);
        if (me.Nova >= Ship.NovaCharge && incoming >= 3 && frame % 4 == 0) buttons |= Buttons.Blue;
        if (me.ShieldCool == 0 && incoming >= 2 && random.NextDouble() < 0.05) buttons |= Buttons.Red;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

static class ShotExtensions
{
    public static float CentreDistance(this Shot s, Ship ship)
    {
        var dx = s.X - ship.CentreX;
        var dy = s.Y - ship.CentreY;
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}
