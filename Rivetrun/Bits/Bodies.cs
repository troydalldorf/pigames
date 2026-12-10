using System.Drawing;

namespace Rivetrun.Bits;

/// <summary>Anything that moves through the tiles with a box: Nib and the foes.</summary>
public class Body
{
    public float X, Y, Vx, Vy;
    public int W, H;
    public bool Ground;
    public byte GroundTile;
}

public enum Weapon { Rivet, Spread, Bounce }

/// <summary>Nib, the otter mechanic. The box is 4 wide and 6 tall; the sprite is 5 wide with the tail behind.</summary>
public sealed class Nib : Body
{
    public const int StartHearts = 3;
    public int Face = 1, Coyote, Buffer, DashT, DashCd, Inv, Hearts = StartHearts, FireCd, Ammo, SpringT;
    public float Od, Anim;
    public bool Over;
    public Weapon Weapon = Weapon.Rivet;
    public readonly List<(float X, float Y, int Face)> Trail = new();

    // Controls, as read this frame.
    public bool Left, Right, Up, Fire, JumpHeld, JumpPressed, DashPressed;
    public bool GreenWas, RedWas;
    public (bool Red, bool Green, bool Blue) LightsShown;
    public int LightsWrittenAt = -999;

    public Nib() { W = 4; H = 6; }
}

public sealed class Foe : Body
{
    public FoeKind Kind;
    public int Hp, Cd = 60, T, Hurt, Face = -1;
    public float Base;
    public bool Alive = true, Active;
}

public sealed class Shot
{
    public float X, Y, Vx, Vy;
    public Weapon Kind;
    public int Life, Bounces;
    public bool Pierce;
    public List<Foe>? Hit;
}

public sealed class Pellet
{
    public float X, Y, Vx, Vy;
    public int Life;
}

public sealed class Spark
{
    public float X, Y, Vx, Vy, Grav;
    public int Life, Max;
    public Color C;
}
