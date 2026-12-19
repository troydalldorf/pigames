namespace Core;

/// <summary>
/// A game that uses Yellow itself. Player one's Yellow normally pauses at once; in these games a tap is
/// the game's, and holding it pauses (see <see cref="Inputs.HoldToPause"/>). Only for games that are
/// also <see cref="IClockTimed"/>, whose controllers are read in the background.
/// </summary>
public interface IHoldYellowToPause
{
    /// <summary>
    /// False (the usual): player one's tap reaches the game as they let go, so holding to pause never
    /// also spends the move. True: the game sees Yellow as it goes down, for games where its timing
    /// matters, and a hold to pause counts as a press too.
    /// </summary>
    bool YellowActsOnPress => false;
}
