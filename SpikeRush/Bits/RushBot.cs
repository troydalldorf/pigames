namespace SpikeRush.Bits;

/// <summary>
/// A computer runner: looks ahead by simulating each choice and takes the first that survives.
/// With a blunder rate it now and then misjudges a threat, jumps too soon and freezes, like a person,
/// more often as the speed rises. With no blunders it never crashes on a fair course, which is how
/// the tests check that every piece the course builder makes can be survived.
/// </summary>
public class RushBot
{
    private readonly Random random;
    private readonly float blunderRate;
    private readonly int horizon;
    private bool threat;
    private int panic;

    public RushBot(Random random, float blunderRate = 0, int horizon = 34)
    {
        this.random = random;
        this.blunderRate = blunderRate;
        this.horizon = horizon;
    }

    public RushInput Decide(Lane lane)
    {
        var hold = new RushInput { Hold = true };
        if (panic > 0)
        {
            panic--;
            return hold;
        }
        if (lane.Survives(default, horizon))
        {
            threat = false;
            return hold;
        }
        if (!threat)
        {
            threat = true;
            if (blunderRate > 0 && random.NextDouble() < blunderRate + 0.02 * Math.Min(lane.ZoneIndex, 10))
            {
                panic = 30;
                return new RushInput { Jump = true, Hold = true };
            }
        }
        foreach (var option in new[] { new RushInput { Jump = true }, new RushInput { Flip = true }, new RushInput { Dash = true } })
        {
            if (option.Dash && lane.State.Charges < 1) continue;
            if (lane.Survives(option, horizon)) return option with { Hold = true };
        }
        return hold;
    }
}
