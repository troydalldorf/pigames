namespace Skyspring.Bits;

/// <summary>
/// A computer climber. On the way up it aims for the highest ledge it can still reach from the top of
/// its arc; on the way down, for the nearest ledge below. It throws pebbles at crows overhead, and if
/// nothing is left to land on it flutters, then rockets. With buttons turned off it only steers, which
/// is how the tests show every gap the course builder makes can be crossed with the stick alone.
/// With a blunder rate it now and then leans the wrong way for a moment, like a person.
/// </summary>
public class TowerBot
{
    private readonly Random random;
    private readonly float blunderRate;
    private readonly bool buttons;
    private int blunder, blunderDir;

    public TowerBot(Random random, float blunderRate = 0, bool buttons = true)
    {
        this.random = random;
        this.blunderRate = blunderRate;
        this.buttons = buttons;
    }

    public TowerInput Decide(Tower t)
    {
        var input = new TowerInput();
        if (!t.Flying) return input;
        if (blunder > 0)
        {
            blunder--;
            input.Left = blunderDir < 0;
            input.Right = blunderDir > 0;
            return input;
        }
        if (blunderRate > 0 && random.NextDouble() < blunderRate / 60)
        {
            blunder = 12 + random.Next(16);
            blunderDir = random.Next(2) * 2 - 1;
        }

        // Aim for the highest ledge Pip can still get to before dropping past it; failing that, the one
        // Pip bounced on last (if it's still there), or the nearest below.
        var feet = t.PipY + Tower.PipH;
        Ledge? target = null;
        var targetX = 0f;
        foreach (var l in t.Ledges)
        {
            if (l.Falling || (target != null && l.Y >= target.Y)) continue;
            var ticks = t.Rocket > 0 ? -1 : TicksToReach(t, l.Y);
            if (ticks < 0) continue;
            var x = Predict(t, l, ticks);
            var need = Math.Abs(Offset(t, x + l.W / 2f)) - (l.W + 3) / 2f + 1;
            if (need > Reachable(t, ticks)) continue;
            target = l;
            targetX = x;
        }
        if (target == null && t.LastLedge is { Falling: false } home && home.Y >= feet - 0.5f)
        {
            target = home;
            targetX = Predict(t, home, Math.Max(0, TicksToReach(t, home.Y)));
        }
        if (target == null)
            foreach (var l in t.Ledges)
                if (!l.Falling && l.Y >= feet && (target == null || l.Y < target.Y))
                {
                    target = l;
                    targetX = Predict(t, l, Math.Max(0, TicksToReach(t, l.Y)));
                }

        if (target != null)
        {
            var dx = Offset(t, targetX + target.W / 2f);
            // Coast when the current speed would carry Pip there anyway.
            var coast = Math.Abs(t.Vx) / (1 - Tower.Friction);
            if (dx > 0.8f && !(t.Vx > 0 && coast > dx + 1)) input.Right = true;
            else if (dx < -0.8f && !(t.Vx < 0 && coast > -dx + 1)) input.Left = true;
        }

        if (!buttons) return input;
        foreach (var c in t.CrowList)
            if (!c.Dead && c.Y < t.PipY && c.Y > t.PipY - 40 && t.WrapDistance(c.X + 2.5f, t.PipX + 2) < 3)
                input.Pebble = true;
        if (t.Vy > 0.5f && !t.Ledges.Any(l => !l.Falling && l.Y >= feet && l.Y < t.Cam + Tower.ScreenH))
        {
            if (t.FlutterReady) input.Flutter = true;
            else if (t.Fuel >= Tower.RocketCost) input.Rocket = true;
        }
        return input;
    }

    /// <summary>Ticks until Pip's feet drop past <paramref name="ledgeY"/> on the way down, or -1 if they never get that high.</summary>
    private static int TicksToReach(Tower t, float ledgeY)
    {
        float y = t.PipY + Tower.PipH, vy = t.Vy;
        if (vy > 0 && y > ledgeY) return -1;
        for (var i = 0; i < 120; i++)
        {
            vy = Math.Min(vy + Tower.Gravity, Tower.MaxFall);
            var old = y;
            y += vy;
            if (vy > 0 && old <= ledgeY && y >= ledgeY) return i + 1;
            if (vy > 0 && old > ledgeY) return -1;
        }
        return -1;
    }

    /// <summary>Roughly how far sideways Pip can get in <paramref name="ticks"/>, allowing for turning round.</summary>
    private static float Reachable(Tower t, int ticks) => Math.Max(0, ticks * Tower.MaxVx - 5);

    private static float Offset(Tower t, float x)
    {
        var dx = x - (t.PipX + 2);
        if (dx > t.Width / 2f) dx -= t.Width;
        if (dx < -t.Width / 2f) dx += t.Width;
        return dx;
    }

    private static float Predict(Tower t, Ledge l, int ticks)
    {
        var x = l.X;
        if (l.Kind != LedgeKind.Slider) return x;
        var vx = l.Vx;
        for (var i = 0; i < ticks; i++)
        {
            x += vx;
            if (x < 0 || x + l.W > t.Width)
            {
                vx = -vx;
                x = Math.Clamp(x, 0, t.Width - l.W);
            }
        }
        return x;
    }
}
