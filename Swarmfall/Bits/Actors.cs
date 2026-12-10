namespace Swarmfall.Bits;

public enum EnemyState { Formation, Diving, Returning, Free }

/// <summary>A member of the swarm. In formation it sits at its slot (SlotX, SlotY) relative to the swarm.</summary>
public sealed class Enemy
{
    public EnemyKind Kind;
    public int Hp;
    public int SlotX, SlotY;
    public float X, Y;
    public int Flash;
    public EnemyState State;
    public int DiveSteps;
    public int DiveDirection;      // +1 diving down the screen, -1 up.
    public float TargetX;
    public float Vx, Vy;           // Free movers (minis split from a splitter).
    public bool Dead;

    public float CentreX => X + 2.5f;
    public float CentreY => Y + 2;
    public bool Contains(float x, float y) => x >= X - 0.5f && x <= X + 5 && y >= Y - 1 && y <= Y + 4;

    public static int HpOf(EnemyKind kind) => kind == EnemyKind.Shellback ? 2 : 1;

    public static int PointsOf(EnemyKind kind) => kind switch
    {
        EnemyKind.Drone => 10,
        EnemyKind.Shellback => 30,
        EnemyKind.Splitter => 25,
        EnemyKind.Diver => 50,
        EnemyKind.Bomber => 40,
        _ => 5,
    };
}

public sealed class Shot
{
    public float X, Y, Vx, Vy;
    public int Owner;              // 0 or 1 for a player's shot, -1 for the swarm's.
    public bool Bomb;              // A slow bomb that bursts into a ring of shots.
    public bool Pierce;            // Passes through enemies.
    public int Age;
    public bool Dead;
}

public enum PowerKind { Spread, Pierce, Twin, Patch, Life }

public sealed class Capsule
{
    public float X, Y;
    public int Owner;
    public PowerKind Kind;
    public bool Dead;
}

public sealed class Courier
{
    public float X, Y, Vx;
    public int Points;
}

/// <summary>One player's ship, its controls, its power-ups and its share of the score.</summary>
public sealed class Ship
{
    public const int Width = 5;

    public int Id;
    public float X;
    public int Y;
    public int Facing;              // -1 fires up the screen (player 1), +1 down (player 2).
    public int Lives = 3;
    public int Score;
    public int DeadSteps;           // Exploded; back after this many steps.
    public int Invulnerable;
    public bool Out;                // No lives left (or downed, in co-op).
    public int ReviveKills;
    public int FireCool;
    public int Nova;                // Kills towards the nova bomb.
    public int ShieldSteps, ShieldCool;
    public int Spread, Pierce, Twin;
    public int Combo, ComboSteps;
    public bool HitThisWave;
    public int HeldSteps, HeldDirection;

    // Controls: held state and presses waiting for the next step.
    public bool Left, Right, FireHeld;
    public bool BlueWas = true, RedWas = true;
    public bool PendingNova, PendingShield;
    public (bool Red, bool Green, bool Blue)? LightsShown;
    public int LightsWrittenAt = int.MinValue;

    public const int NovaCharge = 12;
    public bool Alive => !Out && DeadSteps == 0;
    public float CentreX => X + 2;
    public float CentreY => Y + 1;
    public bool HasTwin => Twin > 0;
    public float PodX => X + 7 <= 61 ? X + 7 : X - 4;
}
