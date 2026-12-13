using Core.Effects;

namespace Breakout.Bits;

public class Ball
{
    /// <summary>2 pixels square, or 3 for a MEGA ball.</summary>
    public int Size => Mega ? 3 : 2;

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

    /// <summary>Smashed off a paddle: the next brick it breaks scores double.</summary>
    public bool Smash { get; set; }

    /// <summary>MEGA: bigger, breaks any brick in one hit, 3 damage to bosses. Lasts until lost.</summary>
    public bool Mega { get; set; }

    /// <summary>Steps before a portal can take this ball again.</summary>
    public int PortalCool { get; set; }

    public bool Lost { get; set; }

    public Trail Trail { get; } = new(2);

    public Ball CloneWithDirection(float angle)
    {
        var ball = new Ball
        {
            X = X, Y = Y, Speed = Speed, Owner = Owner, Combo = Combo, Fire = Fire, Mega = Mega,
            Dx = MathF.Sin(angle) * Speed,
            Dy = -MathF.Abs(MathF.Cos(angle) * Speed),
        };
        return ball;
    }
}
