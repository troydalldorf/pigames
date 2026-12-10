// Run with dotnet run --project tests/CardSharpSim. An optional directory receives table snapshots.
using System.Drawing;
using CardSharp;
using Core;
using Core.Display;
using Phase = CardSharp.CardSharpGame.Phase;

void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"ok  {name}");
}

void Place(Ball b, float x, float y, float vx, float vy) => (b.X, b.Y, b.Vx, b.Vy) = (x, y, vx, vy);

// Plunger: a longer pull throws the ball further round the arch, so the skill-shot lane can be aimed.
var lanesReached = new HashSet<int>();
var pullForLane = new Dictionary<int, int>();
for (var pull = 0; pull <= 32; pull++)
{
    var t = new Rig(1);
    t.Step();
    for (var i = 0; i < pull; i++) t.Step(Input.Pull);
    var before = t.Game.Players[0].Suits.ToArray();
    t.Step();
    for (var i = 0; i < 120 && t.Game.Stage == Phase.Play; i++) t.Step();
    for (var lane = 0; lane < 4; lane++)
        if (t.Game.Players[0].Suits[lane] && !before[lane] && lanesReached.Add(lane)) pullForLane[lane] = pull;
}
Check(lanesReached.Count >= 3, $"plunger strength picks the top lane ({string.Join(", ", pullForLane.Select(kv => $"lane {kv.Key + 1}: {kv.Value} ticks"))})");

{
    var weak = new Rig(1);
    weak.Step(Input.Pull);
    weak.Step();
    for (var i = 0; i < 120; i++) weak.Step();
    Check(weak.Game.Stage == Phase.Plunge && weak.Game.Players[0].BallsLeft == 3, "a weak plunge rolls back onto the plunger without costing a ball");
}

{
    // Skill shot: wait for the flashing lane to be the one this pull reaches, then shoot.
    var (lane, pull) = pullForLane.First();
    var skill = new Rig(1);
    while (skill.Game.SkillLane != lane) skill.Step();
    for (var i = 0; i < pull; i++) skill.Step(Input.Pull);
    skill.Step();
    for (var i = 0; i < 120 && skill.Game.Stage == Phase.Play; i++) skill.Step();
    Check(skill.Game.Players[0].Score >= 5500, $"the flashing lane pays a skill shot ({skill.Game.Players[0].Score})");
}

// Cards: knock down A, K, Q and J for a Royal; the bank resets; every second Royal is an extra ball.
var rig = Rig.InPlay(1);
var game = rig.Game;
var start = game.Players[0].Score;
void StrikeCard(int i)
{
    Place(game.Ball, Table.CardX[i], Table.CardTop - 6, 0, 1.6f);
    for (var k = 0; k < 4; k++) rig.Step();
}
StrikeCard(0);
StrikeCard(0);
Check(game.Players[0].CardsDown.Count(d => d) == 1 && game.Players[0].Score - start == 1000, "a card drops once and pays 1000");
StrikeCard(1);
StrikeCard(2);
StrikeCard(3);
Check(game.Players[0].Royals == 1 && game.Players[0].Score - start == 4000 + 10000, "four cards make a Royal worth 10000");
if (args.Length > 0) rig.Screen.Save(args[0], "royal");
for (var i = 0; i < 45; i++)
{
    Place(game.Ball, 28, 20, 0, 0);
    rig.Step();
}
Check(game.Table.Cards.All(c => c.Active) && !game.Players[0].CardsDown.Any(d => d), "the card bank stands back up after a Royal");
for (var i = 0; i < 4; i++) StrikeCard(i);
Check(game.Players[0].Royals == 2 && game.Players[0].ExtraBalls == 1, "the second Royal lights an extra ball");

// Suits: rolling through all four top lanes raises the bonus multiplier; a flipper press shifts the lit lanes.
rig = Rig.InPlay(1);
game = rig.Game;
void Roll(int lane)
{
    Place(game.Ball, Table.LaneCentres[lane], Table.RolloverY - 2, 0, 1);
    for (var k = 0; k < 4; k++) rig.Step();
}
Roll(0);
Roll(2);
Check(game.Players[0].Suits.SequenceEqual(new[] { true, false, true, false }), "lanes light their suits");
Place(game.Ball, 28, 20, 0, 0);
rig.Step(Input.Right);
Check(game.Players[0].Suits.SequenceEqual(new[] { false, true, false, true }), "a right flipper press shifts the lit lanes right");
rig.Step();
rig.Step(Input.Left);
Check(game.Players[0].Suits.SequenceEqual(new[] { true, false, true, false }), "a left flipper press shifts them back");
Roll(1);
Roll(3);
Check(game.Multiplier == 2 && !game.Players[0].Suits.Any(s => s), "all four suits raise the bonus to x2 and reset");

// Draining: one save just after launch, then the end-of-ball bonus.
rig = new Rig(1);
game = rig.Game;
rig.Launch();
Place(game.Ball, 28, Table.Height + 1, 0, 2);
rig.Step();
Check(game.Stage == Phase.Plunge && game.Players[0].BallsLeft == 3, "a drain just after launch is saved");
rig.Launch();
Place(game.Ball, 28, Table.Height + 1, 0, 2);
rig.Step();
Check(game.Stage == Phase.Drained, "only one save per ball");
for (var i = 0; i < 80; i++) rig.Step();
Check(game.Stage == Phase.Plunge && game.Players[0].BallsLeft == 2, "the next ball waits on the plunger");
rig.Launch();
for (var i = 0; i < 160; i++) rig.Step();
game.Table.Hit!(game.Table.Cards[0]);
game.Table.Hit!(game.Table.Cards[1]);
var scoreBeforeDrain = game.Players[0].Score;
Place(game.Ball, 28, Table.Height + 1, 0, 2);
rig.Step();
Check(game.Players[0].Score - scoreBeforeDrain == 2000, "the end-of-ball bonus pays 1000 a card");

// Two players take turns by ball, and the table turns to face whoever is up.
var duo = new Rig(2);
duo.Launch();
for (var i = 0; i < 160; i++) duo.Step();
Place(duo.Game.Ball, 28, Table.Height + 1, 0, 2);
duo.Step();
for (var i = 0; i < 80; i++) duo.Step();
Check(duo.Game.Current == 1 && duo.Game.Stage == Phase.Turn, "player 2 is up after player 1's ball");
if (args.Length > 0) duo.Screen.Save(args[0], "player2");
for (var i = 0; i < 60; i++) duo.Step(p1: Input.Pull);
Check(duo.Game.Stage == Phase.Plunge && duo.Game.Pull == 0, "player 1 cannot shoot on player 2's turn");
duo.Step(p2: Input.Left);
duo.Step(p2: Input.Left);
Check(duo.Game.Table.Flippers[0].Lift > 0 && duo.Game.Table.Flippers[1].Lift == 0, "player 2's stick left works their own left flipper");

// Fixed clock: the same play at 15 and 30 frames a second ends in the same place.
var fast = new Rig(1);
var slow = new Rig(1);
fast.Launch();
slow.Launch();
for (var i = 0; i < 40; i++) fast.Step();
for (var i = 0; i < 20; i++) slow.Step(ms: 2000.0 / 30);
Check(Math.Abs(fast.Game.Ball.X - slow.Game.Ball.X) < 0.001f && Math.Abs(fast.Game.Ball.Y - slow.Game.Ball.Y) < 0.001f, "ball flight follows elapsed time, not frame rate");

// Whole games.
double Play(int players, Func<Rig, int, int, Input> policy, out int royals, out int longestStuck, int runs = 10)
{
    var frames = 0.0;
    royals = longestStuck = 0;
    for (var run = 0; run < runs; run++)
    {
        var play = new Rig(players, seed: run);
        int t;
        var stillFor = 0;
        var (sx, sy) = (0f, 0f);
        for (t = 0; t < 30 * 900 && play.Game.State == GameOverState.None; t++)
        {
            var input = policy(play, play.Game.Current, t);
            play.Step(play.Game.Current == 0 ? input : Input.None, play.Game.Current == 1 ? input : Input.None);
            var b = play.Game.Ball;
            // A ball is stuck if it stays inside a 4-pixel box during play with nobody holding a flipper.
            if (play.Game.Stage == Phase.Play && !input.HasFlag(Input.Left) && !input.HasFlag(Input.Right) &&
                Math.Abs(b.X - sx) < 2 && Math.Abs(b.Y - sy) < 2) stillFor++;
            else (stillFor, sx, sy) = (0, b.X, b.Y);
            longestStuck = Math.Max(longestStuck, stillFor);
        }
        frames += t;
        royals += play.Game.Players.Sum(p => p.Royals);
    }
    return frames / runs / 30;
}

Input ShootOnly(Rig r, int seat, int t) =>
    r.Game.Stage == Phase.Plunge ? (t % 40 < 25 ? Input.Pull : Input.None) : Input.None;

var idle = Play(1, ShootOnly, out _, out var idleStuck);
Check(idle < 120 && idleStuck < 90, $"an unattended game ends ({idle:F0} s, longest still ball {idleStuck} ticks)");
var mash = Play(1, (r, s, t) => r.Game.Stage == Phase.Plunge ? ShootOnly(r, s, t) : t % 9 < 2 ? Input.Green : Input.None, out _, out var mashStuck);
Check(mash < 400 && mashStuck < 90, $"mashing green is not a safe strategy ({mash:F0} s)");
var random = new Random(5);
Input Flipper(Rig r, int seat, int t)
{
    if (r.Game.Stage == Phase.Plunge) return ShootOnly(r, seat, t);
    // Flip when the ball is just above the near blade and coming down, and miss one time in eight.
    var b = r.Game.Ball;
    var side = b.X < 28.5f ? 0 : 1;
    var along = side == 0 ? (b.X - 12) / 13 : (45 - b.X) / 13;
    if (along < 0.3f || along > 1.05f || b.Vy < -0.3f || random.Next(8) == 0) return Input.None;
    var (_, bladeY) = Table.BladePoint(side, 0, Math.Clamp(along, 0, 1));
    return b.Y > bladeY - 4 ? (side == 0 ? Input.Left : Input.Right) : Input.None;
}
var skilled = Play(1, Flipper, out var skilledRoyals, out var skilledStuck);
Check(skilled > idle * 2 && skilledRoyals > 0 && skilledStuck < 90, $"a player who flips on time lasts {skilled:F0} s and makes {skilledRoyals} Royals in 10 games");
var duoGames = Play(2, Flipper, out _, out _);
Check(duoGames > skilled, $"a two-player game runs both players' balls ({duoGames:F0} s)");

if (args.Length > 0)
{
    var shot = new Rig(1);
    shot.Step();
    shot.Screen.Save(args[0], "plunger");
    for (var i = 0; i < 18; i++) shot.Step(Input.Pull);
    shot.Step();
    for (var i = 0; i < 20; i++) shot.Step();
    shot.Screen.Save(args[0], "top");
    for (var i = 0; i < 40; i++) shot.Step();
    shot.Screen.Save(args[0], "middle");
}

[Flags]
enum Input { None = 0, Left = 1, Right = 2, Green = 4, Pull = 8 }

/// <summary>A controller as the hardware reports it: the far console's stick in screen directions.</summary>
sealed class Pad : IPlayerConsole
{
    public JoystickDirection Stick;
    public bool Green, Lamp;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Lamp = green;
    public Buttons ReadButtons() => Green ? Buttons.Green : Buttons.None;
    public JoystickDirection ReadJoystick() => Stick;

    public void Set(Input input, bool farSeat)
    {
        Green = input.HasFlag(Input.Green);
        var left = input.HasFlag(Input.Left);
        var right = input.HasFlag(Input.Right);
        var down = input.HasFlag(Input.Pull);
        if (farSeat) (left, right) = (right, left);
        Stick = (left ? JoystickDirection.Left : 0) | (right ? JoystickDirection.Right : 0) |
                (down ? (farSeat ? JoystickDirection.Up : JoystickDirection.Down) : 0);
    }
}

sealed class Rig
{
    private double now;
    public readonly CardSharpGame Game;
    public readonly Pad P1 = new(), P2 = new();
    public readonly Panel Screen = new();
    public Rig(int players, int seed = 0)
    {
        Game = new CardSharpGame(players, () => now);
        // Stagger the start so seeded runs see different skill lanes and launch timings.
        for (var i = 0; i < seed * 7; i++) Step();
    }

    public static Rig InPlay(int players)
    {
        var r = new Rig(players);
        r.Launch();
        (r.Game.Ball.X, r.Game.Ball.Y, r.Game.Ball.Vx, r.Game.Ball.Vy) = (28, 20, 0, 0);
        r.Step();
        return r;
    }

    /// <summary>A full-strength launch for whoever is up.</summary>
    public void Launch()
    {
        var seat = Game.Current;
        for (var i = 0; i < 30; i++) Step(seat == 0 ? Input.Pull : Input.None, seat == 1 ? Input.Pull : Input.None);
        Step();
    }

    /// <summary>Inputs are from each player's own seat: the far player's Left is their left.</summary>
    public void Step(Input p1 = Input.None, Input p2 = Input.None, double ms = 1000.0 / 30)
    {
        P1.Set(p1, farSeat: false);
        P2.Set(p2, farSeat: true);
        Game.HandleInput(P1);
        Game.Handle2PInput(P2);
        now += ms;
        Game.Update();
        Screen.Clear();
        Game.Draw(Screen);
    }
}

sealed class Panel : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Clear(pixels);
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color;
    }
    public void DrawLine(int x, int y, int x2, int y2, Color color)
    {
        var steps = Math.Max(Math.Abs(x2 - x), Math.Abs(y2 - y));
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)Math.Max(1, steps);
            SetPixel((int)MathF.Round(x + t * (x2 - x)), (int)MathF.Round(y + t * (y2 - y)), color);
        }
    }
    public void DrawRectangle(int x, int y, int w, int h, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++)
        {
            if (i == 0 || j == 0 || i == w - 1 || j == h - 1) SetPixel(x + i, y + j, color);
            else if (fillColor.HasValue) SetPixel(x + i, y + j, fillColor.Value);
        }
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
    public void Save(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        using var file = File.Create(Path.Combine(directory, name + ".ppm"));
        file.Write(System.Text.Encoding.ASCII.GetBytes("P6\n64 64\n255\n"));
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var p = pixels[x, y];
            file.WriteByte(p.R);
            file.WriteByte(p.G);
            file.WriteByte(p.B);
        }
    }
}
