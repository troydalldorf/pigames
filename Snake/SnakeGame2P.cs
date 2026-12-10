using Core;
using Core.Display;
using Core.Inputs;

namespace Snake;

public sealed class SnakeGame2P : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    private readonly ViperArena arena = new(duel: true);

    public GameOverState State => arena.State;
    public void HandleInput(IPlayerConsole console) => arena.Read(0, console);
    public void Handle2PInput(IPlayerConsole console) => arena.Read(1, new PlayerConsoleInversionDecorator(console));
    public void Update() => arena.Update();
    public void Draw(IDisplay display) => arena.Draw(display);
}
