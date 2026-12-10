using Core;
using Core.Display;
using Core.Fonts;
using PacificWings;
using System.Drawing;

Run("Idle pilot loses the last life", _ => JoystickDirection.None, GameOverState.EndOfGame);

// Recorded joystick sweep that clears all five sorties with automatic fire.
Run("Flagship can be defeated", frame => (frame + 27) / 38 % 2 == 0
    ? JoystickDirection.Left : JoystickDirection.Right, GameOverState.Player1Wins);

static void Run(string name, Func<int, JoystickDirection> input, GameOverState expected)
{
    var console = new FlightConsole();
    var game = new PacificWingsGame(new PanelFont());
    for (int frame = 0; frame < 9000 && game.State == GameOverState.None; frame++)
    {
        console.Direction = input(frame);
        game.HandleInput(console);
        game.Update();
    }
    if (game.State != expected || game.FinalScore <= 0)
        throw new Exception($"{name}: ended in {game.State} with {game.FinalScore} points");
    Console.WriteLine($"{name} ({game.FinalScore} points)");
}

sealed class FlightConsole : IPlayerConsole
{
    public JoystickDirection Direction;
    public JoystickDirection ReadJoystick() => Direction;
    public Buttons ReadButtons() => Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

sealed class PanelFont : IFontFactory, IFont
{
    public IFont GetFont(LedFontType fontType) => this;
    public void DrawText(IDisplay display, int x, int y, Color color, string text, int spacing = 0, bool vertical = false) =>
        TinyFont.Draw(display, x, y - TinyFont.CharHeight, color, text);
}
