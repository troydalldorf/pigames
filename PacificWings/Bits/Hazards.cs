namespace PacificWings.Bits;

internal enum HazardKind { Flak, Lava, Spout }

/// <summary>
/// Things that hurt a plane at one height only. Flak bursts at height after a short warning.
/// A lava bomb arcs up from the volcano and lands where its growing shadow is: it catches a high
/// plane at the top of the arc and a low plane at impact. A waterspout wanders the wavetop.
/// </summary>
internal sealed class Hazard
{
    public HazardKind Kind { get; init; }
    public float X, Y;
    // Lava: launch point, landing point and progress 0..1.
    public float FromX, FromY, ToX, ToY, Progress;
    public int Age;
    public bool Done;

    public const int FlakFuse = 14;
    public const int LavaSteps = 64;

    /// <summary>Where a lava bomb is drawn now: along the ground track, lifted by its arc.</summary>
    public (float X, float Y) LavaBall
    {
        get
        {
            var gx = FromX + (ToX - FromX) * Progress;
            var gy = FromY + (ToY - FromY) * Progress;
            return (gx, gy - MathF.Sin(MathF.PI * Progress) * 14);
        }
    }

    public bool AtApex => Kind == HazardKind.Lava && MathF.Abs(Progress - 0.55f) < 0.07f;

    /// <summary>Moves it on one step; scroll is the map's movement this step (0, or ±1 every other step).</summary>
    public void Update(float scroll)
    {
        Age++;
        switch (Kind)
        {
            case HazardKind.Flak:
                if (Age > FlakFuse + 6) Done = true;
                break;
            case HazardKind.Lava:
                Progress += 1f / LavaSteps;
                FromY += scroll;
                ToY += scroll;
                if (Progress >= 1) Done = true;
                break;
            case HazardKind.Spout:
                Y += scroll;
                X += MathF.Sin(Age / 30f) * 0.4f;
                if (Y > 72) Done = true;
                break;
        }
    }

    /// <summary>Does it hurt the player this step?</summary>
    public bool Hurts(Player p)
    {
        switch (Kind)
        {
            case HazardKind.Flak:
                return Age == FlakFuse && p.High && Near(p, X, Y, 5);
            case HazardKind.Lava:
                if (AtApex && p.High)
                {
                    var (bx, by) = LavaBall;
                    return Near(p, bx, by, 3.5f);
                }
                return Progress >= 1 && !p.High && Near(p, ToX, ToY, 4);
            default:
                return !p.High && Near(p, X, Y, 3.5f);
        }
    }

    private static bool Near(Player p, float x, float y, float r) => MathF.Abs(p.X - x) < r && MathF.Abs(p.Y - y) < r;
}

/// <summary>A torpedo running along the water, or a bomb falling onto land.</summary>
internal sealed class Ordnance
{
    public float X, Y, Vy;
    public bool Bomb;
    public int Age;
    public bool Done;

    public const int BombFall = 12;

    public void Update()
    {
        Age++;
        if (Bomb)
        {
            Y += 0.5f; // stays put on the ground as the map scrolls
            if (Age >= BombFall) Done = true;
        }
        else
        {
            Y += Vy;
            if (Y < 4 || Y > 68) Done = true;
        }
    }
}
