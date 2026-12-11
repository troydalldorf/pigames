namespace Slingwake.Bits;

public sealed partial class Arena
{
    public const int AnchorPoints = 3000, TwinsPoints = 2000, MawPoints = 4000;

    private void StartAnchor(int ventHp, int core)
    {
        var a = new Anchor { CoreMax = core, Core = core };
        Array.Fill(a.Vents, ventHp);
        Anchor = a;
    }

    private void StartTwins()
    {
        var hp = Mode == ArenaMode.Coop ? 14 : 10;
        var tw = new Twins { Cx = 32, Cy = 26 };
        tw.A = Make(Kind.Hunter, 22, 26);
        tw.B = Make(Kind.Hunter, 42, 26);
        foreach (var h in new[] { tw.A, tw.B })
        {
            h.Hp = hp;
            h.Vx = h.Vy = 0;
        }
        Things.Add(tw.A);
        Things.Add(tw.B);
        Twins = tw;
        AddMines(2);
    }

    private void StartMaw()
    {
        var hp = Mode == ArenaMode.Coop ? 14 : 10;
        Maw = new Maw { Hp = hp, HpMax = hp };
        AddMines(3);
    }

    /// <summary>Inside the Anchor's hull: hooks and things bounce off it.</summary>
    private bool InHull(float x, float y) => Anchor is { } a && Hull(a, x, y, 0) < 1;

    private static float Hull(Anchor a, float x, float y, float pad)
    {
        var dx = (x - a.X) / (Anchor.Rx + pad);
        var dy = (y - a.Y) / (Anchor.Ry + pad);
        return dx * dx + dy * dy;
    }

    private void StepBosses()
    {
        if (Anchor != null) StepAnchor(Anchor);
        if (Twins != null) StepTwins(Twins);
        if (Maw != null) StepMaw(Maw);
    }

    private void StepAnchor(Anchor a)
    {
        a.T++;
        for (var i = 0; i < 4; i++)
            if (a.Flash[i] > 0)
                a.Flash[i]--;
        a.X = 32 + MathF.Sin(a.T * 0.006f) * 10;
        var mines = Things.Count(t => !t.Dead && t.Kind == Kind.Mine);
        if (a.T % 100 == 0 && mines < 3)
        {
            var m = Make(Kind.Mine, a.X + (R01 - 0.5f) * 8, a.Y + 8);
            (m.Vx, m.Vy) = ((R01 - 0.5f) * 0.15f, 0.17f);
            Things.Add(m);
        }
        if (a.T % 420 == 210)
        {
            var s = NearestShip(a.X, a.Y, out _);
            if (s != null)
            {
                var aim = MathF.Atan2(s.Y - a.Y - 4, s.X - a.X);
                foreach (var d in new[] { -0.3f, 0f, 0.3f })
                    Orbs.Add(new Orb { X = a.X, Y = a.Y + 4, Vx = MathF.Cos(aim + d) * 0.24f, Vy = MathF.Sin(aim + d) * 0.24f, Life = 320 });
                Events.Add(new Fx { Kind = FxKind.Orb, X = a.X, Y = a.Y + 4 });
            }
        }
        // The hull: ships and things bounce off it; thrown things can break a vent.
        foreach (var s in Ships)
            if (s.Alive && Hull(a, s.X, s.Y, s.R) < 1)
                PushOffHull(a, s);
        foreach (var t in Things)
        {
            if (!t.Active || t.Kind == Kind.Post) continue;
            for (var i = 0; i < 3 && !t.Dead; i++)
            {
                var (vx, vy) = a.Vent(i);
                if (a.Vents[i] <= 0 || Dist(t.X, t.Y, vx, vy) > Anchor.VentR + t.R || !Weapon(t, out var by)) continue;
                HitVent(a, i, by);
                if (t.Kind == Kind.Mine) Detonate(t, by, false);
                else PushOffHull(a, t);
            }
            if (t.Dead) continue;
            if (a.Open && Dist(t.X, t.Y, a.X, a.Y) < Anchor.CoreR + t.R + 1 && Weapon(t, out var cb))
            {
                HitCore(a, 3, cb);
                if (t.Kind == Kind.Mine) Detonate(t, cb, false);
            }
            if (!t.Dead && Hull(a, t.X, t.Y, t.R) < 1)
            {
                if (t.Kind == Kind.Mine && t.Flung > 0) Detonate(t, t.FlungBy);
                else PushOffHull(a, t);
            }
        }
    }

    private static void PushOffHull(Anchor a, Body b)
    {
        var ang = MathF.Atan2((b.Y - a.Y) / Anchor.Ry, (b.X - a.X) / Anchor.Rx);
        b.X = a.X + MathF.Cos(ang) * (Anchor.Rx + b.R + 0.2f);
        b.Y = a.Y + MathF.Sin(ang) * (Anchor.Ry + b.R + 0.2f);
        var nx = MathF.Cos(ang) / Anchor.Rx;
        var ny = MathF.Sin(ang) / Anchor.Ry;
        var nl = MathF.Sqrt(nx * nx + ny * ny);
        nx /= nl;
        ny /= nl;
        var vn = b.Vx * nx + b.Vy * ny;
        if (vn < 0)
        {
            b.Vx -= 1.6f * vn * nx;
            b.Vy -= 1.6f * vn * ny;
        }
        b.Vx += nx * 0.05f;
        b.Vy += ny * 0.05f;
    }

    private void HitVent(Anchor a, int i, int by)
    {
        a.Vents[i]--;
        a.Flash[i] = 12;
        var (x, y) = a.Vent(i);
        Events.Add(new Fx { Kind = FxKind.VentHit, X = x, Y = y, Owner = by, Value = a.Vents[i] });
        Award(by, 250, x, y);
        if (a.Open) Events.Add(new Fx { Kind = FxKind.Relink, X = a.X, Y = a.Y, Value = 1 });
    }

    private void HitCore(Anchor a, int amount, int by)
    {
        a.Core -= amount;
        a.Flash[3] = 8;
        Events.Add(new Fx { Kind = FxKind.CoreHit, X = a.X, Y = a.Y, Owner = by });
        if (a.Core > 0) return;
        Anchor = null;
        BossDown(a.X, a.Y, by, AnchorPoints);
    }

    private bool ShotHitsBoss(Shot b)
    {
        if (Anchor is { } a && Hull(a, b.X, b.Y, 0) < 1)
        {
            b.Life = 0;
            // Open, its belly is the core: anything striking the underside near the middle counts.
            if (a.Open && b.Y > a.Y - 1 && MathF.Abs(b.X - a.X) < Anchor.CoreR + 4) HitCore(a, 1, b.Owner);
            else Events.Add(new Fx { Kind = FxKind.Deflect, X = b.X, Y = b.Y, Thing = Kind.Junk });
            return true;
        }
        if (Maw is { } m && Dist(b.X, b.Y, m.X, m.Y) < Maw.MouthR)
        {
            b.Life = 0;
            Events.Add(new Fx { Kind = FxKind.Deflect, X = b.X, Y = b.Y, Thing = Kind.Junk });
            return true;
        }
        return false;
    }

    private void BlastHitsBoss(Blast b)
    {
        if (Anchor is { } a)
            for (var i = 0; i < 3; i++)
            {
                var (vx, vy) = a.Vent(i);
                var key = (a, i);
                if (a.Vents[i] <= 0 || b.Hit.Contains(key) || Dist(vx, vy, b.X, b.Y) > b.R + Anchor.VentR) continue;
                b.Hit.Add(key);
                if (b.Owner >= 0) HitVent(a, i, b.Owner);
            }
        if (Twins is { Linked: true } tw && !b.Hit.Contains(tw) && SegDist(b.X, b.Y, tw.A.X, tw.A.Y, tw.B.X, tw.B.Y) < b.R)
        {
            b.Hit.Add(tw);
            if (b.Owner >= 0) BreakBeam(tw, b.X, b.Y, b.Owner);
        }
    }

    private void StepTwins(Twins tw)
    {
        tw.T++;
        if (tw.A.Dead && tw.B.Dead)
        {
            Twins = null;
            BossDown((tw.A.X + tw.B.X) / 2, (tw.A.Y + tw.B.Y) / 2, Math.Max(tw.A.TouchBy, 0), TwinsPoints);
            return;
        }
        var mines = Things.Count(t => !t.Dead && t.Kind == Kind.Mine);
        if (tw.T % 200 == 0 && mines < 2)
        {
            var (x, y) = EdgeSpot();
            var m = Make(Kind.Mine, x, y);
            m.Spawn = SpawnTicks;
            Things.Add(m);
        }
        if (tw.Down > 0 && --tw.Down == 0 && !tw.A.Dead && !tw.B.Dead)
        {
            tw.Cx = (tw.A.X + tw.B.X) / 2;
            tw.Cy = (tw.A.Y + tw.B.Y) / 2;
            tw.Spin = MathF.Atan2(tw.B.Y - tw.A.Y, tw.B.X - tw.A.X);
            Events.Add(new Fx { Kind = FxKind.Relink, X = tw.Cx, Y = tw.Cy });
        }
        if (!tw.Linked) return;

        // Linked: they wheel round their midpoint, which creeps toward the nearest ship, and the beam sweeps.
        tw.Spin += 0.008f * Sector.Speed;
        var s = NearestShip(tw.Cx, tw.Cy, out var d);
        if (s != null && d > 6)
        {
            tw.Cx += (s.X - tw.Cx) / d * 0.05f;
            tw.Cy += (s.Y - tw.Cy) / d * 0.05f;
        }
        var half = tw.Sep / 2;
        tw.Cx = Math.Clamp(tw.Cx, Min + half * 0.6f, Max - half * 0.6f);
        tw.Cy = Math.Clamp(tw.Cy, Min + half * 0.6f, Max - half * 0.6f);
        foreach (var (h, sign) in new[] { (tw.A, -1f), (tw.B, 1f) })
        {
            var tx = tw.Cx + MathF.Cos(tw.Spin) * half * sign;
            var ty = tw.Cy + MathF.Sin(tw.Spin) * half * sign;
            var nx = h.X + (tx - h.X) * 0.08f;
            var ny = h.Y + (ty - h.Y) * 0.08f;
            (h.Vx, h.Vy) = (nx - h.X, ny - h.Y);
            (h.X, h.Y) = (Math.Clamp(nx, Min + h.R, Max - h.R), Math.Clamp(ny, Min + h.R, Max - h.R));
        }
        foreach (var ship in Ships)
            if (ship.Alive && SegDist(ship.X, ship.Y, tw.A.X, tw.A.Y, tw.B.X, tw.B.Y) < 1.3f)
                Hurt(ship, false, -1, "beam");
        foreach (var t in Things)
        {
            if (!t.Active || t.Kind is Kind.Hunter or Kind.Post || !Weapon(t, out var by)) continue;
            if (SegDist(t.X, t.Y, tw.A.X, tw.A.Y, tw.B.X, tw.B.Y) > t.R + 0.8f) continue;
            BreakBeam(tw, t.X, t.Y, by);
            if (t.Kind == Kind.Mine) Detonate(t, by);
            break;
        }
    }

    private void BreakBeam(Twins tw, float x, float y, int by)
    {
        tw.Down = 480;
        Events.Add(new Fx { Kind = FxKind.BeamCut, X = x, Y = y, Owner = by });
        Award(by, 300, x, y);
    }

    /// <summary>Unlinked hunters charge at ships like lancers, faster once alone.</summary>
    private void ThinkHunter(Thing t, Ship? target, float dx, float dy, float d)
    {
        if (Twins is { Linked: true }) return;
        var alone = Twins == null || Twins.A.Dead || Twins.B.Dead;
        if (t.Dash > 0)
        {
            t.Dash--;
            Move(t, 1);
            return;
        }
        var cycle = alone ? 130 : 170;
        if (t.T % cycle == cycle - 50 && target != null) t.Aim = MathF.Atan2(dy, dx);
        if (t.T % cycle == 0 && target != null)
        {
            var sp = alone ? 0.7f : 0.55f;
            t.Vx = MathF.Cos(t.Aim) * sp;
            t.Vy = MathF.Sin(t.Aim) * sp;
            t.Dash = 40;
        }
        Move(t, 0.97f);
    }

    private void StepMaw(Maw m)
    {
        m.T++;
        if (m.Flash > 0) m.Flash--;
        var mines = Things.Count(t => !t.Dead && t.Kind == Kind.Mine);
        if (m.T % 150 == 0 && mines < 3)
        {
            var (x, y) = EdgeSpot();
            var mine = Make(Kind.Mine, x, y);
            mine.Spawn = SpawnTicks;
            Things.Add(mine);
        }
        if (m.T % 480 == 240)
            for (var i = 0; i < 2; i++)
            {
                var a = R01 * MathF.PI * 2;
                var dr = Make(Kind.Drone, m.X + MathF.Cos(a) * 8, m.Y + MathF.Sin(a) * 8);
                (dr.Vx, dr.Vy) = (MathF.Cos(a) * 0.35f, MathF.Sin(a) * 0.35f);
                Things.Add(dr);
            }
        foreach (var s in Ships)
            if (s.Alive && Dist(s.X, s.Y, m.X, m.Y) < Maw.MouthR + s.R * 0.5f)
            {
                Events.Add(new Fx { Kind = FxKind.Eaten, X = m.X, Y = m.Y, Owner = s.Id });
                Hurt(s, true, -1, "maw");
            }
        foreach (var t in Things)
        {
            if (!t.Active || t.Kind == Kind.Post || Dist(t.X, t.Y, m.X, m.Y) > Maw.MouthR + t.R * 0.5f) continue;
            var by = Credit(t);
            t.Dead = true;
            DropRopes(t);
            var bite = t.Kind switch { Kind.Mine => 1, Kind.Bulwark => 2, Kind.Junk => 1, _ => 0 };
            if (bite == 0)
            {
                Events.Add(new Fx { Kind = FxKind.Eaten, X = m.X, Y = m.Y, Owner = -1, Thing = t.Kind });
                continue;
            }
            m.Hp -= bite;
            m.Flash = 14;
            Events.Add(new Fx { Kind = FxKind.Fed, X = m.X, Y = m.Y, Owner = by, Value = m.Hp, Thing = t.Kind });
            Award(by, 300, m.X, m.Y);
            if (m.Hp > 0) continue;
            Maw = null;
            BossDown(m.X, m.Y, by, MawPoints);
            return;
        }
    }

    private void BossDown(float x, float y, int by, int points)
    {
        BossBeaten = true;
        Events.Add(new Fx { Kind = FxKind.BossDown, X = x, Y = y, Owner = by, Value = points });
        if (by >= 0) Award(by, points, x, y);
        else
            foreach (var s in Ships.Where(s => !s.Out))
                Award(s.Id, points / Ships.Count(o => !o.Out), x, y);
        DropScrap(x, y, 8);
        // The boss takes its leftovers with it.
        foreach (var t in Things)
            if (!t.Dead && t.Kind is Kind.Mine or Kind.Drone)
            {
                t.Dead = true;
                DropRopes(t);
            }
        Orbs.Clear();
    }

    private void StepOrbs()
    {
        foreach (var o in Orbs)
        {
            o.X += o.Vx;
            o.Y += o.Vy;
            o.Life--;
            if (o.X < Min || o.X > Max || o.Y < Min || o.Y > Max) o.Life = 0;
            foreach (var s in Ships)
                if (s.Alive && Dist(s.X, s.Y, o.X, o.Y) < s.R + 0.6f)
                {
                    Hurt(s, false, -1, "orb");
                    o.Life = 0;
                }
        }
        Orbs.RemoveAll(o => o.Life <= 0);
    }
}
