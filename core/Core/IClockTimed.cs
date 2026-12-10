namespace Core;

/// <summary>
/// A game whose speed comes only from a clock: it works out how far to move from the time that
/// has passed, not from how many frames it has drawn. While it plays, the runner reads the
/// controllers on a background thread (<see cref="Inputs.InputPoller"/>), so frames stop waiting
/// on the I2C bus and run at the full frame rate. Don't add this to a game that moves a fixed
/// amount per <c>Update</c>: it would run two or three times too fast on the box.
/// </summary>
public interface IClockTimed
{
}
