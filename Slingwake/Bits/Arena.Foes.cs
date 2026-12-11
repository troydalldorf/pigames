namespace Slingwake.Bits;

public sealed partial class Arena
{
    public static int Points(Kind k) => k switch
    {
        Kind.Drone => 50,
        Kind.Lancer => 100,
        Kind.Reeler => 150,
        Kind.Bulwark => 300,
        Kind.Hunter => 1500,
        Kind.Mine => 25,
        _ => 0,
    };

    private Ship? NearestShip(float x, float y, out float dist)
    {
        Ship? best = null;
        dist = float.MaxValue;
        foreach (var s in Ships)
        {
            if (!s.Alive) continue;
            var d = Dist(s.X, s.Y, x, y);
            if (d < dist) (dist, best) = (d, s);
        }
        return best;
    }

    /// <summary>Moving fast enough to wreck what it hits: thrown, or swung hot on a rope.</summary>
    private bool Weapon(Thing t, out int by)
    {
        by = t.Flung > 0 ? t.FlungBy : t.TouchBy;
        if (t.Flung > 0) return true;
        if (t.Speed < FlingSpeed) return false;
        return Ropes.Any(r => !r.Gone && r.Kind != RopeKind.Reeler && (r.A == t || r.B == t));
    }

    private int Credit(Body t) => Tick - t.TouchAt < CreditTicks ? t.TouchBy : -1;

    private void StepThings()
    {
        var count = Things.Count;
        for (var i = 0; i < count; i++)
        {
            var t = Things[i];
            if (t.Dead) continue;
            if (t.Spawn > 0)
            {
                if (--t.Spawn == 0) Events.Add(new Fx { Kind = FxKind.Spawn, X = t.X, Y = t.Y, Thing = t.Kind });
                continue;
            }
            t.T++;
            if (t.Flash > 0) t.Flash--;
            if (t.Flung > 0 && --t.Flung == 0) t.FlungBy = -1;
            if (t.Kind == Kind.Post) continue;
            // Held or thrown, a thing's own mind is switched off: it goes where it's sent.
            if (Restrained(t) || t.Flung > 0) Move(t, 0.999f);
            else Think(t);
            if (Maw != null) Pull(t, 2f);
            if (t.Dead) continue;
            Walls(t);
        }
        if (Mode != ArenaMode.HotMine) Collide();
        Separate();
        ShipContact();
    }

    private void Think(Thing t)
    {
        var target = NearestShip(t.X, t.Y, out var dist);
        float dx = 0, dy = 0, d = 1;
        if (target != null)
        {
            dx = target.X - t.X;
            dy = target.Y - t.Y;
            d = MathF.Max(0.01f, dist);
        }
        var sp = Sector.Speed;
        switch (t.Kind)
        {
            case Kind.Drone:
                if (target != null && d < 36)
                {
                    t.Vx += dx / d * 0.004f * sp;
                    t.Vy += dy / d * 0.004f * sp;
                }
                t.Vx += (R01 - 0.5f) * 0.008f;
                t.Vy += (R01 - 0.5f) * 0.008f;
                Limit(t, 0.24f * sp);
                Move(t, 1);
                break;
            case Kind.Lancer:
                if (t.Dash > 0)
                {
                    t.Dash--;
                    Move(t, 1);
                    break;
                }
                var phase = t.T % 200;
                if (phase == 140 && target != null) t.Aim = MathF.Atan2(dy, dx);
                if (phase == 0 && target != null && d < 50)
                {
                    t.Vx = MathF.Cos(t.Aim) * 0.72f * sp;
                    t.Vy = MathF.Sin(t.Aim) * 0.72f * sp;
                    t.Dash = 44;
                }
                Move(t, 0.975f);
                break;
            case Kind.Bulwark:
                if (target != null)
                {
                    var want = MathF.Atan2(dy, dx);
                    t.Angle += Math.Clamp(AngleDiff(want, t.Angle), -0.015f, 0.015f);
                    t.Vx += dx / d * 0.0015f * sp;
                    t.Vy += dy / d * 0.0015f * sp;
                }
                Limit(t, 0.125f * sp);
                Move(t, 1);
                break;
            case Kind.Mine:
                Move(t, 0.99f);
                if (t.Hot) break;
                if (t.Arm == 0 && target != null && d < 6) t.Arm = 1;
                if (t.Arm > 0 && ++t.Arm >= MineFuse) Detonate(t, Credit(t));
                break;
            case Kind.Junk:
            case Kind.Core:
                t.Angle += t.Spin;
                Move(t, t.Kind == Kind.Core ? 0.99f : 0.997f);
                break;
            case Kind.Reeler:
                ThinkReeler(t, target, dx, dy, d);
                break;
            case Kind.Hunter:
                ThinkHunter(t, target, dx, dy, d);
                break;
        }
    }

    /// <summary>Keeps its distance, then hooks the nearest ship and drags it toward the wall.</summary>
    private void ThinkReeler(Thing t, Ship? target, float dx, float dy, float d)
    {
        var line = Ropes.FirstOrDefault(r => !r.Gone && r.Kind == RopeKind.Reeler && r.A == t);
        if (line != null)
        {
            // Pull away from the ship toward the nearest wall.
            var s = line.B;
            var (wx, wy) = NearestWall(t.X, t.Y);
            var ax = (t.X - s.X) * 0.5f + (wx - t.X);
            var ay = (t.Y - s.Y) * 0.5f + (wy - t.Y);
            var al = MathF.Sqrt(ax * ax + ay * ay) + 0.01f;
            t.Vx += ax / al * 0.008f;
            t.Vy += ay / al * 0.008f;
            Limit(t, 0.5f);
            Move(t, 0.99f);
            return;
        }
        if (target != null)
        {
            var push = d > 22 ? 1 : d < 14 ? -1 : 0;
            t.Vx += dx / d * 0.004f * push + (R01 - 0.5f) * 0.004f;
            t.Vy += dy / d * 0.004f * push + (R01 - 0.5f) * 0.004f;
            if (t.Reload > 0) t.Reload--;
            else if (d < 26 && target.Inv <= 0 && !Hooks.Any(h => h.From == t))
            {
                t.Reload = 300;
                var a = MathF.Atan2(dy, dx);
                Hooks.Add(new Hook
                {
                    X = t.X, Y = t.Y, Vx = MathF.Cos(a) * 0.7f, Vy = MathF.Sin(a) * 0.7f, Ticks = 45,
                    Kind = HookKind.Reeler, From = t,
                });
                Events.Add(new Fx { Kind = FxKind.HookOut, X = t.X, Y = t.Y, Owner = -1 });
            }
        }
        Limit(t, 0.2f);
        Move(t, 0.98f);
    }

    private static (float, float) NearestWall(float x, float y)
    {
        var options = new[] { (Min, y, x - Min), (Max, y, Max - x), (x, Min, y - Min), (x, Max, Max - y) };
        var best = options.MinBy(o => o.Item3);
        return (best.Item1, best.Item2);
    }

    /// <summary>Eases a foe back to its own top speed, so a knock still carries it a while.</summary>
    private static void Limit(Body b, float max)
    {
        var v = b.Speed;
        if (v <= max) return;
        var k = (max + (v - max) * 0.95f) / v;
        b.Vx *= k;
        b.Vy *= k;
    }

    private void Walls(Thing t)
    {
        var hit = Bounce(t);
        if (hit < 0) return;
        if (t.Kind is Kind.Post or Kind.Junk or Kind.Core or Kind.Hunter) return;
        if (t.Kind == Kind.Mine)
        {
            if (t.Hot) return;
            if (t.Flung > 0 && hit > 0.2f || hit > WallShred || WallsLive) Detonate(t, Credit(t));
            return;
        }
        // Heavier things shred at lower speeds: what matters is how hard they hit.
        var shredAt = WallShred / MathF.Sqrt(1 / t.InvMass);
        var dashing = t.Kind == Kind.Lancer && t.Dash > 0 && hit > 0.3f;
        if (hit > shredAt || dashing || WallsLive)
        {
            var by = Credit(t);
            Events.Add(new Fx { Kind = FxKind.Shred, X = t.X, Y = t.Y, Thing = t.Kind, Owner = by, Value = (int)(hit * 100) });
            Damage(t, 99, by, by >= 0 ? How.Sling : How.World);
        }
    }

    /// <summary>Thrown and swung things hitting other things.</summary>
    private void Collide()
    {
        var count = Things.Count;
        for (var i = 0; i < count; i++)
        {
            var a = Things[i];
            if (!a.Active || a.Kind is Kind.Post || !Weapon(a, out var by)) continue;
            for (var j = 0; j < count && !a.Dead; j++)
            {
                var b = Things[j];
                if (b == a || !b.Active || Dist(a.X, a.Y, b.X, b.Y) > a.R + b.R) continue;
                if (Ropes.Any(r => !r.Gone && r.Kind == RopeKind.Lash && (r.A == a && r.B == b || r.A == b && r.B == a)) && a.Speed < FlingSpeed * 1.5f)
                    continue;
                Smash(a, b, by);
            }
        }
    }

    private void Smash(Thing a, Thing b, int by)
    {
        switch (b.Kind)
        {
            case Kind.Post:
                Bump(a, b);
                if (a.Kind == Kind.Mine) Detonate(a, by);
                return;
            case Kind.Junk or Kind.Core:
                b.Vx += a.Vx * 0.6f;
                b.Vy += a.Vy * 0.6f;
                Touch(b, by);
                a.Vx *= -0.3f;
                a.Vy *= -0.3f;
                if (a.Kind == Kind.Mine) Detonate(a, by);
                return;
            case Kind.Mine:
                if (b.Hot) return;
                Detonate(b, by);
                break;
            case Kind.Hunter:
                if (Twins is { Linked: true }) Bump(a, b);
                else Damage(b, 3, by, How.Sling);
                break;
            default:
                Damage(b, 99, by, How.Sling);
                break;
        }
        // The weapon itself: fragile things break on impact, heavy ones plough on.
        switch (a.Kind)
        {
            case Kind.Mine:
                Detonate(a, by);
                break;
            case Kind.Drone or Kind.Lancer or Kind.Reeler:
                Damage(a, 99, by, How.Sling);
                break;
            default:
                a.Vx *= 0.75f;
                a.Vy *= 0.75f;
                break;
        }
    }

    private static void Bump(Body a, Body b)
    {
        var d = Dist(a.X, a.Y, b.X, b.Y) + 0.01f;
        var nx = (a.X - b.X) / d;
        var ny = (a.Y - b.Y) / d;
        var vn = a.Vx * nx + a.Vy * ny;
        if (vn < 0)
        {
            a.Vx -= 1.6f * vn * nx;
            a.Vy -= 1.6f * vn * ny;
        }
        a.X = b.X + nx * (a.R + b.R + 0.05f);
        a.Y = b.Y + ny * (a.R + b.R + 0.05f);
    }

    /// <summary>Things that aren't smashing still don't stack on top of each other.</summary>
    private void Separate()
    {
        var count = Things.Count;
        for (var i = 0; i < count; i++)
        {
            var a = Things[i];
            if (!a.Active) continue;
            for (var j = i + 1; j < count; j++)
            {
                var b = Things[j];
                if (!b.Active) continue;
                var d = Dist(a.X, a.Y, b.X, b.Y);
                var overlap = a.R + b.R - d;
                if (overlap <= 0) continue;
                var sum = a.InvMass + b.InvMass;
                if (sum <= 0) continue;
                d = MathF.Max(d, 0.01f);
                var nx = (b.X - a.X) / d;
                var ny = (b.Y - a.Y) / d;
                a.X -= nx * overlap * a.InvMass / sum;
                a.Y -= ny * overlap * a.InvMass / sum;
                b.X += nx * overlap * b.InvMass / sum;
                b.Y += ny * overlap * b.InvMass / sum;
            }
        }
    }

    private void ShipContact()
    {
        foreach (var s in Ships)
        {
            if (!s.Alive) continue;
            foreach (var t in Things)
            {
                if (!t.Active || t.Dead || Dist(s.X, s.Y, t.X, t.Y) > s.R + t.R) continue;
                var ownedBy = Ropes.FirstOrDefault(r => !r.Gone && r.Kind == RopeKind.Tether && r.B == t)?.Owner ?? -1;
                var weapon = Weapon(t, out var by);
                if (ownedBy >= 0 && Friendly(ownedBy, s.Id) && t.Flung == 0) weapon = false;
                if (t.Flung > 0 && t.FlungBy >= 0 && Friendly(t.FlungBy, s.Id)) weapon = false;

                if (t.Kind is Kind.Post or Kind.Junk or Kind.Core || t.Kind == Kind.Mine && t.Hot)
                {
                    if (weapon && by >= 0 && !Friendly(by, s.Id)) Hurt(s, true, by, "thrown");
                    else Bump(s, t);
                    continue;
                }
                if (s.Flung > 0)
                {
                    // A slung partner is a shielded battering ram.
                    var ram = s.FlungBy >= 0 ? s.FlungBy : s.Id;
                    if (t.Kind == Kind.Mine) Detonate(t, ram);
                    else if (t.Kind == Kind.Hunter) Bump(s, t);
                    else Damage(t, 99, ram, How.Sling);
                    continue;
                }
                if (weapon && by >= 0 && !Friendly(by, s.Id))
                {
                    Hurt(s, true, by, "thrown");
                    continue;
                }
                if (t.Kind == Kind.Mine)
                {
                    // Your own throws, and mines you've just handled, don't go off on you.
                    if (ownedBy >= 0 && Friendly(ownedBy, s.Id)) continue;
                    if (t.Flung > 0 && t.FlungBy >= 0 && Friendly(t.FlungBy, s.Id)) continue;
                    var credit = Credit(t);
                    if (credit >= 0 && Friendly(credit, s.Id)) continue;
                    Detonate(t, -1);
                    continue;
                }
                if (Restrained(t) && ownedBy >= 0 && Friendly(ownedBy, s.Id)) continue;
                var shielded = s.Shield > 0 && s.Inv <= 0;
                Hurt(s, false, -1, t.Kind.ToString());
                if (s.Alive && shielded && t.Kind is Kind.Drone or Kind.Lancer or Kind.Reeler) Damage(t, 99, s.Id, How.Ram);
                else Bump(s, t);
            }
        }
    }

    /// <summary>Hurts a foe; at zero it dies, scoring for <paramref name="by"/>.</summary>
    private void Damage(Thing t, int amount, int by, How how)
    {
        if (t.Dead) return;
        if (t.Kind == Kind.Mine)
        {
            Detonate(t, by);
            return;
        }
        if (!t.IsFoe) return;
        t.Hp -= amount;
        t.Flash = 6;
        if (t.Hp > 0)
        {
            Events.Add(new Fx { Kind = FxKind.Deflect, X = t.X, Y = t.Y, Thing = t.Kind, Value = 1 });
            return;
        }
        t.Dead = true;
        DropRopes(t);
        Events.Add(new Fx { Kind = FxKind.Kill, X = t.X, Y = t.Y, Thing = t.Kind, Owner = by, Value = (int)how });
        DropScrap(t.X, t.Y, t.Kind switch { Kind.Bulwark => 4, Kind.Hunter => 6, Kind.Drone => 1, _ => 2 });
        switch (how)
        {
            case How.Gun: GunKills++; break;
            case How.Sling: SlingKills++; break;
            case How.Ram: RamKills++; break;
            default: WorldKills++; break;
        }
        if (by < 0 || by >= Ships.Length) return;
        var s = Ships[by];
        s.Heat = Tick - s.HeatAt <= HeatWindow ? Math.Min(8, s.Heat + 1) : 1;
        s.HeatAt = Tick;
        if (s.Heat >= 2) Events.Add(new Fx { Kind = FxKind.Heat, X = t.X, Y = t.Y, Owner = by, Value = s.Heat });
        var points = Points(t.Kind) * (how == How.Sling ? 2 : 1) * s.Heat;
        Award(by, points, t.X, t.Y);
    }

    /// <summary>A mine goes off: a blast ring that wrecks foes and ships alike (but spares whoever set it off).</summary>
    private void Detonate(Thing t, int by, bool blast = true)
    {
        if (t.Dead) return;
        t.Dead = true;
        DropRopes(t);
        Events.Add(new Fx { Kind = FxKind.Kill, X = t.X, Y = t.Y, Thing = Kind.Mine, Owner = by, Value = (int)How.World });
        if (blast) AddBlast(t.X, t.Y, 9, by);
        DropScrap(t.X, t.Y, 1);
        if (by >= 0 && by < Ships.Length) Award(by, Points(Kind.Mine), t.X, t.Y);
    }
}
