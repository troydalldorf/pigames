namespace Brinepop;

// Shelf coordinates are inclusive. Each shelf has a two-pixel lip, solid on landing
// for both seats. A signed patrol face puts a crab on its top (+1) or underside (-1).
internal readonly record struct Shelf(int Left, int Y, int Right, int PatrolFace = 0);

// The floor and ceiling both open between Gap.Left and Gap.Right: fall out of one, drop in through the other.
internal readonly record struct Gap(int Left, int Right)
{
    // Centre columns where an axolotl's whole body fits through.
    internal bool Fits(float x) => x >= Left + 2 && x <= Right - 2;
}

internal sealed record Grotto(string Name, Gap Gap, Shelf[] Shelves)
{
    internal const int Ceiling = 5, Floor = 58;
    // An axolotl's centre past these is inside the floor or ceiling, so only the gap is open.
    internal const int Top = Ceiling + 4, Bottom = Floor - 4;
    // Centre heights past which it has left the screen and comes back on the far side.
    internal const int WrapAbove = -4, WrapBelow = 67;

    internal static readonly Grotto[] Rooms =
    {
        new("HANDOFF", new Gap(27, 36), new Shelf[] {
            new(0, 46, 20), new(13, 36, 35, 1), new(29, 25, 50), new(43, 15, 63)
        }),
        new("SWITCHBACKS", new Gap(28, 37), new Shelf[] {
            new(42, 47, 63), new(22, 36, 48, 1), new(5, 26, 28, -1), new(0, 16, 16)
        }),
        new("CROSSING", new Gap(27, 36), new Shelf[] {
            new(0, 47, 18, 1), new(43, 47, 63), new(12, 36, 27),
            new(36, 36, 51, -1), new(18, 25, 36, 1), new(42, 15, 63)
        })
    };
}

internal sealed class Axolotl
{
    internal Axolotl(int gravity) { Gravity = gravity; Respawn(); }
    internal readonly int Gravity;
    internal float X, Y, SpeedY;
    internal int Facing, Walk, Protection, Cooldown;
    internal bool Grounded;
    internal bool Jump, Blow;
    internal Core.Buttons Held;
    internal (bool Green, bool Blue)? Lamps;
    internal int RefreshLampsAt;

    internal bool HoldingJump => (Held & Core.Buttons.Green) != 0;

    internal void Respawn()
    {
        X = Gravity > 0 ? 7 : 56;
        Y = Gravity > 0 ? Grotto.Bottom : Grotto.Top;
        Facing = Gravity;
        SpeedY = 0;
        Grounded = true;
        Protection = 30;
        Cooldown = 0;
        Jump = Blow = false;
    }
}

internal sealed class Crab
{
    internal Crab(Shelf home) { Home = home; Reset(); }
    internal readonly Shelf Home;
    internal float X;
    internal int Y => Home.PatrolFace > 0 ? Home.Y - 3 : Home.Y + 4;
    internal int Direction;
    internal bool Trapped;
    internal void Reset()
    {
        X = (Home.Left + Home.Right) / 2f;
        Direction = Home.PatrolFace;
        Trapped = false;
    }
}

// One run of pops set off by a single touch. Each crab it frees is worth double the last.
internal sealed class Chain
{
    internal Chain(Axolotl popper) { Popper = popper; }
    internal readonly Axolotl Popper;
    internal int Crabs;
}

internal sealed class Bubble
{
    // Ticks a fresh bubble flies sideways before it starts to float.
    internal const int ShotTicks = 14;
    // An empty bubble lasts this long, a crab stays caught this long.
    internal const int EmptyLife = 180, HoldTicks = 150;

    internal Bubble(Axolotl owner)
    {
        Owner = owner;
        Direction = owner.Facing;
        X = Math.Clamp(owner.X + 5 * Direction, 3, 60);
        Y = owner.Y;
    }
    internal readonly Axolotl Owner;
    internal readonly int Direction;
    internal float X, Y;
    internal int Age, TrappedTicks, Flash;
    internal bool ClearedShooter;
    internal Crab? Catch;
    // Ticks until this bubble bursts as part of a chain, or -1 while it is whole.
    internal int PopIn = -1;
    internal Chain? Chain;

    internal bool Floating => Catch != null || Age > ShotTicks;
    internal bool Expiring => Catch != null ? TrappedTicks >= HoldTicks - 30 : Age >= EmptyLife - 30;
}

internal sealed class Pearl
{
    internal Pearl(float x, float y, int value) { X = x; Y = y; Value = value; }
    internal const int Life = 150;
    internal readonly float X, Y;
    internal readonly int Value;
    internal int Age;
}
