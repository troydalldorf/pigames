using Core;
using Core.Fonts;
using MastermindGame.Bits;

namespace Mastermind;

public class DuoMastermindGame : MastermindGame, IDuoPlayableGameElement
{
    public DuoMastermindGame(IFontFactory fontFactory) : this(Code.GenerateRandomCode()) { }

    internal DuoMastermindGame(Code secret) : base(secret, true) { }

    public void Handle2PInput(IPlayerConsole console) => ReadSecondPad(console);
}
