// dotnet run --project tests/BrinepopSim   (on a Mac with only newer .NET: DOTNET_ROLL_FORWARD=Major)
using System.Drawing;
using Brinepop;
using Core;
using Core.Display;
using Core.Sounds;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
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
    green.Protection = blue.Protection = 0;  // no spawn blink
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
    Check(Audio.PlayCount("brinepop blow") > 0, "blowing a bubble makes a sound");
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
    var crabs = new[] { new Crab(0, 60, 1) { Trapped = true }, new Crab(0, 60, 1) { Trapped = true }, new Crab(0, 60, 1) { Trapped = true } };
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
    var chainMid = new Panel();
    g.Draw(chainMid);
    chainMid.Snap("chain-mid");
    t.Wait(15);
    Check(row.All(b => !g.Bubbles.Contains(b)) && g.Bubbles.Contains(far), "the chain ripples down the row and stops at a gap");
    Check(g.Pearls.Select(x => x.Value).SequenceEqual(new[] { 100, 200, 400 }) && crabs.All(c => !g.Crabs.Contains(c)),
        "three crabs in one chain leave pearls worth 100, 200 and 400");
}

// --- High scores, extra hearts and the score readout ---
{
    var solo = new Table(BrinepopMode.Solo);
    var coop = new Table(BrinepopMode.Coop);
    Check(solo.Game.HighScoreKey == "brinepop-1p" && coop.Game.HighScoreKey == "brinepop-coop" &&
          solo.Game.HighScoreTitle.Length <= 15 && coop.Game.HighScoreTitle.Length <= 15,
        "1P and Co-op keep separate high-score tables");
    var g = solo.Game;
    var p = g.Players[0];
    foreach (var c in g.Crabs) c.Trapped = true;  // parked
    g.Pearls.Add(new Pearl(p.X, p.Y, 10000) { Age = 5 });
    solo.Step();
    Check(g.Score == 10000 && g.Hearts == 4 && g.ShownScore < g.Score, "10,000 points earns a heart, and the readout starts rolling up");
    solo.Wait(30);
    Check(g.ShownScore == g.Score, "the readout catches up within a second");
    g.Pearls.Add(new Pearl(p.X, p.Y, 30000) { Age = 5 });
    solo.Step();
    Check(g.Hearts == BrinepopGame.MaxHearts && g.FinalScore == 40000, "hearts stop at five");
    var hud = new Panel();
    solo.Wait(30);
    g.Draw(hud);
    hud.Snap("hud");
    Check(Enumerable.Range(20, 17).Any(x => Enumerable.Range(60, 4).Any(y => hud.Pixels[x, y] != Color.Empty)), "the score is drawn along the bottom edge");
}

// --- A quick clear earns a speed bonus, and the tide carries you to the next room ---
{
    var t = new Table(BrinepopMode.Coop);
    var g = t.Game;
    var p = g.Players[0];
    var crab = g.Crabs.Single();
    crab.Trapped = true;
    var b = Table.FloatingBubble(g, p, 40, 30, crab);
    t.Wait(60);
    var expected = (g.HurryAt - g.RoomTicks - 1) / 30 * 20;
    p.X = b.X; p.Y = b.Y; p.SpeedY = 0;
    t.Step();
    Check(g.Stage == Phase.Pickup && g.LastBonus == expected && g.Bonuses == expected && g.Score == expected,
        $"clearing a room early pays 20 a second before the hurry-up (+{expected})");
    while (g.Stage != Phase.Results) t.Step();
    var tideView = new Panel();
    float before = g.TideCover();
    t.Wait(65);
    g.Draw(tideView);
    tideView.Snap("tide");
    Check(before == 0 && g.TideCover() > 0.6f, "after the room-clear card the tide rises");
    while (g.Stage != Phase.Intro) t.Step();
    var full = g.TideCover();
    t.Wait(31);
    Check(g.Room == 1 && full > 0.95f && g.TideCover() == 0, "the next room starts under water and drains");
}

// --- Wrap-around through the floor gap ---
{
    var t = new Table(BrinepopMode.Solo);
    var p = t.Game.Players[0];
    foreach (var c in t.Game.Crabs) c.Trapped = true;  // parked, so the crab can't get in the way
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
    c.ThinkIn = c.JumpCooldown = 999;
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
    crab.ThinkIn = crab.JumpCooldown = 999;
    g.Players[0].X = crab.X - 9;
    g.Players[0].Y = crab.Y;
    t.Step(Buttons.Blue);
    g.Players[0].Respawn();
    t.Wait(Bubble.HoldTicks - 1);
    Check(crab.Trapped && g.Bubbles.Single().Y == Grotto.Top, "a caught crab waits at the top");
    t.Step();
    Check(!crab.Trapped && crab.Angry && g.Bubbles.Count == 0 && Math.Abs(crab.Y - Grotto.Top) < 2,
        "after five seconds the crab breaks out where it was, angry");
}

// --- Hearts ---
{
    var loss = new Table(BrinepopMode.Coop);
    var unlucky = loss.Game.Players[0];
    var hazard = loss.Game.Crabs.Single();
    loss.Wait(60);
    for (var remaining = 2; remaining >= 0; remaining--)
    {
        unlucky.X = hazard.X; unlucky.Y = hazard.Y;
        loss.Step();
        Check(loss.Game.Hearts == remaining && unlucky.X == 7, "a free crab costs a heart and respawns the axolotl it hit");
        if (remaining == 2)
        {
            loss.Wait(4);
            var shatterView = new Panel();
            loss.Game.Draw(shatterView);
            shatterView.Snap("shatter");
            Check(shatterView.Count(c => c == Color.FromArgb(144, 235, 102)) > 10, "the axolotl's own pixels fly apart where it was hit");
        }
        if (remaining == 0) break;
        unlucky.X = hazard.X; unlucky.Y = hazard.Y;
        loss.Step();
        Check(loss.Game.Hearts == remaining, "respawn protects against a repeat hit");
        loss.Wait(62);
    }
    loss.Wait(75);
    Check(loss.Game.State == GameOverState.ScoreComplete, "the last heart ends the run");
}

// --- Every room can be finished: every shelf reachable from both seats, every crab within a shot ---
Check(Grotto.Rooms.Length >= 25, $"there are {Grotto.Rooms.Length} rooms");
var roomProblems = new List<string>();
for (int r = 0; r < Grotto.Rooms.Length; r++)
{
    var room = Grotto.Rooms[r];
    var tag = $"room {r + 1} {room.Name}";
    if (room.Name.Length > 15 || room.Crabs.Length is < 1 or > 7) roomProblems.Add($"{tag}: {room.Crabs.Length} crabs or name too long");
    foreach (var gravity in new[] { 1, -1 })
    {
        var reached = Reach.Surfaces(room, gravity);
        foreach (var s in room.Shelves.Where(s => !reached.Any(x => x.Shelf == s)))
            roomProblems.Add($"{tag}: {(gravity > 0 ? "player 1" : "player 2")} can't reach {s.Left}-{s.Right}@{s.Y}");
    }
    var soloReach = Reach.Surfaces(room, 1);
    foreach (var crab in room.Crabs.Where(c => !Reach.CanShoot(soloReach, c)))
        roomProblems.Add($"{tag}: player 1 alone can't bubble the crab at ({crab.X:F0},{crab.Y})");
    if (room.Crabs.Any(c => Math.Abs(c.X - 7) <= 6 && Math.Abs(c.Y - Grotto.Bottom) <= 6)) roomProblems.Add($"{tag}: a crab starts on player 1's spawn");
    if (room.Crabs.Any(c => Math.Abs(c.X - 56) <= 6 && Math.Abs(c.Y - Grotto.Top) <= 6)) roomProblems.Add($"{tag}: a crab starts on player 2's spawn");
}
foreach (var problem in roomProblems) Console.WriteLine("    " + problem);
Check(roomProblems.Count == 0, $"all {Grotto.Rooms.Length} rooms: every shelf reachable from both seats, every crab within one player's shot, spawns clear");

// --- Crabs hunt ---
{
    var t = new Table(BrinepopMode.Solo, seed: 3);
    var g = t.Game;
    var p = g.Players[0];
    var crab = g.Crabs.Single();
    var startY = crab.Y;
    var lowest = crab.Y;
    p.X = 40; p.Y = 21; p.Protection = 9999;
    for (int i = 0; i < 600 && !(crab.Grounded && crab.Y < startY); i++)
    {
        p.X = 40; p.Y = 21; p.SpeedY = 0;
        t.Step();
        lowest = Math.Max(lowest, crab.Y);
    }
    Check(crab.Grounded && crab.Y == 22 && lowest <= startY + 0.01f, "a crab jumps up a shelf toward a player above it, and doesn't wander off below");

    var t2 = new Table(BrinepopMode.Solo, seed: 3);
    var crab2 = t2.Game.Crabs.Single();
    t2.Game.Players[0].Protection = 9999;
    for (int i = 0; i < 600 && crab2.Y < Grotto.FloorLanding(1, Grotto.CrabFeet); i++) t2.Step();
    Check(crab2.Y == Grotto.FloorLanding(1, Grotto.CrabFeet), "a crab steps off its shelf toward a player below it");
}

// --- Hurry-up and the Undertow ---
{
    var t = new Table(BrinepopMode.Solo);
    var g = t.Game;
    var p = g.Players[0];
    var crab = g.Crabs.Single();
    crab.Trapped = true;  // parked, so only the Undertow can reach the player
    p.Protection = 9999;
    while (g.RoomTicks < g.HurryAt) t.Step();
    Check(crab.Angry && g.Whirlpool == null, "after thirty seconds in a room every crab is angry");
    while (g.RoomTicks < g.HurryAt + BrinepopGame.UndertowDelay) t.Step();
    var w = g.Whirlpool;
    Check(w != null && Math.Abs(w.X - 60) < 1 && Math.Abs(w.Y - 3) < 1, "ten seconds later the Undertow rises from the corner furthest from the player");
    var gap = Math.Abs(w!.X - p.X) + Math.Abs(w.Y - p.Y);
    t.Wait(30);
    Check(Math.Abs(w.X - p.X) + Math.Abs(w.Y - p.Y) < gap - 10, "the Undertow drifts toward the player through the shelves");
    var undertowView = new Panel();
    g.Draw(undertowView);
    undertowView.Snap("undertow");
    p.Protection = 0;
    for (int i = 0; i < 300 && g.Hearts == 3; i++) t.Step();
    Check(g.Hearts == 2 && g.Whirlpool == null && g.RoomTicks < 5, "touching the Undertow costs a heart, sends it away and restarts the clock");
    t.Step(Buttons.Blue);
    Check(g.Bubbles.Count == 1 && g.Bubbles[0].Catch == null, "bubbles still work after the Undertow");
}

// --- Whole campaign, through the normal update path ---
foreach (var mode in new[] { BrinepopMode.Solo, BrinepopMode.Coop })
{
    var campaign = new Table(mode);
    var run = campaign.Game;
    var total = 0;
    for (int room = 0; room < Grotto.Rooms.Length; room++)
    {
        if (run.Room != room || run.Crabs.Count != Grotto.Rooms[room].Crabs.Length)
            Check(false, $"{mode}: room {room + 1} starts with its own crabs");
        // Draw every room at its start, so each layout and palette is rendered at least once.
        var roomView = new Panel();
        run.Draw(roomView);
        roomView.Snap($"{mode}-room-{room + 1:D2}");
        var popped = 0;
        while (run.Crabs.Count > 0)
        {
            var enemy = run.Crabs[0];
            var a = run.Players[0];
            if (run.Players.Length > 1)
            {
                // Player 2 waits on the far side, out of the shot's way.
                var other = run.Players[1];
                other.Respawn();
                other.X = enemy.X > 32 ? 8 : 56;
                other.Protection = 9999;
            }
            a.Protection = 9999;
            // Wait for the crab to be on its feet, then line up beside it and fire.
            for (int i = 0; i < 90 && !enemy.Grounded; i++) campaign.Step();
            enemy.ThinkIn = enemy.JumpCooldown = 999;
            a.Facing = enemy.X > 14 ? 1 : -1;
            a.X = enemy.X - a.Facing * 9; a.Y = Math.Clamp(enemy.Y, Grotto.Top, Grotto.Bottom); a.SpeedY = 0; a.Cooldown = 0;
            campaign.Step(Buttons.Blue);
            var bubble = run.Bubbles.SingleOrDefault(s => s.Catch == enemy);
            for (int i = 0; i < 6 && bubble == null; i++)
            {
                campaign.Step();
                bubble = run.Bubbles.SingleOrDefault(s => s.Catch == enemy);
            }
            if (bubble == null) Check(false, $"{mode}: room {room + 1}: a lined-up shot catches the crab at ({enemy.X:F0},{enemy.Y:F0})");
            a.X = enemy.X > 30 ? 3 : 60; a.Y = Grotto.Bottom;
            campaign.Wait(3);
            a.X = bubble!.X; a.Y = bubble.Y; a.SpeedY = 0;
            campaign.Step();
            if (run.Pearls.Count != 1 || run.Crabs.Contains(enemy)) Check(false, $"{mode}: room {room + 1}: popping a catch leaves one pearl");
            // Stay on the pearl until it can be picked up (it can't be grabbed in its first few ticks).
            var pearl = run.Pearls.Single();
            for (int k = 0; k < 5; k++) { a.X = pearl.X; a.Y = pearl.Y; a.SpeedY = 0; campaign.Step(); }
            total += 100;
            popped++;
            if (run.Score != total + run.Bonuses || run.Pearls.Count != 0) Check(false, $"{mode}: room {room + 1}: picking up the pearl scores it once");
        }
        Console.WriteLine($"ok  {mode}: room {room + 1} {Grotto.Rooms[room].Name} cleared, {popped} crabs");
        for (int i = 0; i < 400 && run.Room == room && run.State == GameOverState.None; i++) campaign.Step();
        while (run.State == GameOverState.None && run.Stage != Phase.Playing) campaign.Step();
    }
    var won = mode == BrinepopMode.Coop ? GameOverState.TeamWins : GameOverState.Player1Wins;
    var crabsInAll = Grotto.Rooms.Sum(r => r.Crabs.Length);
    Check(run.State == won && run.Score == 100 * crabsInAll + run.Bonuses && run.Bonuses > 0 && run.Hearts >= 3,
        $"{mode}: clearing all {Grotto.Rooms.Length} rooms wins with the score kept ({run.Score}, of which {run.Bonuses} speed bonus)");
    Check(run.FinalScore == run.Score, $"{mode}: the high-score table gets the final score");
}
foreach (var name in new[] { "brinepop shallows", "brinepop reef", "brinepop deep" }) Check(Audio.PlayCount(name) > 0, $"music: {name} plays");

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
                string.Join(" ", cabinet.Game.Crabs.Select(c => $"({c.X:F0},{c.Y:F0}{(c.Trapped ? " caught" : "")})")));
        maxBubbles = Math.Max(maxBubbles, cabinet.Game.Bubbles.Count);
        screen.Clear();
        cabinet.Game.Draw(screen);
        if (frames is 20 or 90 or 200 or 600 or 1500 or 2500) screen.Snap($"{mode}-{frames}");
    }
    Check(maxBubbles <= BrinepopGame.MaxBubbles, $"{mode}: random play ran {frames} frames to {cabinet.Game.State}, room {cabinet.Game.Room + 1}, score {cabinet.Game.Score}, drawing every frame");
}

// Which surfaces an axolotl with this gravity can get to from its starting floor: up a shelf by jumping
// (at most 14 rows, within 4 columns of the edge), down by stepping off an edge onto anything that sticks out.
static class Reach
{
    internal record Surface(Shelf? Shelf, int Left, int Right, int Landing);

    internal static List<Surface> Surfaces(Grotto room, int gravity)
    {
        var all = room.Shelves.Select(s => new Surface(s, s.Left, s.Right, Grotto.Landing(s, gravity, Grotto.PlayerFeet))).ToList();
        var floor = new Surface(null, 0, 63, Grotto.FloorLanding(gravity, Grotto.PlayerFeet));
        all.Add(floor);
        var reached = new List<Surface> { floor };
        for (int k = 0; k < reached.Count; k++)
        {
            var a = reached[k];
            foreach (var b in all)
            {
                if (reached.Contains(b)) continue;
                var rise = (a.Landing - b.Landing) * gravity;
                var apart = Math.Max(0, Math.Max(a.Left, b.Left) - Math.Min(a.Right, b.Right));
                var ok = rise > 0
                    ? rise <= 15 && apart <= JumpReach(rise)
                    : b.Shelf == null || (apart <= 6 && (b.Left < a.Left || b.Right > a.Right));
                if (ok) reached.Add(b);
            }
        }
        return reached;
    }

    // How far apart two shelves' edges can be for a running jump to land a climb of `rise` rows:
    // the sideways distance covered before the fall passes back down through that height,
    // at 60% of full walking speed for safety, plus the body's own reach.
    internal static float JumpReach(int rise)
    {
        float y = 0, vy = -3.2f;
        int t = 0;
        while (true)
        {
            vy += 0.32f; y += vy; t++;
            if (vy > 0 && -y < rise) return 2 + 0.6f * 1.1f * t;
        }
    }

    // A crab can be bubbled from a surface whose jump passes through its height, within a shot's range.
    internal static bool CanShoot(List<Surface> reached, CrabStart crab) => reached.Any(s =>
        crab.Y >= s.Landing - 16 && crab.Y <= s.Landing + 4 && crab.X >= s.Left - 20 && crab.X <= s.Right + 20);
}

sealed class Table
{
    private double now;
    internal readonly BrinepopGame Game;
    private readonly Pad p1 = new(), p2 = new();
    internal Table(BrinepopMode mode, int seed = 1) { Game = new BrinepopGame(mode, () => now, seed); Wait(90); }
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
    internal int Count(Func<Color, bool> match) { int n = 0; foreach (var c in Pixels) if (match(c)) n++; return n; }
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
