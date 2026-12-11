namespace Breachline.Bits;

public enum FieldMode { Solo, Coop, Versus }

/// <summary>What fills one pixel of the map. Water stops feet but not bullets; a bridge is open ground.</summary>
public enum Cell : byte { Open, Water, Bridge, Tree, Rock, Bag, Bunker, Cage, Drum, Gate }

/// <summary>One seat's controls for a tick, already turned into screen directions.</summary>
public struct SoldierInput
{
    public int Dx, Dy;
    /// <summary>Red held: fire, and keep facing the same way while moving.</summary>
    public bool Fire;
    /// <summary>Green, a fresh press: throw a grenade.</summary>
    public bool Grenade;
    /// <summary>Blue, a fresh press: board or leave the half-track, or fire a flare at night.</summary>
    public bool Action;
}

public enum FxKind
{
    Shot, EnemyShot, Throw, Boom, BigBoom, Kill, Down, Revived, LifeLost, Out, Freed, Pickup, Armour,
    ExtraLife, Board, Bail, Shell, Crush, Flare, PortDown, GateOpen, GunHit, GunDown, Splash, BunkerDown, Ricochet, VehicleHit, Burning,
}

public readonly record struct Fx(FxKind Kind, float X, float Y, int Owner = -1, int Value = 0);

public sealed class Soldier
{
    public int Id;
    public float X, Y;
    /// <summary>Facing, one of the eight stick directions.</summary>
    public int Fx = 1, Fy;
    public int Lives = 3, Grenades = 5, Score, Kills, NextLife = 10000;
    public int Cool, GrenadeCool, FlareCool, Inv, Spread, Armour;
    /// <summary>Ticks left lying down: waiting for a revive in co-op, or to respawn in Firefight.</summary>
    public int Down;
    public int Revive;
    public bool Out;
    public bool Firing;
    public Vehicle? Riding;
    public bool Standing => !Out && Down == 0;
    public bool OnFoot => Standing && Riding == null;
}

public enum EnemyKind { Rifle, Grenadier, Sniper, Mortar, Jeep }

public sealed class Enemy
{
    public EnemyKind Kind;
    public float X, Y, Fx = -1, Fy, Keep, Vy;
    public int Hp = 1, Cool, Flash, Side = 1, Age;
    /// <summary>A sniper is aiming: its laser shows, and blinks faster just before it fires.</summary>
    public bool Aiming;
}

public sealed class Bullet
{
    public float X, Y, Vx, Vy;
    public int Life;
    /// <summary>The soldier who fired it, or -1 for the enemy.</summary>
    public int Owner;
}

public enum LobKind { Grenade, EnemyGrenade, Mortar, Flare }

/// <summary>Anything thrown in an arc: it flies over walls and lands where it was aimed.</summary>
public sealed class Lob
{
    public LobKind Kind;
    public float X0, Y0, X1, Y1;
    public int T, Dur, Owner;
    public float K => (float)T / Dur;
    public float X => X0 + (X1 - X0) * K;
    public float Y => Y0 + (Y1 - Y0) * K;
    /// <summary>Height above the ground, 0..1, for the shadow.</summary>
    public float Z => MathF.Sin(K * MathF.PI);
}

public sealed class Shell
{
    public float X, Y, Vx, Vy;
    public int Life, Owner;
}

public sealed class Flare { public float X, Y; public int Life; }

public sealed class Pow { public float X, Y; public int Life; }

public sealed class Tree { public int X, Y, R; }

public sealed class Bag { public int X, Y, W, H; public bool Alive = true; }

public sealed class River { public int X, W, B; }

public sealed class Bunker
{
    public int X, Y;
    public bool Top, Alive = true;
    public int Cool;
}

public sealed class Cage { public int X, Y; public bool Open; }

public sealed class Drum { public int X, Y; public bool Alive = true; }

public sealed class Block { public int X, Y, W, H; }

public sealed class Vehicle
{
    public float X, Y, Turret, Track;
    public float Fuel = 1;
    public int Burn, Cool, GunCool, Hit, Flash;
    public int Driver = -1, Gunner = -1;
    public bool Dead;
    public const int HalfW = 4, HalfH = 3;
}

public sealed class Port { public int X, Y, Hp = 10, Cool, Flash; public bool Alive => Hp > 0; }

/// <summary>Iron Gate's wall: four gun ports, then the gate opens and the gate gun inside can be hurt.</summary>
public sealed class Gate
{
    public int X;
    public readonly List<Port> Ports = new();
    public bool Open;
    public int GunX, GunY, GunHp = 40, GunCool = 90, SpawnCool = 200, GunFlash;
    public bool GunDead => GunHp <= 0;
}

public sealed class Crate { public int X, Y, Cool; }
