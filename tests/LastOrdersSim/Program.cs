// Headless checks for Last Orders, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/LastOrdersSim
// Plays the whole prototype through the game itself with a fake controller and clock: every
// death and its rewind, the hint bell, the full solution to the win and the game-over state.
// Then it presses every verb and every item on every hotspot in every room, checking nothing
// throws, every message line fits the bar, every hotspot name fits, and frames stay inside
// the panel's power budget. LASTORDERS_SNAP=<dir> saves frames as PPM.
using System.Drawing;
using Core;
using Core.Display;
using LastOrders;
using LastOrders.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off");
var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var snap = Environment.GetEnvironmentVariable("LASTORDERS_SNAP");
if (snap != null) Directory.CreateDirectory(snap);

var clock = 0.0;
var game = new LastOrdersGame(() => clock, 7);
var w = game.World;
var pad = new FakePad();
var screen = new Screen();
var steps = 0;
var lightSum = 0.0;
var lightFrames = 0;
var lightPeak = 0f;
var longLines = new List<string>();
var roomLight = new (double Sum, int N)[3];

void Step(int n = 1)
{
    for (var i = 0; i < n; i++)
    {
        clock += 1000.0 / 60;
        game.HandleInput(pad);
        game.Update();
        steps++;
        if (steps % 10 == 0)
        {
            game.Draw(screen);
            lightSum += game.FrameMean;
            roomLight[w.Room] = (roomLight[w.Room].Sum + game.FrameMean, roomLight[w.Room].N + 1);
            lightFrames++;
            lightPeak = Math.Max(lightPeak, game.FrameMean);
        }
        if (w.Msg is { } m)
            foreach (var (a, b) in m.Pages)
                foreach (var l in new[] { a, b })
                    if (l.Length > 16 && !longLines.Contains(l)) longLines.Add(l);
    }
}

void Press(Buttons b)
{
    pad.Buttons = b;
    Step();
    pad.Buttons = Buttons.None;
    Step();
}

void Clear()
{
    for (var g = 0; w.Msg != null && g < 40; g++) Press(Buttons.Green);
}

void WalkTo(float x)
{
    for (var g = 0; Math.Abs(w.X - x) > 0.6f && g < 3000; g++)
    {
        pad.Stick = w.X < x ? JoystickDirection.Right : JoystickDirection.Left;
        Step();
        pad.Stick = JoystickDirection.None;
    }
    Step(40);
}

void Verb(int v)
{
    pad.Buttons = Buttons.Blue;
    Step();
    pad.Stick = new[] { JoystickDirection.Up, JoystickDirection.Right, JoystickDirection.Down, JoystickDirection.Left }[v];
    Step();
    pad.Stick = JoystickDirection.None;
    pad.Buttons = Buttons.None;
    Step();
}

void UseItem(string k)
{
    Clear();
    Press(Buttons.Red);
    var i = w.Inv.IndexOf(k);
    if (i < 0) throw new Exception($"no {k} in pockets ({string.Join(",", w.Inv)})");
    for (var g = 0; w.Cur != i && g < 10; g++)
    {
        pad.Stick = JoystickDirection.Right;
        Step();
        pad.Stick = JoystickDirection.None;
        Step();
    }
    Press(Buttons.Green);
}

void Do(string id)
{
    Clear();
    var h = w.Near();
    if (h?.Id != id) throw new Exception($"room {w.Room} x {w.X:0.0}: reaching {h?.Id ?? "nothing"}, wanted {id}");
    Press(Buttons.Green);
    Step(25);
}

void Snap(string name)
{
    if (snap == null) return;
    var pix = new Screen();
    game.Draw(pix);
    pix.Save(Path.Combine(snap, name + ".ppm"));
}

// ---------- The solution, with every death on the way ----------
try
{
    Check(w.Msg != null && w.Msg.Text.StartsWith("I'M PIM"), "it opens with Pim's introduction");
    Snap("01-intro");
    Clear();
    WalkTo(6); Verb(1); Do("fryer"); Step(150);
    Check(w.Dead?.Kind == "fry" && w.Deaths == 1, "taking the fryer deep-fries Pim");
    Snap("02-fried");
    Clear();
    Check(w.Dead == null && w.X > 10, "Green rewinds to beside the fryer");

    WalkTo(31); Do("spat"); WalkTo(40); Do("sauce"); WalkTo(51); Do("freezer");
    Check(w.Inv.SequenceEqual(new[] { "spat", "sauce", "patty" }) && w.Tips == 3, "spatula, Nova sauce and a frozen patty in the pockets, $3");
    WalkTo(23); UseItem("patty"); Do("grill");
    Check(w.Grill == 1, "the patty goes on the grill");
    Snap("03-grill");
    Step(260); Clear();
    Check(w.Grill == 2, "it cooks after a few seconds");
    UseItem("sauce"); Do("grill"); Verb(1); Do("grill");
    Check(w.Inv.Contains("burger") && w.Tips == 8, "sauce turns it into the Nova burger, $8");

    game.TakeHint(); Step(5);
    Check(w.Hints == 1 && w.Tips == 7 && w.Msg?.Who == "bell" && string.Concat(w.Msg.Pages.Select(pg => pg.A + pg.B)).Contains("GLORB"), "the pause screen's hint costs $1 and points at the Glorb");
    Clear();

    WalkTo(62); Step(40);
    Check(w.Room == 1, "through the swing door to the dining room");
    Snap("04-dining");
    WalkTo(11); Verb(1); Do("trucker"); Clear(); Do("trucker"); Step(150);
    Check(w.Dead?.Kind == "pretzel", "grabbing the keycard twice makes Pim a pretzel");
    Snap("05-pretzel");
    Clear();
    WalkTo(11); UseItem("spat"); Do("trucker");
    Check(w.Inv.Contains("card"), "the spatula flips the keycard out");
    WalkTo(36); Verb(2); Do("juke"); Clear(); Step(200);
    Check(w.Juke, "the jukebox plays");
    Snap("06-polka");
    WalkTo(41);
    Check(w.Near()?.Id == "glorb", "the Glorb is in reach where it stops Pim");
    Verb(1); Do("glorb"); Step(150);
    Check(w.Dead?.Kind == "absorb", "picking up the Glorb absorbs Pim");
    Snap("07-absorbed");
    Clear();
    WalkTo(41); UseItem("burger"); Do("glorb"); Step(240);
    Check(w.GlorbGone && w.Puddle, "the Nova burger sends the Glorb running, leaving a puddle");
    WalkTo(62); Step(40);
    Check(w.Room == 2, "into the airlock");
    WalkTo(8); Verb(1); Do("locker"); Clear(); UseItem("card"); Do("locker"); Verb(1); Do("locker"); Clear();
    Check(w.Inv.Contains("suit"), "the keycard opens the locker and the suit comes out");
    WalkTo(25); Verb(2); Do("button"); Step(150);
    Check(w.Dead?.Kind == "pop", "the button without a suit makes a popsicle");
    Snap("08-popsicle");
    Clear();
    UseItem("suit"); Step(60); Clear();
    Check(w.Suited, "Red then Green puts the suit on");
    Verb(2); WalkTo(25); Do("button"); Step(500);
    Check(w.Won, "suited, the button opens the hatch");
    Snap("09-win");
    for (var g = 0; game.State == GameOverState.None && g < 20; g++) Press(Buttons.Green);
    Check(game.State == GameOverState.Player1Wins, "Green through the ending finishes the game as a win");
    Check(w.Deaths == 4 && w.Tips == World.MaxTips - 1, $"4 deaths, ${w.Tips} of ${World.MaxTips} after one hint");
    Check(game.FinalScore > 2300, $"final score {game.FinalScore}");
}
catch (Exception e)
{
    Check(false, "the solution plays through: " + e.Message);
}

// ---------- Every verb and item on every hotspot ----------
var items = new string?[] { null, "spat", "sauce", "patty", "cooked", "burger", "card", "suit" };
var thrown = 0;
var fuzzGame = new LastOrdersGame(() => clock, 11);
var fw = fuzzGame.World;
for (var room = 0; room < 3; room++)
    foreach (var h in World.Spots[room])
        for (var v = 0; v < 4; v++)
            foreach (var it in items)
            {
                try
                {
                    fw.Dead = null; fw.Won = false; fw.Anim = null; fw.Iris = null; fw.Msg = null; fw.InvOpen = false;
                    fw.Room = room; fw.X = (h.X0 + h.X1) / 2f - 2; fw.Y = 44; fw.Verb = v; fw.Item = it;
                    fw.GlorbGone = false; fw.Fed = null;
                    var p = new Pad { Green = true };
                    fw.Step(p);
                    for (var i = 0; i < 40; i++) fw.Step(default);
                    if (fw.Msg is { } m)
                        foreach (var (a, b) in m.Pages)
                            foreach (var l in new[] { a, b })
                                if (l.Length > 16 && !longLines.Contains(l)) longLines.Add(l);
                    fuzzGame.Draw(screen);
                }
                catch (Exception e)
                {
                    thrown++;
                    Console.WriteLine($"     {h.Id} {World.Verbs[v]} {it}: {e.Message}");
                }
            }
Check(thrown == 0, "every verb and item on every hotspot runs without an error");
Check(longLines.Count == 0, "every message line fits the 16-character bar" + (longLines.Count > 0 ? ": " + string.Join(" / ", longLines) : ""));
var names = World.Spots.SelectMany(r => r).Select(h => "> " + h.Name).Concat(World.ItemNames.Values).Where(n => 9 + Canvas.TextWidth(n) > 64).ToList();
Check(names.Count == 0, "every hotspot and item name fits beside the verb icon" + (names.Count > 0 ? ": " + string.Join(", ", names) : ""));
var mean = lightSum / Math.Max(1, lightFrames);
for (var r = 0; r < 3; r++) Console.WriteLine($"     {World.RoomNames[r]}: mean light {roomLight[r].Sum / Math.Max(1, roomLight[r].N):0.0}/255");
Check(mean < 55 && lightPeak < 110, $"frames stay dim enough for the supply: mean {mean:0.0}/255, brightest {lightPeak:0.0}");
Check(screen.OffScreen == 0, "nothing draws off the panel");

// Random wandering: mash everything for a while and make sure it never throws or gets stuck dead.
var rnd = new Random(5);
var wander = new LastOrdersGame(() => clock, 3);
var stuckDead = 0;
try
{
    for (var i = 0; i < 60 * 240; i++)
    {
        if (i % 9 == 0)
        {
            pad.Stick = (JoystickDirection)new[] { 0, 1, 2, 4, 8, 8, 8, 4 }[rnd.Next(8)];
            pad.Buttons = (Buttons)new[] { 0, 0, 0, 4, 4, 8, 1 }[rnd.Next(7)];
        }
        clock += 1000.0 / 60;
        wander.HandleInput(pad);
        wander.Update();
        if (i % 20 == 0) wander.Draw(screen);
        if (wander.World.Dead is { T: > 30 }) stuckDead++;
    }
    Check(stuckDead == 0, $"four minutes of button mashing runs clean (room {wander.World.Room}, ${wander.World.Tips}, {wander.World.Deaths} deaths)");
}
catch (Exception e)
{
    Check(false, "button mashing threw: " + e.Message);
}

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
return failures == 0 ? 0 : 1;

sealed class FakePad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

sealed class Screen : IDisplay
{
    private readonly Color[,] px = new Color[64, 64];
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if ((uint)x >= 64 || (uint)y >= 64) { OffScreen++; return; }
        px[x, y] = color;
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }
    public void Save(string path)
    {
        using var f = File.Create(path);
        var head = System.Text.Encoding.ASCII.GetBytes("P6\n512 512\n255\n");
        f.Write(head);
        for (var y = 0; y < 512; y++)
        for (var x = 0; x < 512; x++)
        {
            var c = px[x / 8, y / 8];
            var edge = x % 8 == 0 || y % 8 == 0;
            f.WriteByte(edge ? (byte)0 : c.R);
            f.WriteByte(edge ? (byte)0 : c.G);
            f.WriteByte(edge ? (byte)0 : c.B);
        }
    }
}
