namespace Core;

public enum GameState
{
    Playing,
    Exit,
}

public enum GameOverState
{
    None,
    EndOfGame,
    Player1Wins,
    Player2Wins,
    Draw,
    ScoreComplete,
    TeamWins,
}

public enum GamePauseAction
{
    Resume,
    Paused,
    Exit,
}

public enum GameOverAction
{
    None,
    PlayAgain,
    Exit
}

/// <summary>
/// Who is playing a mode, so the game-over screen knows what an ending means. Only Versus and
/// VsComputer can be lost: a solo or co-op game that ends is just over.
/// </summary>
public enum PlayStyle
{
    Solo,
    VsComputer,
    Versus,
    Coop,
}