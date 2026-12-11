// dotnet run --project tests/SnakeSim
using System.Drawing;
using Core;
using Core.Sounds;
using Snake;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"ok  {name}");
}

static void Steps(ViperArena arena, int count)
{
    for (var i = 0; i < count; i++) arena.Step();
}

static ViperArena Start(bool duel)
{
    var arena = new ViperArena(duel);
    Steps(arena, 54);
    return arena;
}

var solo = Start(false);
var pilot = new Pad();
var first = solo.Snakes[0];
Steps(solo, 12);
Check(solo.Score == 10 && first.Body.Count == 7, "first core grows the snake and scores");
pilot.Stick = JoystickDirection.Up;
solo.Read(0, pilot);
pilot.Stick = JoystickDirection.Right;
solo.Read(0, pilot);
Steps(solo, 3);
Check(first.Head == new Point(9, 10), "a quick two-turn input commits one corner per move");
Steps(solo, 3);
Check(first.Head == new Point(10, 10), "the second buffered corner follows on the next move");
pilot.Stick = JoystickDirection.Left;
pilot.Green = true;
solo.Read(0, pilot);
Steps(solo, 2);
Check(first.Head == new Point(11, 10) && first.Boost > 0 && !pilot.Lamp, "boost accelerates without allowing reversal");

var chain = Start(false);
first = chain.Snakes[0];
// Drive the opening three cores entirely with the stick, checking every respawn.
foreach (var (direction, goal) in new[]
{
    (JoystickDirection.Right, new Point(14, 11)), (JoystickDirection.Up, new Point(14, 8)),
    (JoystickDirection.Left, new Point(10, 8)), (JoystickDirection.Up, new Point(10, 4))
})
{
    pilot.Stick = direction;
    pilot.Green = false;
    for (var t = 0; first.Head != goal && t < 60; t++)
    {
        chain.Read(0, pilot);
        chain.Step();
        if (chain.Cores.Any(first.Body.Contains)) throw new Exception("core inside snake");
    }
    Check(first.Head == goal, $"reached {goal} by joystick");
}
Check(chain.Score >= 60 && chain.Cores.Count == 9, "quick bites flood the field with frenzy cores");
var points = chain.Score;
var bonus = chain.Cores[0];
first.Reset(bonus.X > 0 ? new Point(bonus.X - 1, bonus.Y) : new Point(1, bonus.Y), bonus.X > 0 ? 1 : -1);
Steps(chain, 3);
Check(chain.Score == points + 100, "frenzy bites score the jackpot");

var duel = Start(true);
var p1 = duel.Snakes[0];
var p2 = duel.Snakes[1];
p1.Reset(new Point(8, 7), 1);
p2.Reset(new Point(10, 7), -1);
Steps(duel, 3);
Check(p1.Crashed && p2.Crashed && p1.Wins == 1 && p2.Wins == 1, "simultaneous head-on KO scores once for both");
Steps(duel, 38 + 25);
Check(!p1.Crashed && !p2.Crashed && p1.Head != p2.Head, "round resets with separate spawns");
p1.Reset(new Point(8, 6), 1);
p2.Reset(new Point(9, 6), -1);
Steps(duel, 3);
Check(p1.Crashed && p2.Crashed, "swapping head cells knocks out both");
Steps(duel, 38 + 25);
Steps(duel, 3 * 15 + 38);
Check(duel.State == GameOverState.Draw, "double knockout at match point finishes as a draw");

foreach (bool grow in new[] { false, true })
{
    var chase = Start(true);
    // P1 enters P2's old tail from below. P2 keeps that tail if its new head takes a core.
    int row = grow ? 4 : 5;
    chase.Snakes[0].Reset(new Point(16, row + 1), 1);
    chase.Snakes[1].Reset(new Point(11, row), -1);
    pilot.Stick = JoystickDirection.Up;
    chase.Read(0, pilot);
    Steps(chase, 3);
    Check(chase.Snakes[0].Crashed == grow && !chase.Snakes[1].Crashed, $"tail occupancy follows rival growth ({grow})");
}

var overtake = Start(true);
overtake.Snakes[0].Reset(new Point(16, 6), 1);
overtake.Snakes[1].Reset(new Point(11, 5), -1);
pilot.Stick = JoystickDirection.Up;
pilot.Green = true;
overtake.Read(0, pilot);
Steps(overtake, 2);
Check(overtake.Snakes[0].Crashed && !overtake.Snakes[1].Crashed, "boost cannot pass through a rival tail between moves");

var match = Start(true);
for (var r = 0; r < 3; r++)
{
    match.Snakes[1].Reset(new Point(0, 4), -1);
    Steps(match, 3 + 38);
    if (r < 2) Steps(match, 25);
}
Check(match.State == GameOverState.Player1Wins, "third single KO awards the match");
Steps(solo, 200);
Check(solo.State == GameOverState.ScoreComplete, "solo finishes after the crash effect");
Check(Audio.PlayCount("pickup") > 0 && Audio.PlayCount("crash") > 0 && Audio.PlayCount("dash") > 0, "bites, boosts and crashes make sounds");

sealed class Pad : IPlayerConsole
{
    public JoystickDirection Stick;
    public bool Green, Lamp;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Green ? Buttons.Green : Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Lamp = green;
}
