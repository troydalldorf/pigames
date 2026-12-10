namespace Core;

/// <summary>
/// A game that sets every button light itself and whose speed comes from a clock, not from how
/// long a frame takes. While it plays, the runner stops the controllers lighting buttons as they're
/// pressed. That saves four I2C writes per controller read, so the game gets more frames a second.
/// Other games keep the extra writes: their speeds were tuned with them.
/// </summary>
public interface IOwnButtonLights
{
}
