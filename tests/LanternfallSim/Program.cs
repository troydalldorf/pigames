// Headless checks for Lanternfall, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/LanternfallSim [wandering games]
// Checks that the rooms fit together, then plays the whole Old Works through the controllers along a scripted
// route (keys, pick, ore bucket, three cracked-rock digs, out by the lift, without losing a life), checks a
// long fall kills, the respawn grace and the map, and lets a random wanderer play Solo and Relay games,
// failing loudly if anything throws or draws off the screen.
// LANTERNFALL_SNAP=<dir> saves a PNG of the screen as each room is entered, and of the end.
using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Lanternfall;
using Lanternfall.Bits;

// Keep the depth reached (and anything else saved) out of the real data folder.
var dataDir = Path.Combine(Path.GetTempPath(), "lanternfall-sim-" + Environment.ProcessId);
Environment.SetEnvironmentVariable("PIGAMES_DATA", dataDir);
Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var wanderers = args.Length > 0 ? int.Parse(args[0]) : 6;
var snapDir = Environment.GetEnvironmentVariable("LANTERNFALL_SNAP");
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// The mine.
{
    var all = Mine.Rooms;
    Check(all.All(r => r.Map.Length == Mine.Rows && r.Map.All(l => l.Length == Mine.Cols)), "every room is 16 by 14 tiles");
    Check(all.Select(r => r.Key).Distinct().Count() == all.Length, "no two rooms in the same place");
    Check(all.All(r => !r.Map.Any(l => l[0] == '%' || l[15] == '%')), "no cracked rock on a room's side edge (it would trap a caver flipping in)");
    Check(all.All(r => r.Map.Any(l => l.Contains('L'))), "every room has a brazier");
    Check(string.Concat(all.SelectMany(r => r.Map)).Count(c => c == 'p') == 1, "one pick");
    foreach (var depth in Mine.Depths)
    {
        var rooms = Mine.RoomsOf(depth.Number).ToArray();
        var text = string.Concat(rooms.SelectMany(r => r.Map));
        var name = depth.Name.ToLower();
        Check(rooms.Length == 12, $"{name}: twelve rooms ({rooms.Length})");
        Check(text.Count(c => c == 'S') == 1, $"{name}: one place the lift sets you down");
        Check(text.Count(c => c == 'v') == 1, $"{name}: one lift out");
        Check("rby".All(k => text.Count(c => c == k) == (text.Contains(char.ToUpperInvariant(k)) ? 1 : 0)), $"{name}: a key for every door colour, and none spare");
        Check(depth.Name.Length * 4 - 1 <= 64, $"{name}: the name fits the screen");
    }
    var d3 = string.Concat(Mine.RoomsOf(3).SelectMany(r => r.Map));
    Check(d3.Count(c => c == 'j') == 1 && d3.Contains('a') && d3.Contains('w') && d3.Contains('x') && d3.Contains('&'), "the ember seam has the grapple, lava, steam vents, firedamp and rubble");
    Check(Mine.RoomsOf(3).All(r => Enumerable.Range(0, Mine.Cols).All(tx => r.Map[13][tx] != 'w' || r.Map[12][tx] == '.')), "every vent has room above it to blow");
    var d2 = string.Concat(Mine.RoomsOf(2).SelectMany(r => r.Map));
    Check(d2.Count(c => c == 'k') == 1 && d2.Count(c => c == 'l') >= 2 && d2.Contains('f'), "the galleries have the cork boots, sluice levers and eels");
    Check(Mine.RoomsOf(2).Count(r => r.Wet) >= 6 && Mine.RoomsOf(2).Where(r => r.Wet).All(r => r.WaterHigh < r.WaterLow), "and rooms the sluices flood (higher when open)");
    var open = new Func<char, bool>(c => c is not ('#' or '>' or '<' or '%'));
    var mismatches = new List<string>();
    foreach (var a in all)
    {
        if (Mine.At(a.Depth, a.Col + 1, a.Row) is { } b)
            for (var ty = 0; ty < Mine.Rows; ty++)
            {
                var (l, r) = (a.Map[ty][15], b.Map[ty][0]);
                if (open(l) != open(r) && (l == '.' || r == '.')) mismatches.Add($"{a.Name}/{b.Name} row {ty}");
            }
        if (Mine.At(a.Depth, a.Col, a.Row + 1) is { } below)
            for (var tx = 0; tx < Mine.Cols; tx++)
                if ((a.Map[13][tx] == 'H') != (below.Map[0][tx] == 'H')) mismatches.Add($"{a.Name}/{below.Name} ladder col {tx}");
        for (var ty = 0; ty < Mine.Rows; ty++)
        {
            if (a.Map[ty][0] == '.' && Mine.At(a.Depth, a.Col - 1, a.Row) == null) mismatches.Add($"{a.Name} opens left onto nothing at row {ty}");
            if (a.Map[ty][15] == '.' && Mine.At(a.Depth, a.Col + 1, a.Row) == null) mismatches.Add($"{a.Name} opens right onto nothing at row {ty}");
        }
    }
    Check(mismatches.Count == 0, "neighbouring rooms line up: side openings meet and ladders carry on" + (mismatches.Count > 0 ? ": " + string.Join(", ", mismatches) : ""));
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new LanternfallGame(LanternfallMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// The scripted route, through the controllers.
{
    var run = new Route(LanternfallMode.Solo, snapDir);
    var ok = run.Play(toBlueKeyOnly: false);
    var g = run.Game;
    Console.WriteLine($"     route: {(ok ? "done" : "stuck at " + run.Stuck)} in {g.Ticks / 60.0:0.0} s, room {g.Room.Key}, lives {g.Active.Lives}, score {g.Active.Score}, gems {g.Gems}");
    Check(ok && g.Won, "the route rides the lift out of the Old Works and through the Drowned Galleries");
    Check(g.Active.Lives == Caver.StartLives, $"without losing a life ({Caver.StartLives - g.Active.Lives} lost)");
    Check(g.Count("KEY") == 7 && g.Count("DOOR") == 7, $"picking up every key and opening every door: three in the Old Works, two in the galleries, two in the seam ({g.Count("KEY")}, {g.Count("DOOR")})");
    Check(g.HasPick && g.Count("DIG") == 4, $"finding the pick and breaking through four runs of cracked rock ({g.Count("DIG")})");
    Check(run.SeenAtDepth2 == 12, $"through every Old Works room but the optional Rope Hall, and down to the galleries' lift foot ({run.SeenAtDepth2})");
    Check(g.HasBoots && g.Count("LEVER") == 2 && g.Count("DROWNED") == 0, $"into the galleries, with the boots, working the sluices ({g.Count("LEVER")} pulls)");
    Check(run.SeenAtDepth3 == 11 + 10 + 1, $"and through every galleries room but the optional Eel Pool and Spillway ({run.SeenAtDepth3 - 12})");
    Check(g.Depth == 3 && g.HasGrapple && g.Count("HOOK") == 2 && g.Count("BLAST") == 1, $"into the ember seam: the grapple used twice, the firedamp blown ({g.Count("HOOK")} ropes, {g.Count("BLAST")} blast)");
    Check(g.RoomsSeen - run.SeenAtDepth3 == 8, $"and through the seam's route, past the optional Cinder Well, Ash Cellar and Slag Pit ({g.RoomsSeen - run.SeenAtDepth3 + 1})");
    Check(g.UnlockedDepth == 3, $"reaching the seam unlocks starting there ({g.UnlockedDepth})");
    Check(g.Count("BRAZIER") >= 6, $"lighting braziers on the way ({g.Count("BRAZIER")})");
    var frames = 0;
    while (g.State == GameOverState.None && frames++ < 1000) run.Frame(Route.Idle);
    Check(g.State == GameOverState.EndOfGame, $"the game ends after the lift ({g.State})");
    Check(g.FinalScore > 1000, $"and the score goes to the high-score table ({g.FinalScore})");
    Check(run.OffScreen == 0, $"nothing drawn off screen ({run.OffScreen})");
    if (snapDir != null) run.Snap("end");
}

// Starting deeper: the main route reached the seam, so a new game offers all three depths.
{
    double clock = 0;
    var pad = new Pad();
    var game = new LanternfallGame(LanternfallMode.Solo, () => clock);
    void Step(Input input) { pad.Now = input; game.HandleInput(pad); clock += 1000.0 / 60; game.Update(); }
    Check(game.Choosing && game.UnlockedDepth == 3 && game.Choice == 3, $"a new game offers the depths reached, deepest first (up to {game.UnlockedDepth})");
    Step(new(JoystickDirection.Up));
    Step(Route.Idle);
    Check(game.Choice == 2, "up picks the depth above");
    Step(new(JoystickDirection.None, Buttons.Green));
    Step(Route.Idle);
    Check(!game.Choosing && game.Depth == 2 && game.Room.Key == "2:0,0" && game.HasPick && !game.HasBoots, "green starts at the galleries' lift foot, carrying the pick");
    var fresh = new LanternfallGame(LanternfallMode.Solo, () => clock);
    pad.Now = new(JoystickDirection.None, Buttons.Green);
    fresh.HandleInput(pad);
    clock += 20;
    fresh.Update();
    Check(fresh.Depth == 3 && fresh.HasPick && fresh.HasBoots && !fresh.HasGrapple, "or straight to the seam, with the pick and the boots");
}

// A long fall kills: walk off the far (rope-less) end of the blue key's ledge in the Ember Shaft.
{
    var run = new Route(LanternfallMode.Solo, null);
    run.Play(toBlueKeyOnly: true);
    var g = run.Game;
    var lives = g.Active.Lives;
    var bug = g.Room.Creatures.First(e => e.Kind == 'c');
    run.Do(() => Route.Idle, () => bug.X > 24, 900, "wait for the beetle to be well away");
    run.Do(() => g.Active.Grounded ? new(JoystickDirection.Left) : Route.Idle, () => g.Active.Down, 200, "walk off the ledge");
    Check(g.Count("SPLAT") == 1 && g.Active.Lives == lives - 1, $"a nine-block fall kills ({g.Count("SPLAT")} splat)");
    run.Do(() => Route.Idle, () => !g.Active.Down, 300, "come back");
    Check(!g.Active.Down && g.Room.Key == "1:2,1" && g.Keys('b') == 1, "and Wick comes back at the room's door, still holding the key");
    Check(g.Active.Safe > 0, "with a moment's grace from beetles and embers");

    // The map: hold down while standing still; the mine waits while it's up.
    run.Do(() => Route.Idle, () => g.Active.Grounded, 100, "stand still");
    run.Do(() => new(JoystickDirection.Down), () => g.MapOpen, 60, "open the map");
    Check(g.MapOpen && g.Count("MAP") == 1, "holding down opens the mine map");
    var ember = g.Room.Creatures.First(e => e.Kind == 'e');
    var (ey, tk) = (ember.Y, g.Ticks);
    for (var i = 0; i < 30; i++) run.Frame(new(JoystickDirection.Down));
    Check(ember.Y == ey && g.Ticks > tk, "and the mine waits while it's up");
    if (snapDir != null) { var mp = new PixelDisplay(); g.Draw(mp); mp.SavePng(Path.Combine(snapDir, "map.png")); }
    run.Frame(Route.Idle);
    Check(!g.MapOpen, "letting go closes it");
}

// Water: without the cork boots, Wick can only hold their breath for so long.
{
    var run = new Route(LanternfallMode.Solo, null) { StopAtGalleries = true };
    var ok = run.Play(toBlueKeyOnly: false);
    var g = run.Game;
    Check(ok && g.Depth == 2 && !g.HasBoots && g.Room.Key == "2:0,0", "the Old Works lift sets Wick down in the galleries");
    run.Do(() => new(JoystickDirection.Right), () => g.Room.Key == "2:1,0", 300, "to the sluice house");
    run.Do(() => new(g.Active.X < 10 ? JoystickDirection.Right : JoystickDirection.Left), () => MathF.Abs(g.Active.X - 11) < 1, 200, "to the lever");
    run.Frame(new(JoystickDirection.Up));
    Check(g.Flooded && g.Count("LEVER") == 1, "pressing up at the lever opens the sluices");
    run.Do(() => new(JoystickDirection.Left), () => g.Room.Key == "2:0,0" && MathF.Abs(g.Active.X - 40.5f) < 1, 400, "to the drip hall ladder");
    run.Do(() => new(JoystickDirection.Down), () => g.Room.Key == "2:0,1" && g.Active.Y > 30, 600, "climb down under the water");
    Check(g.WaterY < 30, $"the drip hall is flooded (surface at {g.WaterY})");
    run.Do(() => Route.Idle, () => g.Active.Down, 200, "hold breath");
    Check(g.Count("DROWNED") == 1, "and without the boots, staying under drowns");
}

// A fall into water is broken by it: with the boots, step off the Flooded Stope's high ledge at low water.
{
    var run = new Route(LanternfallMode.Solo, null) { StopAtGalleries = true };
    run.Play(toBlueKeyOnly: false);
    var g = run.Game;
    var t = typeof(LanternfallGame);
    const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    t.GetField("hasBoots", Any)!.SetValue(g, true);
    ((HashSet<string>)t.GetField("opened", Any)!.GetValue(g)!).Add("2:2,0R");
    var stope = Mine.At(2, 2, 0)!;
    t.GetMethod("Enter", Any)!.Invoke(g, new object[] { stope });
    var c = g.Active;
    (c.X, c.Y, c.FallTop, c.Vy, c.Grounded) = (52.5f, 10f, 10f, 0f, true);
    var lives = c.Lives;
    run.Do(() => new(JoystickDirection.Left), () => !c.Grounded, 60, "step off the ledge");
    run.Do(() => Route.Idle, () => c.Grounded || c.Down, 200, "fall into the water");
    Check(!c.Down && c.Lives == lives && MathF.Abs(c.Y + 6 - g.WaterY) < 0.1f, $"a nine-block drop onto water with the boots is safe ({g.Count("SPLAT")} splat)");
}

// Relay: the lantern passes over when a life is lost, and the screen turns round for player 2.
{
    var run = new Route(LanternfallMode.Relay, null);
    var g = run.Game;
    run.Do(() => new(JoystickDirection.Left), () => g.Room.Key != "1:0,0" || g.Active.X < 9, 200, "walk to the ladder");
    Check(g.Active.Id == 0, "player 1 starts");
    // Walk off the crumbling floor? Too short to kill. Instead drop into Spike Bridge's crumble hole: go the long way.
    var died = false;
    for (var i = 0; i < 3 && !died; i++)
    {
        run.Do(() => new(JoystickDirection.Down), () => g.Room.Key == "1:0,1" && !g.Active.Climbing, 400, "down to Belt Works");
        run.Do(() => new(JoystickDirection.Right), () => g.Active.Down, 300, "walk into the spikes");
        died = g.Active.Down;
    }
    Check(died && g.Count("OUCH") >= 1, "player 1 walks into the spikes");
    run.Do(() => Route.Idle, () => !g.Active.Down, 300, "turn passes");
    Check(g.Active.Id == 1 && g.Count("TURN") == 1, "and the lantern passes to player 2");
    Check(g.CaverOf(0).Lives == Caver.StartLives - 1 && g.CaverOf(1).Lives == Caver.StartLives, "each player keeps their own lives");
    var pixels = new PixelDisplay();
    g.Draw(pixels);
    var hud = pixels[63 - 1, 63 - 2];   // The first life's helmet, at (1, 2) for player 1.
    Check(hud.R + hud.G + hud.B > 0, "player 2's screen is turned round (the HUD is at their end)");
    if (snapDir != null) pixels.SavePng(Path.Combine(snapDir, "relay-p2.png"));
}

// LANTERNFALL_TOUR=<dir>: a lit picture of every room, low and high water, for looking over the layouts.
if (Environment.GetEnvironmentVariable("LANTERNFALL_TOUR") is { } tourDir)
{
    const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    foreach (var def in Mine.Rooms)
    foreach (var high in def.Wet ? new[] { false, true } : new[] { false })
    {
        double clock = 0;
        var game = new LanternfallGame(LanternfallMode.Solo, () => clock, pickDepth: false);
        var t = typeof(LanternfallGame);
        t.GetField("depth", Any)!.SetValue(game, def.Depth);
        if (high) ((HashSet<int>)t.GetField("flooded", Any)!.GetValue(game)!).Add(def.Depth);
        ((HashSet<string>)t.GetField("lit", Any)!.GetValue(game)!).Add(def.Key);
        t.GetMethod("Enter", Any)!.Invoke(game, new object[] { def });
        for (var i = 0; i < 120; i++) { clock += 1000.0 / 60; game.Update(); }
        var px = new PixelDisplay();
        game.Draw(px);
        px.SavePng(Path.Combine(tourDir, $"d{def.Depth}-{def.Col}{def.Row}-{def.Name.Replace(' ', '_')}{(high ? "-HIGH" : "")}.png"));
    }
}

// Ropes in the Rope Hall, the way a player with an on/off stick meets them: walking off a ledge beside a rope,
// holding down beside the top of one, and jumping from the top of one back up onto the ledge.
{
    Route Hall(float x, float y)
    {
        var run = new Route(LanternfallMode.Solo, null) { Verbose = false };
        run.Frame(Route.Idle);
        var g = run.Game;
        typeof(LanternfallGame).GetMethod("Enter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(g, new object[] { Mine.At(1, 1, 0)! });
        g.Room.Creatures.Clear();
        var c = g.Active;
        (c.X, c.Y, c.FallTop, c.Vy, c.Climbing) = (x, y, y, 0, false);
        for (var i = 0; i < 5; i++) run.Frame(Route.Idle);
        return run;
    }
    const float OnLedge = 6, OnFloor = 46;
    var D = JoystickDirection.Down;
    var L = JoystickDirection.Left;
    var R = JoystickDirection.Right;
    var U = JoystickDirection.Up;

    var walk = Hall(13, OnLedge);
    var c1 = walk.Game.Active;
    walk.Do(() => new(L), () => c1.Climbing || c1.Down || c1.Y > 40, 200, "walk off the ledge by the rope");
    Check(c1.Climbing && !c1.Down, $"walking off a ledge beside a rope catches the rope instead of splatting (climbing {c1.Climbing}, down {c1.Down}, y {c1.Y:0.0})");

    foreach (var (stick, x, how) in new[] { (D, 13f, "down"), (D, 14.5f, "down, a step back from the edge"), (D | L, 14f, "down and toward it") })
    {
        var run = Hall(x, OnLedge);
        var c = run.Game.Active;
        run.Do(() => new(stick), () => c.Climbing || c.Down, 30, "hold down by the rope");
        var got = c.Climbing;
        run.Do(() => new(stick), () => c.Grounded || c.Down, 300, "climb down the rope");
        Check(got && !c.Down && c.Grounded && MathF.Abs(c.Y - OnFloor) < 0.1f && !run.Game.MapOpen && run.Game.Active.Lives == Caver.StartLives,
            $"holding {how} beside a rope's top takes Wick onto it and down to the floor (on rope {got}, y {c.Y:0.0}, down {c.Down})");
    }

    foreach (var (tap, how) in new[] { (R, "right and Green"), (U | R, "up-right and Green") })
    {
        var run = Hall(8.5f, OnFloor);
        var c = run.Game.Active;
        run.Do(() => new(U), () => c.Climbing, 30, "grab the rope");
        run.Do(() => new(U), () => c.Y <= 11.01f, 200, "climb to the top");   // The rope's top tile is row 4.
        var first = true;
        run.Do(() => { var i = first ? new Input(tap, Buttons.Green) : new Input(R); first = false; return i; }, () => c.Grounded || c.Down, 120, "jump and land");
        Check(!c.Down && c.Grounded && MathF.Abs(c.Y - OnLedge) < 0.1f, $"from the top of a rope, {how} lands on the ledge beside it (y {c.Y:0.0}, x {c.X:0.0}, down {c.Down})");
    }
}

// Ladders, in every room of every depth: holding down from a ladder's top, even standing partly off it, climbs
// down without a fall; and beetles never patrol onto the top of a ladder coming up from the room below.
{
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    Route In(RoomDef def)
    {
        var run = new Route(LanternfallMode.Solo, null) { Verbose = false };
        run.Frame(Route.Idle);
        typeof(LanternfallGame).GetField("depth", flags)!.SetValue(run.Game, def.Depth);
        typeof(LanternfallGame).GetMethod("Enter", flags)!.Invoke(run.Game, new object[] { def });
        return run;
    }
    bool Solidish(char t) => "#%&<>~RBYa".Contains(t);
    var splats = new List<string>();
    var tried = 0;
    foreach (var def in Mine.Rooms)
    for (var tx = 0; tx < Mine.Cols; tx++)
    for (var ty = 1; ty < Mine.Rows; ty++)
    {
        if (def.Map[ty][tx] != 'H' || def.Map[ty - 1][tx] == 'H') continue;
        foreach (var dx in new[] { -1.5f, 0.5f, 2f })
        foreach (var stick in new[] { JoystickDirection.Down, JoystickDirection.Down | JoystickDirection.Left, JoystickDirection.Down | JoystickDirection.Right })
        {
            var x = tx * 4 + dx;
            var y = ty * 4 - Caver.Tall;
            var blocked = false;
            for (var r = (int)MathF.Floor(y / 4); r <= (int)MathF.Floor((y + Caver.Tall - 0.01f) / 4); r++)
            for (var col = (int)MathF.Floor(x / 4); col <= (int)MathF.Floor((x + Caver.Wide - 0.01f) / 4); col++)
                if (r >= 0 && col is >= 0 and < 16 && Solidish(def.Map[r][col])) blocked = true;
            if (blocked) continue;
            var run = In(def);
            var g = run.Game;
            g.Room.Creatures.Clear();
            var c = g.Active;
            (c.X, c.Y, c.FallTop, c.Vy, c.Climbing, c.Safe) = (x, y, y, 0, false, 100000);
            run.Frame(Route.Idle);
            if (!c.Grounded) continue;   // Not a place to stand.
            tried++;
            var key = g.Room.Key;
            run.Do(() => new(stick), () => c.Down || g.Room.Key != key || (c.Grounded && !c.Climbing && c.Y > y + 1), 900, "climb down");
            if (g.Count("SPLAT") > 0) splats.Add($"{def.Name} col {tx} x{dx:+0.0;-0.0} {stick}");
        }
    }
    Check(tried > 100 && splats.Count == 0, $"holding down from every ladder top, standing on or partly off it, never splats ({tried} tries" + (splats.Count > 0 ? "; splat: " + string.Join(", ", splats.Take(8)) : "") + ")");

    var bitten = new List<string>();
    foreach (var def in Mine.Rooms)
    {
        if (Mine.At(def.Depth, def.Col, def.Row + 1) is null) continue;
        for (var tx = 0; tx < Mine.Cols; tx++)
        {
            if (def.Map[13][tx] != 'H') continue;
            var run = In(def);
            var g = run.Game;
            var c = g.Active;
            (c.X, c.Y, c.Climbing, c.Safe) = (tx * 4 + 0.5f, 50, true, 100000);
            var close = 99f;
            for (var i = 0; i < 2400; i++)
            {
                run.Frame(Route.Idle);
                foreach (var e in g.Room.Creatures.Where(e => e.Kind == 'c' && e.Y > 40 && !e.Out))
                {
                    var d = Math.Max(e.X - (tx * 4 + 4), tx * 4 - (e.X + e.Width));
                    if (d < close && Environment.GetEnvironmentVariable("TRACE_BUGS") != null) Console.WriteLine($"       {def.Name} beetle x {e.X:0.0} y {e.Y:0.0} dir {e.Dir} caver {c.X:0.0},{c.Y:0.0} {g.Room.Key}");
                    close = Math.Min(close, d);
                }
                foreach (var e in g.Room.Creatures.Where(e => e.Kind == 'e' && e.Y > 36))
                    close = Math.Min(close, Math.Max(e.X - (tx * 4 + 4), tx * 4 - (e.X + 3)));
            }
            if (close < 2) bitten.Add($"{def.Name} col {tx} ({close:0.0} px)");
        }
    }
    Check(bitten.Count == 0, "no beetle or ember comes within 2 px of a ladder top that comes up from the room below" + (bitten.Count > 0 ? ": " + string.Join(", ", bitten) : ""));
}

// Wanderers: random play, start to finish.
var totals = new Dictionary<string, int>();
var names = new[] { "SPLAT", "OUCH", "BITTEN", "BURNT", "LOST", "KEY", "DOOR", "GEM", "OIL", "FLARE", "STUN", "BLAZE", "BRAZIER", "CRUMBLE", "ROOM", "TURN" };
for (var i = 0; i < wanderers; i++)
{
    var mode = i % 2 == 0 ? LanternfallMode.Solo : LanternfallMode.Relay;
    var run = new Route(mode, null);
    var w = new Wanderer(new Random(i));
    var g = run.Game;
    var frames = 0;
    while (g.State == GameOverState.None && frames++ < 60 * 60 * 8) run.Frame(w.Next(g));
    foreach (var n in names) totals[n] = totals.GetValueOrDefault(n) + g.Count(n);
    Console.WriteLine($"     wanderer {i} ({mode}): {(g.Ended ? g.State.ToString() : "still going")} after {frames / 60.0 / 60:0.0} min, rooms {g.RoomsSeen}; "
                      + string.Join(" ", names.Where(n => g.Count(n) > 0).Select(n => $"{n.ToLower()} {g.Count(n)}")));
    Check(run.OffScreen == 0, $"wanderer {i}: nothing drawn off screen ({run.OffScreen})");
    if (g.Ended) Check(mode == LanternfallMode.Solo ? g.State == GameOverState.EndOfGame : g.State is GameOverState.Player1Wins or GameOverState.Player2Wins or GameOverState.Draw,
        $"wanderer {i}: the game ends properly ({g.State})");
}
Console.WriteLine("     totals: " + string.Join(" ", totals.Select(kv => $"{kv.Key.ToLower()} {kv.Value}")));
foreach (var n in new[] { "FLARE", "BLAZE", "BRAZIER" })
    Check(totals[n] > 0, $"{n.ToLower()} happens in play");

try { Directory.Delete(dataDir, true); } catch (Exception) { }
Check(Core.Sounds.Audio.PlayCount("lanternfall depth 1") > 0, "music: lanternfall depth 1 plays");
Check(Core.Sounds.Audio.PlayCount("lanternfall depth 2") > 0, "music: lanternfall depth 2 plays");
Check(Core.Sounds.Audio.PlayCount("lanternfall depth 3") > 0, "music: lanternfall depth 3 plays");
Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

record struct Input(JoystickDirection Stick, Buttons Buttons = Buttons.None);

/// <summary>Plays a game frame by frame through a controller, one tick a frame.</summary>
class Route
{
    public static readonly Input Idle = new(JoystickDirection.None);
    private readonly Pad pad1 = new(), pad2 = new();
    private readonly CheckingDisplay display = new();
    private readonly string? snapDir;
    private double clock;
    private string lastRoom = "";

    public Route(LanternfallMode mode, string? snapDir)
    {
        Game = new LanternfallGame(mode, () => clock, pickDepth: false);
        this.snapDir = snapDir;
    }

    public LanternfallGame Game { get; }
    public bool Verbose { get; init; } = true;
    public string? Stuck { get; private set; }
    public int OffScreen => display.OffScreen;

    public void Frame(Input input)
    {
        var pad = Game.Active.Id == 0 ? pad1 : pad2;
        var other = pad == pad1 ? pad2 : pad1;
        pad.Now = input;
        other.Now = Idle;
        Game.HandleInput(pad1);
        Game.Handle2PInput(pad2);
        clock += 1000.0 / LanternfallGame.TicksPerSecond;
        Game.Update();
        Game.Draw(display);
        if (snapDir != null && Game.Room.Key != lastRoom)
        {
            lastRoom = Game.Room.Key;
            Snap("room-" + lastRoom.Replace(',', '-'));
        }
    }

    public void Snap(string name)
    {
        var pixels = new PixelDisplay();
        Game.Draw(pixels);
        pixels.SavePng(Path.Combine(snapDir!, name + ".png"));
    }

    /// <summary>Feeds input until <paramref name="until"/> holds; false (and Stuck set) if it never does.</summary>
    public bool Do(Func<Input> input, Func<bool> until, int max, string what)
    {
        for (var i = 0; i < max; i++)
        {
            var wasDown = Game.Active.Down;
            var inp = input();
            if (Environment.GetEnvironmentVariable("TRACE") == what) Console.WriteLine($"       {inp.Stick} {inp.Buttons} x {Game.Active.X:0.0} y {Game.Active.Y:0.00} g {Game.Active.Grounded} vy {Game.Active.Vy:0.00}");
            Frame(inp);
            if (Game.Active.Down && !wasDown && Verbose)
                Console.WriteLine($"     death while trying to {what}: room {Game.Room.Key}, x {Game.Active.X:0.0}, y {Game.Active.Y:0.0}, "
                                  + string.Join(" ", Game.Room.Creatures.Select(e => $"{e.Kind}@{e.X:0.0},{e.Y:0.0}/{e.Dir}")));
            if (until()) return true;
        }
        Stuck ??= $"{what} (room {Game.Room.Key}, x {Game.Active.X:0.0}, y {Game.Active.Y:0.0}, down {Game.Active.Down})";
        return false;
    }

    private int Tx => (int)MathF.Floor((Game.Active.X + 1.5f) / 4);

    /// <summary>Press <paramref name="button"/> on the first frame only, holding the stick throughout.</summary>
    private Func<Input> Tap(JoystickDirection stick, Buttons button)
    {
        var first = true;
        return () =>
        {
            var b = first ? button : Buttons.None;
            first = false;
            return new Input(stick, b);
        };
    }

    /// <summary>Walks one way, hopping pits, spikes and crumbling floor, and waiting for beetles walking away.</summary>
    private Func<Input> Careful(int dir)
    {
        var stick = dir > 0 ? JoystickDirection.Right : JoystickDirection.Left;
        var jumped = false;
        return () =>
        {
            var c = Game.Active;
            if (!c.Grounded)
            {
                jumped = false;
                return new Input(stick);
            }
            var front = dir > 0 ? c.X + 3 : c.X;
            var jump = false;
            foreach (var e in Game.Room.Creatures)
            {
                var d = (e.X + 2 - (c.X + 1.5f)) * dir;
                if (e.Kind != 'c' || e.Stun > 0 || d <= 0 || d >= 16 || MathF.Abs(e.Y - c.Y - 3) >= 4) continue;
                if (e.Dir == dir) return Idle;
                if (d < 11) jump = true;
            }
            var feet = (int)MathF.Floor((c.Y + 6.5f) / 4);
            for (var k = 1; k <= 4; k++)
            {
                var tx = (int)MathF.Floor((front + dir * k) / 4);
                var t = Game.Room[tx, feet];
                if (t is '^' or '.' or '~' or 'a' || Game.Room[tx, feet - 1] is '^' or 'a') jump = true;
            }
            // A press, not a hold: let go for a frame between jumps.
            var press = jump && !jumped;
            jumped = jump && !jumped ? true : false;
            return new Input(stick, press ? Buttons.Green : Buttons.None);
        };
    }

    public bool StopAtGalleries;

    public bool Play(bool toBlueKeyOnly)
    {
        var g = Game;
        Caver c() => g.Active;
        var L = JoystickDirection.Left;
        var R = JoystickDirection.Right;
        var U = JoystickDirection.Up;
        var D = JoystickDirection.Down;
        // Gatehouse: down the ladder to Belt Works.
        if (!Do(() => new(L), () => Tx == 2, 200, "walk to the ladder")) return false;
        if (!Do(() => new(D), () => g.Room.Key == "1:0,1", 400, "climb down")) return false;
        if (!Do(() => new(D), () => !c().Climbing, 400, "reach the floor")) return false;
        // Belt Works: back up the ladder, jump onto the belt, ride it to the red key, drop clear of the spikes.
        if (!Do(() => new(U), () => c().Climbing && c().Y + 6 <= 20, 400, "climb to the belt")) return false;
        if (!Do(Tap(R, Buttons.Green), () => !c().Climbing, 3, "jump off the ladder")) return false;
        if (!Do(() => new(R), () => c().Grounded, 100, "land on the belt")) return false;
        if (!Do(() => new(R), () => g.Keys('r') == 1, 400, "ride to the red key")) return false;
        if (!Do(() => Idle, () => c().Grounded, 60, "settle")) return false;
        if (!Do(() => new(L), () => c().X < 41, 100, "walk to the ledge's edge")) return false;
        if (!Do(() => c().Grounded ? new(L) : Idle, () => c().Grounded && c().Y >= 46, 200, "drop off")) return false;
        // Spike Bridge: past the beetle, the crumbling floor and the spike pit, through the red door.
        if (!Do(Tap(R, Buttons.Red), () => true, 1, "throw a flare at the beetle")) return false;
        if (!Do(() => Idle, () => g.Room.Creatures.All(e => e.Stun > 0), 120, "stun the beetle")) return false;
        if (!Do(Careful(1), () => g.IsOpened("1:1,1", 'R'), 900, "cross Spike Bridge")) return false;
        if (!Do(() => new(R), () => g.Room.Key == "1:2,1", 200, "into the Ember Shaft")) return false;
        // Ember Shaft: up the rope, onto the ledge, take the blue key.
        if (!Do(() => new(R), () => Tx == 8, 300, "walk to the rope")) return false;
        if (!Do(() => new(U), () => c().Y <= 11.5f, 400, "climb the rope")) return false;
        if (!Do(Tap(L, Buttons.Green), () => c().Grounded, 100, "jump to the ledge")) return false;
        if (!Do(() => new(L), () => g.Keys('b') == 1, 200, "take the blue key")) return false;
        if (toBlueKeyOnly) return true;
        if (!Do(() => new(R), () => c().Climbing, 200, "walk back off the ledge onto the rope")) return false;
        if (!Do(() => new(D), () => c().Y > 30, 400, "climb down a way")) return false;
        var beetle = g.Room.Creatures.First(e => e.Kind == 'c');
        if (!Do(() => Idle, () => beetle.Dir < 0 && beetle.X < 18, 900, "wait for the beetle")) return false;
        if (!Do(() => new(D), () => !c().Climbing, 400, "climb down")) return false;
        if (!Do(() => new(R), () => Tx == 9, 100, "step off")) return false;
        var ember = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => ember.Y < 12 && ember.Vy < 0, 600, "wait for the ember")) return false;
        if (!Do(() => new(R), () => Tx == 13, 200, "walk to the ladder")) return false;
        // Heart Vault: up into the vault, along to the other ladder, up to the blue door and the Heartstone.
        if (!Do(() => new(U), () => g.Room.Key == "1:2,0", 400, "climb into the Heart Vault")) return false;
        if (!Do(() => new(U), () => !c().Climbing, 200, "climb off the ladder")) return false;
        if (!Do(Careful(-1), () => Tx == 9, 400, "cross the vault")) return false;
        if (!Do(() => new(U), () => !c().Climbing && c().Y < 20, 400, "climb to the corridor")) return false;
        // Strongroom: through the blue door to the pick, then back and break through the cracked wall.
        if (!Do(() => new(L), () => g.HasPick, 300, "take the pick")) return false;
        if (!Do(() => new(R), () => g.Room.Key == "1:3,0", 600, "dig into the Timber Loft")) return false;
        // Timber Loft: along the top (hopping the hole), down the ladder, past the ember, dig down by the beetle.
        if (!Do(Careful(1), () => Tx == 12, 400, "cross the loft")) return false;
        if (!Do(() => new(D), () => c().Climbing, 60, "get on the ladder")) return false;
        if (!Do(() => new(D), () => c().Y > 34, 600, "climb down the loft")) return false;
        var loftBeetle = g.Room.Creatures.First(e => e.Kind == 'c');
        if (!Do(() => Idle, () => loftBeetle.Dir < 0 && loftBeetle.X < 30, 600, "wait on the ladder for the loft beetle")) return false;
        if (!Do(() => new(D), () => !c().Climbing, 100, "climb down to the loft floor")) return false;
        if (!Do(Tap(L, Buttons.Red), () => true, 1, "throw a flare at the loft beetle")) return false;
        var loftEmber = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => loftEmber.Y < 34 && loftEmber.Vy < 0, 300, "wait for the loft ember")) return false;
        if (!Do(() => new(L), () => Tx == 7, 200, "walk to the cracked floor")) return false;
        if (!Do(() => new(D), () => g.Count("DIG") == 2, 300, "dig down")) return false;
        if (!Do(() => new(L), () => g.Room.Key == "1:3,1", 100, "drop through to the Bucket Run")) return false;
        // Bucket Run: land on the shelf, down the ladder, ride the bucket over the spikes for the yellow key and back.
        if (!Do(() => Idle, () => c().Grounded, 120, "land on the shelf")) return false;
        if (!Do(() => new(R), () => Tx == 14, 300, "walk to the shelf ladder")) return false;
        if (!Do(() => new(D), () => c().Climbing, 60, "get on the shelf ladder")) return false;
        if (!Do(() => new(D), () => !c().Climbing, 600, "climb down to the floor")) return false;
        if (!Do(() => new(L), () => c().X < 45, 100, "walk to the pit's edge")) return false;
        var bucket = g.Room.Buckets.Single();
        if (!Do(() => Idle, () => bucket.X >= bucket.MaxX && bucket.Wait > 25, 600, "wait for the bucket")) return false;
        if (!Do(Tap(JoystickDirection.None, Buttons.Green), () => c().Grounded && c().Y < 42, 60, "jump on the bucket")) return false;
        if (!Do(() => Idle, () => bucket.X <= bucket.MinX, 300, "ride across")) return false;
        if (!Do(() => new(L), () => g.Keys('y') == 1, 100, "take the yellow key")) return false;
        if (!Do(() => new(R), () => c().X > 12.2f, 60, "stand under the bucket")) return false;
        if (!Do(() => Idle, () => bucket.X <= bucket.MinX && bucket.Wait > 25, 600, "wait for the bucket to come back")) return false;
        if (!Do(Tap(JoystickDirection.None, Buttons.Green), () => c().Grounded && c().Y < 42, 60, "jump on the bucket again")) return false;
        if (!Do(() => Idle, () => bucket.X >= bucket.MaxX, 300, "ride back")) return false;
        if (!Do(() => new(R), () => c().Grounded && c().Y > 44, 100, "step off the bucket")) return false;
        if (!Do(() => new(Tx < 12 ? R : L), () => Tx == 12, 100, "walk to the floor ladder")) return false;
        if (!Do(() => new(D), () => g.Room.Key == "1:3,2", 300, "climb down to the Pump Room")) return false;
        if (!Do(() => new(D), () => !c().Climbing, 400, "climb down the Pump Room")) return false;
        // Pump Room: over the spikes and out to the left.
        if (!Do(Careful(-1), () => g.Room.Key == "1:2,2", 400, "cross the Pump Room")) return false;
        // Collapsed Drift: flare the beetle, wait for the ember, run the crumbling floor, dig through to the Sump.
        if (!Do(() => new(L), () => c().X < 49, 100, "walk to the step")) return false;
        if (!Do(Tap(L, Buttons.Red), () => true, 1, "throw a flare at the drift beetle")) return false;
        var driftBeetle = g.Room.Creatures.First(e => e.Kind == 'c');
        var driftEmber = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => driftBeetle.Stun > 20 && driftEmber.Y < 24 && driftEmber.Vy < 0, 900, "wait for the beetle and ember")) return false;
        if (!Do(Tap(L, Buttons.Green), () => c().Grounded && c().X < 44, 60, "hop the step")) return false;
        if (!Do(() => new(L), () => g.Room.Key == "1:1,2", 400, "run the drift and dig through")) return false;
        // Sump: along the floor and out.
        if (!Do(Careful(-1), () => g.Room.Key == "1:0,2", 900, "cross the Sump")) return false;
        // Lift Head: through the yellow door, past the ember, over the spikes, into the lift.
        if (!Do(() => new(L), () => c().X < 54, 200, "open the yellow door")) return false;
        var liftEmber = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => liftEmber.Y < 20 && liftEmber.Vy < 0, 400, "wait for the lift ember")) return false;
        if (!Do(Careful(-1), () => g.Count("LIFT") == 1, 400, "reach the lift")) return false;
        if (!Do(() => Idle, () => g.Depth == 2, 300, "ride the lift down")) return false;
        SeenAtDepth2 = g.RoomsSeen;
        if (!Do(() => Idle, () => !g.Arriving, 300, "arrive in the galleries")) return false;
        return StopAtGalleries || PlayGalleries();
    }

    public int SeenAtDepth2, SeenAtDepth3;

    /// <summary>The Drowned Galleries: boots, sluices, the red key from the flooded Drip Hall, across the
    /// Flooded Stope on the water, drain the Cistern, the blue key in the Undercroft, out by the lower lift.</summary>
    public bool PlayGalleries()
    {
        var g = Game;
        Caver c() => g.Active;
        var L = JoystickDirection.Left;
        var R = JoystickDirection.Right;
        var U = JoystickDirection.Up;
        var D = JoystickDirection.Down;
        bool On(string key) => g.Room.Key == "2:" + key;
        // Lift Foot: down the ladder to the Drip Hall for the boots.
        if (!Do(() => new(R), () => Tx == 10, 300, "walk to the drip hall ladder")) return false;
        if (!Do(() => new(D), () => On("0,1"), 300, "climb down to the drip hall")) return false;
        if (!Do(() => new(D), () => !c().Climbing, 600, "climb down the drip hall")) return false;
        if (!Do(Tap(L, Buttons.Red), () => true, 1, "flare the drip hall beetle")) return false;
        if (!Do(Careful(-1), () => g.HasBoots, 600, "take the cork boots")) return false;
        if (!Do(Careful(1), () => Tx == 10, 600, "back to the ladder")) return false;
        if (!Do(() => new(U), () => On("0,0") && !c().Climbing, 800, "climb back to the lift foot")) return false;
        // Sluice House: pull the lever. The water rises all through the galleries.
        if (!Do(() => new(R), () => On("1,0"), 300, "walk to the sluice house")) return false;
        if (!Do(() => new(R), () => Tx == 3, 100, "walk to the lever")) return false;
        if (!Do(Tap(U, Buttons.None), () => true, 1, "pull the lever")) return false;
        if (!Do(() => Idle, () => g.Flooded, 2, "open the sluices")) return false;
        // Back to the Drip Hall, now flooded: down the ladder, off onto the water, up onto the key's ledge.
        if (!Do(() => new(L), () => On("0,0") && Tx == 10, 400, "back to the drip hall ladder")) return false;
        if (!Do(() => new(D), () => On("0,1") && c().Y > 8, 400, "climb down into the flooded hall")) return false;
        if (!Do(Tap(L, Buttons.Green), () => c().Grounded && !c().Climbing, 120, "step off onto the water")) return false;
        if (!Do(() => new(L), () => c().X < 22, 200, "walk the water to the ledge")) return false;
        if (!Do(Tap(L, Buttons.Green), () => g.Keys('r') == 1, 120, "jump up for the red key")) return false;
        if (!Do(() => new(R), () => c().Grounded && c().Y + 6 >= g.WaterY - 0.1f && c().X > 30, 300, "back down onto the water")) return false;
        if (!Do(() => new(R), () => Tx == 10, 200, "walk the water to the ladder")) return false;
        if (!Do(() => new(U), () => On("0,0") && !c().Climbing, 800, "climb out")) return false;
        // Flooded Stope: float up the flooded shaft, walk the surface through the red door.
        if (!Do(Careful(1), () => On("2,0"), 600, "walk to the flooded stope")) return false;
        if (!Do(() => new(R), () => c().Grounded && c().Y < 12, 300, "float up the stope")) return false;
        var eel = g.Room.Creatures.First(e => e.Kind == 'f');
        if (!Do(() => Idle, () => !eel.Leaping && eel.Timer > 60, 400, "wait for the eel to settle")) return false;
        if (!Do(() => new(R), () => On("3,0"), 400, "cross the stope on the water")) return false;
        // Grotto: along the top, past the beetle, down the ladder into the flooded Cistern.
        if (!Do(Careful(1), () => Tx == 13, 600, "cross the grotto")) return false;
        if (!Do(() => new(D), () => On("3,1") && c().Y > 5, 600, "climb down into the cistern")) return false;   // Low enough that the leap stays in the room.
        if (!Do(Tap(L, Buttons.Green), () => c().Grounded && !c().Climbing, 120, "step off onto the cistern water")) return false;
        if (!Do(() => new(L), () => Tx == 6, 300, "walk the water to the chain")) return false;
        if (!Do(Tap(U, Buttons.None), () => true, 1, "pull the chain")) return false;
        if (!Do(() => Idle, () => !g.Flooded && c().Grounded && c().Y > 44, 600, "ride the water down")) return false;
        if (!Do(Careful(-1), () => On("2,1"), 600, "out of the cistern")) return false;
        // Weir: dig the gem out, then down the ladder.
        if (!Do(Careful(-1), () => Tx == 3, 600, "cross the weir")) return false;
        if (!Do(() => new(L), () => g.Count("DIG") == 4, 200, "dig out the weir gem")) return false;
        if (!Do(() => new(L), () => c().X < 6, 60, "take the weir gem")) return false;
        if (!Do(() => new(R), () => Tx == 3, 60, "back to the ladder")) return false;
        if (!Do(() => new(D), () => On("2,2"), 300, "climb down to the undercroft")) return false;
        if (!Do(() => new(D), () => !c().Climbing, 400, "climb down the undercroft")) return false;
        // Undercroft: up the rope to the blue key, then out to the west.
        if (!Do(Careful(1), () => Tx == 7, 300, "walk to the rope")) return false;
        if (!Do(() => new(U), () => c().Y <= 12f, 400, "climb the rope")) return false;
        if (!Do(Tap(R, Buttons.Green), () => c().Grounded, 100, "jump to the key's platform")) return false;
        if (!Do(() => new(L), () => g.Keys('b') == 1, 100, "take the blue key")) return false;
        if (!Do(() => new(L), () => c().Grounded && c().Y > 44, 200, "drop off the platform")) return false;
        if (!Do(Careful(-1), () => On("1,2"), 600, "out of the undercroft")) return false;
        // Silt Beds and the Lower Lift.
        if (!Do(Careful(-1), () => c().X < 58, 300, "into the silt beds")) return false;
        var silt = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => silt.Y < 14 && silt.Vy < 0, 400, "wait for the silt beds ember")) return false;
        if (!Do(Careful(-1), () => On("0,2"), 900, "cross the silt beds")) return false;
        if (!Do(() => new(L), () => c().X < 50, 200, "open the blue door")) return false;
        var ember = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => ember.Y < 20 && ember.Vy < 0, 400, "wait for the lower lift ember")) return false;
        if (!Do(Careful(-1), () => g.Count("LIFT") == 2, 400, "reach the lower lift")) return false;
        if (!Do(() => Idle, () => g.Depth == 3, 300, "ride down to the ember seam")) return false;
        if (!Do(() => Idle, () => !g.Arriving, 300, "arrive in the ember seam")) return false;
        SeenAtDepth3 = g.RoomsSeen;
        return PlaySeam();
    }

    /// <summary>Waits until the vent at column <paramref name="tx"/> (floor row 13) has just gone quiet.</summary>
    private bool WaitVent(int tx, string what) => Do(() => Idle, () => Game.VentQuietFor(tx, 13) > 95, 400, what);

    /// <summary>The Ember Seam: over the lava and steam to the grapple, rope up into the Flue for the red key,
    /// through the Furnace's red door, rope up over the Lava Run, blow the Gas Gallery's rubble for the blue
    /// key, and down past the Seam Face to the Ash Lift.</summary>
    public bool PlaySeam()
    {
        var g = Game;
        Caver c() => g.Active;
        var L = JoystickDirection.Left;
        var R = JoystickDirection.Right;
        var D = JoystickDirection.Down;
        var U = JoystickDirection.Up;
        bool On(string key) => g.Room.Key == "3:" + key;
        // Cinder Gate: over the lava pit.
        if (!Do(Careful(1), () => On("1,0"), 600, "cross the cinder gate")) return false;
        // Vent Hall: one vent at a time, each as it goes quiet.
        foreach (var vent in new[] { 4, 8, 12 })
        {
            if (!Do(() => new(R), () => c().X + 3 >= vent * 4 - 1.5f, 200, $"walk up to vent {vent}")) return false;
            if (!WaitVent(vent, $"wait for vent {vent}")) return false;
            if (!Do(() => new(R), () => c().X > vent * 4 + 5, 60, $"cross vent {vent}")) return false;
        }
        if (!Do(() => new(R), () => On("2,0"), 200, "into the hook store")) return false;
        // Hook Store: take the grapple, flare the beetle, rope up to the high ledge.
        if (!Do(() => new(R), () => g.HasGrapple, 300, "take the grapple")) return false;
        if (!Do(Tap(R, Buttons.Red), () => true, 1, "flare the hook store beetle")) return false;
        if (!Do(() => new(R), () => Tx == 11, 200, "walk under the ledge")) return false;
        if (!Do(() => new(U, Buttons.Green), () => c().Climbing, 3, "fire the grapple")) return false;
        if (!Do(() => new(U), () => c().Y < 0, 400, "climb the rope")) return false;
        if (!Do(Tap(R, Buttons.Green), () => c().Grounded && !c().Climbing, 100, "jump onto the ledge")) return false;
        if (!Do(() => new(R), () => On("3,0"), 200, "into the flue")) return false;
        // Flue: down the ladder, past the ember, the red key, down to the Furnace.
        if (!Do(() => new(R), () => Tx == 6, 200, "walk to the flue ladder")) return false;
        if (!Do(() => new(D), () => !c().Climbing && c().Y > 40, 600, "climb down the flue")) return false;
        var flueEmber = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => flueEmber.Y < 26 && flueEmber.Vy < 0, 400, "wait for the flue ember")) return false;
        if (!Do(() => new(R), () => g.Keys('r') == 1 && Tx == 10, 200, "take the red key")) return false;
        if (!Do(() => new(D), () => On("3,1"), 300, "climb down to the furnace")) return false;
        // Furnace: wait on the ladder for the vent to go quiet and the beetle to head off right, then past the
        // vent and the lava, through the red door.
        if (!Do(() => new(D), () => c().Y > 42.5f, 600, "climb down the furnace")) return false;   // Just above a beetle's bite.
        var furnaceBeetle = g.Room.Creatures.First(e => e.Kind == 'c');
        if (!Do(() => Idle, () => g.VentQuietFor(8, 13) > 60 && furnaceBeetle.Dir > 0 && furnaceBeetle.X > 43, 1500, "wait for the furnace vent and beetle")) return false;
        if (!Do(() => new(D | L), () => !c().Climbing, 200, "down to the furnace floor")) return false;
        if (!Do(Careful(-1), () => On("2,1"), 600, "cross the furnace")) return false;
        // Lava Run: rope up from the landing onto the walkway, along it, drop to the far side.
        if (!Do(() => new(L), () => Tx == 12, 200, "walk to the landing's edge")) return false;
        if (!Do(() => new(U, Buttons.Green), () => c().Climbing, 3, "fire the grapple over the lava")) return false;
        if (!Do(() => new(U), () => c().Y < 16, 400, "climb the lava rope")) return false;
        var runEmber = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => runEmber.Y < 10 && runEmber.Vy < 0, 400, "wait for the walkway ember")) return false;
        if (!Do(Tap(L, Buttons.Green), () => c().Grounded && !c().Climbing, 100, "jump onto the walkway")) return false;
        if (!Do(() => new(L), () => c().Grounded && c().Y > 44, 300, "along the walkway and down")) return false;
        if (!Do(() => new(L), () => On("1,1"), 200, "into the gas gallery")) return false;
        // Gas Gallery: a flare into the firedamp blows the rubble aside; the blue key, then down.
        if (!Do(() => new(L), () => c().X < 57, 100, "step in")) return false;
        if (!Do(Tap(L, Buttons.Red), () => true, 1, "throw a flare into the firedamp")) return false;
        if (!Do(() => Idle, () => g.Count("BLAST") == 1, 120, "set off the firedamp")) return false;
        if (!Do(Careful(-1), () => g.Keys('b') == 1, 600, "take the blue key")) return false;
        if (!Do(Careful(1), () => Tx == 10, 400, "back to the gallery ladder")) return false;
        if (!Do(() => new(D), () => On("1,2"), 300, "climb down to the seam face")) return false;
        if (!Do(() => new(D), () => !c().Climbing, 600, "climb down the seam face")) return false;
        // Seam Face: when the vent goes quiet, over the crumbling floor, the vent and the lava.
        if (!WaitVent(6, "wait for the seam face vent")) return false;
        if (!Do(Careful(-1), () => On("0,2"), 600, "cross the seam face")) return false;
        // Ash Lift: through the blue door, past the ember over the lava, into the lift.
        if (!Do(() => new(L), () => c().X < 46, 200, "open the blue door")) return false;
        var ashEmber = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => ashEmber.Y < 16 && ashEmber.Vy < 0, 400, "wait for the ash lift ember")) return false;
        if (!Do(Careful(-1), () => g.Count("LIFT") == 3, 400, "reach the ash lift")) return false;
        return Do(() => Idle, () => g.Won, 300, "ride out of the ember seam");
    }
}

/// <summary>Random play: wanders the stick about, jumps now and then, throws the odd flare and blaze.</summary>
class Wanderer
{
    private readonly Random random;
    private JoystickDirection stick;
    private int hold;

    public Wanderer(Random random) => this.random = random;

    public Input Next(LanternfallGame game)
    {
        if (--hold <= 0)
        {
            stick = new[] { JoystickDirection.Left, JoystickDirection.Right, JoystickDirection.Right, JoystickDirection.Up, JoystickDirection.Down, JoystickDirection.None }[random.Next(6)];
            hold = 20 + random.Next(80);
        }
        var b = Buttons.None;
        if (random.Next(25) == 0) b |= Buttons.Green;
        if (random.Next(500) == 0) b |= Buttons.Red;
        if (random.Next(700) == 0) b |= Buttons.Blue;
        return new Input(stick, b);
    }
}

class Pad : IPlayerConsole
{
    public Input Now = new(JoystickDirection.None);
    public JoystickDirection ReadJoystick() => Now.Stick;
    public Buttons ReadButtons() => Now.Buttons;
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
