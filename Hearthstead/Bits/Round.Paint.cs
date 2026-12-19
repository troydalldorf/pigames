using Core.Sounds;

namespace Hearthstead.Bits;

/// <summary>Paintball: most hits in 90 seconds. Paint sticks to blocks, and the third splat breaks one.</summary>
public sealed partial class Round
{
    private const double ShotSpeed = 21, ShotGravity = 7;

    private void Shoot(Player p, in View v)
    {
        p.Cooldown = p.Computer ? .5 : .24;
        double fx = v.Fx, fy = v.Fy, fz = v.Fz;
        if (Rival(p) is { Safe: <= 0 } q && q.Side == p.Side)
        {
            // Close to lined up: the shot finds the right height, and most of the way round, by itself.
            double dx = q.X - v.X, dy = q.Y - v.Y, dz = q.Z - v.Z, d = Math.Sqrt(dx * dx + dy * dy + dz * dz), flat = Math.Max(.1, Far(dx, dz)), facing = Math.Max(.05, Far(fx, fz));
            if (d < 20 && (dx * fx + dz * fz) / flat / facing > .95)
            {
                var rise = Math.Clamp(dy / d + p.Side * .5 * ShotGravity * d / ShotSpeed / ShotSpeed, -.95, .95);
                var a = Math.Atan2(fx, fz);
                a += Wrap(Math.Atan2(dx, dz) - a) * (p.Computer ? 0 : .6);
                var n = Math.Sqrt(1 - rise * rise);
                (fx, fy, fz) = (Math.Sin(a) * n, rise, Math.Cos(a) * n);
            }
        }
        Shots.Add(new Shot { Owner = p.Id, X = v.X + fx * .3, Y = v.Y + fy * .3 - p.Side * .15, Z = v.Z + fz * .3, Vx = fx * ShotSpeed, Vy = fy * ShotSpeed, Vz = fz * ShotSpeed, Life = 2.5 });
        Sfx.PlayVaried(Sfx.Shoot, p.Computer ? .25f : .45f);
    }

    private void StepShots()
    {
        foreach (var s in Shots)
        {
            s.Life -= Dt;
            for (var k = 0; k < 3 && s.Life > 0; k++)
            {
                const double h = Dt / 3;
                s.Vy -= ShotGravity * (s.Y > World.Core ? 1 : -1) * h;
                double ox = s.X, oy = s.Y;
                s.X += s.Vx * h; s.Y += s.Vy * h; s.Z += s.Vz * h;
                var q = Players[1 - s.Owner];
                if (q.Safe <= 0 && Far(s.X - q.X, s.Z - q.Z) < .5 && Math.Abs(s.Y - q.Y) < 1)
                {
                    s.Life = 0;
                    Players[s.Owner].Points++;
                    (q.Splat, q.Dead, q.Safe) = (1.2, 1.1, 2.4);
                    Burst(q.X, q.Y, q.Z, Colors[s.Owner], 26);
                    Players[s.Owner].Say("SPLAT!", Colors[s.Owner]);
                    Sfx.Play(Sfx.Splash);
                    break;
                }
                int x = (int)Math.Floor(s.X), y = (int)Math.Floor(s.Y), z = (int)Math.Floor(s.Z);
                if (!World.Solid(x, y, z)) continue;
                s.Life = 0;
                var axis = (int)Math.Floor(ox) != x && !World.Solid((int)Math.Floor(ox), y, z) ? 0 : (int)Math.Floor(oy) != y && !World.Solid(x, (int)Math.Floor(oy), z) ? 1 : 2;
                Splat(s, x, y, z, axis, (axis == 0 ? s.Vx : axis == 1 ? s.Vy : s.Vz) < 0);
            }
        }
        Shots.RemoveAll(s => s.Life <= 0);
    }

    private void Splat(Shot s, int x, int y, int z, int axis, bool positive)
    {
        var i = World.At(x, y, z);
        var face = axis * 2 + (positive ? 0 : 1);
        int Mark() => s.Owner + 1 | Random.Next(4) << 2;
        Burst(s.X, s.Y, s.Z, Colors[s.Owner], 6);
        World.Paint[i * 6 + face] = (byte)(Mark() | 16);
        foreach (var d in World.Sides)
        {
            if ((axis == 0 ? d.X : axis == 1 ? d.Y : d.Z) != 0 || Random.NextDouble() < .35 || !World.Solid(x + d.X, y + d.Y, z + d.Z)) continue;
            World.Paint[World.At(x + d.X, y + d.Y, z + d.Z) * 6 + face] = (byte)Mark();
        }
        if (++World.Damage[i] < (World.Cells[i] == Blocks.Leaves ? 1 : 3)) return;
        Burst(x + .5, y + .5, z + .5, Blocks.Average(World.Cells[i]), 8);
        World.Set(i, 0);
        Sfx.PlayVaried(Sfx.Break, .35f);
    }

    /// <summary>Back in on top, as far from the rival as ten tries find.</summary>
    private void Respawn(Player p)
    {
        var q = Rival(p)!;
        (int X, int Z) best = (24, 15);
        var most = -1.0;
        for (var i = 0; i < 10; i++)
        {
            double a = Random.NextDouble() * Math.Tau, r = 4 + Random.NextDouble() * 7;
            int x = (int)(24 + Math.Cos(a) * r), z = (int)(24 + Math.Sin(a) * r);
            var d = Far(x - q.X, z - q.Z);
            if (World.TopAt(x, z) > 0 && d > most) (most, best) = (d, (x, z));
        }
        Spawn(p, best.X, best.Z, 1);
        p.Yaw = Math.Atan2(q.X - p.X, q.Z - p.Z);
    }
}
