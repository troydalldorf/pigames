using Core;
using Core.Sounds;
using MoonbootMechanic;
using static Core.JoystickDirection;

var game = new MoonbootGame();
var pad = new Pad();

void Frames(int count, JoystickDirection direction = None, Buttons buttons = Buttons.None)
{
    pad.Stick = direction;
    pad.Buttons = buttons;
    for (int i = 0; i < count; i++)
    {
        game.HandleInput(pad);
        game.Update();
    }
}

void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine(message);
}

Frames(3000);
Check(game.State == GameOverState.None, "The mission clock waits for the player to start.");
Frames(1, buttons: Buttons.Green);
Frames(2699);
Check(game.State == GameOverState.None, "The player gets the full 90 seconds.");
Frames(49);
Check(game.State == GameOverState.EndOfGame, "An expired mission returns to the cabinet game-over screen.");

game = new MoonbootGame();
Frames(1, buttons: Buttons.Green);
// Deliberately walk into the first pit. Recovery puts us back beside the rocket.
Frames(90, Right);
Frames(30);
// Walk to the first lip, tap jump, then pogo across the three wider pits.
Frames(76, Right);
Frames(1, Right, Buttons.Green);
Frames(82, Right);
Frames(28, Right, Buttons.Blue);
Frames(61, Right);
Frames(27, Right, Buttons.Blue);
Frames(53, Right);
Frames(27, Right, Buttons.Blue);
Frames(33, Right);
// Holding pogo in the service bay lets the patrolling robot boost us onto the catwalk.
Frames(165, buttons: Buttons.Blue);
Frames(24);
Frames(62, Left);
Frames(1, Left, Buttons.Green);
Frames(114, Left);
Frames(1, Left, Buttons.Green);
Frames(123, Left);
Frames(1, Left, Buttons.Green);
Frames(95, Left);
Frames(92);
Check(game.State == GameOverState.Player1Wins, "The mechanic can recover from a fall, fetch the plug and launch.");
Check(Audio.PlayCount("launch") > 0 && Audio.PlayCount("jump") > 0, "jumping and launching make sounds");
sealed class Pad : IPlayerConsole
{
    public Buttons Buttons;
    public JoystickDirection Stick;
    public Buttons ReadButtons() => Buttons;
    public JoystickDirection ReadJoystick() => Stick;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
