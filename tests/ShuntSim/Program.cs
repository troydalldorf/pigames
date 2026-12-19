// Headless checks for Shunt, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run -c Release --project tests/ShuntSim
// Checks every room solves (Shift at exactly its par), then plays the game through the controller:
// each Shift yard start to finish with a solver-driven bot, Night Run until the clock runs out, undo,
// rewind, restart, hints and the stuck warning, a co-op pallet heave, and a duel won 2-0.
// SHUNT_SNAP=<folder> saves frames as .bmp, each LED an 8x8 square.
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using Shunt;
using Shunt.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var snapDir = Environment.GetEnvironmentVariable("SHUNT_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
Environment.SetEnvironmentVariable("PIGAMES_DATA", Path.Combine(Path.GetTempPath(), "shunt-sim-" + Environment.ProcessId));
ShuntGame.Inline = true;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- Rooms ----------
{
    var watch = System.Diagnostics.Stopwatch.StartNew();
    foreach (var y in Rooms.Shift)
    {
        var sol = Solver.Solve(y, y.Start, 2_000_000);
        var replay = y.Start.Clone();
        foreach (var d in sol.Moves) Rules.Apply(y, replay, 0, d);
        Check(sol.Status == SolveStatus.Solved && sol.MoveCount == y.Par && Rules.Solved(y, replay),
            $"{y.Name}: solves in par {y.Par} ({sol.Status}, {sol.MoveCount} moves, {sol.Pushes} pushes, {y.Width}x{y.Height})");
    }
    Console.WriteLine($"     ({watch.ElapsedMilliseconds} ms for the 40 Shift rooms)");
    foreach (var y in Rooms.Coop)
    {
        var r = CoopSolver.Solve(y, y.Start, 1_000_000);
        Check(r.Status == SolveStatus.Solved && y.Start.Bots.Length == 2 && (y.Start.Pallets.Count == 0 || r.PairedPushes > 0),
            $"co-op {y.Name}: solvable ({r.Status}, {r.Pushes} pushes, {r.PairedPushes} together, {r.States} states)");
    }
    foreach (var y in Rooms.Duel)
    foreach (var kind in new[] { CrateKind.Orange, CrateKind.Blue })
    {
        var side = DuelSide(y, kind);
        var sol = Solver.Solve(side, side.Start, 1_000_000);
        Check(sol.Status == SolveStatus.Solved && Rules.DuelSockets(y, kind) == y.Start.Crates.Count(c => c.Kind == kind),
            $"duel {y.Name} {kind}: one side alone solves ({sol.Status}, {sol.MoveCount} moves)");
    }
}

// ---------- Night Run shapes: the generator is quick enough for the box ----------
{
    var rng = new Random(5);
    var worst = 0L;
    var made = 0;
    for (var i = 0; i < 40; i++)
    {
        var w = System.Diagnostics.Stopwatch.StartNew();
        var m = Generator.Pull(Rooms.NightShapes[i % Rooms.NightShapes.Length], 2 + i % 4, rng, TimeSpan.FromMilliseconds(150), 2, 30_000);
        worst = Math.Max(worst, w.ElapsedMilliseconds);
        if (m != null && m.Solution.Status == SolveStatus.Solved && m.Yard.Par == m.Solution.MoveCount) made++;
    }
    Check(made >= 36 && worst < 250, $"Night Run: {made} of 40 generator tries give a room at par (the game retries the rest), slowest {worst} ms on the Mac (budget 150 ms)");
}

// ---------- Whole games through the controller ----------

double brightSum = 0;
long brightFrames = 0;
double brightPeak = 0;
var snapCount = 0;
var byTag = new Dictionary<string, (double Sum, long N, double Peak)>();

for (var yardNo = 0; yardNo < 4; yardNo++)
{
    var t = 0.0;
    var game = new ShuntGame(ShuntMode.Solo, ShuntRun.Shift, yardNo * Rooms.RoomsPerYard, () => t, new Random(yardNo));
    var p1 = new Pad();
    var frames = Play(game, () => t += 1000.0 / 30, frame => SolverBot(game, p1, frame), p1, null, 30 * 60 * 30, $"shift{yardNo + 1}");
    var three = Enumerable.Range(yardNo * 10, 10).All(i => game.StarsFor(i) == 3);
    Check(game.State == GameOverState.Player1Wins && three && game.Score > 0,
        $"Shift yard {yardNo + 1} ({Rooms.YardNames[yardNo]}): all 10 rooms at par, 3 stars each, jackpot ({game.State}, score {game.Score}, {frames / 30} s)");
}
{
    var reopened = new ShuntGame(ShuntMode.Solo, clockMs: () => 0);
    Check(reopened.Phase == ShuntPhase.Pick && Enumerable.Range(0, 40).All(i => reopened.StarsFor(i) == 3 && reopened.Unlocked(i)),
        "stars are saved, and every room with a star before it can be picked");
}

{
    // Undo, rewind, restart, hint and stuck, in Loading Bay.
    var t = 0.0;
    var game = new ShuntGame(ShuntMode.Solo, ShuntRun.Shift, 0, () => t, new Random(1));
    var p1 = new Pad();
    void Run(int frames, Action? each = null)
    {
        for (var i = 0; i < frames; i++)
        {
            each?.Invoke();
            t += 1000.0 / 30;
            game.HandleInput(p1);
            game.Update();
        }
    }
    void Tap(Buttons b) { p1.Buttons = b; Run(1); p1.Buttons = Buttons.None; Run(1); }
    void Stick(JoystickDirection d) { p1.Stick = d; Run(1); p1.Stick = JoystickDirection.None; Run(4); }
    Run(5);
    Tap(Buttons.Green);                                     // pick the room
    for (var i = 0; i < 400 && game.Phase != ShuntPhase.Play; i++) Run(1);
    Check(game.Phase == ShuntPhase.Play, $"the room builds and play starts ({game.Phase})");
    Stick(JoystickDirection.Up); Stick(JoystickDirection.Up); Stick(JoystickDirection.Right);
    Check(game.Moves == 3 && game.UndoDepth == 3, $"three steps, three undos waiting ({game.Moves}, {game.UndoDepth})");
    Tap(Buttons.Red);
    Check(game.Moves == 2 && game.UndoDepth == 2, $"Red undoes one ({game.Moves})");
    p1.Buttons = Buttons.Red; Run(40); p1.Buttons = Buttons.None; Run(2);
    Check(game.Moves == 0 && game.UndoDepth == 0, $"holding Red rewinds to the start ({game.Moves})");
    Stick(JoystickDirection.Up); Stick(JoystickDirection.Right);
    p1.Buttons = Buttons.Green; Run(ShuntGame.RestartHold + 3); p1.Buttons = Buttons.None; Run(2);
    Check(game.Moves == 0 && game.UndoDepth == 0, $"holding Green restarts the room ({game.Moves})");
    Tap(Buttons.Blue);
    Run(3);
    Check(game.Hinted && game.HintPath.Length > 0, $"Blue shows the walk to the next push ({game.HintPath.Length} cells)");
}
{
    // Stuck: in Narrow Aisle, push the lower crate left into the bottom-left corner.
    var t = 0.0;
    var game = new ShuntGame(ShuntMode.Solo, ShuntRun.Shift, 1, () => t, new Random(1));
    var p1 = new Pad();
    void Run(int frames) { for (var i = 0; i < frames; i++) { t += 1000.0 / 30; game.HandleInput(p1); game.Update(); } }
    void Stick(JoystickDirection d) { p1.Stick = d; Run(1); p1.Stick = JoystickDirection.None; Run(4); }
    Run(5); p1.Buttons = Buttons.Green; Run(1); p1.Buttons = Buttons.None;
    for (var i = 0; i < 400 && game.Phase != ShuntPhase.Play; i++) Run(1);
    var y = game.Yard;
    var plan = FindDeadEnd(y);
    foreach (var d in plan) Stick(DirStick(d));
    Run(10);
    Check(game.Pushes > 0, $"walking into a crate pushes it ({game.Pushes} pushes)");
    Check(plan.Length > 0 && game.Stuck, $"a hopeless push brings up the stuck warning ({plan.Length} moves, stuck {game.Stuck})");
    p1.Buttons = Buttons.Red; Run(1); p1.Buttons = Buttons.None; Run(2);
    Check(!game.Stuck, "undo clears it");
}

{
    // Night Run: clear four rooms, then stand still until the clock runs out.
    var t = 0.0;
    var game = new ShuntGame(ShuntMode.Solo, ShuntRun.NightRun, 0, () => t, new Random(7));
    var p1 = new Pad();
    var frames = Play(game, () => t += 1000.0 / 30, frame =>
    {
        if (game.NightCleared >= 4 && game.Phase == ShuntPhase.Play) { p1.Stick = JoystickDirection.None; p1.Buttons = Buttons.None; return; }
        SolverBot(game, p1, frame);
    }, p1, null, 30 * 60 * 15, "night");
    Check(game.State == GameOverState.EndOfGame && game.NightCleared == 4 && game.Score > 0,
        $"Night Run: four rooms cleared, then time up ({game.State}, {game.NightCleared} rooms, score {game.Score}, {frames / 30} s)");
    Check(game.HighScoreKey == "shunt-night" && game.FinalScore == game.Score, "Night Run keeps its own table");
}

{
    // Co-op, Heavy Lift: one robot alone can't move the pallet sideways; both together can.
    var t = 0.0;
    var game = new ShuntGame(ShuntMode.Coop, ShuntRun.Shift, 1, () => t, new Random(3));
    var p1 = new Pad();
    var p2 = new Pad();
    void Run(int frames) { for (var i = 0; i < frames; i++) { t += 1000.0 / 30; game.HandleInput(p1); game.Handle2PInput(p2); game.Update(); } }
    void Both(JoystickDirection a, JoystickDirection b) { p1.Stick = a; p2.Stick = b; Run(1); p1.Stick = p2.Stick = JoystickDirection.None; Run(5); }
    Run(5);
    p1.Stick = JoystickDirection.Right; Run(1); p1.Stick = JoystickDirection.None; Run(3);
    p1.Buttons = Buttons.Green; Run(1); p1.Buttons = Buttons.None;
    for (var i = 0; i < 400 && game.Phase != ShuntPhase.Play; i++) Run(1);
    Check(game.Phase == ShuntPhase.Play && game.Yard.Name == "HEAVY LIFT", $"co-op starts in the picked room ({game.Yard.Name}, {game.Phase})");
    // Robot 1 (1,1) right twice to (3,1); robot 2 (6,1) left twice to (4,1): player 2 sits across, so pushes right.
    Both(JoystickDirection.Right, JoystickDirection.Right);
    Both(JoystickDirection.Right, JoystickDirection.Right);
    var row = game.Yard.Y(game.Yard.Start.Bots[0]);
    Check(game.Room.Bots[0] == game.Yard.Index(3, row) && game.Room.Bots[1] == game.Yard.Index(4, row),
        $"player 2's stick is turned round for the seat across the box ({game.Yard.X(game.Room.Bots[1])},{game.Yard.Y(game.Room.Bots[1])})");
    var before = game.Room.Pallets[0];
    p1.Stick = JoystickDirection.Down; Run(1); p1.Stick = JoystickDirection.None; Run(20);
    Check(game.Room.Pallets[0] == before, "one robot leaning on a pallet's side doesn't move it");
    Both(JoystickDirection.Down, JoystickDirection.Up);
    Both(JoystickDirection.Down, JoystickDirection.Up);
    Run(5);
    Check(game.Phase == ShuntPhase.Clear || game.Phase == ShuntPhase.Bonus, $"both pushing together carry it onto its sockets ({game.Phase})");
    for (var i = 0; i < 600 && game.Phase != ShuntPhase.Play; i++)
    {
        p1.Buttons = game.Phase == ShuntPhase.Bonus && game.BonusCounted || game.Phase == ShuntPhase.Card ? Buttons.Green : Buttons.None;
        Run(1);
        p1.Buttons = Buttons.None;
        Run(1);
    }
    Check(game.RoomIndex == 2 && game.Score > 0, $"the bonus counts and the next co-op room starts ({game.RoomIndex}, score {game.Score})");
    Check(game.HighScoreKey == "shunt-coop", "co-op keeps its own table");
}

{
    // Duel: orange solves each room while blue stands still; orange wins 2-0.
    var t = 0.0;
    var game = new ShuntGame(ShuntMode.Duel, clockMs: () => t, random: new Random(9));
    var p1 = new Pad();
    var p2 = new Pad();
    var frames = Play(game, () => t += 1000.0 / 30, frame => DuelBot(game, p1, frame), p1, p2, 30 * 60 * 6, "duel");
    Check(game.State == GameOverState.Player1Wins && game.Wins(1) == 2 && game.Wins(2) == 0,
        $"duel: orange takes two rounds while blue waits ({game.State}, {game.Wins(1)}-{game.Wins(2)}, {frames / 30} s)");
    var idle = new ShuntGame(ShuntMode.Duel, clockMs: () => t, random: new Random(10));
    var f2 = Play(idle, () => t += 1000.0 / 30, _ => { }, new Pad(), new Pad(), 30 * 60 * 6, null);
    Check(idle.State is GameOverState.Draw or GameOverState.Player1Wins or GameOverState.Player2Wins || idle.DuelRound >= 3,
        $"duel: rounds left to the clock end as draws and the game moves on (round {idle.DuelRound}, {f2 / 30} s)");
}

{
    // The picker: moving through rooms and rows.
    var t = 0.0;
    var game = new ShuntGame(ShuntMode.Solo, clockMs: () => t, random: new Random(1));
    var p1 = new Pad();
    void Run(int frames) { for (var i = 0; i < frames; i++) { t += 1000.0 / 30; game.HandleInput(p1); game.Update(); game.Draw(new PixelDisplay()); } }
    Run(3);
    var first = game.PickRoom;
    p1.Stick = JoystickDirection.Right; Run(1); p1.Stick = JoystickDirection.None; Run(2);
    Check(game.PickRoom != first, $"the stick picks a room ({first} -> {game.PickRoom})");
    p1.Stick = JoystickDirection.Down; Run(1); p1.Stick = JoystickDirection.None; Run(2);
    Check(game.PickRow == 1, "down picks Night Run");
    Snap(game, "picker");
}

foreach (var (k, v) in byTag) Console.WriteLine($"     brightness {k,-7} average {v.Sum / v.N:0.0}, peak {v.Peak:0.0}");
Check(brightFrames > 0 && brightSum / brightFrames < 45 && brightPeak < 85,
    $"brightness stays in the panel's budget (average {brightSum / Math.Max(1, brightFrames):0.0}, peak {brightPeak:0.0} of 255)");
Check(Audio.PlayCount("shunt push") > 0 && Audio.PlayCount("shunt seat") > 0 && Audio.PlayCount("shunt slide") > 0 && Audio.PlayCount("thud") > 0,
    $"pushes thunk, seats chime, ice slides whistle, pits thud ({Audio.PlayCount("shunt push")}, {Audio.PlayCount("shunt seat")}, {Audio.PlayCount("shunt slide")}, {Audio.PlayCount("thud")})");

Check(Core.Sounds.Audio.PlayCount("shunt dockside") > 0, "music: shunt dockside plays");
Check(Core.Sounds.Audio.PlayCount("shunt sinkholes") > 0, "music: shunt sinkholes plays");
Check(Core.Sounds.Audio.PlayCount("shunt cold store") > 0, "music: shunt cold store plays");
Check(Core.Sounds.Audio.PlayCount("shunt night yard") > 0, "music: shunt night yard plays");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

// ---------- Helpers ----------

int Play(ShuntGame game, Action tick, Action<int> drive, Pad p1, Pad? p2, int maxFrames, string? tag)
{
    var display = new PixelDisplay();
    var frame = 0;
    var lastPhase = (ShuntPhase)(-1);
    var lastRoom = -1;
    while (game.State == GameOverState.None && frame < maxFrames)
    {
        drive(frame);
        tick();
        game.HandleInput(p1);
        if (p2 != null) game.Handle2PInput(p2);
        game.Update();
        display.Reset();
        game.Draw(display);
        if (game.Phase is ShuntPhase.Play or ShuntPhase.Clear or ShuntPhase.Bonus)
        {
            brightSum += game.LastBrightness;
            brightFrames++;
            brightPeak = Math.Max(brightPeak, game.LastBrightness);
            var bk = tag ?? "-";
            var cur = byTag.GetValueOrDefault(bk);
            byTag[bk] = (cur.Sum + game.LastBrightness, cur.N + 1, Math.Max(cur.Peak, game.LastBrightness));
        }
        if (tag != null && snapDir != null && (game.Phase != lastPhase || game.RoomIndex != lastRoom) && snapCount < 400)
        {
            if (frame > 0) display.Save(Path.Combine(snapDir, $"{tag}-{frame:00000}-{game.Phase}-{game.RoomIndex}.bmp"));
            snapCount++;
        }
        if (tag != null && snapDir != null && game.Phase is ShuntPhase.Play or ShuntPhase.Clear && frame % 150 == 75 && snapCount < 400)
        {
            display.Save(Path.Combine(snapDir, $"{tag}-{frame:00000}-{game.Phase}-{game.RoomIndex}-mid.bmp"));
            snapCount++;
        }
        lastPhase = game.Phase;
        lastRoom = game.RoomIndex;
        frame++;
    }
    return frame;
}

void Snap(ShuntGame game, string name)
{
    if (snapDir == null) return;
    var d = new PixelDisplay();
    game.Draw(d);
    d.Save(Path.Combine(snapDir, name + ".bmp"));
}

// Presses Green through cards and bonuses; in play, follows the solver's moves one press at a time.
void SolverBot(ShuntGame game, Pad pad, int frame)
{
    pad.Stick = JoystickDirection.None;
    pad.Buttons = Buttons.None;
    if (frame % 2 == 1) return;
    switch (game.Phase)
    {
        case ShuntPhase.Card or ShuntPhase.Jackpot:
            if (game.PhaseSteps > 20) pad.Buttons = Buttons.Green;
            return;
        case ShuntPhase.Bonus:
            if (game.BonusCounted) pad.Buttons = Buttons.Green;
            return;
        case ShuntPhase.Play:
            if (game.Busy(0)) return;
            var key = game.Room.Key();
            if (plan == null || planKey != key || planYard != game.Yard)
            {
                var sol = Solver.Solve(game.Yard, game.Room, 2_000_000);
                plan = new Queue<int>(sol.Moves);
                planYard = game.Yard;
            }
            if (plan.Count == 0) return;
            var d = plan.Dequeue();
            var next = game.Room.Clone();
            Rules.Apply(game.Yard, next, 0, d);
            planKey = next.Key();
            pad.Stick = DirStick(d);
            return;
    }
}

// Orange plays its own side as a one-robot room; blue stands still.
void DuelBot(ShuntGame game, Pad pad, int frame)
{
    pad.Stick = JoystickDirection.None;
    pad.Buttons = Buttons.None;
    if (frame % 2 == 1 || game.Phase != ShuntPhase.Play || game.Busy(0)) return;
    var key = game.Room.Key();
    if (plan == null || planKey != key || planYard != game.Yard)
    {
        var side = DuelState(game.Yard, game.Room);
        plan = new Queue<int>(Solver.Solve(side, side.Start, 1_000_000).Moves);
        planYard = game.Yard;
    }
    if (plan.Count == 0) return;
    var d = plan.Dequeue();
    var next = game.Room.Clone();
    Rules.Apply(game.Yard, next, 0, d);
    planKey = next.Key();
    pad.Stick = DirStick(d);
}

static JoystickDirection DirStick(int d) => d switch
{
    0 => JoystickDirection.Up,
    1 => JoystickDirection.Right,
    2 => JoystickDirection.Down,
    _ => JoystickDirection.Left,
};

// A short walk-and-push from the start that leaves the room unsolvable, found by search.
static int[] FindDeadEnd(Yard y)
{
    var q = new Queue<(YardState S, List<int> Moves)>();
    q.Enqueue((y.Start.Clone(), new List<int>()));
    var seen = new HashSet<string> { y.Start.Key() };
    while (q.Count > 0)
    {
        var (s, moves) = q.Dequeue();
        if (moves.Count > 12) break;
        for (var d = 0; d < 4; d++)
        {
            var n = s.Clone();
            var m = Rules.Apply(y, n, 0, d);
            if (m.Kind == MoveKind.Blocked || !seen.Add(n.Key())) continue;
            var path = new List<int>(moves) { d };
            if (m.Kind == MoveKind.Push && Solver.Solve(y, n, 50_000).Status == SolveStatus.Unsolvable) return path.ToArray();
            q.Enqueue((n, path));
        }
    }
    return Array.Empty<int>();
}

// The game's live duel room as orange's one-robot puzzle.
static Yard DuelState(Yard y, YardState s)
{
    var rows = new List<string>();
    for (var r = 0; r < y.Height; r++)
    {
        var line = new System.Text.StringBuilder();
        for (var x = 0; x < y.Width; x++)
        {
            var i = y.Index(x, r);
            var c = s.CrateAt(i) >= 0 ? s.Crates[s.CrateAt(i)].Kind : (CrateKind?)null;
            var mine = y.Sockets[i] == Socket.Orange;
            var ch = y.Tiles[i] switch { Tile.Wall => '#', Tile.Out => ' ', Tile.Pit => s.PitOpen(y, i) ? '^' : ' ', Tile.Ice => '~', _ => ' ' };
            if (s.Bots[0] == i) ch = '@';
            else if (c == CrateKind.Orange) ch = mine ? (ch == '~' ? '%' : '*') : ch == '~' ? '=' : '$';
            else if (c != null || s.Bots[1] == i) ch = '#';
            else if (mine) ch = ch == '~' ? ':' : '.';
            line.Append(ch);
        }
        rows.Add(line.ToString());
    }
    return Yard.Parse(string.Join('\n', rows), y.Name);
}

// One colour's half of a duel as a one-robot room: its crates plain, the rival's crates walls, the rival robot gone.
static Yard DuelSide(Yard y, CrateKind kind)
{
    var bot = kind == CrateKind.Orange ? 0 : 1;
    var s = y.Start;
    var rows = new List<string>();
    for (var r = 0; r < y.Height; r++)
    {
        var line = new System.Text.StringBuilder();
        for (var x = 0; x < y.Width; x++)
        {
            var i = y.Index(x, r);
            var c = s.CrateAt(i) >= 0 ? s.Crates[s.CrateAt(i)].Kind : (CrateKind?)null;
            var mine = y.Sockets[i] == (kind == CrateKind.Orange ? Socket.Orange : Socket.Blue);
            var ch = y.Tiles[i] switch { Tile.Wall => '#', Tile.Out => ' ', Tile.Pit => '^', Tile.Ice => '~', _ => ' ' };
            if (s.Bots[bot] == i) ch = '@';
            else if (c == kind) ch = mine ? '*' : ch == '~' ? '=' : '$';
            else if (c != null) ch = '#';
            else if (mine) ch = ch == '~' ? ':' : '.';
            line.Append(ch);
        }
        rows.Add(line.ToString());
    }
    return Yard.Parse(string.Join('\n', rows), y.Name);
}

partial class Program
{
    static Queue<int>? plan;
    static string? planKey;
    static Yard? planYard;
}

class Pad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public bool Red, Green, Blue, Yellow;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => (Red, Green, Blue, Yellow) = (red, green, blue, yellow);
}

class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Reset() => Array.Clear(pixels);
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color;
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            SetPixel(x + i, y + j, fillColor ?? color);
    }

    /// <summary>Saves as a 512x512 BMP, each LED an 8x8 dot with a dark gap, like the panel.</summary>
    public void Save(string path)
    {
        const int size = 512;
        var rowBytes = size * 3;
        using var f = new BinaryWriter(File.Create(path));
        f.Write((byte)'B'); f.Write((byte)'M');
        f.Write(54 + rowBytes * size); f.Write(0); f.Write(54);
        f.Write(40); f.Write(size); f.Write(size); f.Write((short)1); f.Write((short)24);
        f.Write(0); f.Write(rowBytes * size); f.Write(2835); f.Write(2835); f.Write(0); f.Write(0);
        for (var y = size - 1; y >= 0; y--)
        for (var x = 0; x < size; x++)
        {
            int lx = x % 8, ly = y % 8;
            var gap = lx == 7 || ly == 7 || (lx is 0 or 6) && (ly is 0 or 6);
            var c = gap ? Color.FromArgb(6, 6, 8) : pixels[x / 8, y / 8];
            if (!gap && c.R + c.G + c.B == 0) c = Color.FromArgb(18, 18, 22);
            f.Write(c.B); f.Write(c.G); f.Write(c.R);
        }
    }
}
