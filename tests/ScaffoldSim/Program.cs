using Core;
using Core.Sounds;
using Scaffold;
using static Core.JoystickDirection;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine(name);
}

var escape = new Cabinet(versus: true);
escape.Frames(91);
Check(escape.Crane.Green && !escape.Crane.Blue, "the crane starts with a spool ready");
escape.Frames(65, Right);
escape.Frames(32, Up);
escape.Frames(56, Left);
escape.Frames(32, Up);
escape.Frames(56, Right);
escape.Frames(32, Up);
escape.Frames(21, Left);
escape.Frames(32, Up);
escape.Frames(22, Right);
escape.Frames(55);
Check(escape.Game.State == GameOverState.Player1Wins && escape.Game.FinalScore == 0,
    "the climber can climb from start to the flag and win the duel");
Check(Audio.PlayCount("scaffold rung") > 0 && Audio.PlayCount("level up") >= 1, "climbing and clearing the stage make sounds");

var defend = new Cabinet(versus: true);
defend.Frames(91);
// From the crane's seat, left advances toward the ladder at the right of the climber's screen.
defend.Crane.Stick = Left;
defend.Frames(60);
defend.Crane.Stick = None;
defend.Crane.Buttons = Buttons.Green;
defend.Frames(2);
Check(!defend.Crane.Green && !defend.Crane.Blue, "a throw starts the cooldown");
defend.Frames(16);
Check(defend.Crane.Blue, "the moving crane's spool reaches the ladder");
defend.Crane.Buttons |= Buttons.Blue;
defend.Frames(2);
Check(!defend.Crane.Blue, "the drop command diverts the eligible spool");
defend.Frames(70);
Check(defend.Crane.Green, "a held throw button does not spend the next spool");
for (int i = 0; i < 2200 && defend.Game.State == GameOverState.None; i++)
{
    defend.Crane.Buttons = defend.Crane.Green && i % 2 == 0 ? Buttons.Green : Buttons.None;
    defend.Frames(1);
}
Check(defend.Game.State == GameOverState.Player2Wins && defend.Game.FinalScore == 0,
    "the crane's spools can take all three lives and win the duel");

var idle = new Cabinet(false);
idle.Frames(2000);
Check(idle.Game.State == GameOverState.ScoreComplete, "the solo crane rolls spools automatically");

// Recorded joystick and button inputs for a clean run through both solo boards.
var solo = new Cabinet(false);
solo.Frames(54);
void Cross(int wait, JoystickDirection direction, int steps, int jump = -1, bool climb = true)
{
    solo.Frames(wait);
    for (int i = 0; i < steps; i++)
    {
        solo.Jack.Buttons = i == jump ? Buttons.Green : Buttons.None;
        solo.Frames(1, direction);
    }
    solo.Jack.Buttons = Buttons.None;
    if (climb) solo.Frames(32, Up);
}
Cross(5, Right, 65, 16);
Cross(14, Left, 56, 30);
Cross(25, Right, 56, 10);
Cross(6, Left, 21, 9);
Cross(46, Right, 22, 21, climb: false);
var rescueScore = solo.Game.FinalScore;
Check(rescueScore >= 500, "a solo player can reach the flag through live spools");
solo.Frames(108);
Cross(79, Right, 69);
Cross(25, Left, 56);
Cross(9, Right, 54, 8);
Cross(73, Left, 50, climb: false);
Check(solo.Game.FinalScore == rescueScore + 1300, "all eight bolts and the second clear bonus are reachable");

sealed class Pad : IPlayerConsole
{
    public Buttons Buttons;
    public JoystickDirection Stick;
    public bool Green, Blue;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => (Green, Blue) = (green, blue);
    public Buttons ReadButtons() => Buttons;
    public JoystickDirection ReadJoystick() => Stick;
}

sealed class Cabinet
{
    private double now;
    public readonly Pad Jack = new(), Crane = new();
    public readonly ScaffoldGame Game;
    public Cabinet(bool versus) => Game = new ScaffoldGame(versus, () => now);
    public void Frames(int count, JoystickDirection stick = JoystickDirection.None)
    {
        Jack.Stick = stick;
        for (int i = 0; i < count; i++)
        {
            Game.HandleInput(Jack);
            Game.Handle2PInput(Crane);
            now += 1000.0 / 30;
            Game.Update();
        }
    }
}
