namespace Emberhold.Bits;

public enum HeroKind { Hild, Corwen }
public enum Act { Idle, Walk, Atk, Jump, Dash, Hurt, Down, Dead, Cast }
public enum FoeKind { Grunt, Spear, Rider, Slinger, Imp, Leech, Kilnwarden, GaleSister, MireMother }
public enum FoeAct { Walk, Idle, Wind, Strike, Hurt, Down, Die, Flee, CWind, Charge, Slam, Rise, Hover, Dive, Land, Fan, Sink, Under, Emerge, Spawn }
public enum MountKind { Tusker, Scorchtail }
public enum MountAct { Idle, Wind, Atk }
public enum ItemKind { Ember, Meat }
public enum HazKind { Shock, Stone, Feather }

/// <summary>One player's controls, as held this tick.</summary>
public record struct Pad(bool L, bool R, bool U, bool D, bool A, bool J, bool M)
{
    public static Pad Edges(Pad now, Pad was) => new(now.L && !was.L, now.R && !was.R, now.U && !was.U, now.D && !was.D, now.A && !was.A, now.J && !was.J, now.M && !was.M);
}

public sealed record HeroSpec(string Name, int Hp, float Speed, float ZSpeed, Art.Weapon Weapon, bool Shield, bool Ring, (int Dmg, int Range, int Wind, int Active, int Rec, bool Kd)[] Combo, int Bar);

public abstract class Body
{
    public int Id;
    public float X, Z, Y, Vx, Vy;
    public int Face = 1, Flash;
}

public sealed class Hero : Body
{
    public int Seat;
    public HeroKind Kind;
    public Act St;
    public int T, Hp, Lives = 3, Embers = 2, Inv = 60, Ci, Cw, DashCd, TapDir, TapT = -99, Score;
    public float Vz;
    public bool Queued, Air;
    public Mount? Ride;
    public readonly HashSet<int> Hit = new();
    public Pad In, Was;
    /// <summary>Lights last written to this player's buttons, and when.</summary>
    public (bool Red, bool Green, bool Blue) LightsShown;
    public int LightsAt = -999;
    public bool Alive => St != Act.Dead;
    public bool Targetable => St != Act.Dead && !(St == Act.Down && Hp <= 0);
}

public sealed class Foe : Body
{
    public FoeKind Kind;
    public FoeAct St = FoeAct.Walk;
    public int T, Hp, MaxHp, Stag;
    public float Cd, Hang, Zo, Tx, Tz;
    public bool In, Half, Gone;
    public Mount? Ride;
    public readonly HashSet<int> Hit = new();
    public bool Boss => Kind is FoeKind.Kilnwarden or FoeKind.GaleSister or FoeKind.MireMother;
}

public sealed class Mount : Body
{
    public MountKind Kind;
    public MountAct St;
    public int T;
    public bool In, Moving;
    public Body? Rider;
    public readonly HashSet<int> Hit = new();
}

public sealed class Item
{
    public ItemKind Kind;
    public float X, Z, Y, Vy;
    public int T = 600;
}

public sealed class Haz
{
    public HazKind Kind;
    public float X, Z, Y, Vx, Vz;
    public int T, Dmg;
    public bool Kd;
    public readonly HashSet<int> Hit = new();
}

public sealed class Spark
{
    public float X, Z, Y, Vx, Vy, Gr;
    public int T, C;
    public bool Glow;
}
