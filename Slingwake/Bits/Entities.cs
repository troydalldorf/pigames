namespace Slingwake.Bits;

/// <summary>Everything in the arena that isn't a ship. Colour on the panel says which.</summary>
public enum Kind
{
    /// <summary>Small, quick, comes in packs; one bolt.</summary>
    Drone,
    /// <summary>Blinks, then charges in a straight line; shreds itself on a wall.</summary>
    Lancer,
    /// <summary>Heavy, shielded at the front; shoot it from behind or use it as a wrecking ball.</summary>
    Bulwark,
    /// <summary>Arms when a ship comes close. Flung, it goes off on whatever it hits.</summary>
    Mine,
    /// <summary>Hull plate: indestructible, flingable, cover in the duel.</summary>
    Junk,
    /// <summary>Hooks a ship and drags it toward the wall.</summary>
    Reeler,
    /// <summary>A fixed anchor post: hook it to swing yourself round.</summary>
    Post,
    /// <summary>Tug's heavy ball.</summary>
    Core,
    /// <summary>One of the Twins.</summary>
    Hunter,
}

/// <summary>Something with position, velocity and weight that a rope can pull on.</summary>
public abstract class Body
{
    public float X, Y, Vx, Vy, R = 1.5f;
    /// <summary>1 / mass; 0 for a fixed post.</summary>
    public float InvMass = 1;
    /// <summary>Ticks left as a thrown weapon, and who threw it (-1: nobody).</summary>
    public int Flung, FlungBy = -1;
    /// <summary>The last player whose rope or throw moved it, and when: credit for a wall shred.</summary>
    public int TouchBy = -1, TouchAt = -10000;

    public float Speed => MathF.Sqrt(Vx * Vx + Vy * Vy);
}

/// <summary>One tick's controls for a ship, already edge-detected.</summary>
public struct ShipInput
{
    /// <summary>-1 anticlockwise, 1 clockwise, held.</summary>
    public int Turn;
    public bool Thrust, Reel;
    /// <summary>Green: held, and freshly pressed (a fresh press while holding something lashes).</summary>
    public bool Fire, FirePressed;
    /// <summary>Blue, held. Pressing grabs (or cuts a rope that holds you), letting go flings.</summary>
    public bool Hook;
    /// <summary>Red: overload.</summary>
    public bool Overload;
}

public enum Upgrade { LongRope, FastReel, Magnet, ShieldPlus, GunPlus }

public sealed class Ship : Body
{
    public int Id;
    /// <summary>0..15, sixteenths of a turn clockwise from pointing right (12 points up the screen).</summary>
    public int Heading;
    public int Dead, Inv, Cool, TurnHold, Overspeed, Cut;
    /// <summary>Co-op: ticks left as an escape pod your partner can reel in.</summary>
    public int Pod;
    public int Scrap, Heat = 1, HeatAt = -1000;
    public int Shield, ShieldMax = 1, HurtAt = -10000;
    public bool Thrusting, Reeling, Out, HookHeld;
    public int Score, Kills, Lives;
    public int NextLifeAt = Arena.ExtraLifeEvery;
    public float HomeX, HomeY;
    public int HomeHeading;
    public readonly HashSet<Upgrade> Upgrades = new();

    public bool Alive => Dead == 0 && Pod == 0 && !Out;
    public bool OverloadReady => Scrap >= Arena.ScrapFull;
    public float Angle => Heading * MathF.PI / 8;
    public float RopeMax => Upgrades.Contains(Upgrade.LongRope) ? Arena.RopeMax + 4 : Arena.RopeMax;
    public float HookRange => Upgrades.Contains(Upgrade.LongRope) ? Arena.HookRange + 6 : Arena.HookRange;
    public float ReelRate => Upgrades.Contains(Upgrade.FastReel) ? Arena.ReelRate * 2 : Arena.ReelRate;
    public float MagnetR => Upgrades.Contains(Upgrade.Magnet) ? 16 : 9;
    public int MaxShots => Upgrades.Contains(Upgrade.GunPlus) ? 5 : Arena.MaxShots;
    public int FireCool => Upgrades.Contains(Upgrade.GunPlus) ? 11 : Arena.FireCool;
}

public sealed class Thing : Body
{
    public Kind Kind;
    public int Hp, Flash, T, Arm, Dash, Spawn, Born;
    public float Angle, Aim, Spin;
    public bool Dead;
    /// <summary>Hot Mine's mine: on a fuse, never goes off on contact.</summary>
    public bool Hot;
    /// <summary>A Reeler's cooldown before it can hook again.</summary>
    public int Reload;

    /// <summary>Spawning things are shown as a converging ring and can't touch or be touched.</summary>
    public bool Active => !Dead && Spawn == 0;
    public bool IsFoe => Kind is Kind.Drone or Kind.Lancer or Kind.Bulwark or Kind.Reeler or Kind.Hunter;
    /// <summary>Small foes a taut rope can cut through.</summary>
    public bool Cuttable => Kind is Kind.Drone or Kind.Lancer or Kind.Reeler;
    public bool Hookable => Active && Kind != Kind.Hunter;
}

public enum RopeKind
{
    /// <summary>A player's tether, held on Blue.</summary>
    Tether,
    /// <summary>Ties two things together for a while.</summary>
    Lash,
    /// <summary>A Reeler's line on a ship.</summary>
    Reeler,
}

public sealed class Rope
{
    public Body A = null!, B = null!;
    public float Len;
    public RopeKind Kind;
    /// <summary>The player who made it, or -1 (a Reeler's).</summary>
    public int Owner = -1;
    /// <summary>Lash and Reeler ropes run out; a tether lasts while Blue is held.</summary>
    public int Ticks = int.MaxValue;
    /// <summary>A Reeler's line breaks after this many bolts.</summary>
    public int Hp = 2;
    /// <summary>The far end is moving fast enough to kill if let go.</summary>
    public bool Hot;
    public bool Gone;

    public bool Taut => Arena.Dist(A.X, A.Y, B.X, B.Y) >= Len * 0.92f;
}

public enum HookKind { Tether, Lash, Reeler }

/// <summary>A hook in flight: it latches onto the first thing it meets.</summary>
public sealed class Hook
{
    public float X, Y, Vx, Vy;
    public int Ticks;
    public HookKind Kind;
    public Body From = null!;
    public int Owner = -1;
    /// <summary>A lash hook: the thing the new rope will tie to whatever the hook catches.</summary>
    public Thing? Tie;
    /// <summary>A Reeler's hook aims only at ships.</summary>
    public bool Gone;
}

public sealed class Shot
{
    public float X, Y, Vx, Vy, Px, Py;
    public int Life, Owner;
}

public sealed class Scrap
{
    public float X, Y, Vx, Vy;
    public int Life;
}

/// <summary>An expanding ring that wrecks what it crosses: a mine, an overload, a boss's death.</summary>
public sealed class Blast
{
    public float X, Y, R, Max, Grow = 0.55f;
    /// <summary>The player it belongs to (their kills, and it spares them), or -1.</summary>
    public int Owner = -1;
    public readonly HashSet<object> Hit = new();
}

public sealed class Orb
{
    public float X, Y, Vx, Vy;
    public int Life;
}

/// <summary>Ember reach's boss: a hulk that bolts bounce off. Throw its own mines into its three vents.</summary>
public sealed class Anchor
{
    public const float Rx = 12, Ry = 6, VentR = 2.4f, CoreR = 3;
    public float X = 32, Y = 11;
    public int T;
    public int[] Vents = new int[3];
    public int Core, CoreMax;
    public int[] Flash = new int[4];
    public bool Open => Vents.All(v => v <= 0);
    public (float X, float Y) Vent(int i) => (X - 9 + i * 9, Y + 5);
}

/// <summary>Veil drift's boss: two hunters joined by a beam. Swing something through the beam to break it.</summary>
public sealed class Twins
{
    public Thing A = null!, B = null!;
    public float Cx = 32, Cy = 28, Spin, Sep = 20;
    public int Down, T;
    public bool Linked => Down == 0 && !A.Dead && !B.Dead;
}

/// <summary>Ion storm's boss: a gravity hulk. Feed it mines until it bursts.</summary>
public sealed class Maw
{
    public const float MouthR = 4.5f;
    public float X = 32, Y = 30;
    public int Hp, HpMax, Flash, T;
}

public struct Cloud
{
    public float X, Y, R, Vx, Vy;
}
