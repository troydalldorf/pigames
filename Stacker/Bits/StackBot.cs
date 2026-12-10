namespace Stacker.Bits;

/// <summary>
/// A computer player for tests: it watches the row as the panel draws it and presses when it lines up
/// with the floor below, plus a deliberate error that grows with height. With an error rate of 0 it's
/// flawless, which proves the speeds can be played at the box's frame rate.
/// </summary>
public class StackBot
{
    private readonly Random random;
    private readonly float errorRate;
    private int floorsSeen = -1;
    private int target;
    private float? lastSeen;

    public StackBot(Random random, float errorRate)
    {
        this.random = random;
        this.errorRate = errorRate;
    }

    /// <summary>True to press Green on this frame, given where the row was just drawn.</summary>
    public bool Decide(Tower tower, float seenX)
    {
        if (tower.Floors != floorsSeen)
        {
            floorsSeen = tower.Floors;
            lastSeen = null;
            var err = Math.Min(0.6f, errorRate * (1 + tower.Floors / 20f));
            var off = random.NextDouble() < err ? (random.Next(2) * 2 - 1) * random.Next(2, 4 + tower.Floors / 12) : 0;
            target = Math.Clamp(tower.Top.X + off, 0, tower.Width - tower.RowWidth);
        }
        var prev = lastSeen;
        lastSeen = seenX;
        if (tower.RowTicks < 15 || prev == null) return false;
        // Press on the frame closest to the target: when it's reached, or about to be passed.
        var d = seenX - target;
        var step = seenX - prev.Value;
        return Math.Abs(d) <= Math.Max(0.5f, Math.Abs(step) / 2) || (Math.Sign(d) != Math.Sign(prev.Value - target) && prev.Value != target);
    }
}
