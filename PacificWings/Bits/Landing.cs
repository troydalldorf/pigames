using Core;

namespace PacificWings.Bits;

/// <summary>
/// The carrier recovery after each sector. The carrier sails into view from ahead and slowly
/// comes down the screen; the plane holds its height and the player only lines up sideways.
/// As the stern passes under the plane it drops onto the deck, graded on how close to the
/// centre line it touched: PERFECT, GOOD or ROUGH. Then it rolls out with the ship.
/// </summary>
internal sealed class Landing
{
    public enum Phase { Approach, Trap, Done }
    public const int HalfLength = 28;
    private int tick;
    private float offset;

    public Phase Stage { get; private set; } = Phase.Approach;
    /// <summary>Steps spent in the current stage.</summary>
    public int Steps { get; private set; }
    public float CarrierX { get; private set; } = 32;
    public float CarrierY { get; private set; } = -HalfLength - 8;
    public string Grade { get; private set; } = "";
    public int Tick => tick;

    public void Update(Player player, JoystickDirection direction)
    {
        tick++;
        Steps++;
        CarrierY += 0.42f;
        CarrierX = 32 + 5 * MathF.Sin(tick / 55f);
        switch (Stage)
        {
            case Phase.Approach:
            {
                player.Steer(direction, 0.7f);
                var stern = CarrierY + HalfLength;
                var altitude = Math.Clamp((player.Y + 3 - stern) / 14f, 0, 1);
                player.Place(player.X, player.Y, altitude);
                if (stern >= player.Y + 3)
                {
                    offset = player.X - CarrierX;
                    var off = MathF.Abs(offset);
                    Grade = off < 1.5f ? "PERFECT" : off < 3.5f ? "GOOD" : "ROUGH";
                    Stage = Phase.Trap;
                    Steps = 0;
                }
                break;
            }
            case Phase.Trap:
            {
                // The wire catches: the plane slows to the ship's speed and rides down with it.
                var y = player.Y + MathF.Max(0, CarrierY + 14 - player.Y) * 0.12f + 0.42f;
                player.Place(CarrierX + offset * MathF.Max(0, 1 - Steps / 30f), y, 0);
                if (Steps > 110)
                {
                    Stage = Phase.Done;
                    Steps = 0;
                }
                break;
            }
        }
    }
}
