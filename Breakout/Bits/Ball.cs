using Core.Effects;

namespace Breakout.Bits;

public class Ball
{
    public const int Size = 2;

    public float X { get; set; }
    public float Y { get; set; }
    public float Dx { get; set; }
    public float Dy { get; set; }
    public float Speed { get; set; }

    /// <summary>The player who touched it last: its colour, and who scores its bricks.</summary>
    public int Owner { get; set; }

    /// <summary>The player whose paddle is holding it (before a serve, or with Catch), if any.</summary>
    public int? StuckTo { get; set; }

    public float StuckOffset { get; set; }

    /// <summary>Bricks broken since this ball last touched a paddle (capped at 5).</summary>
    public int Combo { get; set; }

    /// <summary>Steps of Fireball left: goes through bricks without bouncing.</summary>
    public int Fire { get; set; }

    /// <summary>Steps of Storm left: lightning crackles off the ball and strikes bricks in reach.</summary>
    public int Storm { get; set; }

    /// <summary>Steps until the storm can strike again.</summary>
    public int StormCooldown { get; set; }

    /// <summary>Steps the current strike stays locked on its brick.</summary>
    public int StormHold { get; set; }

    /// <summary>Where the current strike is locked on.</summary>
    public (float X, float Y) StormTarget { get; set; }

    /// <summary>The lightning riding the ball while Storm lasts.</summary>
    public RadialLightning? Crackle { get; set; }

    /// <summary>Smashed off a paddle: the next brick it breaks scores double.</summary>
    public bool Smash { get; set; }

    public bool Lost { get; set; }

    public Trail Trail { get; } = new(2);

    public Ball CloneWithDirection(float angle)
    {
        var ball = new Ball
        {
            X = X, Y = Y, Speed = Speed, Owner = Owner, Combo = Combo, Fire = Fire, Storm = Storm,
            Dx = MathF.Sin(angle) * Speed,
            Dy = -MathF.Abs(MathF.Cos(angle) * Speed),
        };
        return ball;
    }
}
