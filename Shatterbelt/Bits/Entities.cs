namespace Shatterbelt.Bits;

/// <summary>What a rock is made of. The colour says what it will do before you shoot it.</summary>
public enum Mat
{
    /// <summary>Splits into two smaller rocks.</summary>
    Stone,
    /// <summary>Shatters into three fast shards that melt away.</summary>
    Ice,
    /// <summary>Takes three hits, glowing hotter each time; shots knock it back.</summary>
    Iron,
    /// <summary>Explodes when broken and sets off volatile rocks nearby. The blast hurts ships.</summary>
    Volt,
    /// <summary>Rare; drops a crystal that gives a power.</summary>
    Gem,
}

public enum Power { None, Spread, Pierce }

/// <summary>One tick's controls for a ship, already edge-detected by whoever reads the stick.</summary>
public struct ShipInput
{
    /// <summary>-1 turns anticlockwise, 1 clockwise, held.</summary>
    public int Turn;
    public bool Thrust;
    /// <summary>Green: true while held; shots repeat at the held rate, a fresh press fires sooner.</summary>
    public bool Fire, FirePressed;
    public bool Blink, Breaker;
}

public sealed class Ship
{
    public int Id;
    public float X, Y, Vx, Vy;
    /// <summary>0..15, sixteenths of a turn clockwise from pointing right (4 points down the screen).</summary>
    public int Heading;
    public int Dead, Inv, Cool, BlinkCool, TurnHold;
    public int Ore;
    public int Heat = 1, HeatAt = -1000;
    public Power Power;
    public int PowerTicks;
    public bool Shield, Thrusting, Out;
    public int Score, Kills, Lives;
    public int NextLifeAt = Field.ExtraLifeEvery;
    public float HomeX, HomeY;
    public int HomeHeading;

    public bool Alive => Dead == 0 && !Out;
    public bool BreakerReady => Ore >= Field.OreFull;
    public float Angle => Heading * MathF.PI / 8;
}

public sealed class Rock
{
    public float X, Y, Vx, Vy, R, Angle, Spin, Heat;
    public int Tier, Hp, Flash;
    /// <summary>The tick it appeared: a wave only touches rocks that were there before it.</summary>
    public int Born;
    /// <summary>Ticks left before an ice shard melts, or -1.</summary>
    public int Melt = -1;
    public Mat Mat;
    public float[] Verts = Array.Empty<float>();
    /// <summary>The radius ships and shots collide with: a little inside the ragged outline.</summary>
    public float HitR => R * 0.9f;
}

public sealed class Shot
{
    public float X, Y, Vx, Vy, Px, Py;
    public int Life, Owner;
    public bool Pierce;
}

public sealed class Ore
{
    public float X, Y, Vx, Vy;
    public int Life;
    /// <summary>A crystal: gives a power instead of filling the meter.</summary>
    public bool Gem;
}

/// <summary>An expanding ring: a volatile blast (hurts ships) or a breaker shockwave (doesn't).</summary>
public sealed class Wave
{
    public float X, Y, R, Max, Grow;
    public bool Breaker;
    public int Owner;
    public int Tier;
    public int Born;
}

/// <summary>The boss of every eighth sector: a slow rock with a spinning shell of plates round a core.</summary>
public sealed class Mother
{
    public const int Plates = 12;
    public const float CoreR = 4.5f, ShellIn = 9f, ShellOut = 13.5f;
    public float X, Y, Vx, Vy, Angle, Spin;
    public int[] Plate = new int[Plates];
    public int Core, CoreMax, Flash, SpitTimer;

    /// <summary>The plate covering a direction from the centre, in world angle.</summary>
    public int PlateAt(float worldAngle)
    {
        var a = (worldAngle - Angle) % (MathF.PI * 2);
        if (a < 0) a += MathF.PI * 2;
        return (int)(a / (MathF.PI * 2 / Plates)) % Plates;
    }
}

/// <summary>Co-op: where a ship went down. The partner flying through it brings the ship back free.</summary>
public sealed class Beacon
{
    public float X, Y;
    public int Ticks, Ship;
}
