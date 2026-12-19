namespace WreckingRun.Bits;

public enum Cell : byte { Open, Wall, Post, Roof, Rubble, Fuel, Fence, Gate, Rock }

public enum BuildingKind { Barracks, Prison, Chimney, Radar, Garage }

public enum FoeKind { Troop, Turret, Tank }

public enum FxKind
{
    Shell, Shot, FoeShot, FoeShell, Spark, Boom, FuelBoom, CellDown, PostDown, Wobble, Landed, FoeDown, Hurt, BuggyLost,
    RunnerDown, Out, BuggyLanding, BuggyLanded, Boarded, ChargeSet, ChargeTick, Swapped, PrisonOpen, PrisonerOut, PrisonerLost,
    CrateOut, Repaired, Reinforcements,
}

/// <summary>Something the renderer should show or play: where, by which player (-1 for none) and how big.</summary>
public readonly record struct Fx(FxKind Kind, float X, float Y, int Owner = -1, float Value = 0);

/// <summary>What one seat is holding this tick. Charge and Swap are fresh presses.</summary>
public struct DriverInput
{
    public int Dx, Dy;
    public bool Fire, Charge, Swap;
}

/// <summary>One player: a buggy, or on foot once it's gone.</summary>
public sealed class Driver
{
    public int Id;
    public float X, Y;
    /// <summary>Where the gun points, in radians: one of the stick's eight ways.</summary>
    public float Aim;
    /// <summary>True with the fast gun, false with the cannon.</summary>
    public bool FastGun;
    public bool OnFoot;
    /// <summary>Flattened with no buggy left to come back in: out until the next raid.</summary>
    public bool Out;
    public int Armour = Yard.MaxArmour, FootHp = Yard.MaxFootHp, Charges = Yard.MaxCharges;
    public int Down, Inv, Cool, Hurt;
    public bool Standing => !Out && Down == 0;
    public int Half => OnFoot ? 0 : 2;
}

public sealed class Foe
{
    public FoeKind Kind;
    public float X, Y, Aim = MathF.PI, SideX, SideY;
    public int Hp, Cool, Flash, Stuck;
    public float Radius => Kind == FoeKind.Troop ? 0 : 1.6f;
    public int Half => Kind == FoeKind.Tank ? 2 : 0;
}

/// <summary>
/// A building on four corner posts (0 top left, 1 top right, 2 bottom left, 3 bottom right). Lose both
/// posts on a side and it falls that way; lose opposite corners and it drops where it stands.
/// </summary>
public sealed class Building
{
    public int Id, X, Y, W, H, PostMax;
    /// <summary>How far past its own walls it reaches when it falls.</summary>
    public int Reach;
    public BuildingKind Kind;
    public readonly int[] Posts = new int[4];
    public bool Dead;
    /// <summary>The first hole in the walls, where whoever's inside comes out.</summary>
    public (int X, int Y)? Breach;
    public int Cool;
    internal int HitPosts, HitDamage, LastHitBy = -1;
    public bool Contains(float x, float y) => x >= X && x < X + W && y >= Y && y < Y + H;
}

/// <summary>A building on its way down: first it wobbles (time to get clear), then it falls.</summary>
public sealed class Fall
{
    public Building Building = null!;
    public int Dx, Dy, T, By = -1;
    public float Length;
    public bool Wobbling => T < Yard.WobbleTicks;

    /// <summary>The ground it covers at a given length, not counting its own footprint.</summary>
    public (int X, int Y, int W, int H) Strip(int length)
    {
        var b = Building;
        if (Dx != 0) return (Dx > 0 ? b.X + b.W : b.X - length, b.Y, length, b.H);
        if (Dy != 0) return (b.X, Dy > 0 ? b.Y + b.H : b.Y - length, b.W, length);
        return (b.X, b.Y, 0, 0);
    }
}

public sealed class Round { public float X, Y, Vx, Vy; public int Life, Owner; public bool Friendly, Shell; }

public sealed class Charge { public float X, Y; public int T, Owner; }

public sealed class Prisoner { public float X, Y; public int Wait; public bool Gone; }

/// <summary>A new buggy on its way down for one player, then parked until they reach it.</summary>
public sealed class Pad { public int Id, T; public float X, Y; public bool Used; }

/// <summary>Spares left in the garage: full armour and charges for whoever drives over it.</summary>
public sealed class Crate { public float X, Y; public bool Used; }
