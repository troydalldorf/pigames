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
    var text = string.Concat(all.SelectMany(r => r.Map));
    Check(text.Count(c => c == 'S') == 1 && Mine.Start.Map.Any(l => l.Contains('S')), "one start, in the first room");
    Check(all.Length == 12, $"the Old Works is twelve rooms ({all.Length})");
    Check(all.Select(r => r.Key).Distinct().Count() == all.Length, "no two rooms in the same place");
    Check(text.Count(c => c == 'v') == 1, "one lift");
    Check(text.Count(c => c == 'p') == 1, "one pick");
    Check("rby".All(k => text.Count(c => c == k) == 1 && text.Contains(char.ToUpperInvariant(k))), "a red, a blue and a yellow key, and a door for each");
    Check(all.All(r => !r.Map[0].StartsWith('%') && !r.Map.Any(l => l[0] == '%' || l[15] == '%')), "no cracked rock on a room's side edge (it would trap a caver flipping in)");
    Check(all.All(r => r.Map.Any(l => l.Contains('L'))), "every room has a brazier");
    var open = new Func<char, bool>(c => c is not ('#' or '>' or '<' or '%'));
    var mismatches = new List<string>();
    foreach (var a in all)
    {
        if (Mine.At(a.Col + 1, a.Row) is { } b)
            for (var ty = 0; ty < Mine.Rows; ty++)
            {
                var (l, r) = (a.Map[ty][15], b.Map[ty][0]);
                if (open(l) != open(r) && (l == '.' || r == '.')) mismatches.Add($"{a.Name}/{b.Name} row {ty}");
            }
        if (Mine.At(a.Col, a.Row + 1) is { } below)
            for (var tx = 0; tx < Mine.Cols; tx++)
                if ((a.Map[13][tx] == 'H') != (below.Map[0][tx] == 'H')) mismatches.Add($"{a.Name}/{below.Name} ladder col {tx}");
        for (var ty = 0; ty < Mine.Rows; ty++)
        {
            if (a.Map[ty][0] == '.' && Mine.At(a.Col - 1, a.Row) == null) mismatches.Add($"{a.Name} opens left onto nothing at row {ty}");
            if (a.Map[ty][15] == '.' && Mine.At(a.Col + 1, a.Row) == null) mismatches.Add($"{a.Name} opens right onto nothing at row {ty}");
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
    Check(ok && g.Won, "the route rides the lift out of the Old Works");
    Check(g.Active.Lives == Caver.StartLives, $"without losing a life ({Caver.StartLives - g.Active.Lives} lost)");
    Check(g.Count("KEY") == 3 && g.Count("DOOR") == 3, $"picking up all three keys and opening all three doors ({g.Count("KEY")}, {g.Count("DOOR")})");
    Check(g.HasPick && g.Count("DIG") == 3, $"finding the pick and breaking through three runs of cracked rock ({g.Count("DIG")})");
    Check(g.RoomsSeen == Mine.Rooms.Length - 1, $"through every room but the optional Rope Hall ({g.RoomsSeen})");
    Check(g.Count("BRAZIER") >= 6, $"lighting braziers on the way ({g.Count("BRAZIER")})");
    var frames = 0;
    while (g.State == GameOverState.None && frames++ < 1000) run.Frame(Route.Idle);
    Check(g.State == GameOverState.EndOfGame, $"the game ends after the lift ({g.State})");
    Check(g.FinalScore > 1000, $"and the score goes to the high-score table ({g.FinalScore})");
    Check(run.OffScreen == 0, $"nothing drawn off screen ({run.OffScreen})");
    if (snapDir != null) run.Snap("end");
}

// A long fall kills: walk off the blue key's ledge in the Ember Shaft instead of taking the rope down.
{
    var run = new Route(LanternfallMode.Solo, null);
    run.Play(toBlueKeyOnly: true);
    var g = run.Game;
    var lives = g.Active.Lives;
    var bug = g.Room.Creatures.First(e => e.Kind == 'c');
    run.Do(() => Route.Idle, () => bug.X < 14, 900, "wait for the beetle to be well away");
    run.Do(() => g.Active.Grounded ? new(JoystickDirection.Right) : Route.Idle, () => g.Active.Down, 200, "walk off the ledge");
    Check(g.Count("SPLAT") == 1 && g.Active.Lives == lives - 1, $"a nine-block fall kills ({g.Count("SPLAT")} splat)");
    run.Do(() => Route.Idle, () => !g.Active.Down, 300, "come back");
    Check(!g.Active.Down && g.Room.Key == "2,1" && g.Keys('b') == 1, "and Wick comes back at the room's door, still holding the key");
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

// Relay: the lantern passes over when a life is lost, and the screen turns round for player 2.
{
    var run = new Route(LanternfallMode.Relay, null);
    var g = run.Game;
    run.Do(() => new(JoystickDirection.Left), () => g.Room.Key != "0,0" || g.Active.X < 9, 200, "walk to the ladder");
    Check(g.Active.Id == 0, "player 1 starts");
    // Walk off the crumbling floor? Too short to kill. Instead drop into Spike Bridge's crumble hole: go the long way.
    var died = false;
    for (var i = 0; i < 3 && !died; i++)
    {
        run.Do(() => new(JoystickDirection.Down), () => g.Room.Key == "0,1" && !g.Active.Climbing, 400, "down to Belt Works");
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
        Game = new LanternfallGame(mode, () => clock);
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
                if (t is '^' or '.' or '~' || Game.Room[tx, feet - 1] == '^') jump = true;
            }
            // A press, not a hold: let go for a frame between jumps.
            var press = jump && !jumped;
            jumped = jump && !jumped ? true : false;
            return new Input(stick, press ? Buttons.Green : Buttons.None);
        };
    }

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
        if (!Do(() => new(D), () => g.Room.Key == "0,1", 400, "climb down")) return false;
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
        if (!Do(Careful(1), () => g.IsOpened("1,1", 'R'), 900, "cross Spike Bridge")) return false;
        if (!Do(() => new(R), () => g.Room.Key == "2,1", 200, "into the Ember Shaft")) return false;
        // Ember Shaft: up the rope, onto the ledge, take the blue key.
        if (!Do(() => new(R), () => Tx == 8, 300, "walk to the rope")) return false;
        if (!Do(() => new(U), () => c().Y <= 11.5f, 400, "climb the rope")) return false;
        if (!Do(Tap(L, Buttons.Green), () => c().Grounded, 100, "jump to the ledge")) return false;
        if (!Do(() => new(L), () => g.Keys('b') == 1, 200, "take the blue key")) return false;
        if (toBlueKeyOnly) return true;
        if (!Do(() => new(R), () => c().X > 34, 200, "walk back to the rope")) return false;
        if (!Do(() => new(R | U), () => c().Climbing, 60, "grab the rope")) return false;
        if (!Do(() => new(D), () => c().Y > 30, 400, "climb down a way")) return false;
        var beetle = g.Room.Creatures.First(e => e.Kind == 'c');
        if (!Do(() => Idle, () => beetle.Dir < 0 && beetle.X < 18, 900, "wait for the beetle")) return false;
        if (!Do(() => new(D), () => !c().Climbing, 400, "climb down")) return false;
        if (!Do(() => new(R), () => Tx == 9, 100, "step off")) return false;
        var ember = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => ember.Y < 12 && ember.Vy < 0, 600, "wait for the ember")) return false;
        if (!Do(() => new(R), () => Tx == 13, 200, "walk to the ladder")) return false;
        // Heart Vault: up into the vault, along to the other ladder, up to the blue door and the Heartstone.
        if (!Do(() => new(U), () => g.Room.Key == "2,0", 400, "climb into the Heart Vault")) return false;
        if (!Do(() => new(U), () => !c().Climbing, 200, "climb off the ladder")) return false;
        if (!Do(Careful(-1), () => Tx == 9, 400, "cross the vault")) return false;
        if (!Do(() => new(U), () => !c().Climbing && c().Y < 20, 400, "climb to the corridor")) return false;
        // Strongroom: through the blue door to the pick, then back and break through the cracked wall.
        if (!Do(() => new(L), () => g.HasPick, 300, "take the pick")) return false;
        if (!Do(() => new(R), () => g.Room.Key == "3,0", 600, "dig into the Timber Loft")) return false;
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
        if (!Do(() => new(L), () => g.Room.Key == "3,1", 100, "drop through to the Bucket Run")) return false;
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
        if (!Do(() => new(D), () => g.Room.Key == "3,2", 300, "climb down to the Pump Room")) return false;
        if (!Do(() => new(D), () => !c().Climbing, 400, "climb down the Pump Room")) return false;
        // Pump Room: over the spikes and out to the left.
        if (!Do(Careful(-1), () => g.Room.Key == "2,2", 400, "cross the Pump Room")) return false;
        // Collapsed Drift: flare the beetle, wait for the ember, run the crumbling floor, dig through to the Sump.
        if (!Do(() => new(L), () => c().X < 49, 100, "walk to the step")) return false;
        if (!Do(Tap(L, Buttons.Red), () => true, 1, "throw a flare at the drift beetle")) return false;
        var driftBeetle = g.Room.Creatures.First(e => e.Kind == 'c');
        var driftEmber = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => driftBeetle.Stun > 20 && driftEmber.Y < 24 && driftEmber.Vy < 0, 900, "wait for the beetle and ember")) return false;
        if (!Do(Tap(L, Buttons.Green), () => c().Grounded && c().X < 44, 60, "hop the step")) return false;
        if (!Do(() => new(L), () => g.Room.Key == "1,2", 400, "run the drift and dig through")) return false;
        // Sump: along the floor and out.
        if (!Do(Careful(-1), () => g.Room.Key == "0,2", 900, "cross the Sump")) return false;
        // Lift Head: through the yellow door, past the ember, over the spikes, into the lift.
        if (!Do(() => new(L), () => c().X < 54, 200, "open the yellow door")) return false;
        var liftEmber = g.Room.Creatures.First(e => e.Kind == 'e');
        if (!Do(() => Idle, () => liftEmber.Y < 20 && liftEmber.Vy < 0, 400, "wait for the lift ember")) return false;
        if (!Do(Careful(-1), () => g.Count("LIFT") == 1, 400, "reach the lift")) return false;
        return Do(() => Idle, () => g.Won, 300, "ride the lift down");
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
