// dotnet run --project tests/BrinepopSim   (on a Mac with only newer .NET: DOTNET_ROLL_FORWARD=Major)
using System.Drawing;
using Brinepop;
using Core;
using Core.Display;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAIL " + message);
    Console.WriteLine("ok  " + message);
}

// --- Both seats share one room, each from its own side ---
{
    var table = new Table(BrinepopMode.Coop);
    var game = table.Game;
    var green = game.Players[0];
    var blue = game.Players[1];
    table.Step(Buttons.Green | Buttons.Blue, Buttons.Green | Buttons.Blue, JoystickDirection.Right, JoystickDirection.Right);
    Check(green.X > 7 && blue.X < 56 && green.Y < 54 && blue.Y > 9 && game.Bubbles.Count == 2,
        "both consoles can walk, jump and fire on the same tick from their own orientation");
    for (int i = 0; i < 22; i++) table.Step(Buttons.Green | Buttons.Blue, Buttons.Green | Buttons.Blue);
    Check(game.Bubbles.Count == 2 && game.Bubbles.All(b => b.Floating) && green.Grounded && blue.Grounded && green.Y == 42 && blue.Y == 20,
        "held buttons do not repeat, both land on the correct face, and both bubbles are now floating");
    var greenShot = game.Bubbles.Single(b => b.Owner == green);
    var blueShot = game.Bubbles.Single(b => b.Owner == blue);
    var (g0, b0) = (greenShot.Y, blueShot.Y);
    table.Wait(10);
    Check(greenShot.Y < g0 && blueShot.Y > b0, "each seat's bubbles drift toward the other seat");

    green.X = blue.X = 30; green.Y = blue.Y = 30;
    var screen = new Panel();
    game.Draw(screen);
    var colors = new HashSet<Color>();
    for (int y = 27; y <= 33; y++)
    for (int x = 27; x <= 33; x++) colors.Add(screen.Pixels[x, y]);
    Check(colors.Contains(Color.FromArgb(144, 235, 102)) && colors.Contains(Color.FromArgb(104, 192, 255)),
        "both axolotl colours draw at exact overlap");
}

// --- 1P mode ---
{
    var solo = new Table(BrinepopMode.Solo);
    Check(solo.Game.Players.Length == 1, "1P has a single axolotl");
    solo.Step(Buttons.None, Buttons.Blue | Buttons.Green, JoystickDirection.None, JoystickDirection.Left);
    Check(solo.Game.Bubbles.Count == 0 && solo.Game.Players[0].X == 7, "1P ignores the second console");
}

// --- Bubbles float, last a while, then fizz ---
{
    var t = new Table(BrinepopMode.Solo);
    t.Step(Buttons.Blue);
    var b = t.Game.Bubbles.Single();
    t.Wait(Bubble.ShotTicks + 1);
    var x = b.X;
    t.Wait(10);
    Check(b.Floating && b.Y < 54 && Math.Abs(b.X - x) < 2, "after its short flight a bubble floats upward");
    t.Wait(Bubble.EmptyLife - Bubble.ShotTicks - 13);
    Check(t.Game.Bubbles.Contains(b), "an empty bubble is still there after five seconds");
    t.Wait(5);
    Check(t.Game.Bubbles.Count == 0, "an empty bubble fizzes away after six seconds");
}

// --- Bounce on a bubble while holding jump; pop it otherwise ---
foreach (var hold in new[] { true, false })
{
    var t = new Table(BrinepopMode.Solo);
    var p = t.Game.Players[0];
    var b = Table.FloatingBubble(t.Game, p, 55, 47);
    p.X = 55; p.Y = 40; p.SpeedY = 1; p.Grounded = false; p.Protection = 99;
    for (int i = 0; i < 4 && p.SpeedY >= 0; i++) t.Step(hold ? Buttons.Green : Buttons.None);
    if (hold)
        Check(p.SpeedY < -3 && t.Game.Bubbles.Contains(b), "falling onto a bubble with Green held bounces off it, leaving it whole");
    else
        Check(!t.Game.Bubbles.Contains(b) && p.SpeedY >= 0, "falling into a bubble without holding Green pops it");
}

// --- Chain pops: touching bubbles go together, each crab worth double ---
{
    var t = new Table(BrinepopMode.Solo);
    var g = t.Game;
    var p = g.Players[0];
    var home = new Shelf(0, 63, 63, 1);
    var crabs = new[] { new Crab(home) { Trapped = true }, new Crab(home) { Trapped = true }, new Crab(home) { Trapped = true } };
    g.Crabs.AddRange(crabs);
    var row = new[] { 30, 37, 44, 51 }.Select((x, i) => Table.FloatingBubble(g, p, x, 40, i < 3 ? crabs[i] : null)).ToList();
    var far = Table.FloatingBubble(g, p, 8, 20);
    p.X = 26; p.Y = 40; p.SpeedY = 0; p.Protection = 99;
    var chainView = new Panel();
    g.Draw(chainView);
    chainView.Snap("chain-before");
    t.Step();
    t.Step();
    chainView.Clear(); g.Draw(chainView); chainView.Snap("chain-popping");
    Check(!g.Bubbles.Contains(row[0]) && g.Bubbles.Contains(row[1]) && row[1].PopIn >= 0, "a touch pops one bubble and lights its neighbour");
    t.Wait(11);
    Check(row.All(b => !g.Bubbles.Contains(b)) && g.Bubbles.Contains(far), "the chain ripples down the row and stops at a gap");
    Check(g.Pearls.Select(x => x.Value).SequenceEqual(new[] { 100, 200, 400 }) && crabs.All(c => !g.Crabs.Contains(c)),
        "three crabs in one chain leave pearls worth 100, 200 and 400");
}

// --- Wrap-around through the floor gap ---
{
    var t = new Table(BrinepopMode.Solo);
    var p = t.Game.Players[0];
    p.X = 10;
    t.Wait(10);
    Check(p.Y == Grotto.Bottom && p.Grounded, "outside the gap the floor holds");
    p.X = 31; p.Grounded = false;
    var sawTop = false;
    for (int i = 0; i < 60; i++)
    {
        t.Step();
        sawTop |= p.Y < Grotto.Top;
    }
    Check(sawTop && p.Grounded && p.Y == 21, "falling through the floor gap drops back in through the ceiling and onto a shelf");
    p.X = 31; p.Y = Grotto.Bottom + 6; p.SpeedY = 0;
    t.Step(stick: JoystickDirection.Left);
    t.Step(stick: JoystickDirection.Left);
    Check(p.X >= 29, "inside the floor you can only go straight through the gap");
}

// --- Trap with one seat, pop with the other ---
foreach (var seat in new[] { 0, 1 })
{
    var rig = new Table(BrinepopMode.Coop);
    var g = rig.Game;
    var shooter = g.Players[seat];
    var partner = g.Players[1 - seat];
    var c = g.Crabs.Single();
    shooter.X = c.X - shooter.Facing * 9;
    shooter.Y = c.Y;
    rig.Step(seat == 0 ? Buttons.Blue : Buttons.None, seat == 1 ? Buttons.Blue : Buttons.None);
    var shot = g.Bubbles.Single();
    Check(c.Trapped && shot.Catch == c, $"seat {seat + 1} traps a live crab");
    var captureY = shot.Y;
    shooter.Respawn();
    rig.Step();
    Check((shot.Y - captureY) * shooter.Gravity < 0, "the catch drifts toward the opposite seat");
    partner.X = shot.X; partner.Y = shot.Y;
    rig.Step();
    Check(g.Crabs.Count == 0 && g.Pearls.Count == 1 && g.Stage == Phase.Pickup, "the other seat can pop the catch");
}

// --- A crab escapes if left too long ---
{
    var t = new Table(BrinepopMode.Solo);
    var g = t.Game;
    var crab = g.Crabs.Single();
    g.Players[0].X = crab.X - 9;
    g.Players[0].Y = crab.Y;
    t.Step(Buttons.Blue);
    g.Players[0].Respawn();
    t.Wait(Bubble.HoldTicks - 1);
    Check(crab.Trapped && g.Bubbles.Single().Y == Grotto.Top, "a caught crab waits at the top");
    t.Step();
    Check(!crab.Trapped && g.Bubbles.Count == 0, "after five seconds the crab breaks out and goes back to its patrol");
}

// --- Hearts ---
{
    var loss = new Table(BrinepopMode.Coop);
    var unlucky = loss.Game.Players[0];
    var hazard = loss.Game.Crabs.Single();
    loss.Wait(30);
    for (var remaining = 2; remaining >= 0; remaining--)
    {
        unlucky.X = hazard.X; unlucky.Y = hazard.Y;
        loss.Step();
        Check(loss.Game.Hearts == remaining && unlucky.X == 7, "a free crab costs a heart and respawns the axolotl it hit");
        if (remaining == 0) break;
        unlucky.X = hazard.X; unlucky.Y = hazard.Y;
        loss.Step();
        Check(loss.Game.Hearts == remaining, "respawn protects against a repeat hit");
        loss.Wait(32);
    }
    loss.Wait(75);
    Check(loss.Game.State == GameOverState.ScoreComplete, "the last heart ends the run");
}

// --- Whole campaign, through the normal update path ---
foreach (var mode in new[] { BrinepopMode.Solo, BrinepopMode.Coop })
{
    var campaign = new Table(mode);
    var run = campaign.Game;
    var total = 0;
    for (int room = 0; room < Grotto.Rooms.Length; room++)
    {
        Check(run.Room == room && run.Crabs.Count == room + 1, $"{mode}: room {room + 1} has its own patrols");
        while (run.Crabs.Count > 0)
        {
            var enemy = run.Crabs[0];
            var a = run.Players[0];
            a.X = enemy.X - 9; a.Y = enemy.Y; a.SpeedY = 0; a.Facing = 1;
            if (run.Players.Length > 1) run.Players[1].Respawn();
            campaign.Step(Buttons.Blue);
            var bubble = run.Bubbles.Single(s => s.Catch == enemy);
            a.X = 3; a.Y = 53;
            campaign.Wait(3);
            a.X = bubble.X; a.Y = bubble.Y; a.SpeedY = 0;
            campaign.Step();
            Check(run.Pearls.Count == 1 && !run.Crabs.Contains(enemy), $"{mode}: popping a catch leaves one pearl");
            // Stay on the pearl until it can be picked up (it can't be grabbed in its first few ticks).
            var pearl = run.Pearls.Single();
            for (int k = 0; k < 5; k++) { a.X = pearl.X; a.Y = pearl.Y; a.SpeedY = 0; campaign.Step(); }
            total += 100;
            Check(run.Score == total && run.Pearls.Count == 0, $"{mode}: picking up the pearl scores it once");
        }
        for (int i = 0; i < 400 && run.Room == room && run.State == GameOverState.None; i++) campaign.Step();
        while (run.State == GameOverState.None && run.Stage != Phase.Playing) campaign.Step();
    }
    var won = mode == BrinepopMode.Coop ? GameOverState.TeamWins : GameOverState.Player1Wins;
    Check(run.State == won && run.Score == 600, $"{mode}: clearing all three rooms wins with the score kept");
}

// --- Mash both pads from spawn, drawing every frame ---
foreach (var mode in new[] { BrinepopMode.Solo, BrinepopMode.Coop })
{
    var cabinet = new Table(mode);
    var random = new Random(0);
    var directions = new[] { 1, 1 };
    var controls = new Buttons[2];
    var sticks = new JoystickDirection[2];
    var screen = new Panel();
    int frames = 0, maxBubbles = 0;
    for (; frames < 9000 && cabinet.Game.State == GameOverState.None; frames++)
    {
        for (int i = 0; i < cabinet.Game.Players.Length; i++)
        {
            var player = cabinet.Game.Players[i];
            if (frames % 15 == 0 && random.Next(3) == 0) directions[i] = -directions[i];
            if (player.X <= 4) directions[i] = player.Gravity;
            if (player.X >= 59) directions[i] = -player.Gravity;
            sticks[i] = directions[i] > 0 ? JoystickDirection.Right : JoystickDirection.Left;
            controls[i] = frames % 10 == 0 ? Buttons.Blue : Buttons.None;
            if (frames % 2 == 0 && player.Grounded) controls[i] |= Buttons.Green;
        }
        var hearts = cabinet.Game.Hearts;
        var where = string.Join(" ", cabinet.Game.Players.Select(p => $"({p.X:F0},{p.Y:F0})"));
        cabinet.Step(controls[0], controls[1], sticks[0], sticks[1]);
        // BRINEPOP_TRACE=1 prints where each heart was lost.
        if (cabinet.Game.Hearts != hearts && Environment.GetEnvironmentVariable("BRINEPOP_TRACE") != null)
            Console.WriteLine($"    {mode} frame {frames}: heart lost; players were {where}; crabs " +
                string.Join(" ", cabinet.Game.Crabs.Select(c => $"({c.X:F0},{c.Y}{(c.Trapped ? " caught" : "")})")));
        maxBubbles = Math.Max(maxBubbles, cabinet.Game.Bubbles.Count);
        screen.Clear();
        cabinet.Game.Draw(screen);
        if (frames is 20 or 90 or 200 or 600 or 1500 or 2500) screen.Snap($"{mode}-{frames}");
    }
    Check(maxBubbles <= BrinepopGame.MaxBubbles, $"{mode}: random play ran {frames} frames to {cabinet.Game.State}, room {cabinet.Game.Room + 1}, score {cabinet.Game.Score}, drawing every frame");
}

sealed class Table
{
    private double now;
    internal readonly BrinepopGame Game;
    private readonly Pad p1 = new(), p2 = new();
    internal Table(BrinepopMode mode) { Game = new BrinepopGame(mode, () => now); Wait(75); }
    internal void Step(Buttons buttons1 = Buttons.None, Buttons buttons2 = Buttons.None,
        JoystickDirection stick = JoystickDirection.None, JoystickDirection stick2 = JoystickDirection.None)
    {
        (p1.Buttons, p1.Stick, p2.Buttons, p2.Stick) = (buttons1, stick, buttons2, stick2);
        Game.HandleInput(p1); Game.Handle2PInput(p2);
        now += 1000.0 / 30;
        Game.Update();
    }
    internal void Wait(int ticks) { for (int i = 0; i < ticks; i++) Step(); }

    // A bubble already afloat at (x, y), owned by p but poppable by p straight away.
    internal static Bubble FloatingBubble(BrinepopGame g, Axolotl p, float x, float y, Crab? catchIt = null)
    {
        var b = new Bubble(p) { X = x, Y = y, Age = Bubble.ShotTicks + 1, ClearedShooter = true, Catch = catchIt };
        g.Bubbles.Add(b);
        return b;
    }
}

sealed class Pad : IPlayerConsole
{
    internal Buttons Buttons;
    internal JoystickDirection Stick;
    public Buttons ReadButtons() => Buttons;
    public JoystickDirection ReadJoystick() => Stick;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

sealed class Panel : IDisplay
{
    internal readonly Color[,] Pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Clear(Pixels);
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color c) { if (x is >= 0 and < 64 && y is >= 0 and < 64) Pixels[x, y] = c; }
    public void DrawRectangle(int x, int y, int w, int h, Color c, Color? fillColor = null)
    {
        for (int j = y; j < y + h; j++)
        for (int i = x; i < x + w; i++)
            SetPixel(i, j, fillColor ?? c);
    }
    public void DrawLine(int x, int y, int x1, int y1, Color c)
    {
        var steps = Math.Max(Math.Abs(x - x1), Math.Abs(y - y1));
        for (int k = 0; k <= steps; k++)
            SetPixel(x + (x1 - x) * k / Math.Max(1, steps), y + (y1 - y) * k / Math.Max(1, steps), c);
    }
    // Midpoint circle, as the panel draws it.
    public void DrawCircle(int x0, int y0, int r, Color c, Color? fillColor = null)
    {
        int x = r, y = 0, err = 0;
        while (x >= y)
        {
            foreach (var (dx, dy) in new[] { (x, y), (y, x), (-y, x), (-x, y), (-x, -y), (-y, -x), (y, -x), (x, -y) })
                SetPixel(x0 + dx, y0 + dy, c);
            if (err <= 0) { y++; err += 2 * y + 1; }
            if (err > 0) { x--; err -= 2 * x + 1; }
        }
    }

    // BRINEPOP_SNAP=<dir> saves chosen frames as 8x-scaled PPM images.
    internal void Snap(string name)
    {
        var dir = Environment.GetEnvironmentVariable("BRINEPOP_SNAP");
        if (dir == null) return;
        Directory.CreateDirectory(dir);
        using var f = File.Create(Path.Combine(dir, name + ".ppm"));
        f.Write(System.Text.Encoding.ASCII.GetBytes("P6 512 512 255\n"));
        for (int y = 0; y < 512; y++)
        for (int x = 0; x < 512; x++)
        {
            var c = Pixels[x / 8, y / 8];
            var gap = x % 8 == 7 || y % 8 == 7;
            f.WriteByte(gap ? (byte)0 : c.R); f.WriteByte(gap ? (byte)0 : c.G); f.WriteByte(gap ? (byte)0 : c.B);
        }
    }
}
