namespace Core.Scores;

/// <summary>
/// A game with a high-score table. When the game ends, the runner checks <see cref="FinalScore"/>
/// against the table named <see cref="HighScoreKey"/>; if it qualifies, the player enters their
/// initials and sees the table before the game-over screen.
/// </summary>
public interface IHighScoreGame
{
    /// <summary>The table's file name, e.g. "breakout-1p". Use a separate table per mode.</summary>
    string HighScoreKey { get; }

    /// <summary>Shown above the table, in capitals; at most 15 characters fit on the screen.</summary>
    string HighScoreTitle { get; }

    /// <summary>The score to submit once the game is over.</summary>
    int FinalScore { get; }
}
