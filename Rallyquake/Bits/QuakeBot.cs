namespace Rallyquake.Bits;

/// <summary>
/// The computer player. It predicts where the nearest incoming ball will cross its row, bouncing it
/// off the side walls, and aims there with an error that grows with the heat. It dashes for balls
/// it can't walk to, sometimes smashes, quakes when a ball is on its way to the opponent, and now
/// and then loads a ghost shot.
/// </summary>
public class QuakeBot
{
    private readonly Random random;
    private readonly float smashChance;
    private float error;

    /// <param name="smashChance">The chance, each tick a ball is close, that it swings.</param>
    public QuakeBot(Random random, float smashChance = 0.06f)
    {
        this.random = random;
        this.smashChance = smashChance;
    }

    /// <summary>Picks a new aiming error; call after every return, by either player.</summary>
    public void Rethink(int heat) => error = ((float)random.NextDouble() * 2 - 1) * (2 + heat * 0.6f);

    public QuakeInput Decide(Paddle me, IReadOnlyList<Ball> balls)
    {
        var input = new QuakeInput();
        Ball? incoming = null;
        foreach (var b in balls)
            if (me.Facing(b) && (incoming == null || Math.Abs(b.Y - me.ContactY) < Math.Abs(incoming.Y - me.ContactY)))
                incoming = b;

        var target = Court.Size / 2f;
        if (incoming != null)
        {
            var ticks = (me.ContactY - incoming.Y) / incoming.Vy;
            target = Bounce(incoming.X + 1 + incoming.Vx * ticks) + error;
            if (Math.Abs(target - me.X) > 14 && me.CanDash && ticks < 40) input.Dash = true;
            if (Math.Abs(incoming.Y - me.ContactY) < 7 && Math.Abs(incoming.X + 1 - me.X) < me.Width / 2f + 2
                && random.NextDouble() < smashChance)
                input.Smash = true;
        }
        else if (balls.Count > 0) target = Court.Size / 2f + (balls[0].X - Court.Size / 2f) * 0.4f;

        input.Move = target < me.X - 1 ? -1 : target > me.X + 1 ? 1 : 0;
        if (me.CanQuake && balls.Any(b => !me.Facing(b) && (me.Id == 1 ? b.Y > 36 : b.Y < 28))) input.Quake = true;
        if (me.Meter == Court.GhostCost && me.CanGhost && random.NextDouble() < 0.004) input.Ghost = true;
        return input;
    }

    /// <summary>Folds an x position back inside the court, as the side walls would.</summary>
    private static float Bounce(float x)
    {
        const float w = Court.Size - 1;
        x = ((x % (2 * w)) + 2 * w) % (2 * w);
        return x > w ? 2 * w - x : x;
    }
}
