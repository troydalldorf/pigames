namespace Core;

/// <summary>
/// A game that sells a hint from the pause screen. While paused, the screen shows
/// <see cref="HintLabel"/> and lights Blue; pressing Blue calls <see cref="TakeHint"/> and then
/// counts back into the game, so the hint plays out where the player can see it.
/// </summary>
public interface IPauseHint
{
    /// <summary>What the pause screen shows, at most 16 characters, such as "BLUE: HINT $1".</summary>
    string HintLabel { get; }

    /// <summary>Called once when Blue is pressed on the pause screen, before the countdown.</summary>
    void TakeHint();
}
