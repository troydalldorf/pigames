namespace Core.Runner.RunnerElements;

public enum ResultKind
{
    /// <summary>You beat the game or the computer.</summary>
    Win,
    /// <summary>The computer beat you.</summary>
    Lose,
    /// <summary>One player beat the other; <see cref="GameResult.Winner"/> says which.</summary>
    PlayerWins,
    /// <summary>Two players beat the game together.</summary>
    TeamWin,
    Draw,
    /// <summary>The game ended with nobody beaten: a solo run or a co-op run that's over.</summary>
    Over,
}

/// <summary>
/// What the game-over screen says: a headline of one or two short words (five letters at most, so
/// they fit at triple size) and a caption shown when there's no score to show instead.
/// </summary>
public sealed record GameResult(ResultKind Kind, string? Line1, string Line2, string Caption, int Winner = 0)
{
    /// <summary>
    /// Reads a finished game's state in the light of who was playing. Losing needs an opponent:
    /// a solo or co-op game that ends is "game over", never "you lose".
    /// </summary>
    public static GameResult For(GameOverState state, PlayStyle play) => play switch
    {
        PlayStyle.Solo => state is GameOverState.Player1Wins or GameOverState.TeamWins
            ? new GameResult(ResultKind.Win, "YOU", "WIN!", "WELL PLAYED")
            : Over("NICE RUN"),

        PlayStyle.VsComputer => state switch
        {
            GameOverState.Player1Wins => new GameResult(ResultKind.Win, "YOU", "WIN!", "CPU BEATEN"),
            // Checkers reports a plain end of game when the computer wins.
            GameOverState.Player2Wins or GameOverState.EndOfGame => new GameResult(ResultKind.Lose, "YOU", "LOSE", "CPU WINS"),
            GameOverState.Draw => Draw(),
            _ => Over("GOOD GAME"),
        },

        PlayStyle.Versus => state switch
        {
            GameOverState.Player1Wins => new GameResult(ResultKind.PlayerWins, "P1", "WINS!", "P2 LOSES", 1),
            GameOverState.Player2Wins => new GameResult(ResultKind.PlayerWins, "P2", "WINS!", "P1 LOSES", 2),
            GameOverState.Draw => Draw(),
            _ => Over("GOOD GAME"),
        },

        PlayStyle.Coop => state is GameOverState.TeamWins or GameOverState.Player1Wins or GameOverState.Player2Wins
            ? new GameResult(ResultKind.TeamWin, "TEAM", "WINS!", "TOGETHER!")
            : Over("GOOD TEAMWORK"),

        _ => Over("NICE RUN"),
    };

    /// <summary>True for the kinds that get fireworks and crowns.</summary>
    public bool Celebrates => Kind is ResultKind.Win or ResultKind.PlayerWins or ResultKind.TeamWin;

    private static GameResult Over(string caption) => new(ResultKind.Over, "GAME", "OVER", caption);
    private static GameResult Draw() => new(ResultKind.Draw, null, "DRAW", "DEAD EVEN");
}
