using Core;
using Core.Display;
using Core.Scores;

namespace Snake;

public sealed class SnakePlayableGame : IPlayableGameElement, IOwnButtonLights, IHighScoreGame, IClockTimed
{
    private readonly ViperArena arena = new(duel: false);

    public string HighScoreKey => "voltage-vipers-1p";
    public string HighScoreTitle => "VOLTAGE VIPERS";
    public int FinalScore => arena.Score;
    public GameOverState State => arena.State;
    public void HandleInput(IPlayerConsole console) => arena.Read(0, console);
    public void Update() => arena.Update();
    public void Draw(IDisplay display) => arena.Draw(display);
}
