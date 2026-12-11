// Headless checks for Slingwake, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/SlingwakeSim [games]
// Checks the sector table, each rule on a hand-built arena (the rope, throws, steering, lash,
// clothesline, posts, Reelers, pods, overload, storms, bosses, Tug, Hot Mine), the clock, that a
// computer pilot clears the sectors and the trials using the tether, then plays whole games of
// every mode through the controllers, failing loudly if anything throws, draws off the screen,
// runs too bright, or never ends. SLINGWAKE_SNAP=<dir> saves frames.
using System.Drawing;
using Core;
using Core.Display;
using Slingwake;
using Slingwake.Bits;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 3;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- The sector table ----------
{
    var bosses = Enumerable.Range(1, 12).Where(n => Sector.Get(n).Boss != Boss.None).Select(n => $"{n}:{Sector.Get(n).Boss}");
    Check(string.Join(" ", bosses) == "4:Anchor 8:Twins 12:Maw", $"every fourth sector is a boss ({string.Join(" ", bosses)})");
    Check(Sector.Get(2).Nebula == Nebula.Ember && Sector.Get(6).Gas && Sector.Get(10).Storm && !Sector.Get(8).Gas,
        "Ember reach, then Veil drift's gas, then Ion storm's walls");
    var loop = Sector.Get(13).Speed / Sector.Get(1).Speed;
    Check(Math.Abs(loop - 1.15f) < 0.01f && Sector.Get(16).Boss == Boss.Anchor, $"after 12 the loop repeats about 15% faster (x{loop:0.00})");
}

// ---------- Rules on a hand-built arena ----------
Arena Bare(ArenaMode mode = ArenaMode.Solo, int sector = 1)
{
    var f = new Arena(mode, new Random(1));
    if (mode is ArenaMode.Duel or ArenaMode.Tug or ArenaMode.HotMine) f.LoadVersus();
    else f.Load(Sector.Get(sector));
    f.SkipWaves();
    f.Things.Clear();
    f.Ropes.Clear();
    f.Hooks.Clear();
    f.Clouds.Clear();
    foreach (var s in f.Ships) (s.Vx, s.Vy, s.Inv) = (0, 0, 0);
    (f.Ships[0].X, f.Ships[0].Y, f.Ships[0].Heading) = (32, 40, 12);
    return f;
}
Thing Put(Arena f, Kind k, float x, float y)
{
    var t = f.Make(k, x, y);
    t.Vx = t.Vy = 0;
    t.T = 1;
    f.Things.Add(t);
    return t;
}
void Run(Arena f, int ticks, ShipInput a = default, ShipInput b = default)
{
    for (var i = 0; i < ticks; i++) f.Step(new[] { a, b });
}
int Count(Arena f, FxKind k, int ticks, ShipInput a = default, ShipInput b = default)
{
    var n = 0;
    for (var i = 0; i < ticks; i++)
    {
        f.Step(new[] { a, b });
        n += f.Events.Count(e => e.Kind == k);
    }
    return n;
}
var hold = new ShipInput { Hook = true };

// Swings whatever ship 0 holds round it for a while, the way a person would: thrust sideways.
void Spin(Arena f, int ticks, bool reel = false)
{
    var s = f.Ships[0];
    for (var i = 0; i < ticks; i++)
    {
        var r = f.TetherOf(s);
        var input = new ShipInput { Hook = true, Reel = reel };
        if (r != null)
        {
            var tang = MathF.Atan2(r.B.X - s.X, -(r.B.Y - s.Y));
            var want = ((int)MathF.Round(tang / (MathF.PI / 8)) % 16 + 16) % 16;
            var diff = ((want - s.Heading + 24) % 16) - 8;
            input.Turn = Math.Sign(diff);
            input.Thrust = Math.Abs(diff) <= 3;
        }
        f.Step(new[] { input, default });
    }
}

{
    // The hook snaps to a mine inside the cone, and the rope then holds it at length.
    var f = Bare();
    var mine = Put(f, Kind.Mine, 36, 24);
    Run(f, 20, hold);
    var r = f.TetherOf(f.Ships[0]);
    Check(r != null && r.B == mine, $"Blue hooks a mine 14° off the nose ({r?.B.GetType().Name ?? "nothing"})");
    mine.Vx = 0.6f;
    Run(f, 40, hold);
    var d = Arena.Dist(mine.X, mine.Y, f.Ships[0].X, f.Ships[0].Y);
    Check(r != null && d <= r.Len + 0.05f, $"the rope holds it at length ({d:0.0} vs {r?.Len:0.0})");

    // Swinging builds speed; the rope goes hot; letting go throws it into a drone.
    f = Bare();
    mine = Put(f, Kind.Mine, 32, 30);
    Run(f, 12, hold);
    Spin(f, 60, reel: true);
    for (var i = 0; i < 300 && f.TetherOf(f.Ships[0]) is { Hot: false }; i++) Spin(f, 1, reel: true);
    r = f.TetherOf(f.Ships[0]);
    Check(r is { Hot: true } && mine.Speed >= Arena.FlingSpeed, $"a swing gets the mine moving fast enough to kill, and the rope says so (speed {mine.Speed:0.00}, hot {r?.Hot})");
    var heading = MathF.Atan2(mine.Vy, mine.Vx);
    var drone = Put(f, Kind.Drone, mine.X + MathF.Cos(heading) * 14, mine.Y + MathF.Sin(heading) * 14);
    drone.Vx = drone.Vy = 0;
    f.Step(new[] { new ShipInput(), default });
    Check(mine.Flung > 0 && f.Flings == 1, $"letting go flings it ({mine.Flung} ticks)");
    Run(f, 40);
    Check(drone.Dead && f.SlingKills >= 1, $"a thrown mine wrecks the drone it hits ({drone.Dead}, sling kills {f.SlingKills})");

    // Steering bends a throw onto a target 8° off its line, but not one 25° off.
    foreach (var (off, expect) in new[] { (8f, true), (25f, false) })
    {
        f = Bare();
        f.Ships[0].X = 10;
        var junk = Put(f, Kind.Junk, 20, 40);
        var a = off * MathF.PI / 180;
        var bul = Put(f, Kind.Bulwark, 20 + MathF.Cos(a) * 30, 40 + MathF.Sin(a) * 30);
        bul.Angle = MathF.PI;
        f.Ships[0].Heading = 0;
        Run(f, 20, hold);
        if (f.TetherOf(f.Ships[0]) is { } jr)
        {
            (junk.X, junk.Y, junk.Vx, junk.Vy) = (20, 40, 0.9f, 0);
            f.Step(new[] { new ShipInput(), default });
            var bent = MathF.Abs(MathF.Atan2(junk.Vy, junk.Vx)) > 0.05f;
            Check(bent == expect, $"a throw {(expect ? "bends onto" : "doesn't bend onto")} a target {off}° off its line ({MathF.Atan2(junk.Vy, junk.Vx) * 180 / MathF.PI:0.0}°)");
        }
        else Check(false, $"steering setup: the hook caught the junk ({off}°)");
    }

    // Anything hitting a charged wall fast is shredded, and the last player to touch it gets the credit.
    f = Bare();
    drone = Put(f, Kind.Drone, 10, 32);
    (drone.Vx, drone.Flung, drone.FlungBy, drone.TouchBy, drone.TouchAt) = (-0.8f, 30, 0, 0, 1);
    var shreds = Count(f, FxKind.Shred, 30);
    Check(drone.Dead && shreds == 1 && f.Ships[0].Score >= 100, $"a drone thrown at the wall is shredded, for double points ({shreds}, {f.Ships[0].Score})");

    // A Bulwark's front stops bolts; from behind it goes down.
    f = Bare();
    var bulwark = Put(f, Kind.Bulwark, 32, 24);
    bulwark.Angle = MathF.PI / 2;
    for (var i = 0; i < 120; i++) f.Step(new[] { new ShipInput { Fire = true }, default });
    var front = bulwark.Hp;
    bulwark.Angle = -MathF.PI / 2;
    for (var i = 0; i < 200 && !bulwark.Dead; i++) { bulwark.Angle = -MathF.PI / 2; f.Step(new[] { new ShipInput { Fire = true }, default }); }
    Check(front == 3 && bulwark.Dead, $"a Bulwark's front stops bolts, its back doesn't (hp {front} from the front, dead {bulwark.Dead} from behind)");

    // Lash: Green while holding ties it to the next thing in the cone, and lets go of your end.
    f = Bare();
    mine = Put(f, Kind.Mine, 32, 32);
    var junk2 = Put(f, Kind.Junk, 32, 16);
    Run(f, 12, hold);
    f.Step(new[] { new ShipInput { Hook = true, FirePressed = true }, default });
    Run(f, 25, hold);
    var lash = f.Ropes.FirstOrDefault(x => x.Kind == RopeKind.Lash);
    Check(lash != null && (lash.A == mine && lash.B == junk2) && f.TetherOf(f.Ships[0]) == null && f.Lashes == 1,
        $"Green while holding lashes the mine to the wreckage and frees you ({lash != null}, tether {f.TetherOf(f.Ships[0]) != null})");
    Run(f, Arena.LashTicks + 5);
    Check(!f.Ropes.Any(x => x.Kind == RopeKind.Lash), "a lash wears off after eight seconds");

    // Clothesline: a taut rope between two co-op ships cuts through the drones it sweeps.
    f = Bare(ArenaMode.Coop);
    var (p1, p2) = (f.Ships[0], f.Ships[1]);
    (p2.X, p2.Y) = (32, 26);
    Run(f, 14, hold);
    var cl = f.TetherOf(p1);
    Check(cl?.B == p2, $"co-op: you can hook your partner ({cl?.B == p2})");
    if (cl != null) cl.Len = 13.5f;
    drone = Put(f, Kind.Drone, 32, 33);
    p2.Vy = -0.3f;
    var lines = Count(f, FxKind.Clothesline, 10, hold);
    Check(drone.Dead && lines == 1, $"co-op: the rope between you cuts a drone on it ({drone.Dead}, {lines})");

    // Posts: hook one, swing round, let go, and keep the speed for a moment.
    f = Bare();
    var post = Put(f, Kind.Post, 32, 30);
    Run(f, 10, hold);
    Spin(f, 150);
    var spun = f.Ships[0].Speed;
    f.Step(new[] { new ShipInput(), default });
    Run(f, 10);
    Check(spun > Arena.MaxSpeed && f.Ships[0].Speed > Arena.MaxSpeed * 0.95f && post.X == 32,
        $"a post doesn't move, and swinging off it beats your top speed ({spun:0.00}, then {f.Ships[0].Speed:0.00} vs {Arena.MaxSpeed})");

    // A Reeler hooks you; two bolts on its line cut it; tapping Blue cuts it too.
    f = Bare();
    var reeler = Put(f, Kind.Reeler, 32, 22);
    reeler.Reload = 0;
    Run(f, 60);
    var line = f.Ropes.FirstOrDefault(x => x.Kind == RopeKind.Reeler);
    Check(line != null && line.B == f.Ships[0], $"a Reeler hooks a ship in range ({line != null})");
    var tapped = 0;
    for (var i = 0; i < 60 && f.Ropes.Any(x => x.Kind == RopeKind.Reeler); i++, tapped++)
        f.Step(new[] { new ShipInput { Hook = i == 0 }, default });
    Check(!f.Ropes.Any(x => x.Kind == RopeKind.Reeler) && tapped >= Arena.CutTicks - 1, $"tapping Blue cuts it after {Arena.CutTicks} ticks ({tapped})");

    // Co-op pods: reel your partner's pod in and they're back for free.
    f = Bare(ArenaMode.Coop);
    (p1, p2) = (f.Ships[0], f.Ships[1]);
    (p2.X, p2.Y) = (32, 28);
    f.Hurt(p2, true);
    Check(p2.Pod > 0 && !p2.Alive, $"co-op: a wrecked ship drops a pod ({p2.Pod})");
    Run(f, 12, hold);
    Run(f, 200, new ShipInput { Hook = true, Reel = true });
    Check(p2.Alive && f.TeamLives == Arena.CoopLives, $"co-op: reeling the pod in saves your partner for free ({p2.Alive}, {f.TeamLives} lives)");
    p2.Inv = 0;
    f.Hurt(p2, true);
    Run(f, Arena.PodTicks + Arena.RespawnTicks + 10);
    Check(p2.Alive && f.TeamLives == Arena.CoopLives - 1, $"co-op: a pod left to drift costs a shared life ({p2.Alive}, {f.TeamLives})");

    // Overload: holding a Bulwark, Red blows it up and takes the drones round it.
    f = Bare();
    bulwark = Put(f, Kind.Bulwark, 32, 28);
    var pack = Enumerable.Range(0, 4).Select(i => Put(f, Kind.Drone, 32 + MathF.Cos(i * 1.6f) * 6, 22 + MathF.Sin(i * 1.6f) * 4)).ToList();
    f.Ships[0].Scrap = Arena.ScrapFull;
    Run(f, 10, hold);
    f.Step(new[] { new ShipInput { Hook = true, Overload = true }, default });
    Run(f, 30);
    Check(bulwark.Dead && pack.Count(t => t.Dead) >= 3 && f.Ships[0].Alive && f.Ships[0].Scrap == 0,
        $"overload blows up what you hold and the pack round it ({pack.Count(t => t.Dead)} drones), sparing you");

    // Ion clouds cut a rope that crosses them; storm walls kill when lit.
    f = Bare(sector: 9);
    mine = Put(f, Kind.Mine, 32, 28);
    Run(f, 10, hold);
    f.Clouds.Add(new Cloud { X = 32, Y = 34, R = 5 });
    var cuts = Count(f, FxKind.Cut, 3, hold);
    Check(f.TetherOf(f.Ships[0]) == null && cuts == 1, $"an ion cloud cuts the rope through it ({cuts})");
    f = Bare(sector: 9);
    f.Ships[0].Inv = 0;
    while (!f.WallsLive) f.Step(new[] { new ShipInput(), default });
    (f.Ships[0].X, f.Ships[0].Y, f.Ships[0].Vx) = (3.4f, 32, -0.1f);
    Run(f, 5);
    Check(!f.Ships[0].Alive, "a lit storm wall kills a ship that touches it, shield or not");

    // The shield comes back after eight seconds without a hit.
    f = Bare();
    f.Hurt(f.Ships[0], false);
    var popped = f.Ships[0].Shield == 0 && f.Ships[0].Alive;
    Run(f, Arena.ShieldRegen + 10);
    Check(popped && f.Ships[0].Shield == 1, "a soft hit takes the shield, which recharges after 6 s");

    // The Anchor: bolts bounce off until its vents are out; thrown mines take the vents.
    f = Bare(sector: 4);
    var anchor = f.Anchor!;
    var core = anchor.Core;
    (f.Ships[0].X, f.Ships[0].Y) = (32, 40);
    anchor.T = 1000;
    for (var i = 0; i < 100; i++) { anchor.T = 1; f.Step(new[] { new ShipInput { Fire = true }, default }); }
    Check(anchor.Core == core, $"the Anchor's hull shrugs off bolts ({anchor.Core}/{core})");
    for (var v = 0; v < 3; v++)
        while (anchor.Vents[v] > 0 && f.Anchor != null)
        {
            var (vx, vy) = anchor.Vent(v);
            var m = Put(f, Kind.Mine, vx, vy + 8);
            (m.Vy, m.Flung, m.FlungBy) = (-0.6f, 30, 0);
            Run(f, 20);
        }
    Check(anchor.Open, $"thrown mines put its vents out ({string.Join(",", anchor.Vents)})");
    for (var i = 0; i < 1200 && f.Anchor != null; i++) { f.Ships[0].Inv = 9; anchor.T = 1; f.Step(new[] { new ShipInput { Fire = true }, default }); }
    Check(f.Anchor == null && f.BossBeaten, "then bolts reach the core and the Anchor goes down");

    // The Twins: bolts glance off while the beam is up; a throw through the beam breaks it.
    f = Bare(sector: 8);
    var twins = f.Twins!;
    var before = twins.A.Hp + twins.B.Hp;
    (twins.Cx, twins.Cy, twins.Spin) = (32, 20, 0);
    Run(f, 60);
    junk2 = Put(f, Kind.Junk, 32, 30);
    (junk2.Vy, junk2.Flung, junk2.FlungBy) = (-0.8f, 40, 0);
    var cut = Count(f, FxKind.BeamCut, 30);
    Check(cut == 1 && !twins.Linked && twins.A.Hp + twins.B.Hp == before, $"a thrown thing breaks the Twins' beam ({cut})");

    // The Maw: feed it mines.
    f = Bare(sector: 12);
    var maw = f.Maw!;
    var hp = maw.Hp;
    var fed = Put(f, Kind.Mine, 32, 36);
    (fed.Vy, fed.TouchBy, fed.TouchAt) = (-0.5f, 0, 1);
    Run(f, 30);
    Check(maw.Hp == hp - 1 && fed.Dead, $"the Maw takes damage from a mine it swallows ({maw.Hp}/{hp})");

    // Tug: the core into the top wall scores for player 1.
    f = new Arena(ArenaMode.Tug, new Random(2));
    f.LoadVersus();
    var ball = f.Core!;
    (ball.X, ball.Y, ball.Vy) = (32, 6, -0.5f);
    var goals = Count(f, FxKind.Goal, 20);
    Check(goals == 1 && f.Ships[0].Kills == 1, $"Tug: the core over the top goal line scores for player 1 ({f.Ships[0].Kills}-{f.Ships[1].Kills})");
    Run(f, Arena.GoalPause + 2);
    Check(Arena.Dist(ball.X, ball.Y, 32, 32) < 1, "Tug: after a goal the core goes back to the middle");

    // Hot Mine: a thrown mine that reaches the rival sticks to them; the fuse decides the round.
    f = new Arena(ArenaMode.HotMine, new Random(3));
    f.LoadVersus();
    var it = f.It;
    var hot = f.HotMine!;
    var rival = f.Ships[1 - it];
    (hot.X, hot.Y, hot.Vx, hot.Vy) = (rival.X, rival.Y + (rival.Y > 32 ? -6 : 6), 0, rival.Y > 32 ? 0.5f : -0.5f);
    var inputs = new ShipInput[2];
    inputs[it] = new ShipInput { Hook = true };
    f.Step(inputs);
    Run(f, 20);
    Check(f.It == rival.Id, $"Hot Mine: the mine thrown into your rival makes them it ({f.It} was {it})");
    for (var i = 0; i < Arena.HotFuse + 5 && f.Ships.All(s => s.Kills == 0); i++) f.Step(new ShipInput[2]);
    Check(f.Ships[it].Kills == 1, $"Hot Mine: whoever holds it when the fuse runs out loses the round ({f.Ships[0].Kills}-{f.Ships[1].Kills})");
}

// ---------- Speed: ticks follow the clock, not the frame count ----------
{
    double clock = 0;
    var game = new SlingwakeGame(SlingwakeMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// ---------- A computer pilot clears the sectors, with the tether doing real work ----------
{
    var report = new List<string>();
    int lost = 0, gun = 0, sling = 0, ram = 0, flings = 0, lashes = 0;
    const int seeds = 4;
    for (var n = 1; n <= 12; n++)
    {
        int cleared = 0, deaths = 0;
        var secs = 0.0;
        for (var seed = 0; seed < seeds; seed++)
        {
            var f = new Arena(ArenaMode.Solo, new Random(seed * 31 + n));
            f.Ships[0].Lives = 99;
            f.Load(Sector.Get(n));
            var bot = new Bot(new Random(seed));
            var t = 0;
            for (; t < 60 * 60 * 3 && !f.Cleared; t++)
            {
                f.Step(new[] { bot.Decide(f, 0) });
                deaths += f.Events.Count(e => e.Kind == FxKind.ShipDown);
            }
            if (f.Cleared) { cleared++; secs += t / 60.0; }
            gun += f.GunKills;
            sling += f.SlingKills;
            ram += f.RamKills;
            flings += f.Flings;
            lashes += f.Lashes;
        }
        lost += seeds - cleared;
        report.Add($"{n}:{cleared}/{seeds}" + (cleared > 0 ? $"@{secs / cleared:0}s" : "") + $" d{deaths}");
    }
    Console.WriteLine($"     sectors (cleared/tries @ mean time, deaths): {string.Join("  ", report)}");
    var share = sling / (double)Math.Max(1, gun + sling + ram);
    Console.WriteLine($"     kills: gun {gun}, sling {sling}, ram {ram}; {flings} throws, {lashes} lashes");
    Check(lost <= 12 * seeds / 4, $"the bot clears at least 75% of sectors ({lost} lost of {12 * seeds})");
    Check(share >= 0.3, $"at least 30% of kills use the tether, a wall or a blast ({share:P0})");
    Check(lashes > 0, "the bot lashes things together sometimes");
}

// ---------- The trials: the bot clears most of them ----------
{
    var report = new List<string>();
    var clears = 0;
    for (var i = 0; i < Trial.All.Length; i++)
    {
        var ok = 0;
        for (var seed = 0; seed < 4; seed++)
        {
            var f = new Arena(ArenaMode.Trial, new Random(seed + 7 * i));
            f.Load(Trial.All[i]);
            var bot = new Bot(new Random(seed));
            for (var t = 0; t < Trial.TimeLimitSeconds * 60 && !f.Cleared && !f.Over; t++) f.Step(new[] { bot.Decide(f, 0) });
            if (f.Cleared && !f.Over) ok++;
        }
        clears += ok;
        report.Add($"{Trial.All[i].Name}:{ok}/4");
    }
    Console.WriteLine($"     trials cleared: {string.Join("  ", report)}");
    Check(clears >= Trial.All.Length * 4 / 3, $"the bot clears at least a third of the trial attempts ({clears} of {Trial.All.Length * 4})");
}

// ---------- Whole games through the controllers ----------
var snapDir = Environment.GetEnvironmentVariable("SLINGWAKE_SNAP");
var runs = new List<(SlingwakeMode Mode, int Variant, int Seed)>();
for (var i = 0; i < games; i++) runs.Add((SlingwakeMode.Solo, 0, i));
for (var i = 0; i < 2; i++) runs.Add((SlingwakeMode.Coop, 0, 20 + i));
runs.Add((SlingwakeMode.Trials, 0, 30));
for (var v = 0; v < 3; v++)
    for (var i = 0; i < Math.Max(4, games + 1); i++)
        runs.Add((SlingwakeMode.Versus, v, 50 + v * 10 + i));
var wins = new Dictionary<int, (int P1, int P2, List<double> Minutes)>();
foreach (var (mode, variant, seed) in runs)
{
    var clock = 0.0;
    var game = new SlingwakeGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, variant, new Random(seed + 100)), new Pilot(game, 1, variant, new Random(seed + 200)) };
    var display = new CheckingDisplay();
    var light = new PixelDisplay();
    int frames = 0, samples = 0;
    var level = 0.0;
    var peak = 0.0;
    var upgrades = 0;
    var wasPicking = false;
    while (game.State == GameOverState.None && frames < 30 * 60 * 40)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        if (game.Picking && !wasPicking && game.Ticks > 10) upgrades++;
        wasPicking = game.Picking;
        frames++;
        if (frames % 30 == 0)
        {
            game.Draw(light);
            var l = light.Level();
            level += l;
            peak = Math.Max(peak, l);
            samples++;
        }
        if (snapDir != null && frames % 150 == 0 && frames <= 30 * 60 * 6)
        {
            Directory.CreateDirectory(snapDir);
            light.Save(Path.Combine(snapDir, $"{mode}{(mode == SlingwakeMode.Versus ? game.Variant.ToString() : "")}-{seed}-{frames:00000}.ppm"));
        }
    }
    var name = mode == SlingwakeMode.Versus ? $"{game.Variant} game {seed}" : $"{mode} game {seed}";
    var minutes = clock / 60000;
    var mean = level / Math.Max(1, samples);
    var f = game.Arena;
    if (mode == SlingwakeMode.Versus)
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, {f.Ships[0].Kills}-{f.Ships[1].Kills}, mean level {mean:0.0}");
        Check(game.Variant == new[] { ArenaMode.Duel, ArenaMode.Tug, ArenaMode.HotMine }[variant], $"{name}: the picker chose the variant ({game.Variant})");
        Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins or GameOverState.Draw, $"{name}: the match ends with a result ({game.State})");
        Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
        var w = wins.TryGetValue(variant, out var x) ? x : (P1: 0, P2: 0, Minutes: new List<double>());
        if (game.State == GameOverState.Player1Wins) w.P1++;
        if (game.State == GameOverState.Player2Wins) w.P2++;
        w.Minutes.Add(minutes);
        wins[variant] = w;
    }
    else if (mode == SlingwakeMode.Trials)
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, trials {string.Join(",", game.TrialScores)}, total {game.FinalScore}, mean level {mean:0.0}");
        Check(game.State == GameOverState.EndOfGame && game.TrialScores.Count == Trial.All.Length, $"{name}: all six trials run and the game ends");
        Check(game.FinalScore > 0, $"{name}: some trials are cleared and the total goes to the table ({game.FinalScore})");
    }
    else
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, sector {game.SectorNumber}, cleared {game.SectorsCleared}, score {game.FinalScore}, upgrades {upgrades}, kills gun {f.GunKills}/sling {f.SlingKills}/ram {f.RamKills}, deaths {string.Join(" ", f.Deaths.Select(d => $"{d.Key}:{d.Value}"))}, mean level {mean:0.0}");
        Check(game.State == GameOverState.EndOfGame || frames >= 30 * 60 * 40, $"{name}: the game ends properly or is still going strong at 40 min ({game.State})");
        Check(game.FinalScore > 0 && game.SectorsCleared > 0, $"{name}: sectors are cleared and the score goes to the table ({game.FinalScore})");
        if (game.SectorsCleared >= 4) Check(upgrades >= 1, $"{name}: beating a boss offers an upgrade ({upgrades})");
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
    Check(mean < 30 && peak < 60, $"{name}: the panel stays dim (mean {mean:0.0}, worst second {peak:0.0} of 255)");
}
foreach (var (variant, w) in wins)
{
    var name = new[] { "Duel", "Tug", "Hot Mine" }[variant];
    var avg = w.Minutes.Average();
    Check(avg is > 0.7 and < 6, $"{name} matches last a few minutes ({avg:0.0} min on average)");
    Check(w.P1 > 0 && w.P2 > 0, $"{name}: both seats win ({w.P1}-{w.P2})");
}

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
            SetPixel(x + i, y + j, fillColor ?? color);
    }

    /// <summary>The mean of every channel of every pixel, 0..255.</summary>
    public double Level()
    {
        double sum = 0;
        foreach (var c in pixels) sum += (c.R + c.G + c.B) / 3.0;
        return sum / 4096;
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
            f.WriteByte(c.R); f.WriteByte(c.G); f.WriteByte(c.B);
        }
    }
}

/// <summary>
/// Flies one ship through its controller like a decent but fallible person: the computer pilot
/// decides, and this holds the stick and presses the buttons. In the versus picker it steers to
/// the variant under test; at an upgrade pick it takes one after a moment.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly SlingwakeGame game;
    private readonly int id, variant;
    private readonly Bot bot;
    private readonly Random random;
    private ShipInput plan;
    private bool green, red, moved;
    private int wait;

    public Pilot(SlingwakeGame game, int id, int variant, Random random)
    {
        this.game = game;
        this.id = id;
        this.variant = variant;
        this.random = random;
        bot = new Bot(random, blunderRate: 0.1f);
    }

    public JoystickDirection ReadJoystick()
    {
        plan = default;
        if (game.ChoosingVariant)
        {
            // Player 1 steps the cursor down to the variant under test, one press at a time.
            moved = !moved;
            return id == 0 && game.PickCursor != variant && moved ? JoystickDirection.Down : JoystickDirection.None;
        }
        if (game.Picking || id >= game.Arena.Ships.Length) return JoystickDirection.None;
        plan = bot.Decide(game.Arena, id);
        var dir = JoystickDirection.None;
        if (plan.Turn < 0) dir |= JoystickDirection.Left;
        if (plan.Turn > 0) dir |= JoystickDirection.Right;
        if (plan.Thrust) dir |= JoystickDirection.Up;
        else if (plan.Reel) dir |= JoystickDirection.Down;
        return dir;
    }

    public Buttons ReadButtons()
    {
        if (game.ChoosingVariant)
            return id == 0 && game.PickCursor == variant && ++wait % 10 == 0 ? Buttons.Green : Buttons.None;
        if (game.Picking)
            return ++wait % 25 == 0 && random.Next(2) == 0 ? Buttons.Green : Buttons.None;
        green = (plan.Fire || plan.FirePressed && !green) && !(plan.FirePressed && green);
        red = plan.Overload && !red;
        var buttons = Buttons.None;
        if (green) buttons |= Buttons.Green;
        if (plan.Hook) buttons |= Buttons.Blue;
        if (red) buttons |= Buttons.Red;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
