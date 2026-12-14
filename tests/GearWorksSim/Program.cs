using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using GearWorks;

// Headless checks for Gear Works. `-- design [n...]` runs the offline level designer instead;
// `-- table` prints only the solver table. GEARWORKS_SNAP=<dir> saves PNG frames (each LED an
// 8x8 dot); GEARWORKS_ANIM=1 adds a run of frames from the last workshop's run-up.
Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off");
if (args.Length > 0 && args[0] == "design") { Drafts.Run(args.Skip(1).ToArray()); return 0; }
bool tableOnly = args.Contains("table");
int failures = 0;
void Check(bool ok, string name)
{
    if (!ok || !tableOnly) Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}");
    if (!ok) failures++;
}

// ---------- Every workshop: solvable, par proven minimal, tight, reachable ----------
var table = new List<string>
{
    "| # | Workshop | Lesson | Pegs | Tray | Par | Min solutions | All solutions (irreducible) | Search states |",
    "|---|---|---|---|---|---|---|---|---|",
};
var directions = new[] { (1, 0, JoystickDirection.Right), (-1, 0, JoystickDirection.Left), (0, 1, JoystickDirection.Down), (0, -1, JoystickDirection.Up) };
for (int li = 0; li < Workshop.Levels.Count; li++)
{
    var level = Workshop.Levels[li];
    var report = Solver.Solve(level, all: true, maxStates: 6_000_000);
    string tag = $"{li + 1:00} {level.Name}";
    Check(report.Complete, $"{tag}: exhaustive search completes ({report.States} states)");
    Check(report.MinParts > 0 && report.MinParts == level.Par, $"{tag}: par {level.Par} is the proven minimum ({report.MinParts})");
    var stored = level.Solutions.Select(Solver.Key).ToHashSet();
    var found = report.MinSolutions.Select(Solver.Key).ToHashSet();
    Check(stored.SetEquals(found), $"{tag}: stored solutions are exactly the {found.Count} minimal solutions");
    bool storedValid = level.Solutions.All(s =>
    {
        var left = level.Remaining(s);
        if (left.Any(n => n < 0)) return false;
        var empty = new byte[s.Length];
        for (int h = 0; h < s.Length; h++)
            if (s[h] != 0 && level.Blocker(Without(s, h), h, Piece.FromCode(s[h])) != -1) return false;
        return Transmission.Trace(level, s).Solved;
    });
    Check(storedValid, $"{tag}: each stored solution fits the tray, has no clash and runs every machine");
    Check(!Transmission.Trace(level, new byte[level.Holes.Count]).Solved, $"{tag}: the empty bench is unsolved");
    bool reachable = true;
    var seen = new HashSet<int> { 0 }; var q = new Queue<int>(); q.Enqueue(0);
    while (q.TryDequeue(out int h))
        foreach (var (dx, dy, _) in directions) { int n = level.Neighbor(h, dx, dy); if (seen.Add(n)) q.Enqueue(n); }
    reachable &= seen.Count == level.Holes.Count;
    // And back: every peg can reach every other (the neighbour graph is strongly connected).
    for (int start = 0; start < level.Holes.Count && reachable; start++)
    {
        var s2 = new HashSet<int> { start }; var q2 = new Queue<int>(); q2.Enqueue(start);
        while (q2.TryDequeue(out int h))
            foreach (var (dx, dy, _) in directions) { int n = level.Neighbor(h, dx, dy); if (s2.Add(n)) q2.Enqueue(n); }
        reachable &= s2.Count == level.Holes.Count;
    }
    Check(reachable, $"{tag}: the stick reaches every peg from every peg");
    bool clean = level.Holes.All(hp => level.Obstacles.All(o => !o.Hits(hp.X, hp.Y, 1))) &&
        level.Holes.All(hp => hp.Y >= 9 && hp.Y <= 54 && hp.X >= 2 && hp.X <= 61);
    for (int a = 0; a < level.F; a++)
    for (int b = a + 1; b < level.F; b++)
    {
        var fa = level.Fixtures[a]; var fb = level.Fixtures[b];
        int d2 = (fa.X - fb.X) * (fa.X - fb.X) + (fa.Y - fb.Y) * (fa.Y - fb.Y);
        int sum = fa.Piece.MaxRadius + fb.Piece.MaxRadius + 2;
        if (d2 < sum * sum) clean = false;
    }
    Check(clean, $"{tag}: pegs on the bench and clear of bolts; fixtures don't overlap in either deck");
    table.Add($"| {li + 1} | {level.Name} | {level.Lesson} | {level.Holes.Count} | {TrayText(level)} | {level.Par} | {report.MinSolutions.Count} | {report.AllSolutions} ({report.Irreducible}) | {report.States:N0} |");
}
Console.WriteLine();
foreach (var line in table) Console.WriteLine(line);
Console.WriteLine();
if (tableOnly) return failures == 0 ? 0 : 1;

// ---------- Hints: from an empty bench and from a cluttered one, hints alone solve it ----------
bool hintsSolve = true; int worstHints = 0;
var rng = new Random(5);
foreach (var level in Workshop.Levels)
{
    for (int trial = 0; trial < 3; trial++)
    {
        var s = new byte[level.Holes.Count];
        if (trial > 0)
        {
            // Clutter: a few random legal placements first.
            for (int k = 0; k < 4; k++)
            {
                int h = rng.Next(s.Length); var p = level.Options[rng.Next(level.Options.Count)];
                if (s[h] == 0 && level.Remaining(s)[p.Kind] > 0 && level.Blocker(s, h, p) == -1) s[h] = p.Code;
            }
        }
        int steps = 0;
        while (!Transmission.Trace(level, s).Solved && steps < 40)
        {
            if (Solver.Hint(level, s) is not var (h, p)) break;
            if (!p.IsEmpty && (level.Remaining(s)[p.Kind] <= 0 || level.Blocker(s, h, p) != -1)) break;
            s[h] = p.Code; steps++;
        }
        hintsSolve &= Transmission.Trace(level, s).Solved;
        worstHints = Math.Max(worstHints, steps);
    }
}
Check(hintsSolve, $"repeated hints solve every workshop from empty and cluttered benches (at most {worstHints} hints)");

// ---------- Mechanics on small hand-made benches ----------
Check(new Ratio(6, 4) == new Ratio(3, 2) && new Ratio(3, 2).Mesh(4, 6) == new Ratio(-1), "rational ratios reduce and reverse exactly");
var tri = new GearLevel("T", "T", 0, "motor 20,30 L; out 26,38 M 1 flywheel; inv L1; holes 32,30");
var triState = new byte[1]; triState[0] = new Piece(3, 0).Code;
var triResult = Transmission.Trace(tri, triState);
Check(triResult.Locked && !triResult.Solved, "an odd loop (L-L-M triangle on a 6/8/10 diagonal) locks the bench");
var duo = new GearLevel("T", "T", 0, "motor 10,30 M; motor 26,30 M; out 40,40 M 1 flywheel; inv M1; holes 18,30");
var duoState = new byte[] { new Piece(2, 0).Code };
Check(!Transmission.Trace(duo, duoState).Locked, "two CW motors agree through one shared idler");
var duo2 = new GearLevel("T", "T", 0, "motor 10,30 M; motor 26,30 M -1; out 18,38 M -1 flywheel; inv M1; holes 18,30");
Check(Transmission.Trace(duo2, duoState).Locked, "a CW and a CCW motor fight through one idler: locked");
var bell = new GearLevel("T", "T", 0, "motor 10,30 M; bell 18,40 M; out 26,30 M 1 flywheel; inv M1 S1; holes 18,30 18,34");
var bellState = new byte[] { new Piece(2, 0).Code, 0 };
var bellResult = Transmission.Trace(bell, bellState);
Check(bellResult.Solved, "a bell out of reach stays still: solved");
Check(bell.Blocker(bellState, 1, new Piece(1, 0)) != -1, "a gear overlapping a placed gear is refused");
var bell2 = new GearLevel("T", "T", 0, "motor 10,30 M; bell 18,40 M; out 26,30 M 1 flywheel; inv M1; holes 18,32");
var ring = Transmission.Trace(bell2, new byte[] { new Piece(2, 0).Code });
Check(!ring.Solved && ring.RingingBells.Count == 0, "a gear 2px off its mesh neither meshes nor drives");
var bell3 = new GearLevel("T", "T", 0, "motor 10,30 M; bell 18,38 M; out 26,30 M 1 flywheel; inv M1; holes 18,30");
var rung = Transmission.Trace(bell3, new byte[] { new Piece(2, 0).Code });
Check(rung.RingingBells.Count == 1 && !rung.Solved && rung.RunningMachines.Count == 1, "driving a bell rings it and fails the bench even with the machine at speed");
var comp = new GearLevel("T", "T", 0, "motor 10,30 M; out 24,30 rS 6 dynamo; inv SL1; holes 16,30");
var compState = new byte[] { new Piece(1, 3).Code };
var compResult = Transmission.Trace(comp, compState);
Check(compResult.Solved && compResult.Speeds[1] == new Ratio(6), "a compound S/L shaft steps CW 1X up to a rear-deck CW 6X");
Check(!Transmission.Trace(comp, new byte[] { new Piece(3, 1).Code }).Solved, "the flipped compound does not");
var diag = new GearLevel("T", "T", 0, "motor 10,20 M; out 16,28 L -2/3 piston; inv L1; holes 30,40");
Check(Transmission.Trace(diag, new byte[1]).Solved, "a medium and a large mesh on the (6,8) diagonal");
var edge = new GearLevel("T", "T", 0, "motor 20,30 M; out 40,30 M 1 flywheel; inv L1; holes 4,30 30,30");
Check(edge.Blocker(new byte[2], 0, new Piece(3, 0)) == -2 - edge.Obstacles.Count, "a gear hanging off the bench is refused");
var bolt = new GearLevel("T", "T", 0, "motor 20,30 M; out 40,30 M 1 flywheel; bolt 30,36 1; inv L1; holes 30,30");
Check(bolt.Blocker(new byte[1], 0, new Piece(3, 0)) == -2 && bolt.Blocker(new byte[1], 0, new Piece(1, 0)) == -1, "bolts block big gears and let small ones by");

// ---------- Controls, both seats, and the whole campaign by scripted play ----------
string? snaps = Environment.GetEnvironmentVariable("GEARWORKS_SNAP");
bool animate = Environment.GetEnvironmentVariable("GEARWORKS_ANIM") == "1";
if (snaps != null) Directory.CreateDirectory(snaps);
var panel = new Panel();
var p1 = new Pad(); var p2 = new Pad();
void Frame(GearWorksGame game, string? name = null)
{
    game.Draw(panel);
    panel.Record();
    if (name != null && snaps != null) panel.SavePng(Path.Combine(snaps, name + ".png"));
}
void Tick(GearWorksGame game, int n = 1)
{
    for (int i = 0; i < n; i++) { game.HandleInput(p1); game.Handle2PInput(p2); game.Update(); Frame(game); }
}
void Tap(GearWorksGame g, Pad p, Buttons b) { p.Buttons = b; Tick(g); p.Buttons = Buttons.None; Tick(g); }
JoystickDirection Flip(JoystickDirection d) => d switch
{
    JoystickDirection.Right => JoystickDirection.Left, JoystickDirection.Left => JoystickDirection.Right,
    JoystickDirection.Up => JoystickDirection.Down, _ => JoystickDirection.Up,
};
void Move(GearWorksGame g, int desired, int player = 1)
{
    var pad = player == 1 ? p1 : p2;
    int start = g.Cursor(player);
    var seenM = new HashSet<int> { start }; var qm = new Queue<int>(); qm.Enqueue(start);
    var path = new Dictionary<int, (int Parent, JoystickDirection Direction)>();
    while (qm.TryDequeue(out int current))
    {
        if (current == desired) break;
        foreach (var (dx, dy, dir) in directions)
        { int next = g.Level.Neighbor(current, dx, dy); if (seenM.Add(next)) { qm.Enqueue(next); path[next] = (current, dir); } }
    }
    var list = new Stack<JoystickDirection>();
    for (int i = desired; i != start;) { var p = path[i]; list.Push(p.Direction); i = p.Parent; }
    while (list.TryPop(out var dir))
    {
        pad.Stick = player == 2 ? Flip(dir) : dir; Tick(g); pad.Stick = JoystickDirection.None; Tick(g);
    }
    if (g.Cursor(player) != desired) throw new Exception("Cursor did not reach peg");
}
void Choose(GearWorksGame g, Piece piece, int player = 1)
{
    for (int k = 0; k < 20 && g.Selected(player) != piece; k++) Tap(g, player == 1 ? p1 : p2, Buttons.Blue);
    if (g.Selected(player) != piece) throw new Exception($"Could not select {piece.Name}");
}
void Place(GearWorksGame g, int hole, Piece piece, int player = 1)
{
    Move(g, hole, player);
    var pad = player == 1 ? p1 : p2;
    if (g.Pieces[hole] != 0) Tap(g, pad, Buttons.Red);
    Choose(g, piece, player);
    Tap(g, pad, Buttons.Green);
    if (g.Pieces[hole] != piece.Code) throw new Exception($"{g.Level.Name}: {piece.Name} not fitted on peg {hole}");
}

var solo = new GearWorksGame();
Frame(solo, "00-title");
p1.Buttons = Buttons.Green; Tick(solo, 3);
Check(solo.Phase == WorkshopPhase.Briefing, "a held launch button cannot also start the game");
p1.Buttons = Buttons.None; Tick(solo);
p1.Stick = JoystickDirection.Right; Tick(solo); p1.Stick = JoystickDirection.None; Tick(solo);
Check(solo.PickedHall == 1, "the stick picks a later hall on the title");
Frame(solo, "00-title-hall2");
p1.Stick = JoystickDirection.Left; Tick(solo); p1.Stick = JoystickDirection.None; Tick(solo);
Tap(solo, p1, Buttons.Green);
Check(solo.Phase == WorkshopPhase.Build && solo.LevelIndex == 0 && solo.PartsPlaced == 0, "Green starts hall 1 without fitting a part");
Tick(solo, 4);
Frame(solo, "01-banner");
var first = solo.Level;
var sol = first.Solutions[0];
int target = Array.FindIndex(sol, c => c != 0);
var want = Piece.FromCode(sol[target]);
// A wrong part first: Green fits the selected part; Green again swaps it; Red lifts it.
Move(solo, target);
Frame(solo, "02-ghost");
var wrong = first.Options.First(o => o != want);
Choose(solo, wrong);
Tap(solo, p1, Buttons.Green);
Check(solo.Pieces[target] == wrong.Code && solo.PartsPlaced == 1, "Green fits the selected part on an empty peg");
Tap(solo, p1, Buttons.Green);
Check(solo.Pieces[target] != wrong.Code && solo.Pieces[target] != 0, "Green on a full peg swaps in the next part");
Tap(solo, p1, Buttons.Red);
Check(solo.Pieces[target] == 0, "Red lifts the part back into the tray");
Tap(solo, p1, Buttons.Red);
Check(solo.Pieces[target] != 0, "Red on an empty peg undoes the last edit");
Tap(solo, p1, Buttons.Red);
int optionBefore = first.Options.ToList().IndexOf(solo.Selected(1));
Tap(solo, p1, Buttons.Blue);
Check(first.Options.ToList().IndexOf(solo.Selected(1)) == (optionBefore + 1) % first.Options.Count, "a Blue tap picks the next part in the tray");
p1.Buttons = Buttons.Blue; Tick(solo, GearWorksGame.HintHoldSteps + 2); p1.Buttons = Buttons.None; Tick(solo);
Check(solo.Hints == 1 && solo.PartsPlaced == 1, "holding Blue gives one hint, which fits one part");
Frame(solo, "03-hint");
for (int k = 0; k < 12 && !solo.Result.Solved; k++) { p1.Buttons = Buttons.Blue; Tick(solo, GearWorksGame.HintHoldSteps + 1); p1.Buttons = Buttons.None; Tick(solo); }
Check(solo.Result.Solved, "hints finish the first workshop");
Tick(solo, GearWorksGame.HoldSteps + 2);
Check(solo.Phase == WorkshopPhase.Running && solo.LastAward < GearWorksGame.BaseAward(first), $"the machines run once proven; hints cost score ({solo.LastAward})");
Tick(solo, 20); Frame(solo, "04-runup");
Tick(solo, 25); Frame(solo, "05-card");
Tick(solo, GearWorksGame.ClearSteps);
Check(solo.Phase == WorkshopPhase.Build && solo.LevelIndex == 1, "the next workshop follows");

// A blocked placement is refused.
bool sawBlock = false;
{
    var g = solo; var lv = g.Level;
    for (int h = 0; h < lv.Holes.Count && !sawBlock; h++)
        foreach (var o in lv.Options)
        {
            if (lv.Blocker(g.Pieces, h, o) == -1) continue;
            Move(g, h); Choose(g, o);
            int before = g.PartsPlaced;
            Tap(g, p1, Buttons.Green);
            sawBlock = g.Pieces[h] == 0 && g.PartsPlaced == before;
            Frame(g, "06-blocked");
            break;
        }
}
Check(sawBlock, "a part that would clash, hang off the bench or hit a bolt is refused");

var coop = new GearWorksGame(true); Tick(coop);
p2.Stick = JoystickDirection.Left; Tick(coop); p2.Stick = JoystickDirection.None; Tick(coop);
Check(coop.PickedHall == 1, "P2's inverted stick picks halls from the far seat");
p2.Stick = JoystickDirection.Right; Tick(coop); p2.Stick = JoystickDirection.None; Tick(coop);
Tap(coop, p2, Buttons.Green);
Check(coop.Phase == WorkshopPhase.Build && coop.PickedHall == 0, "P2 can start CO-OP");
Check(coop.Cursor(1) != coop.Cursor(2), "the seats start at opposite ends of the bench");
{
    var lv = coop.Level; var s = lv.Solutions[0];
    int h = Array.FindIndex(s, c => c != 0);
    Move(coop, h, 1); Move(coop, h, 2);
    Choose(coop, Piece.FromCode(s[h]), 1); Choose(coop, Piece.FromCode(s[h]), 2);
    int movesBefore = coop.Moves;
    p1.Buttons = p2.Buttons = Buttons.Green; Tick(coop);
    p1.Buttons = p2.Buttons = Buttons.None; Tick(coop);
    Check(coop.Moves == movesBefore + 1 && coop.Pieces[h] == s[h], "simultaneous presses on one peg act once");
}
Frame(coop, "07-coop");

// Wrong turns: a part that locks the train, rings a bell, or drives a machine at the wrong speed
// is fitted (through the controls), shown, and lifted again.
var traps = new HashSet<string>();
string Kind(GearLevel lv, byte[] t)
{
    var r = Transmission.Trace(lv, t);
    return r.Locked ? "lock" : r.RingingBells.Count > 0 ? "bell" :
        lv.Machines.Any(i => r.Speeds[i] is Ratio v && v != lv.Fixtures[i].Speed) ? "wrong" : "";
}
IEnumerable<(int H, Piece P, byte[] After)> Moves(GearLevel lv, byte[] s)
{
    var left = lv.Remaining(s); var r = Transmission.Trace(lv, s);
    for (int h = 0; h < lv.Holes.Count; h++)
    {
        if (s[h] != 0) continue;
        foreach (var p in lv.Options)
        {
            if (left[p.Kind] <= 0 || lv.Blocker(s, h, p) != -1 || !Solver.MeshesDriven(lv, s, r, h, p)) continue;
            var t = (byte[])s.Clone(); t[h] = p.Code;
            yield return (h, p, t);
        }
    }
}
void Trap(GearWorksGame g)
{
    var lv = g.Level;
    // One or two driven parts away from the bench as it is.
    List<(int H, Piece P)>? found = null; string kind = "";
    foreach (var (h, p, t) in Moves(lv, g.Pieces))
    {
        var k = Kind(lv, t);
        if (k != "" && !traps.Contains(k)) { found = new() { (h, p) }; kind = k; break; }
        if (k != "" || traps.Contains("wrong")) continue;
        foreach (var (h2, p2, t2) in Moves(lv, t))
            if (Kind(lv, t2) == "wrong") { found = new() { (h, p), (h2, p2) }; kind = "wrong"; break; }
        if (found != null) break;
    }
    if (found == null) return;
    foreach (var (h, p) in found) Place(g, h, p);
    Tick(g, 20);
    var now = g.Result;
    bool shown = kind switch { "lock" => now.Locked, "bell" => now.RingingBells.Count > 0, _ => !now.Solved && now.RunningMachines.Count < lv.Machines.Count };
    Check(shown && g.Phase == WorkshopPhase.Build, $"trap '{kind}' in {lv.Name}: fitted, shown, bench not solved");
    Frame(g, $"trap-{kind}-a");
    Tick(g, 12);
    Frame(g, $"trap-{kind}-b");
    foreach (var (h, _) in Enumerable.Reverse(found)) { Move(g, h); Tap(g, p1, Buttons.Red); }
    Check(found.All(f => g.Pieces[f.H] == 0), $"trap '{kind}': Red lifts the parts again");
    traps.Add(kind);
}

int Play(GearWorksGame game, bool alternate)
{
    int loops = 0, lastRoom = -1, placed = 0;
    while (game.State == GameOverState.None && loops++ < 4000)
    {
        if (game.Phase == WorkshopPhase.Build)
        {
            if (lastRoom != game.LevelIndex)
            {
                Tick(game, 3); Frame(game, $"room-{game.LevelIndex + 1:00}-{game.HighScoreKey}-a"); lastRoom = game.LevelIndex;
                if (!alternate) { Tick(game, 70); Frame(game, $"room-{game.LevelIndex + 1:00}-{game.HighScoreKey}-empty"); }
            }
            var lv = game.Level; var goal = lv.Solutions[0];
            if (!alternate && game.PartsPlaced > 0 && traps.Count < 3) Trap(game);
            // Build like a player: grow the train from the motor, each new part meshing a turning gear.
            var wrongs = Enumerable.Range(0, goal.Length).Where(i => game.Pieces[i] != goal[i]).ToList();
            int h = wrongs.Count == 0 ? -1 : wrongs.FirstOrDefault(i => goal[i] != 0 &&
                Solver.MeshesDriven(lv, game.Pieces, game.Result, i, Piece.FromCode(goal[i])), wrongs[0]);
            if (h < 0) { Tick(game, 4); continue; }
            int player = alternate && (placed % 2 == 1) ? 2 : 1;
            if (goal[h] == 0) { Move(game, h, player); Tap(game, player == 1 ? p1 : p2, Buttons.Red); }
            else Place(game, h, Piece.FromCode(goal[h]), player);
            placed++;
            if (game.Phase == WorkshopPhase.Build && Enumerable.Range(0, goal.Length).Count(i => game.Pieces[i] != goal[i]) == 1)
                Frame(game, $"room-{game.LevelIndex + 1:00}-{game.HighScoreKey}-b");
        }
        else if (game.Phase == WorkshopPhase.Running)
        {
            if (animate && game.LevelIndex == Workshop.Levels.Count - 1 && game.HighScoreKey.EndsWith("1p"))
                for (int f = 0; f < 60; f++) { Frame(game, $"anim-{f:00}"); Tick(game); }
            Tick(game, 30); Frame(game, $"power-{game.LevelIndex + 1:00}-{game.HighScoreKey}");
            Tick(game, GearWorksGame.ClearSteps);
        }
        else Tick(game, 20);
        if (game.Phase == WorkshopPhase.Complete) Frame(game, $"finish-{game.HighScoreKey}");
    }
    return game.Score;
}
// Solo carries on from workshop 2; CO-OP from where it is, alternating seats.
int soloScore = Play(solo, false);
Check(traps.Count == 3, $"the campaign shows every kind of wrong turn ({string.Join(", ", traps)})");
Check(solo.State == GameOverState.ScoreComplete && soloScore > 0, $"1P: the whole campaign completes by scripted play ({soloScore} points)");
int coopScore = Play(coop, true);
Check(coop.State == GameOverState.TeamWins && coopScore > 0, $"CO-OP: the whole campaign completes with both seats fitting parts ({coopScore} points)");
int maxScore = Workshop.Levels.Sum(GearWorksGame.BaseAward);
Check(coopScore == maxScore, $"perfect par play scores the maximum {maxScore}");
// Starting at the last hall scores only that hall.
var late = new GearWorksGame();
Tick(late); p1.Stick = JoystickDirection.Left; Tick(late); p1.Stick = JoystickDirection.None; Tick(late);
Tap(late, p1, Buttons.Green);
Check(late.Level.Hall == GearWorksGame.HallCount - 1, "the hall picker wraps to the last hall");
int lateScore = Play(late, false);
Check(late.State == GameOverState.ScoreComplete && lateScore < maxScore / 2, $"starting at the last hall completes it, scoring less ({lateScore})");

Check(panel.Peak <= 44.1, $"cabinet mean max-channel brightness within budget (mean {panel.Avg:F1}, peak {panel.Peak:F1}/255)");
Check(panel.Min > 0 && panel.Frames > 100 && panel.Unique > 50, $"renderer produces distinct, nonblank frames ({panel.Frames}, {panel.Unique} distinct)");
Console.WriteLine(failures == 0 ? "ALL OK" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;

static byte[] Without(byte[] s, int h) { var t = (byte[])s.Clone(); t[h] = 0; return t; }
static string TrayText(GearLevel l) => string.Join(" ", Enumerable.Range(0, Inventory.Kinds).Where(k => l.Stock[k] > 0)
    .Select(k => (k < 3 ? Inventory.Names[k] : Inventory.Names[k][0] + "/" + Inventory.Names[k][1]) + (l.Stock[k] > 1 ? "×" + l.Stock[k] : "")));

sealed class Pad : IPlayerConsole
{
    public Buttons Buttons;
    public JoystickDirection Stick;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

sealed class Panel : IDisplay
{
    public int Width => 64; public int Height => 64;
    public byte[] Pixels { get; } = new byte[64 * 64 * 3];
    public int Frames { get; private set; }
    public double Peak { get; private set; }
    public double Min { get; private set; } = double.MaxValue;
    private double total;
    private readonly HashSet<uint> frameHashes = new();
    public int Unique => frameHashes.Count;
    public double Avg => total / Math.Max(1, Frames);
    public void Record()
    {
        double sum = 0; for (int i = 0; i < Pixels.Length; i += 3) sum += Math.Max(Pixels[i], Math.Max(Pixels[i + 1], Pixels[i + 2]));
        sum /= 4096; Peak = Math.Max(Peak, sum); Min = Math.Min(Min, sum); total += sum; Frames++;
        uint hash = 2166136261; foreach (byte b in Pixels) hash = unchecked((hash ^ b) * 16777619); frameHashes.Add(hash);
    }
    public void SetPixel(int x, int y, Color c)
    {
        if ((uint)x >= 64 || (uint)y >= 64) throw new Exception($"Out of panel {x},{y}");
        int i = (y * 64 + x) * 3; Pixels[i] = c.R; Pixels[i + 1] = c.G; Pixels[i + 2] = c.B;
    }
    public void Clear() => Array.Clear(Pixels);
    public void Update(int? frameIntervalMs) { }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) => throw new NotSupportedException();
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => throw new NotSupportedException();

    /// <summary>Saves the frame as a PNG, each LED an 8x8 dot with a dark gap, like the panel.</summary>
    public void SavePng(string path)
    {
        const int s = 8, size = 64 * s;
        var raw = new byte[size * (size * 3 + 1)];
        for (var y = 0; y < size; y++)
        {
            var row = y * (size * 3 + 1);
            for (var x = 0; x < size; x++)
            {
                var gap = x % s == s - 1 || y % s == s - 1;
                int i = (y / s * 64 + x / s) * 3;
                raw[row + 1 + x * 3] = gap ? (byte)8 : Pixels[i];
                raw[row + 2 + x * 3] = gap ? (byte)8 : Pixels[i + 1];
                raw[row + 3 + x * 3] = gap ? (byte)10 : Pixels[i + 2];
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
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray(); s.Write(td);
        var c = 0xffffffffu;
        foreach (var b in td) { c ^= b; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320u ^ (c >> 1) : c >> 1; }
        var cb = new byte[4]; BE(cb, 0, (int)(c ^ 0xffffffffu)); s.Write(cb);
    }
}
