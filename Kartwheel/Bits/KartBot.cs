namespace Kartwheel.Bits;

/// <summary>
/// The computer driver. On a course it aims at a point on its own line a little way ahead, lifts for
/// sharp bends (much earlier on ice), dodges the tide and uses items when they'd work. In the battle
/// bowl it hunts the nearest rival, grabs crates when it has nothing, and keeps off the walls.
/// The sim's pilots use it too, through the controller, to stand in for people.
/// </summary>
public sealed class KartBot
{
    private readonly Race race;
    private readonly Random rng;

    public KartBot(Race race, Random rng)
    {
        this.race = race;
        this.rng = rng;
    }

    public KartInput Decide(Kart k) => race.Track.Arena ? Battle(k) : Course(k);

    private KartInput Course(Kart k)
    {
        var t = race.Track;
        var look = (int)MathF.Round(8 + Math.Max(0, k.Speed) * 10);
        var j = (k.Idx + look) % t.N;
        var lane = Math.Clamp(k.Lane, -t.HalfWidth * .55f, t.HalfWidth * .55f);
        // The shortcut when the tide is out (people have to learn it; computers know it).
        var (tx, ty) = t.Side(j, lane);
        if (t.ShortcutLine is { } sc && !race.TideIn && !race.TideComing && k.Id % 2 == 0)
        {
            var dStart = (sc.X1 - k.X) * (sc.X1 - k.X) + (sc.Y1 - k.Y) * (sc.Y1 - k.Y);
            var onIt = t.SurfaceAt(k.X, k.Y) == Surface.Shortcut;
            if (dStart < 400 || onIt) (tx, ty) = (sc.X2, sc.Y2);
        }
        var d = Track.Wrap(MathF.Atan2(ty - k.Y, tx - k.X) - k.Ang);
        if (rng.NextDouble() < .004) k.Lane = ((float)rng.NextDouble() - .5f) * t.HalfWidth;
        if (k.Dark > 0) d += ((float)rng.NextDouble() - .5f) * .3f;

        // Lift for bends: how hard depends on grip.
        var bend = Math.Max(t.Bend(k.Idx, 14), t.Bend((k.Idx + 8) % t.N, 14));
        var limit = t.Def.Ice ? 1.25f - bend * .55f : 1.3f - bend * .3f;
        var gas = k.Speed < Math.Max(.55f, limit) * race.SpeedScale || k.Boost > 0;
        var brake = t.Def.Ice && k.Speed > (limit + .15f) * race.SpeedScale;

        return new KartInput { Steer = Math.Clamp(d * 4, -1, 1), Gas = gas, Brake = brake, Item = WantsItem(k, d) };
    }

    private bool WantsItem(Kart k, float heading)
    {
        if (k.Item == ItemKind.None || k.Roll > 0)
        {
            if (race.Kind == RaceKind.TimeTrial) return k.Turbos > 0 && Math.Abs(heading) < .05f && race.Track.Bend(k.Idx, 30) < .3f && race.Tick % 200 == 0;
            return false;
        }
        k.AiTicks++;
        if (k.AiTicks < 30) return false;
        float c = MathF.Cos(k.Ang), s = MathF.Sin(k.Ang);
        bool Near(Func<float, float, bool> f) => race.Karts.Any(o =>
        {
            if (o == k || o.Out) return false;
            float dx = o.X - k.X, dy = o.Y - k.Y;
            return f(dx * c + dy * s, -dx * s + dy * c);
        });
        return k.Item switch
        {
            ItemKind.Turbo => Math.Abs(heading) < .12f,
            ItemKind.Fizz => Near((f, l) => f is > 3 and < 38 && Math.Abs(l) < 2.5f),
            ItemKind.Slick => Near((f, l) => f is < -2 and > -20 && Math.Abs(l) < 4),
            ItemKind.Shield => Near((f, l) => f is < 0 and > -40) || k.AiTicks > 200,
            ItemKind.Wasp or ItemKind.Magnet => race.Ahead(k) != null,
            _ => true,
        } || k.AiTicks > 500;
    }

    private KartInput Battle(Kart k)
    {
        var target = race.Ahead(k);
        float gx = 256, gy = 256;
        if (target != null)
        {
            gx = target.X + MathF.Cos(target.MoveAng) * target.Speed * 12;
            gy = target.Y + MathF.Sin(target.MoveAng) * target.Speed * 12;
        }
        var crate = race.Crates.Where(c => c.Off == 0).OrderBy(c => (c.X - k.X) * (c.X - k.X) + (c.Y - k.Y) * (c.Y - k.Y)).FirstOrDefault();
        if (k.Item == ItemKind.None && k.Roll == 0 && crate != null) (gx, gy) = (crate.X, crate.Y);
        var d = Track.Wrap(MathF.Atan2(gy - k.Y, gx - k.X) - k.Ang);

        // A wall (or pillar) dead ahead: turn toward the middle of the bowl.
        float px = k.X + MathF.Cos(k.Ang) * 9, py = k.Y + MathF.Sin(k.Ang) * 9;
        if (race.Track.SurfaceAt(px, py) == Surface.Wall)
        {
            var toMid = Track.Wrap(MathF.Atan2(256 - k.Y, 256 - k.X) - k.Ang);
            d = toMid == 0 ? 1 : toMid;
        }
        var stuck = k.Speed < .05f && race.Tick % 120 < 30;
        var item = false;
        if (k.Item != ItemKind.None && k.Roll == 0 && target != null)
        {
            k.AiTicks++;
            var aim = Math.Abs(Track.Wrap(MathF.Atan2(target.Y - k.Y, target.X - k.X) - k.Ang));
            var dist = MathF.Sqrt((target.X - k.X) * (target.X - k.X) + (target.Y - k.Y) * (target.Y - k.Y));
            item = k.Item switch
            {
                ItemKind.Fizz => aim < .25f && dist < 70,
                ItemKind.Slick => aim > 2.5f && dist < 15,
                ItemKind.Turbo => aim < .2f,
                _ => true,
            } || k.AiTicks > 400;
        }
        return new KartInput { Steer = Math.Clamp(d * 3, -1, 1), Gas = !stuck, Brake = stuck, Item = item };
    }
}
