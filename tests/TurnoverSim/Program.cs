// Headless checks for Turnover, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run -c Release --project tests/TurnoverSim
// Solves every room and checks its par, then plays all 24 through the controller on the solver's routes, and checks
// taps, rewinding, mishaps, kitchen locks, saved stars and a race (player 2's stick turned round).
// TURNOVER_SNAP=<folder> saves frames as .bmp, each LED an 8x8 square.
using System.Drawing;
using Core;
using Core.Display;
using Turnover;
using Turnover.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var snaps = Environment.GetEnvironmentVariable("TURNOVER_SNAP");
if (snaps != null) Directory.CreateDirectory(snaps);
Environment.SetEnvironmentVariable("PIGAMES_DATA", Path.Combine(Path.GetTempPath(), "turnover-sim-" + Environment.ProcessId));
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- The rules and the rooms ----------
var routes = new TinAction[Rooms.All.Length][];
Check(Rooms.All.Length == Rooms.Kitchens.Length * Rooms.PerKitchen && Rooms.All.Select((r, i) => r.Kitchen == i / Rooms.PerKitchen).All(b => b),
    $"{Rooms.All.Length} rooms, eight to each kitchen");
Check(Rooms.All.All(r => Core.Fonts.TinyFont.Width(r.Name) <= 62), "every room's name fits the panel");
for (var i = 0; i < Rooms.All.Length; i++)
{
    var room = Rooms.All[i];
    var start = TinSolver.Start(room.Rows);
    var route = TinSolver.Solve(start, cherry: true, 2_000_000);
    var s = start;
    foreach (var a in route.Actions) s = TinRules.Apply(s, a)!;
    routes[i] = route.Actions;
    var mashed = TinSolver.Solve(start, false, 2_000_000, spinsOnly: true).Found;
    Check(route.Found && route.Turns == room.Par && s.Cleared && s.Cherry && (!mashed || i < 2),
        $"{room.Name}: three stars in par {room.Par} ({route.Actions.Length} moves){(mashed ? " (a first lesson: turning alone clears it, less the cherry)" : ", and turning alone won't clear it")}");
}
{
    var s = TinSolver.Start(Rooms.All[3].Rows);
    var t = s.Clone();
    for (var i = 0; i < 4; i++) TinRules.Turn(t, 1);
    Check(t.Cells.SequenceEqual(s.Cells) && (t.X, t.Y, t.Rot) == (s.X, s.Y, 0), "four quarter turns bring a tin back to where it was");
    TinRules.Turn(t, 1);
    TinRules.Turn(t, -1);
    Check(t.Cells.SequenceEqual(s.Cells) && (t.X, t.Y) == (s.X, s.Y), "a turn one way undoes a turn the other");
}

// ---------- The game, through the controller ----------
var panel = new PixelDisplay();
double light = 0, peak = 0;
long frames = 0;
var drawMs = new List<double>();
void Frame(Rig g, string? snap = null)
{
    g.Time += 1000.0 / 60;
    g.Game.HandleInput(g.P1);
    g.Game.Handle2PInput(g.P2);
    g.Game.Update();
    if (++g.Count % 2 != 0 && snap == null) return;
    var w = System.Diagnostics.Stopwatch.StartNew();
    g.Game.Draw(panel);
    drawMs.Add(w.Elapsed.TotalMilliseconds);
    light += g.Game.MeanLevel;
    peak = Math.Max(peak, g.Game.MeanLevel);
    frames++;
    if (snap != null && snaps != null) panel.Save(Path.Combine(snaps, snap + ".bmp"));
}
void Wait(Rig g, Func<bool> until, int most = 2000) { for (var i = 0; i < most && !until(); i++) Frame(g); }

// Does one solver action on the stick and buttons, as a hand would, and waits for it to play out.
void Do(Rig g, int seat, TinAction a)
{
    var pad = seat == 0 ? g.P1 : g.P2;
    var tin = g.Game.Tin(seat);
    JoystickDirection Way(bool left) => left == (seat == 0) ? JoystickDirection.Left : JoystickDirection.Right;
    switch (a)
    {
        case TinAction.Cw: pad.Buttons = Buttons.Green; break;
        case TinAction.Ccw: pad.Buttons = Buttons.Blue; break;
        case TinAction.Left: pad.Stick = Way(true); break;
        case TinAction.Right: pad.Stick = Way(false); break;
        default:
            pad.Buttons = Buttons.Red;
            if (a is TinAction.HopLeft1 or TinAction.HopLeft2) pad.Stick = Way(true);
            if (a is TinAction.HopRight1 or TinAction.HopRight2) pad.Stick = Way(false);
            break;
    }
    Frame(g);
    pad.Buttons = Buttons.None;
    if (a is TinAction.HopLeft2 or TinAction.HopRight2)
        Wait(g, () => tin.Drifts == 2 || tin.Beat is Beat.Fall or Beat.Rest or Beat.Done, 60);
    pad.Stick = JoystickDirection.None;
    Wait(g, () => tin.Beat is Beat.Rest or Beat.Done);
    Frame(g);
}

for (var k = 0; k < Rooms.Kitchens.Length; k++)
{
    var g = new Rig(t => new TurnoverGame(startRoom: k * Rooms.PerKitchen, clockMs: t));
    if (k > 0) Check(g.Game.Open(k), $"twelve stars have opened the {Rooms.Kitchens[k]}");
    var good = 0;
    for (var i = 0; i < Rooms.PerKitchen; i++)
    {
        var index = k * Rooms.PerKitchen + i;
        Wait(g, () => g.Game.PhaseSteps == 24);
        if (i is 0 or 4) Frame(g, $"{index + 1:00}-intro");
        Wait(g, () => g.Game.Phase == TurnoverPhase.Play);
        Frame(g, $"{index + 1:00}-play");
        var expect = TinSolver.Start(Rooms.All[index].Rows);
        var same = true;
        foreach (var a in routes[index])
        {
            Do(g, 0, a);
            expect = TinRules.Apply(expect, a)!;
            same &= g.Game.Tin(0).Now.Key() == expect.Key() && g.Game.Tin(0).Now.Turns == expect.Turns;
            if (!same) { Console.WriteLine($"     {Rooms.All[index].Name}: off the route at {a}"); break; }
        }
        Wait(g, () => g.Game.Phase == TurnoverPhase.Clear && g.Game.PhaseSteps > 110, 300);
        if (i == 0) Frame(g, $"{index + 1:00}-clear");
        if (same && g.Game.Phase == TurnoverPhase.Clear && g.Game.LastStars == 7) good++;
        g.P1.Buttons = Buttons.Green;
        Frame(g);
        g.P1.Buttons = Buttons.None;
    }
    Wait(g, () => g.Game.Phase == TurnoverPhase.Over && g.Game.PhaseSteps > 60, 300);
    Frame(g, $"over-{k + 1}");
    Wait(g, () => g.Game.State != GameOverState.None);
    Check(good == 8 && g.Game.State == GameOverState.Player1Wins && g.Game.KitchenStars(k) == 24,
        $"{Rooms.Kitchens[k]}: all eight rooms played to three stars, and the kitchen ends ({good} of 8, score {g.Game.FinalScore}, {g.Time / 1000:0} s)");
}
{
    var g = new Rig(t => new TurnoverGame(clockMs: t));
    Check(Enumerable.Range(0, 24).All(i => g.Game.StarsFor(i) == 7), "stars are kept for next time");
    File.Delete(Directory.GetFiles(Environment.GetEnvironmentVariable("PIGAMES_DATA")!, "turnover-stars.txt", SearchOption.AllDirectories).Single());
    g = new Rig(t => new TurnoverGame(clockMs: t));
    for (var i = 0; i < 20; i++) Frame(g);
    Frame(g, "pick-1");
    void Tap(JoystickDirection d) { g.P1.Stick = d; Frame(g); g.P1.Stick = JoystickDirection.None; Frame(g); }
    Tap(JoystickDirection.Down);
    Tap(JoystickDirection.Down);
    Frame(g, "pick-locked");
    g.P1.Buttons = Buttons.Green; Frame(g); g.P1.Buttons = Buttons.None; Frame(g);
    Check(g.Game.PickedRoom == 8 && g.Game.Phase == TurnoverPhase.Pick, "a locked kitchen can be looked at but not played");
    Tap(JoystickDirection.Up);
    g.P1.Buttons = Buttons.Green; Frame(g); g.P1.Buttons = Buttons.None; Frame(g);
    Check(g.Game.RoomIndex == 4 && g.Game.Phase == TurnoverPhase.Intro, "Green starts the picked room");
}
{
    // Taps, holding, rewinding and the buffered press, in First Tip (a clear floor).
    var g = new Rig(t => new TurnoverGame(startRoom: 0, clockMs: t));
    Wait(g, () => g.Game.Phase == TurnoverPhase.Play);
    var tin = g.Game.Tin(0);
    g.P1.Stick = JoystickDirection.Right;
    for (var i = 0; i < 6; i++) Frame(g);
    g.P1.Stick = JoystickDirection.None;
    for (var i = 0; i < 20; i++) Frame(g);
    Check(tin.Now.X == 2, $"a 100 ms tap is one step (x {tin.Now.X})");
    g.P1.Stick = JoystickDirection.Right;
    for (var i = 0; i < 40; i++) Frame(g);
    g.P1.Stick = JoystickDirection.None;
    Check(tin.Now.X == 5, $"holding the stick walks to the wall (x {tin.Now.X})");
    for (var i = 0; i < 20; i++) Frame(g);
    g.P1.Buttons = Buttons.Green; Frame(g); g.P1.Buttons = Buttons.None;
    for (var i = 0; i < 9; i++) Frame(g, $"turn-{i}");
    g.P1.Buttons = Buttons.Blue; Frame(g); g.P1.Buttons = Buttons.None;
    Wait(g, () => tin.Now.Turns == 2 && tin.Beat == Beat.Rest, 200);
    Check(tin.Now.Turns == 2, "a turn pressed during a turn waits, then happens");
    var depth = tin.UndoDepth;
    g.P1.Stick = JoystickDirection.Down;
    for (var i = 0; i < 4; i++) Frame(g);
    g.P1.Stick = JoystickDirection.None;
    Frame(g);
    Check(tin.UndoDepth == depth - 1 && tin.Now.Turns == 1, "stick down takes back one move, turn count and all");
    g.P1.Stick = JoystickDirection.Down;
    for (var i = 0; i < 90; i++) Frame(g);
    g.P1.Stick = JoystickDirection.None;
    Frame(g);
    Check(tin.UndoDepth == 0 && (tin.Now.X, tin.Now.Y, tin.Now.Turns) == (1, 10, 0), "holding it rewinds to the start");
}
{
    // Mishaps: search each kitchen for the shortest way to squash a sweet and to singe the baker, then do it.
    foreach (var how in new[] { Death.Squashed, Death.Singed })
    {
        var (index, path) = Mishap(how);
        Directory.CreateDirectory(Environment.GetEnvironmentVariable("PIGAMES_DATA")!);
        var g = new Rig(t => new TurnoverGame(startRoom: index, clockMs: t));
        Wait(g, () => g.Game.Phase == TurnoverPhase.Play);
        foreach (var a in path.SkipLast(1)) Do(g, 0, a);
        var tin = g.Game.Tin(0);
        var before = tin.Now.Key();
        var sawDeath = false;
        var pad = g.P1;
        var last = path[^1];
        pad.Buttons = last switch { TinAction.Cw => Buttons.Green, TinAction.Ccw => Buttons.Blue, TinAction.Left or TinAction.Right => Buttons.None, _ => Buttons.Red };
        pad.Stick = last is TinAction.Left or TinAction.HopLeft1 or TinAction.HopLeft2 ? JoystickDirection.Left :
            last is TinAction.Right or TinAction.HopRight1 or TinAction.HopRight2 ? JoystickDirection.Right : JoystickDirection.None;
        Frame(g);
        pad.Buttons = Buttons.None;
        for (var i = 0; i < 200; i++)
        {
            if (tin.Beat == Beat.Dead) { if (!sawDeath) Frame(g, $"dead-{how}"); sawDeath = true; pad.Stick = JoystickDirection.None; }
            else if (sawDeath) break;
            Frame(g);
        }
        pad.Stick = JoystickDirection.None;
        Frame(g);
        Check(sawDeath && tin.Now.Key() == before && tin.Beat == Beat.Rest, $"{how.ToString().ToLower()} in {Rooms.All[index].Name}: just that move is taken back");
    }
}
{
    // The race: player 2 plays the route from across the box while player 1 stands still.
    var g = new Rig(t => new TurnoverGame(race: true, clockMs: t, random: new Random(4)));
    var played = 0;
    while (g.Game.State == GameOverState.None && played < 9)
    {
        Wait(g, () => g.Game.Phase == TurnoverPhase.Play || g.Game.State != GameOverState.None);
        if (g.Game.State != GameOverState.None) break;
        Frame(g, $"race-{played}");
        var n = 0;
        foreach (var a in routes[g.Game.RoomIndex])
        {
            if (++n == 2 && played == 0) { g.P1.Buttons = Buttons.Green; Frame(g); g.P1.Buttons = Buttons.None; for (var i = 0; i < 6; i++) Frame(g); Frame(g, "race-turning"); }
            if (g.Game.Phase == TurnoverPhase.Play) Do(g, 1, a);
        }
        played++;
        Wait(g, () => g.Game.Phase == TurnoverPhase.RoundOver && g.Game.PhaseSteps > 60, 200);
        if (played == 1) Frame(g, "race-won");
        Wait(g, () => g.Game.Phase != TurnoverPhase.RoundOver, 400);
    }
    Check(g.Game.State == GameOverState.Player2Wins && g.Game.Wins(1) == 3 && g.Game.Wins(0) == 0,
        $"race: player 2 wins three rooms from the far seat ({g.Game.State}, {g.Game.Wins(0)}-{g.Game.Wins(1)})");
    g = new Rig(t => new TurnoverGame(race: true, clockMs: t, random: new Random(5)));
    Wait(g, () => g.Game.State != GameOverState.None, 60 * 60 * 15);
    Check(g.Game.State == GameOverState.Draw && g.Game.Round == TurnoverGame.RaceRounds, "race: nobody moving runs out seven rounds to a draw");
}
drawMs.Sort();
Check(light / frames < .17 && peak < .30, $"brightness: mean {light / frames:P1}, brightest frame {peak:P1}");
Console.WriteLine($"     draw: median {drawMs[drawMs.Count / 2]:0.00} ms, 99th {drawMs[drawMs.Count * 99 / 100]:0.00} ms on this Mac");
Check(Core.Sounds.Audio.PlayCount("turnover kitchen 1") > 0, "music: turnover kitchen 1 plays");
Check(Core.Sounds.Audio.PlayCount("turnover kitchen 2") > 0, "music: turnover kitchen 2 plays");
Check(Core.Sounds.Audio.PlayCount("turnover kitchen 3") > 0, "music: turnover kitchen 3 plays");

Console.WriteLine(failures == 0 ? "All good." : $"{failures} FAILED");
return failures == 0 ? 0 : 1;

(int Room, TinAction[] Path) Mishap(Death how)
{
    for (var index = 8; index < Rooms.All.Length; index++)
    {
        var q = new Queue<(TinState S, TinAction[] Path)>();
        var start = TinSolver.Start(Rooms.All[index].Rows);
        q.Enqueue((start, Array.Empty<TinAction>()));
        var seen = new HashSet<ulong> { start.Key() };
        while (q.Count > 0 && seen.Count < 20_000)
        {
            var (s, path) = q.Dequeue();
            foreach (var a in Enum.GetValues<TinAction>())
            {
                var n = TinRules.Apply(s, a);
                if (n == null) continue;
                if (n.Dead == how) return (index, path.Append(a).ToArray());
                if (n.Dead == Death.None && !n.Cleared && seen.Add(n.Key())) q.Enqueue((n, path.Append(a).ToArray()));
            }
        }
    }
    throw new Exception($"no room can end in {how}");
}

class Rig
{
    public double Time;
    public int Count;
    public readonly TurnoverGame Game;
    public readonly Pad P1 = new(), P2 = new();
    public Rig(Func<Func<double>, TurnoverGame> make) => Game = make(() => Time);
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
