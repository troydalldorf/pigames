// Headless checks for Tinmarch, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/TinmarchSim
// Checks the walker rules on small test levels, replays a recorded solution for every level (and checks
// that doing nothing loses it), drives the stick-and-button selection and the job board through the
// controllers, plays through levels with a scripted pad, and checks co-op and the progress file.
// Fails loudly if anything throws or draws off the screen. TINMARCH_SNAP=<dir> saves frames as PNGs.
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Core.Sounds;
using Tinmarch;
using Tinmarch.Bits;

var failures = 0;
var snapDir = Environment.GetEnvironmentVariable("TINMARCH_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

World Box(Action<Shaper> shape, int[]? jobs = null, int width = 64) =>
    new(new Level { Name = "TEST", Width = width, Jobs = jobs ?? new[] { 9, 9, 9, 9, 9, 9, 9 }, Shape = shape });

void Run(World w, int ticks)
{
    for (var i = 0; i < ticks; i++) w.Step();
}

// ---------- Rules ----------
{
    var w = Box(s => s.Ground(1, 62, 30));
    var a = w.Spawn(10, 29, 1, Act.Walk);
    Run(w, 4 * 60);
    Check(a.Active && a.Y == 29 && a.X is > 1 and < 62, $"a walker walks the floor and turns at the walls (x {a.X})");

    w = Box(s => s.Ground(1, 62, 30));
    a = w.Spawn(10, 29, 1, Act.Walk);
    w.Give(a, Job.Stair);
    Run(w, 10 * 13);
    var planks = w.T.Count(c => c == Cell.Plank);
    Check(planks == World.Bricks && a.Y == 29 - World.Bricks, $"a stair is {World.Bricks} planks, each one up and forward ({planks} planks, feet at {a.Y})");
    Check(a.Act == Act.Stair && w.Can(a, Job.Stair), "at the top it shrugs for a moment and can be given another stair");
    Run(w, 40);
    Check(a.Act != Act.Stair, "then it walks on");

    w = Box(s =>
    {
        s.Ground(1, 62, 20);
        s.Fill(1, 30, 62, 2, Cell.Steel);
    });
    a = w.Spawn(30, 19, 1, Act.Walk);
    w.Give(a, Job.Dig);
    Run(w, 8 * 14);
    Check(a.Active && a.Y == 29 && a.Act == Act.Walk, $"dig goes down three wide and stops at steel (feet at {a.Y})");
    Check(w.At(29, 25) == Cell.Air && w.At(31, 25) == Cell.Air && w.At(32, 25) == Cell.Dirt, "the shaft is three pixels wide");

    w = Box(s =>
    {
        s.Ground(1, 62, 30);
        s.Fill(30, 20, 5, 10, Cell.Dirt);
        s.Fill(45, 20, 3, 10, Cell.Steel);
    });
    a = w.Spawn(28, 29, 1, Act.Walk);
    w.Give(a, Job.Ram);
    Run(w, 6 * 7);
    Check(a.X >= 34 && w.At(32, 28) == Cell.Air && w.At(32, 26) == Cell.Dirt, $"ram punches a tunnel three high through dirt (x {a.X})");
    Run(w, 4 * 40);
    Check(a.X < 45 && w.At(45, 29) == Cell.Steel, "and never through steel");

    w = Box(s =>
    {
        s.Fill(1, 10, 20, 2, Cell.Steel);
        s.Ground(1, 62, 40);
    });
    a = w.Spawn(10, 9, 1, Act.Walk);
    var b = w.Spawn(6, 9, 1, Act.Walk);
    w.Give(a, Job.Brolly);
    Run(w, 400);
    Check(a.Active && a.Y == 39 && !b.Alive, $"a fall of {39 - 9} kills, but not with a brolly (with {a.Active}, without {b.Alive})");

    w = Box(s =>
    {
        s.Ground(1, 62, 30);
        s.Fill(30, 18, 4, 12, Cell.Dirt);
    });
    a = w.Spawn(20, 29, 1, Act.Walk);
    b = w.Spawn(18, 29, 1, Act.Walk);
    w.Give(a, Job.Climb);
    Run(w, 400);
    Check(a.Active && a.X > 33 && b.X < 30, $"a climber goes up and over a wall; a walker without it turns back ({a.X}, {b.X})");

    w = Box(s =>
    {
        s.Ground(1, 62, 30);
        s.Fill(20, 30, 6, 2, Cell.Steel);
    });
    a = w.Spawn(22, 29, 1, Act.Block);
    w.Give(a, Job.Pop);
    Run(w, World.FuseTicks + 1);
    Check(!a.Alive && w.At(22, 30) == Cell.Steel && w.At(19, 30) == Cell.Air && w.At(22, 32) == Cell.Air, "pop blows a hole in dirt but leaves steel");

    w = Box(s => s.Ground(1, 62, 30));
    a = w.Spawn(30, 29, 1, Act.Block);
    b = w.Spawn(20, 29, 1, Act.Walk);
    Run(w, 4 * 30);
    Check(b.X < 30, $"a blocker turns walkers round (x {b.X})");

    w = Box(s =>
    {
        s.Ground(1, 20, 30);
        s.Fill(21, 35, 20, 3, Cell.Lava);
        s.Ground(1, 62, 38);
    });
    a = w.Spawn(18, 29, 1, Act.Walk);
    Run(w, 200);
    Check(!a.Alive, "lava kills");
}

// ---------- Every level: idle loses, the recorded solution wins ----------
var solutions = new Action<World>?[]
{
    // 1 Step up: one stair in the window before the step.
    w => { var a = w.Find(0); if (a is { Act: Act.Walk, X: 49 }) w.Give(a, Job.Stair); },
    // 2 Hold the line: block the leader before the pit.
    w => { var a = w.Find(0); if (a is { Act: Act.Walk, X: 70 }) w.Give(a, Job.Block); },
    // 3 Down we go: dig through the slab.
    w => { var a = w.Find(0); if (a is { Act: Act.Walk, X: 40, Y: 24 }) w.Give(a, Job.Dig); },
    // 4 Break through: ram both walls.
    w =>
    {
        foreach (var a in w.Walkers)
            if (a is { Active: true, Act: Act.Walk, Dir: 1, Y: 44 } && (a.X == 49 || a.X == 84) && w.Solid(a.X + 1, a.Y)) w.Give(a, Job.Ram);
    },
    // 5 Morning rush: stair the pit, hold the crowd, pop the blocker, ram the wall.
    w =>
    {
        var a = w.Find(0);
        var b = w.Find(1);
        if (a is { Act: Act.Walk, X: 46, Y: 30 }) w.Give(a, Job.Stair);
        if (b is { Act: Act.Walk, X: >= 36 and <= 40 } && w.Charges[(int)Job.Block] == 2) w.Give(b, Job.Block);
        if (a != null && a.X >= 58 && a.Act != Act.Stair && b is { Act: Act.Block, Fuse: 0 }) w.Give(b, Job.Pop);
        foreach (var r in w.Walkers)
            if (r is { Active: true, Act: Act.Walk, Dir: 1, X: 82, Y: 30 } && w.Charges[(int)Job.Ram] == 3) w.Give(r, Job.Ram);
    },
    // 6 High shelf: grab everyone on the shelf once, brolly and climb them all.
    w =>
    {
        if (w.Charges[(int)Job.Brolly] < 10 || !w.Walkers.Any(a => a is { Active: true, Y: 20, X: >= 60 })) return;
        foreach (var a in w.Walkers.Where(a => a is { Active: true, Y: 20 }).ToList())
        {
            w.Give(a, Job.Brolly);
            w.Give(a, Job.Climb);
        }
    },
    // 7 Two doors: a brolly for everyone on either shelf.
    w =>
    {
        foreach (var a in w.Walkers)
            if (a is { Active: true, Y: 20, Brolly: false }) w.Give(a, Job.Brolly);
    },
    // 8 Steel trap: dig the dirt patch, ram the low wall.
    w =>
    {
        var a = w.Find(0);
        if (a is { Act: Act.Walk, X: 70, Y: 30 }) w.Give(a, Job.Dig);
        foreach (var r in w.Walkers)
            if (r is { Active: true, Act: Act.Walk, Dir: 1, X: 87, Y: 46 }) w.Give(r, Job.Ram);
    },
    // 9 Long way round: two stairs back to back, a blocker to hold the crowd, then pop it.
    w =>
    {
        var a = w.Find(0);
        var b = w.Find(1);
        if (a is { Act: Act.Walk, X: 37, Y: 44 }) w.Give(a, Job.Stair);
        if (a is { Act: Act.Stair, Bricks: <= 0 } && w.Charges[(int)Job.Stair] == 3) w.Give(a, Job.Stair);
        if (b is { Act: Act.Walk, X: >= 28 and <= 32 } && w.Charges[(int)Job.Block] == 2) w.Give(b, Job.Block);
        if (a != null && a.X >= 59 && a.Act == Act.Walk && b is { Act: Act.Block, Fuse: 0 }) w.Give(b, Job.Pop);
    },
    // 10 Furnace floor: stair over the lava in its window, then dig and ram under the steel.
    w =>
    {
        var a = w.Find(0);
        var b = w.Find(1);
        if (a is { Act: Act.Walk, X: 38, Y: 44 }) w.Give(a, Job.Stair);
        if (b is { Act: Act.Walk, X: >= 32 and <= 36 } && w.Charges[(int)Job.Block] == 2) w.Give(b, Job.Block);
        if (a != null && a.X >= 50 && a.Act != Act.Stair && b is { Act: Act.Block, Fuse: 0 }) w.Give(b, Job.Pop);
        foreach (var d in w.Walkers)
        {
            if (d is { Active: true, Act: Act.Walk, X: 90, Y: 44 } && w.Charges[(int)Job.Dig] == 2) w.Give(d, Job.Dig);
            if (d is { Active: true, Act: Act.Dig, Y: 50 }) w.Give(d, Job.Ram);
        }
    },
    // 11 Chimney: climbs only for walkers heading right, away from the lava.
    w =>
    {
        foreach (var a in w.Walkers)
            if (a is { Active: true, Act: Act.Walk, Dir: 1, Y: 50, X: >= 56 and <= 68, Climber: false }) w.Give(a, Job.Climb);
    },
    // 12 Night shift: ram the wall, hold the crowd, stair the pit, pop the blocker.
    w =>
    {
        var a = w.Find(0);
        var b = w.Find(1);
        if (a is { Act: Act.Walk, X: 29, Y: 40 }) w.Give(a, Job.Ram);
        if (a is { Act: Act.Walk, X: 48, Y: 40, Dir: 1 }) w.Give(a, Job.Stair);
        if (b is { Act: Act.Walk, X: >= 38 and <= 42 } && w.Charges[(int)Job.Block] == 2) w.Give(b, Job.Block);
        if (a != null && a.X >= 61 && a.Act == Act.Walk && b is { Act: Act.Block, Fuse: 0 }) w.Give(b, Job.Pop);
    },
};
Check(solutions.Length == Levels.All.Length, $"a recorded solution for each of the {Levels.All.Length} levels");

World Play(int li, Action<World>? bot, string? snap = null)
{
    var w = new World(Levels.All[li], li + 1);
    var view = new View();
    var limit = w.Level.Seconds * TinmarchGame.TicksPerSecond;
    for (var t = 0; t < limit && !w.Over; t++)
    {
        w.Step();
        bot?.Invoke(w);
        if (w.OnlyBlockersLeft) w.Ended = true;
        if (snap != null && snapDir != null && t % 300 == 150)
        {
            var px = new PixelDisplay();
            var lead = w.Walkers.Where(a => a.Active).OrderByDescending(a => a.X).FirstOrDefault();
            view.Snap(w, lead?.X ?? w.Level.Hatches[0].X);
            view.DrawWorld(px, w, view.Left, 0, View.Rows, w.Tick);
            px.SavePng(Path.Combine(snapDir, $"{snap}-{t / 30:000}s.png"));
        }
    }
    return w;
}

for (var li = 0; li < Levels.All.Length; li++)
{
    var l = Levels.All[li];
    var jobs = l.Jobs.Sum();
    Check(l.Name.Length <= 15 && l.Need <= l.Count && l.Hatches.All(h => h.Y >= 8) && l.Exit.Y >= 8,
        $"level {li + 1} {l.Name}: fits the card, top rows clear for player 2's bar");
    var idle = Play(li, null);
    Check(!idle.Won, $"level {li + 1} {l.Name}: doing nothing loses ({idle.Home}/{l.Need} home)");
    var won = Play(li, solutions[li], $"level{li + 1:00}");
    Check(won.Won, $"level {li + 1} {l.Name}: the recorded solution wins ({won.Home}/{l.Need} home, {won.Lost} lost, {jobs - won.Charges.Sum()} of {jobs} jobs used, {won.Tick / 30} s)");
}

// ---------- Picking: stick and buttons ----------
var pad = new Pad();
World Row(int n)
{
    var w = Box(s => s.Ground(1, 126, 40), width: 128);
    for (var i = 0; i < n; i++) w.Spawn(10 + i * 10, 39, 1, Act.Walk);
    return w;
}
{
    var w = Row(6);
    var p = new Picker(Enum.GetValues<Job>());
    double t = 0;
    void Feed(JoystickDirection s, Buttons b, double dt = 20, bool mirrored = false)
    {
        p.Read(w, s, b, t, 0, 64, mirrored);
        t += dt;
    }
    p.Fix(w);
    Check(p.Cursor == 0, "with no selection, the walker nearest the hatch side is selected");
    Feed(JoystickDirection.Right, Buttons.None);
    Feed(JoystickDirection.None, Buttons.None, 400);
    Check(p.Cursor == 1, "a tap right selects the next walker to the right");
    Feed(JoystickDirection.Left, Buttons.None);
    Feed(JoystickDirection.None, Buttons.None, 400);
    Feed(JoystickDirection.Left, Buttons.None);
    Feed(JoystickDirection.None, Buttons.None, 400);
    Check(p.Cursor == 5, "stepping left past the first walker wraps round to the last");
    Feed(JoystickDirection.Left, Buttons.None, 100);
    Feed(JoystickDirection.None, Buttons.None, 100);
    Feed(JoystickDirection.Left, Buttons.None, 100);
    Feed(JoystickDirection.None, Buttons.None, 400);
    Check(p.Cursor == 0, "a double-tap left jumps to the left end of the crowd");
    Feed(JoystickDirection.Right, Buttons.None, 100);
    Feed(JoystickDirection.None, Buttons.None, 100);
    Feed(JoystickDirection.Right, Buttons.None, 100);
    Feed(JoystickDirection.None, Buttons.None, 400);
    Check(p.Cursor == 5, "and right to the leader");
    Feed(JoystickDirection.Right, Buttons.None, 20, mirrored: true);
    Feed(JoystickDirection.None, Buttons.None, 400, mirrored: true);
    Check(p.Cursor == 4, "player 2's stick is mirrored: their right is the screen's left");

    // Holding: one step at once, repeats after the delay, then faster.
    w = Row(40);
    p = new Picker(Enum.GetValues<Job>());
    p.Fix(w);
    var moves = new List<double>();
    var last = p.Cursor;
    for (t = 10_000; t < 11_500; t += 10)
    {
        p.Read(w, JoystickDirection.Right, Buttons.None, t, 0, 64, false);
        if (p.Cursor != last) moves.Add(t - 10_000);
        last = p.Cursor;
    }
    var gaps = moves.Zip(moves.Skip(1), (x, y) => y - x).ToList();
    Check(moves.Count >= 12 && moves[0] == 0 && moves[1] >= Picker.RepeatDelay && gaps.Last() < gaps[1],
        $"holding steps once, repeats after {Picker.RepeatDelay} ms and speeds up ({moves.Count} steps in 1.5 s, last gap {gaps.Last()} ms)");

    // Red: held while stepping grabs everyone passed; green gives the job nearest first.
    w = Row(6);
    p = new Picker(Enum.GetValues<Job>());
    p.Fix(w);
    t = 20_000;
    Feed(JoystickDirection.None, Buttons.Red);
    Feed(JoystickDirection.Right, Buttons.Red);
    Feed(JoystickDirection.None, Buttons.Red, 400);
    Feed(JoystickDirection.Right, Buttons.Red);
    Feed(JoystickDirection.None, Buttons.None, 400);
    Check(p.Group.SetEquals(new[] { 0, 1, 2 }), $"holding red while stepping grabs everyone passed ({string.Join(",", p.Group)})");
    w.Charges[(int)Job.Brolly] = 2;
    p.SelectJob(Job.Brolly);
    Feed(JoystickDirection.None, Buttons.Green);
    Feed(JoystickDirection.None, Buttons.None, 400);
    Check(w.Find(2)!.Brolly && w.Find(1)!.Brolly && !w.Find(0)!.Brolly && w.Find(0)!.Refused > 0 && p.Group.Count == 0,
        "green gives the group the job, nearest the selection first; the one left over flashes");
    Check(p.ToastTicks > 0 && p.Toast == "2/3", $"and the job bar says how many got it ({p.Toast})");

    Feed(JoystickDirection.None, Buttons.Red, 100);
    Feed(JoystickDirection.None, Buttons.None, 400);
    Check(p.Group.SetEquals(new[] { 2 }), "a tap on red adds the selected walker");
    Feed(JoystickDirection.None, Buttons.Red, 100);
    Feed(JoystickDirection.None, Buttons.None, 100);
    Feed(JoystickDirection.None, Buttons.Red, 100);
    Feed(JoystickDirection.None, Buttons.None, 400);
    Check(p.Group.SetEquals(new[] { 0, 1, 2, 3, 4, 5 }), $"a double-tap on red grabs everyone in view ({p.Group.Count})");
    Feed(JoystickDirection.Right, Buttons.None);
    Feed(JoystickDirection.None, Buttons.None, 400);
    Check(p.Group.Count == 0, "stepping without red lets the group go");

    w = Box(s =>
    {
        s.Ground(1, 126, 50);
        s.Fill(40, 30, 30, 2, Cell.Steel);
    }, width: 128);
    w.Spawn(20, 49, 1, Act.Walk);
    w.Spawn(50, 29, 1, Act.Walk);
    w.Spawn(90, 49, 1, Act.Walk);
    p = new Picker(Enum.GetValues<Job>());
    p.Fix(w);
    p.Ledge(w, -1);
    Check(p.Cursor == 1, "stick up jumps to the walker on the ledge above");
    p.Ledge(w, 1);
    Check(p.Cursor is 0 or 2, "and down to one below");
}

// ---------- The game through the controllers ----------
var tmp = Path.Combine(Path.GetTempPath(), $"tinmarch-sim-{Environment.ProcessId}");
Directory.CreateDirectory(tmp);
var check = new CheckingDisplay();
double clock = 0;
TinmarchGame Game(TinmarchMode mode, string progress)
{
    clock = 0;
    return new TinmarchGame(mode, () => clock, Path.Combine(tmp, progress));
}
void Frame(TinmarchGame g, Pad p1, Pad? p2 = null, IDisplay? display = null)
{
    g.HandleInput(p1);
    if (p2 != null) g.Handle2PInput(p2);
    g.Update();
    g.Draw(display ?? check);
    clock += 1000.0 / 30;
}
void Hold(TinmarchGame g, Pad p, JoystickDirection s, Buttons b, int frames, Pad? p2 = null)
{
    p.Stick = s;
    p.Buttons = b;
    for (var i = 0; i < frames; i++) Frame(g, p, p2);
    p.Stick = JoystickDirection.None;
    p.Buttons = Buttons.None;
}
void Tap(TinmarchGame g, Pad p, JoystickDirection s = JoystickDirection.None, Buttons b = Buttons.None, Pad? p2 = null)
{
    Hold(g, p, s, b, 2, p2);
    Hold(g, p, JoystickDirection.None, Buttons.None, 3, p2);
}
void Snap(TinmarchGame g, string name)
{
    if (snapDir == null) return;
    var px = new PixelDisplay();
    g.Draw(px);
    px.SavePng(Path.Combine(snapDir, name + ".png"));
}
{
    var g = Game(TinmarchMode.Solo, "solo.json");
    Check(g.Now == TinmarchGame.Phase.Card && g.LevelIndex == 0, "a first game opens on level 1's card");
    Snap(g, "card-level1");
    Tap(g, pad, b: Buttons.Green);
    Check(g.Now == TinmarchGame.Phase.Play, "green starts the level");
    for (var i = 0; i < 90; i++) Frame(g, pad);
    Check(g.Pickers[0].Cursor >= 0, "the first walker out is selected");

    // The job board: blue opens it and the level waits.
    Tap(g, pad, b: Buttons.Blue);
    Check(g.Board.Open, "a tap on blue opens the job board");
    var frozen = g.World.Tick;
    for (var i = 0; i < 60; i++) Frame(g, pad);
    Check(g.World.Tick == frozen && g.Board.DemoTicks > 50, $"the level waits while the board is open, and the demo plays ({g.Board.DemoTicks} demo ticks)");
    Snap(g, "board-block");
    var used = new List<string>();
    for (var j = 0; j < 7; j++)
    {
        var job = g.Board.Current!.Value;
        var jobUsed = job == Job.Block;
        for (var i = 0; i < Board.LoopTicks + 10 && !jobUsed; i++)
        {
            Frame(g, pad);
            if (g.Board.Demo != null && g.Board.Demo.Charges[(int)job] == 0) jobUsed = true;
            if (i == 140) Snap(g, $"board-{job.ToString().ToLowerInvariant()}");
        }
        if (jobUsed) used.Add(job.ToString());
        Tap(g, pad, JoystickDirection.Right);
    }
    Check(used.Count == 7, $"every job's demo plays the job for real ({string.Join(" ", used)})");
    Check(g.Board.Current == null, "after the seven jobs comes the END tile");
    Snap(g, "board-end");
    Tap(g, pad, JoystickDirection.Left);
    Tap(g, pad, JoystickDirection.Left);
    Tap(g, pad, JoystickDirection.Left);
    Tap(g, pad, JoystickDirection.Left);
    Check(g.Board.Current == Job.Stair, "the stick moves along the tiles");
    Tap(g, pad, b: Buttons.Green);
    Check(!g.Board.Open && g.Pickers[0].Job == Job.Stair, "green picks the job and goes back to the level");
    Tap(g, pad, b: Buttons.Blue);
    Tap(g, pad, JoystickDirection.Right);
    Tap(g, pad, b: Buttons.Red);
    Check(!g.Board.Open && g.Pickers[0].Job == Job.Stair, "red goes back without changing the job");

    // Hold blue: fast-forward.
    var before = g.World.Tick;
    Hold(g, pad, JoystickDirection.None, Buttons.Blue, 40);
    var fast = g.World.Tick - before;
    Check(!g.Board.Open && fast > 40 * 2, $"holding blue fast-forwards without opening the board ({fast} ticks in 40 frames)");

    // Play the rest of level 1 through the pad: select the leader, stair at the step.
    Tap(g, pad, JoystickDirection.Right);
    Hold(g, pad, JoystickDirection.Right, Buttons.None, 1);
    Hold(g, pad, JoystickDirection.None, Buttons.None, 1);
    Hold(g, pad, JoystickDirection.Right, Buttons.None, 1);
    Hold(g, pad, JoystickDirection.None, Buttons.None, 1);
    var leader = g.World.Walkers.Where(w => w.Active).OrderByDescending(w => w.X).First();
    Check(g.Pickers[0].Cursor == leader.Id, "a double-tap right selects the leader");
    var gave = false;
    for (var i = 0; i < 30 * 200 && g.Now == TinmarchGame.Phase.Play; i++)
    {
        var sel = g.Pickers[0].Selected(g.World);
        if (!gave && sel is { Act: Act.Walk, Dir: 1, X: >= 48 and <= 50, Y: 44 })
        {
            pad.Buttons = Buttons.Green;
            gave = true;
        }
        else pad.Buttons = Buttons.None;
        Frame(g, pad);
        if (i == 400) Snap(g, "play-level1");
    }
    Check(g.Now == TinmarchGame.Phase.Result && g.World.Won, $"level 1 played through the controllers is cleared ({g.World.Home}/{g.World.Level.Need})");
    Snap(g, "result");
    for (var i = 0; i < 50; i++) Frame(g, pad);
    Tap(g, pad, b: Buttons.Green);
    Check(g.Now == TinmarchGame.Phase.Card && g.LevelIndex == 1 && g.Score >= 100, $"green goes on to level 2 (score {g.Score})");
    Check(File.Exists(Path.Combine(tmp, "solo.json")) && g.Reached == 1, "the furthest level reached is saved");

    // Level 2 with a blocker left standing: the level ends by itself once only blockers are left.
    Tap(g, pad, b: Buttons.Green);
    pad.Buttons = Buttons.None;
    for (var i = 0; i < 30 * 200 && g.Now == TinmarchGame.Phase.Play; i++)
    {
        var a = g.World.Find(0);
        if (a is { Act: Act.Walk, X: 70 }) g.World.Give(a, Job.Block);
        Frame(g, pad);
    }
    Check(g.Now == TinmarchGame.Phase.Result && g.World.Won && g.World.OnlyBlockersLeft, $"a level ends once only blockers are left ({g.World.Home} home)");

    // END needs two greens, and saving too few costs a try.
    for (var i = 0; i < 50; i++) Frame(g, pad);
    Tap(g, pad, b: Buttons.Green);
    Tap(g, pad, b: Buttons.Green);
    for (var i = 0; i < 60; i++) Frame(g, pad);
    Tap(g, pad, b: Buttons.Blue);
    Tap(g, pad, JoystickDirection.Left);
    Check(g.Board.Current == null, "left from the first tile wraps to END");
    Tap(g, pad, b: Buttons.Green);
    Check(g.Board.Open && g.Board.Confirm, "one green on END asks again");
    Tap(g, pad, b: Buttons.Green);
    for (var i = 0; i < 5; i++) Frame(g, pad);
    Check(g.Now == TinmarchGame.Phase.Result && !g.World.Won && g.Tries == TinmarchGame.StartTries - 1, $"the second ends the level; too few home costs a try (tries {g.Tries})");
    for (var i = 0; i < 50; i++) Frame(g, pad);
    Tap(g, pad, b: Buttons.Green);
    Check(g.Now == TinmarchGame.Phase.Card && g.LevelIndex == 2, "and the same level comes round again");

    // Run out of tries.
    for (var k = 0; k < 2; k++)
    {
        Tap(g, pad, b: Buttons.Green);
        g.World.Ended = true;
        for (var i = 0; i < 50; i++) Frame(g, pad);
        Tap(g, pad, b: Buttons.Green);
    }
    for (var i = 0; i < 200; i++) Frame(g, pad);
    Check(g.Now == TinmarchGame.Phase.Over && g.State == GameOverState.EndOfGame && g.FinalScore == g.Score, $"out of tries, the game ends (score {g.Score})");

    // A new game starts at the furthest level and can pick an earlier one.
    var g2 = Game(TinmarchMode.Solo, "solo.json");
    Check(g2.LevelIndex == 2 && g2.Reached == 2, $"a new game starts from the furthest level reached (level {g2.LevelIndex + 1})");
    Snap(g2, "card-choose");
    Tap(g2, pad, JoystickDirection.Down);
    Check(g2.LevelIndex == 1, "and stick down picks an earlier one");
}

// ---------- Co-op ----------
{
    var p1 = new Pad();
    var p2 = new Pad();
    var g = Game(TinmarchMode.Coop, "coop.json");
    Snap(g, "coop-card");
    Tap(g, p1, b: Buttons.Green, p2: p2);
    for (var i = 0; i < 200; i++) Frame(g, p1, p2);
    Check(g.Pickers[0].Jobs.Length == 7 && g.Pickers[1].Jobs.Length == 7, "in co-op both players have every job, from the shared counts");
    var c1 = g.Pickers[1].Cursor;
    var order = Picker.Order(g.World);
    var at = order.FindIndex(w => w.Id == c1);
    Tap(g, p2, JoystickDirection.Left, p2: p2);
    Check(order.Count > 1 && g.Pickers[1].Cursor == order[(at + 1) % order.Count].Id, "player 2's left steps right on the screen, as they see it from across the box");
    Tap(g, p1, p2: p2);
    p2.Buttons = Buttons.Blue;
    Frame(g, p1, p2);
    p2.Buttons = Buttons.None;
    Frame(g, p1, p2);
    Check(g.Board.Open && g.Board.Owner == 1 && g.Board.Tiles.Length == 8, "player 2 opens their own board, drawn the right way up for them");
    var job1 = g.Pickers[0].JobIndex;
    Tap(g, p1, JoystickDirection.Right, p2: p2);
    Tap(g, p1, b: Buttons.Blue, p2: p2);
    Check(g.Board.Open && g.Pickers[0].JobIndex == job1, "player 1 waits while player 2 has the board");
    Snap(g, "coop-board-p2");
    Tap(g, p2, JoystickDirection.Right, p2: p2);
    Tap(g, p2, b: Buttons.Green, p2: p2);
    Check(!g.Board.Open && g.Pickers[1].Job == Job.Dig && g.Pickers[0].JobIndex == job1, "player 2 picks their own job; player 1's stays");
    for (var i = 0; i < 60; i++) Frame(g, p1, p2);
    Snap(g, "coop-play");
}

// ---------- Drawing ----------
Check(check.OffScreen == 0, $"nothing drawn off the screen ({check.OffScreen})");
try { Directory.Delete(tmp, true); } catch { }
// ---------- Sound ----------
Check(Audio.PlayCount("pickup") > 0 && Audio.PlayCount("place") > 0, $"walkers saved and jobs given sound ({Audio.PlayCount("pickup")} saved, {Audio.PlayCount("place")} jobs)");

Console.WriteLine(failures == 0 ? "ALL OK" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;

class Pad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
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
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }

    /// <summary>Saves as a PNG, each LED a 6x6 square with a dark gap, like the panel.</summary>
    public void SavePng(string path)
    {
        const int S = 6, N = 64 * S;
        var raw = new MemoryStream();
        for (var y = 0; y < N; y++)
        {
            raw.WriteByte(0);
            for (var x = 0; x < N; x++)
            {
                var gap = x % S == S - 1 || y % S == S - 1;
                var c = gap ? Color.FromArgb(8, 8, 10) : pixels[x / S, y / S];
                raw.WriteByte(c.R);
                raw.WriteByte(c.G);
                raw.WriteByte(c.B);
            }
        }
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, true)) raw.WriteTo(z);
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        WriteInt(header, 0, N);
        WriteInt(header, 4, N);
        header[8] = 8;
        header[9] = 2;
        Chunk(f, "IHDR", header);
        Chunk(f, "IDAT", packed.ToArray());
        Chunk(f, "IEND", Array.Empty<byte>());
    }

    private static void WriteInt(byte[] b, int at, int v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteInt(len, 0, data.Length);
        s.Write(len);
        var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(body);
        var crc = 0xffffffffu;
        foreach (var x in body)
        {
            crc ^= x;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xedb88320u ^ (crc >> 1) : crc >> 1;
        }
        var c = new byte[4];
        WriteInt(c, 0, (int)~crc);
        s.Write(c);
    }
}
