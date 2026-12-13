namespace PacificWings.Bits.Movements;

/// <summary>
/// Moves with the sea or the ground (the map scrolls half a pixel a step), with an optional sway
/// and a little speed of its own. Subs, AA nests, searchlights and escort boats use it. A sub also
/// cycles between dived (deep) and surfaced here.
/// </summary>
internal sealed class Drift : IMovementStrategy
{
    private readonly float vy, sway, phase;
    private readonly bool sub;
    private float x, y;
    private int tick;

    public Drift(float x, float y, float vy = 0.5f, float sway = 0, float phase = 0, bool sub = false)
    {
        (this.x, this.y, this.vy, this.sway, this.phase, this.sub) = (x, y, vy, sway, phase, sub);
        StartPosition = new Point(x, y);
    }

    public Point StartPosition { get; }

    public bool Move(Enemy e)
    {
        tick++;
        y += vy;
        e.X = (int)MathF.Round(x + sway * MathF.Sin(tick / 30f + phase));
        e.Y = (int)MathF.Round(y);
        if (sub)
        {
            // Surfaced for 60 of every 170 steps, to fire; dived (torpedo only) the rest.
            var c = (tick + (int)(phase * 40)) % 170;
            var surfaced = c is > 70 and < 130;
            if (surfaced && e.Layer == Layer.Deep) Core.Sounds.Sfx.Play(Core.Sounds.Sfx.Splash, 0.25f, 0.7f);
            e.Layer = surfaced ? Layer.Surface : Layer.Deep;
        }
        if (e.Kind == EnemyKind.Searchlight) e.Angle = 1.05f * MathF.Sin(tick / 38f + phase);
        return y < 74;
    }
}

/// <summary>Crosses the screen sideways at a fixed height: torpedo boats making for the convoy.</summary>
internal sealed class Crossing : IMovementStrategy
{
    private readonly float vx, drift;
    private float x, y;

    public Crossing(bool fromLeft, float y, float speed, float drift = 0.5f)
    {
        x = fromLeft ? -6 : 70;
        this.y = y;
        vx = fromLeft ? speed : -speed;
        this.drift = drift;
        StartPosition = new Point(x, y);
    }

    public Point StartPosition { get; }

    public bool Move(Enemy e)
    {
        x += vx;
        y += drift * 0.2f;
        e.X = (int)MathF.Round(x);
        e.Y = (int)MathF.Round(y);
        return x is > -10 and < 74;
    }
}

/// <summary>A dive bomber: lines up above a friendly ship, dives, bombs it, and climbs away.</summary>
internal sealed class DiveAttack : IMovementStrategy
{
    private float x, y;
    private int tick;
    private bool bombed;

    public DiveAttack(float x) => (this.x, y, StartPosition) = (x, -8, new Point(x, -8));

    public Point StartPosition { get; }

    public bool Move(Enemy e)
    {
        tick++;
        var target = e.Target;
        if (bombed || target == null || target.Sunk)
        {
            y += 1.1f;
            x += MathF.Sin(tick / 10f) * 0.3f;
        }
        else
        {
            float dx = target.X - x, dy = target.Y - 7 - y;
            x += Math.Clamp(dx, -0.6f, 0.6f);
            y += tick < 30 ? 0.6f : Math.Clamp(dy * 0.05f, 0.3f, 1.0f);
            if (MathF.Abs(dy) < 3 && MathF.Abs(dx) < 3)
            {
                bombed = true;
                target.Damage(2, "bomb");
            }
        }
        e.X = (int)MathF.Round(x);
        e.Y = (int)MathF.Round(y);
        return y < 74;
    }
}

/// <summary>A boss that sails or flies in from the top and patrols side to side at <paramref name="hold"/>.</summary>
internal sealed class Patrol : IMovementStrategy
{
    private readonly float hold, width, period, enter;
    private int tick;

    public Patrol(float hold, float width, float period, float enter = 1 / 3f)
    {
        (this.hold, this.width, this.period, this.enter) = (hold, width, period, enter);
        StartPosition = new Point(32, -14);
    }

    public Point StartPosition { get; }

    public bool Move(Enemy e)
    {
        tick++;
        e.Y = (int)MathF.Min(hold, -14 + tick * enter);
        e.X = 32 + (int)(width * MathF.Sin(tick / period));
        return true;
    }
}

/// <summary>Flies in and circles: the storm flying boat in the eye of the typhoon.</summary>
internal sealed class Circle : IMovementStrategy
{
    private readonly float cx, cy, r;
    private int tick;

    public Circle(float cx, float cy, float r) => (this.cx, this.cy, this.r, StartPosition) = (cx, cy, r, new Point(cx, -12));

    public Point StartPosition { get; }

    public bool Move(Enemy e)
    {
        tick++;
        if (tick < 60)
        {
            e.X = (int)cx;
            e.Y = (int)(-12 + (cy - r + 12) * tick / 60f);
            return true;
        }
        var a = (tick - 60) / 70f - MathF.PI / 2;
        e.X = (int)MathF.Round(cx + r * 1.3f * MathF.Cos(a));
        e.Y = (int)MathF.Round(cy + r * MathF.Sin(a));
        return true;
    }
}

/// <summary>Rides on a parent at a fixed offset: turrets on the battleship, lights round the battery.</summary>
internal sealed class Mounted : IMovementStrategy
{
    private readonly Enemy parent;
    private readonly int ox, oy;
    private int tick;
    private readonly float phase;

    public Mounted(Enemy parent, int ox, int oy, float phase = 0)
    {
        (this.parent, this.ox, this.oy, this.phase) = (parent, ox, oy, phase);
        StartPosition = new Point(parent.X + ox, parent.Y + oy);
    }

    public Point StartPosition { get; }

    public bool Move(Enemy e)
    {
        tick++;
        e.X = parent.X + ox;
        e.Y = parent.Y + oy;
        if (e.Kind == EnemyKind.Searchlight) e.Angle = 0.9f * MathF.Sin(tick / 34f + phase);
        return !parent.Gone;
    }
}

/// <summary>Climbs up the screen from behind: pursuers on the run home.</summary>
internal sealed class Climb : IMovementStrategy
{
    private readonly float x0, phase;
    private float y;
    private int tick;

    public Climb(float x, float delay, float phase) => (x0, y, this.phase, StartPosition) = (x, 70 + delay, phase, new Point(x, 70 + delay));

    public Point StartPosition { get; }

    public bool Move(Enemy e)
    {
        tick++;
        y -= 0.95f;
        e.X = (int)MathF.Round(x0 + 9 * MathF.Sin(tick / 16f + phase));
        e.Y = (int)MathF.Round(y);
        return y > -10;
    }
}
