using Core.Scores;

namespace Chess;

/// <summary>Mate Rush, with its own high-score table. Classic and Rush have no scores, so they don't get one.</summary>
public sealed class MateRushGame : ChessGame, IHighScoreGame
{
    public MateRushGame(Func<double>? clockMs = null, Random? random = null) : base(ChessMode.MateRush, clockMs, random)
    {
    }

    public string HighScoreKey => "chess-mate-rush";
    public string HighScoreTitle => "MATE RUSH";
    public int FinalScore => Score;
}
