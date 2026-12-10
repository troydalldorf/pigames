using Core;
using Core.Display;
using Core.Fonts;
using MastermindGame.Bits;

namespace Mastermind;

public class MastermindGame : IPlayableGameElement, IOwnButtonLights
{
    private readonly Code secret;
    private readonly Codebreaker first = new();
    private readonly Codebreaker? second;
    private GameOverState result;
    private int revealFrames;

    public MastermindGame(IFontFactory fontFactory) : this(Code.GenerateRandomCode(), false) { }

    // Both seats guess against this one code. Resolve the race in Update, after both pads have been read.
    internal MastermindGame(Code secret, bool duel)
    {
        this.secret = secret;
        if (duel) second = new Codebreaker();
    }

    public GameOverState State { get; private set; }

    public void HandleInput(IPlayerConsole console) =>
        first.ReadInput(console, secret, result != GameOverState.None);

    private protected void ReadSecondPad(IPlayerConsole console) =>
        second!.ReadInput(console, secret, result != GameOverState.None);

    public void Update()
    {
        if (result != GameOverState.None)
        {
            // Keep the key and the final clues on the LEDs before yielding to the replay menu.
            if (++revealFrames >= 120) State = result;
            return;
        }

        if (first.Solved && second?.Solved == true) result = GameOverState.Draw;
        else if (first.Solved) result = GameOverState.Player1Wins;
        else if (second?.Solved == true) result = GameOverState.Player2Wins;
        else if (first.Full && (second == null || second.Full))
            result = second == null ? GameOverState.EndOfGame : GameOverState.Draw;
    }

    public void Draw(IDisplay display)
    {
        first.Draw(display, secret, result, second == null ? 0 : 1);
        if (second == null) first.DrawSoloGuide(display, result != GameOverState.None);
        else second.Draw(new RotatedDisplay(display), secret, result, 2);
    }
}
