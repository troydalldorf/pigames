using Core.Sounds;
// Headless checks for Threadlight, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/ThreadlightSim [minutes]
// Checks the clock, that every maze generates whole with its embers and gate, that walking never enters a wall,
// that swapping passages never cuts the maze, then lets a bot play 1P, two bots race, a runner and a hunter play
// Hunt, and random wanderers mash about, failing loudly if anything throws or draws off the screen.
// THREADLIGHT_SNAP=<dir> saves PNGs of the screen at a few moments. CATCHDEBUG=1 prints (and with
// THREADLIGHT_SNAP, saves) each time the Warden catches the bot in the last ring.
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Threadlight;
using Threadlight.Bits;

var failures = 0;
var minutes = args.Length > 0 ? int.Parse(args[0]) : 20;
var snapDir = Environment.GetEnvironmentVariable("THREADLIGHT_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new ThreadlightGame(ThreadlightMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// Generation.
{
    var specs = MazeSpecs.Solo.Select((s, i) => ($"maze {i + 1} ({s.Name})", s))
        .Concat(MazeSpecs.Race.Select((s, i) => ($"race {i + 1}", s)))
        .Append(("hunt", MazeSpecs.Hunt));
    foreach (var (name, spec) in specs)
    {
        var l = Labyrinth.Build(spec, spec.Seed);
        var loops = l.Pas.Sum(p => Labyrinth.Exits(p)) / 2 - (l.N - 1);
        Console.WriteLine($"     {name}: {l.W}x{l.H} ({l.W * 4 + 1}x{l.H * 4 + 1} LEDs), embers {l.EmberCount}, loops {loops}");
        Check(l.Valid, $"{name} generates whole, with its embers and gate");
        var bad = 0;
        for (var s = 1; s <= 60; s++) if (!Labyrinth.Build(spec, s * 101).Valid) bad++;
        Check(bad == 0, $"{name}: 60 other seeds all generate ({bad} failed)");
    }
    var a = Labyrinth.Build(MazeSpecs.Race[1], 4242);
    var b = Labyrinth.Build(MazeSpecs.Race[1], 4242);
    Check(a.Pas.SequenceEqual(b.Pas) && a.Ember.SequenceEqual(b.Ember), "the same seed makes the same maze (both racers run the same one)");
    Check(MazeSpecs.Solo.Take(3).All(s => s.W * 4 + 1 <= 64 && s.H * 4 + 1 <= ThreadlightGame.ViewH), "the Lit Halls fit on one screen");
    Check(MazeSpecs.Race.All(s => s.W * 4 + 1 <= 32), "race mazes fit a 32-LED window across");
}

// Walking: a mover pushed about at random never stands in a wall, and only turns at cell centres.
{
    var l = Labyrinth.Build(MazeSpecs.Solo[5], 5);
    var mv = new Mover();
    mv.Place(l, l.Start);
    var r = new Random(3);
    var inWall = 0;
    var want = -1;
    for (var i = 0; i < 40000; i++)
    {
        if (r.Next(25) == 0) want = r.Next(5) - 1;
        mv.Step(l, want);
        if (!Floor(l, mv.X, mv.Y)) inWall++;
    }
    Check(inWall == 0, $"walking never enters a wall ({inWall} times)");

    // Holding a blocked direction carries you on to the next turn that way.
    l = Labyrinth.Build(MazeSpecs.Solo[0], 7);
    var straight = Enumerable.Range(0, l.N).FirstOrDefault(c => l.Opens(c, 1) && l.Opens(l.Next(c, 1), 1) && !l.Opens(l.Next(c, 1), 0) && l.Opens(l.Next(l.Next(c, 1), 1), 0), -1);
    if (straight >= 0)
    {
        mv.Place(l, straight);
        for (var i = 0; i < 4; i++) mv.Step(l, 1);
        for (var i = 0; i < 4; i++) mv.Step(l, 0);   // Up is blocked here: carry on right.
        var ok = mv.Cell(l) == l.Next(l.Next(straight, 1), 1) && mv.AtNode;
        mv.Step(l, 0);
        Check(ok && mv.Cur == 0, "holding a turn early carries you on to it, then takes it");
    }
}

// Swapping passages never cuts the maze in two.
{
    var l = Labyrinth.Build(MazeSpecs.Solo[11], 53);
    var r = new Random(9);
    var cut = 0;
    var swaps = 0;
    for (var i = 0; i < 400; i++)
    {
        var keep = r.Next(l.N);
        var s = l.PlanSwap(r, c => c == keep, (_, _) => false);
        if (s == null) continue;
        if (l.Opens(s.A, s.K) || !l.Opens(s.C, s.D)) cut++;
        l.Apply(s);
        swaps++;
        if (!l.Connected) cut++;
    }
    Check(swaps > 350 && cut == 0, $"{swaps} passage swaps all keep every cell reachable ({cut} bad)");
}

// A bot plays 1P through the controller.
{
    var run = new Run(ThreadlightMode.Solo, snapDir);
    var g = run.Game;
    var bot = new RunnerBot(new Random(1));
    var frames = 0;
    var snapped = 0;
    var threadBad = 0;
    while (!g.Ended && frames++ < minutes * 3600)
    {
        run.Frame(bot.Next(g, 0), Input.Idle);
        if (!ThreadOk(g, 0)) threadBad++;
        if (snapDir == null) continue;
        if (snapped == 0 && g.MazeNumber(0) == 0 && g.EmbersOf(0) == 1) { run.Snap("solo-lit"); snapped++; }
        if (snapped == 1 && g.MazeNumber(0) == 4 && g.EmbersOf(0) == 2 && g.PhaseOf(0) == "Play") { run.Snap("solo-dark"); snapped++; }
        if (snapped == 2 && g.WardenOf(0) is { Scent: true } && g.PhaseOf(0) == "Play") { run.Snap("solo-scent"); snapped++; }
        if (snapped == 3 && g.MazeNumber(0) == 9 && g.PhaseOf(0) == "Intro") { run.Snap("solo-intro"); snapped++; }
        if (snapped == 4 && g.MazeNumber(0) == 9 && g.Count("SHIFT") > 0 && g.PhaseOf(0) == "Play" && g.EmbersOf(0) >= 2) { run.Snap("solo-shift"); snapped++; }
    }
    Console.WriteLine($"     bot: {frames / 3600.0:0.0} min, maze {g.MazeNumber(0) + 1}, lives {g.LivesOf(0)}, score {g.ScoreOf(0)}, "
                      + string.Join(" ", new[] { "ESCAPE", "EMBER", "CAUGHT", "LAMP OUT", "FLARE", "SNIP", "DASH", "SCENT", "SHIFT" }.Select(n => $"{n.ToLower()} {g.Count(n)}")));
    Check(g.Count("ESCAPE") >= 12, $"the bot gets through all twelve mazes on three lives ({g.Count("ESCAPE")} escaped)");
    Check(g.Count("SCENT") > 0 && g.Count("SHIFT") > 0, "the Warden finds the thread and the halls shift");
    Check(Audio.PlayCount("pickup") > 0 && Audio.PlayCount("level up") > 0, "embers and escapes make sounds");
    Check(threadBad == 0, $"the thread always runs hall by hall from its start to you ({threadBad} bad frames)");
    Check(run.OffScreen == 0, $"nothing drawn off screen ({run.OffScreen})");
    Check(run.Lights1 < frames / 15 + 10, $"button lights written only when they change ({run.Lights1} writes in {frames} frames)");
}

// The last ring, started fresh: the bot escapes each of its mazes, in one of three games of three lives.
for (var maze = 9; maze < 12; maze++)
{
    var tries = 0;
    var caught = 0;
    var escaped = false;
    while (!escaped && tries++ < 3)
    {
        var run = new Run(ThreadlightMode.Solo, snapDir, seed: tries, startMaze: maze);
        var g = run.Game;
        var bot = new RunnerBot(new Random(maze * 10 + tries));
        var lastPhase = "";
        run.Until(() => g.Ended || g.Count("ESCAPE") > 0, 60 * 600, _ =>
        {
            if (Environment.GetEnvironmentVariable("CATCHDEBUG") != null && g.PhaseOf(0) == "Hit" && lastPhase != "Hit")
            {
                var l = g.LabOf(0);
                var (px, py) = g.PlayerOf(0);
                var pc = Math.Clamp(py >> 2, 0, l.H - 1) * l.W + Math.Clamp(px >> 2, 0, l.W - 1);
                var dg = l.Distances(l.Gate, int.MaxValue, new int[l.N]);
                var w = g.WardenOf(0)!.Value;
                if (snapDir != null) run.Snap($"catch-{maze + 1}-{tries}-{g.Count("CAUGHT")}");
                Console.WriteLine($"     catch: maze {maze + 1} embers {g.EmbersOf(0)}/{l.EmberCount} to gate {dg[pc]} exits {Labyrinth.Exits(l.Pas[pc])} scent {w.Scent} thread {g.ThreadOf(0).Count} snips {g.SnipsOf(0)}");
            }
            lastPhase = g.PhaseOf(0);
            return bot.Next(g, 0);
        });
        escaped = g.Count("ESCAPE") == 1;
        caught += g.Count("CAUGHT");
    }
    Check(escaped, $"maze {maze + 1} can be escaped (game {tries}, caught {caught} times in all)");
}

// The Warden catches someone who stands still on their thread, and the lamp running dry costs a life.
{
    var run = new Run(ThreadlightMode.Solo, null);
    var g = run.Game;
    var bot = new RunnerBot(new Random(4));
    run.Until(() => g.MazeNumber(0) == 6 && g.PhaseOf(0) == "Play" && g.EmbersOf(0) == 1, 60 * 3600, _ => bot.Next(g, 0));
    var lives = g.LivesOf(0);
    var waited = 0;
    run.Until(() => g.PhaseOf(0) == "Hit", 60 * 300, i => { waited = i; return Input.Idle; });
    Console.WriteLine($"     caught after {waited / 60.0:0.0} s standing still");
    Check(g.Count("CAUGHT") > 0 && g.PhaseOf(0) == "Hit", $"standing still, the Warden finds you ({g.Count("CAUGHT")} caught)");
    run.Until(() => g.PhaseOf(0) == "Play", 600, _ => Input.Idle);
    Check(g.LivesOf(0) == lives - 1 && g.ThreadOf(0).Count == 1, "a catch costs a life and puts you back at the entrance");
}
{
    var run = new Run(ThreadlightMode.Solo, null);
    var g = run.Game;
    run.Until(() => g.Ended, 60 * 600, _ => Input.Idle);
    Check(g.Ended && g.Count("LAMP OUT") == ThreadlightGame.Lives, $"waiting in the dark, the lamp goes out three times and the game ends ({g.Count("LAMP OUT")})");
    run.Until(() => g.State != GameOverState.None, 600, _ => Input.Idle);
    Check(g.State == GameOverState.EndOfGame, $"then hands over to the score table ({g.State})");
}

// Two bots race.
{
    var run = new Run(ThreadlightMode.Race, snapDir, seed: 7);
    var g = run.Game;
    RunnerBot b1 = new(new Random(2)), b2 = new(new Random(3));
    var frames = 0;
    var snapped = false;
    while (g.State == GameOverState.None && frames++ < minutes * 3600)
    {
        run.Frame(b1.Next(g, 0), b2.Next(g, 1));
        if (snapDir != null && !snapped && g.EmbersOf(0) + g.EmbersOf(1) >= 3) { run.Snap("race"); snapped = true; }
    }
    Console.WriteLine($"     race: {frames / 3600.0:0.0} min, rounds {g.Round}, wins {g.WinsOf(0)}-{g.WinsOf(1)}, {g.State}, "
                      + string.Join(" ", new[] { "ESCAPE", "EMBER", "LAMP OUT", "FLARE" }.Select(n => $"{n.ToLower()} {g.Count(n)}")));
    Check(g.State is GameOverState.Player1Wins or GameOverState.Player2Wins && Math.Max(g.WinsOf(0), g.WinsOf(1)) == 2, $"the race ends best of three ({g.State})");
    Check(run.OffScreen == 0, $"nothing drawn off screen ({run.OffScreen})");
    var pixels = new PixelDisplay();
    g.Draw(pixels);
    // Each window's HUD line is its row 5: row 5 on the left half, row 58 (63 - 5) on the right half.
    Color line1 = pixels[10, ThreadlightGame.Top - 1], line2 = pixels[63 - 10, 63 - (ThreadlightGame.Top - 1)], top2 = pixels[63 - 10, ThreadlightGame.Top - 1];
    Check(line1 == line2 && line2.G > 0x20 && line2 != top2, $"player 2's window is turned round (their HUD line is at their end: {line2})");
}

// Hunt: a runner bot and a hunter bot, swapping roles each round.
{
    var run = new Run(ThreadlightMode.Hunt, snapDir, seed: 5);
    var g = run.Game;
    var runnerBot = new RunnerBot(new Random(6));
    var hunter = new HunterBot();
    var frames = 0;
    var runners = new HashSet<int>();
    var snapped = false;
    while (g.State == GameOverState.None && frames++ < minutes * 3600)
    {
        runners.Add(g.Runner);
        var r = runnerBot.Next(g, 0);
        var h = hunter.Next(g);
        // Player 2's stick is turned round in Hunt (the screen faces player 1), so turn the bot's round too.
        run.Frame(g.Runner == 0 ? r : h, g.Runner == 0 ? Flip(h) : Flip(r));
        if (snapDir != null && !snapped && g.WardenOf(0) is { Awake: true } && g.EmbersOf(0) >= 1 && g.PhaseOf(0) == "Play") { run.Snap("hunt"); snapped = true; }
    }
    Console.WriteLine($"     hunt: {frames / 3600.0:0.0} min, rounds {g.Round}, score {g.ScoreOf(0)}-{g.ScoreOf(1)}, {g.State}, "
                      + string.Join(" ", new[] { "ESCAPE", "EMBER", "CAUGHT", "LAMP OUT", "POUNCE", "SCENT" }.Select(n => $"{n.ToLower()} {g.Count(n)}")));
    Check(g.State is GameOverState.Player1Wins or GameOverState.Player2Wins or GameOverState.Draw && g.Round % 2 == 0, $"hunt ends after both have run ({g.State}, {g.Round} rounds)");
    Check(runners.SetEquals(new[] { 0, 1 }), "both players carry the lamp in turn");
    Check(g.Count("CAUGHT") + g.Count("ESCAPE") >= 2, "rounds end by catching or escaping");
    Check(run.OffScreen == 0, $"nothing drawn off screen ({run.OffScreen})");
}

// Wanderers: random play, start to finish.
for (var i = 0; i < 6; i++)
{
    var mode = (ThreadlightMode)(i % 3);
    var run = new Run(mode, null, seed: i);
    var g = run.Game;
    Wanderer w1 = new(new Random(i)), w2 = new(new Random(100 + i));
    var frames = 0;
    var threadBad = 0;
    while (g.State == GameOverState.None && frames++ < 60 * 60 * 25)
    {
        run.Frame(w1.Next(), w2.Next());
        if (mode != ThreadlightMode.Race && !ThreadOk(g, 0)) threadBad++;
    }
    Console.WriteLine($"     wanderer {i} ({mode}): {g.State} after {frames / 3600.0:0.0} min; "
                      + string.Join(" ", new[] { "EMBER", "ESCAPE", "CAUGHT", "LAMP OUT", "FLARE", "SNIP", "DASH", "POUNCE" }.Where(n => g.Count(n) > 0).Select(n => $"{n.ToLower()} {g.Count(n)}")));
    Check(run.OffScreen == 0 && threadBad == 0, $"wanderer {i}: nothing drawn off screen, thread whole ({run.OffScreen}, {threadBad})");
    if (mode == ThreadlightMode.Solo) Check(g.State == GameOverState.EndOfGame && g.FinalScore == g.ScoreOf(0), $"wanderer {i}: the game ends and the score goes to the table ({g.State})");
}

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

static bool Floor(Labyrinth l, int x, int y)
{
    int ix = x >> 2, iy = y >> 2, rx = x & 3, ry = y & 3;
    if (rx != 0 && ry != 0) return ix < l.W && iy < l.H;
    if (rx == 0 && ry != 0) return ix > 0 && ix < l.W && l.Opens(iy * l.W + ix, 3);
    if (ry == 0 && rx != 0) return iy > 0 && iy < l.H && l.Opens(iy * l.W + ix, 0);
    return false;
}

static bool ThreadOk(ThreadlightGame g, int b)
{
    var th = g.ThreadOf(b);
    var l = g.LabOf(b);
    if (th.Count == 0 || th.Distinct().Count() != th.Count) return false;
    for (var i = 1; i < th.Count; i++)
    {
        var ok = false;
        for (var d = 0; d < 4; d++)
            if (l.Opens(th[i - 1], d) && l.Next(th[i - 1], d) == th[i]) ok = true;
        if (!ok) return false;
    }
    return true;
}

static Input Flip(Input i)
{
    var s = JoystickDirection.None;
    if (i.Stick.IsUp()) s |= JoystickDirection.Down;
    if (i.Stick.IsDown()) s |= JoystickDirection.Up;
    if (i.Stick.IsLeft()) s |= JoystickDirection.Right;
    if (i.Stick.IsRight()) s |= JoystickDirection.Left;
    return i with { Stick = s };
}

record struct Input(JoystickDirection Stick, Buttons Buttons = Buttons.None)
{
    public static readonly Input Idle = new(JoystickDirection.None);
    public static readonly JoystickDirection[] Dirs = { JoystickDirection.Up, JoystickDirection.Right, JoystickDirection.Down, JoystickDirection.Left };
}

/// <summary>Plays a game frame by frame through both controllers, one tick a frame.</summary>
class Run
{
    private readonly Pad pad1 = new(), pad2 = new();
    private readonly CheckingDisplay display = new();
    private readonly string? snapDir;
    private double clock;

    public Run(ThreadlightMode mode, string? snapDir, int seed = 1, int startMaze = 0)
    {
        Game = new ThreadlightGame(mode, () => clock, seed, startMaze);
        this.snapDir = snapDir;
    }

    public ThreadlightGame Game { get; }
    public int OffScreen => display.OffScreen;
    public int Lights1 => pad1.Writes;

    public void Frame(Input p1, Input p2)
    {
        pad1.Now = p1;
        pad2.Now = p2;
        Game.HandleInput(pad1);
        Game.Handle2PInput(pad2);
        clock += 1000.0 / ThreadlightGame.TicksPerSecond;
        Game.Update();
        Game.Draw(display);
    }

    public void Until(Func<bool> done, int max, Func<int, Input> input)
    {
        for (var i = 0; i < max && !done(); i++) Frame(input(i), Input.Idle);
    }

    public void Snap(string name)
    {
        var pixels = new PixelDisplay();
        Game.Draw(pixels);
        pixels.SavePng(Path.Combine(snapDir!, name + ".png"));
    }
}

/// <summary>Walks the shortest way to the nearest ember (the gate once it's open). When the Warden is awake and
/// close, runs from it instead, snipping the thread if it has the scent and dashing if it can. Flares once a maze
/// in the dark.</summary>
class RunnerBot
{
    private readonly Random random;
    private int dir = -1, lastMaze = -1, lastRound = -1;
    private bool flared;

    public RunnerBot(Random random) => this.random = random;

    public Input Next(ThreadlightGame g, int b)
    {
        var l = g.LabOf(b);
        if (g.MazeNumber(b) != lastMaze || g.Round != lastRound)
        {
            lastMaze = g.MazeNumber(b);
            lastRound = g.Round;
            flared = false;
        }
        var (x, y) = g.PlayerOf(b);
        if (g.PhaseOf(b) != "Play") return Input.Idle;
        var buttons = Buttons.None;
        if ((x & 3) == 2 && (y & 3) == 2)
        {
            var c = (y >> 2) * l.W + (x >> 2);
            var w = g.WardenOf(b);
            var wc = w is { } ww ? Math.Clamp(ww.Y >> 2, 0, l.H - 1) * l.W + Math.Clamp(ww.X >> 2, 0, l.W - 1) : -1;
            var near = l.Distances(c, 5, new int[l.N]);
            // Cells within two steps of an awake Warden count as walls when planning the way.
            var danger = new bool[l.N];
            if (w is { Awake: true } && wc >= 0)
            {
                var dw = l.Distances(wc, 2, new int[l.N]);
                for (var i = 0; i < l.N; i++) danger[i] = dw[i] >= 0 && i != c;
            }
            var target = -1;
            var fromMe = Safe(l, c, danger);
            for (var i = 0; i < l.N; i++)
                if (l.Ember[i] && fromMe[i] >= 0 && (target < 0 || fromMe[i] < fromMe[target])) target = i;
            if (target < 0 && g.GateOpen(b) && fromMe[l.Gate] >= 0) target = l.Gate;
            if (w is { Awake: true } wa && wc >= 0 && (target < 0 || (near[wc] >= 0 && near[wc] <= 2)))
            {
                // Run: to the cell reached most ahead of the Warden, junctions before dead ends, by a way that
                // doesn't pass it.
                var fromW = l.Distances(wc, int.MaxValue, new int[l.N]);
                danger[c] = false;
                var mine = Safe(l, c, danger);
                int safest = -1;
                float score = float.MinValue;
                for (var i = 0; i < l.N; i++)
                {
                    if (mine[i] < 0) continue;
                    var s = fromW[i] - mine[i] * 0.6f + (Labyrinth.Exits(l.Pas[i]) >= 3 ? 4 : Labyrinth.Exits(l.Pas[i]) == 1 ? -6 : 0) + (float)random.NextDouble() * 4;
                    if (s > score) { score = s; safest = i; }
                }
                dir = -1;
                if (safest >= 0 && safest != c)
                {
                    var back = Safe(l, safest, danger);
                    for (var k = 0; k < 4; k++)
                        if (l.Opens(c, k) && back[l.Next(c, k)] == back[c] - 1) dir = k;
                }
                if (dir < 0)
                    for (var k = 0; k < 4; k++)
                        if (l.Opens(c, k) && (dir < 0 || fromW[l.Next(c, k)] > fromW[l.Next(c, dir)])) dir = k;
                if (wa.Scent && g.SnipsOf(b) > 0) buttons |= Buttons.Blue;
                buttons |= Buttons.Red;
            }
            else
            {
                if (target < 0) target = l.Gate;
                danger[c] = false;
                var d = Safe(l, target, danger);
                if (d[c] < 0) d = l.Distances(target, int.MaxValue, new int[l.N]);
                dir = -1;
                for (var k = 0; k < 4; k++)
                    if (l.Opens(c, k) && d[l.Next(c, k)] == d[c] - 1) dir = k;
            }
            if (!flared && !l.Spec.Lit && random.Next(40) == 0)
            {
                buttons |= Buttons.Green;
                flared = true;
            }
        }
        return new Input(dir >= 0 ? Input.Dirs[dir] : JoystickDirection.None, buttons);
    }

    /// <summary>Steps from <paramref name="src"/> along open halls, never through a blocked cell; -1 where unreached.</summary>
    private static int[] Safe(Labyrinth l, int src, bool[] blocked)
    {
        var d = new int[l.N];
        Array.Fill(d, -1);
        d[src] = 0;
        var q = new Queue<int>();
        q.Enqueue(src);
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            for (var k = 0; k < 4; k++)
            {
                if (!l.Opens(c, k)) continue;
                var n = l.Next(c, k);
                if (d[n] >= 0 || blocked[n]) continue;
                d[n] = d[c] + 1;
                q.Enqueue(n);
            }
        }
        return d;
    }
}

/// <summary>Steers the Warden in Hunt: the shortest way to the lamp, pouncing when it's close.</summary>
class HunterBot
{
    private int dir = -1;

    public Input Next(ThreadlightGame g)
    {
        if (g.PhaseOf(0) != "Play" || g.WardenOf(0) is not { } w) return Input.Idle;
        var l = g.LabOf(0);
        var buttons = Buttons.None;
        if ((w.X & 3) == 2 && (w.Y & 3) == 2)
        {
            var c = (w.Y >> 2) * l.W + (w.X >> 2);
            var (px, py) = g.PlayerOf(0);
            var pc = Math.Clamp(py >> 2, 0, l.H - 1) * l.W + Math.Clamp(px >> 2, 0, l.W - 1);
            var d = l.Distances(pc, int.MaxValue, new int[l.N]);
            dir = -1;
            for (var k = 0; k < 4; k++)
                if (l.Opens(c, k) && d[l.Next(c, k)] == d[c] - 1) dir = k;
            if (d[c] <= 3) buttons |= Buttons.Red;
        }
        return new Input(dir >= 0 ? Input.Dirs[dir] : JoystickDirection.None, buttons);
    }
}

class Wanderer
{
    private readonly Random random;
    private JoystickDirection stick;
    private int hold;

    public Wanderer(Random random) => this.random = random;

    public Input Next()
    {
        if (--hold <= 0)
        {
            stick = new[] { JoystickDirection.Left, JoystickDirection.Right, JoystickDirection.Down, JoystickDirection.Up, JoystickDirection.None }[random.Next(5)];
            hold = 10 + random.Next(60);
        }
        var b = Buttons.None;
        if (random.Next(400) == 0) b |= Buttons.Green;
        if (random.Next(300) == 0) b |= Buttons.Blue;
        if (random.Next(200) == 0) b |= Buttons.Red;
        return new Input(stick, b);
    }
}

class Pad : IPlayerConsole
{
    public Input Now = Input.Idle;
    public int Writes;
    public JoystickDirection ReadJoystick() => Now.Stick;
    public Buttons ReadButtons() => Now.Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Writes++;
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
    public Color this[int x, int y] => pixels[x, y];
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
        var tail = new byte[4];
        WriteInt(tail, 0, (int)(crc ^ 0xffffffffu));
        s.Write(tail);
    }
}
