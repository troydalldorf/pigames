namespace Shatterbelt.Bits;

/// <summary>
/// A computer pilot, for the sim and for testing the modes. It leads its shots at the nearest rock
/// (or the rival, in the duel), scoops ore when it's safe, blinks out of collisions, fires the
/// breaker when crowded and keeps out of the well. <paramref name="blunderRate"/> makes it hesitate
/// now and then, like a person.
/// </summary>
public sealed class Bot
{
    private readonly Random random;
    private readonly float blunderRate;
    private int dither, wobble, wobbleTicks;

    public Bot(Random random, float blunderRate = 0)
    {
        this.random = random;
        this.blunderRate = blunderRate;
    }

    public ShipInput Decide(Field f, int id)
    {
        var s = f.Ships[id];
        var input = new ShipInput();
        if (!s.Alive) return input;
        if (dither > 0)
        {
            dither--;
            return input;
        }
        if (blunderRate > 0 && random.NextDouble() < blunderRate / 60) dither = 10 + random.Next(30);

        // The target: the nearest rock, the mother rock's core, or the rival.
        float tx = 0, ty = 0, tvx = 0, tvy = 0, best = float.MaxValue;
        var have = false;
        if (f.Mode == FieldMode.Duel)
        {
            var rival = f.Ships[1 - id];
            if (rival.Alive && rival.Inv <= 0)
            {
                best = Field.Dist(rival.X, rival.Y, s.X, s.Y) * 0.8f;
                (tx, ty, tvx, tvy, have) = (rival.X, rival.Y, rival.Vx, rival.Vy, true);
            }
        }
        foreach (var r in f.Rocks)
        {
            var d = Field.Dist(r.X, r.Y, s.X, s.Y) - r.R;
            if (d < best) (best, tx, ty, tvx, tvy, have) = (d, r.X, r.Y, r.Vx, r.Vy, true);
        }
        if (f.Mother is { } m)
        {
            var d = Field.Dist(m.X, m.Y, s.X, s.Y) - Mother.ShellOut;
            if (d < best || !have) (best, tx, ty, tvx, tvy, have) = (d, m.X, m.Y, m.Vx, m.Vy, true);
        }

        // Danger: a rock on course to hit within a quarter second or so.
        var danger = false;
        foreach (var r in f.Rocks)
        {
            float dx = Field.Delta(r.X - s.X), dy = Field.Delta(r.Y - s.Y), rvx = r.Vx - s.Vx, rvy = r.Vy - s.Vy;
            for (var t = 0; t < 28 && !danger; t += 4)
                if (MathF.Sqrt((dx + rvx * t) * (dx + rvx * t) + (dy + rvy * t) * (dy + rvy * t)) < r.HitR + 3)
                    danger = true;
            if (danger) break;
        }
        if (danger && s.BlinkCool == 0 && s.Inv <= 0 && random.Next(3) == 0) input.Blink = true;
        var crowd = f.Rocks.Count(r => Field.Dist(r.X, r.Y, s.X, s.Y) < 16);
        if (s.BreakerReady && (crowd >= 3 || danger || (f.Mother != null && best < 10))) input.Breaker = true;

        if (!have) return input;
        var tdx = Field.Delta(tx - s.X);
        var tdy = Field.Delta(ty - s.Y);
        var dist = MathF.Sqrt(tdx * tdx + tdy * tdy);
        var lead = dist / Field.ShotSpeed;
        var want = Heading(tdx + (tvx - s.Vx) * lead, tdy + (tvy - s.Vy) * lead);
        // A fallible pilot's aim drifts a notch now and then, as a person's does.
        if (blunderRate > 0 && --wobbleTicks <= 0)
        {
            wobbleTicks = 15 + random.Next(25);
            wobble = random.NextDouble() < blunderRate * 4 ? random.Next(2) * 2 - 1 : 0;
        }
        want = (want + wobble + 16) % 16;

        // Fly to nearby ore when nothing's close.
        var ore = f.Ores.Where(o => Field.Dist(o.X, o.Y, s.X, s.Y) < 16).OrderBy(o => Field.Dist(o.X, o.Y, s.X, s.Y)).FirstOrDefault();
        var chasing = ore != null && !danger && (s.Ore < Field.OreFull || ore.Gem) && best > 12;
        if (chasing) want = Heading(Field.Delta(ore!.X - s.X), Field.Delta(ore.Y - s.Y));

        // Keep out of the well, and off the mother rock's shell.
        var escape = false;
        if (f.Well && Field.Dist(s.X, s.Y, Field.WellX, Field.WellY) < 13)
        {
            want = Heading(s.X - Field.WellX, s.Y - Field.WellY);
            escape = true;
        }
        if (f.Mother is { } mm && Field.Dist(mm.X, mm.Y, s.X, s.Y) < Mother.ShellOut + 5)
        {
            want = Heading(Field.Delta(s.X - mm.X), Field.Delta(s.Y - mm.Y));
            escape = true;
        }

        var diff = ((want - s.Heading + 24) % 16) - 8;
        input.Turn = Math.Sign(diff);
        var speed = MathF.Sqrt(s.Vx * s.Vx + s.Vy * s.Vy);
        var aligned = Math.Abs(diff) <= 1;
        if (escape && Math.Abs(diff) <= 2) input.Thrust = true;
        else if (aligned && (dist > 26 || chasing) && speed < 0.35f) input.Thrust = true;
        else if (danger && Math.Abs(diff) > 3 && speed < 0.45f) input.Thrust = true;
        if (!chasing && !escape && aligned && dist < 40) input.Fire = true;
        return input;
    }

    private static int Heading(float dx, float dy)
    {
        var h = (int)MathF.Round(MathF.Atan2(dy, dx) / (MathF.PI / 8));
        return (h % 16 + 16) % 16;
    }
}
