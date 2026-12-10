using Emberhold.Bits;

namespace Emberhold;

/// <summary>
/// A computer player, for the sim and for checking that every stage can be cleared. It sees everything
/// (the dark of Fenmire doesn't bother it) and dodges telegraphed attacks perfectly, so it dies less often
/// than a person will.
/// </summary>
public static class Bot
{
    public static Pad Think(EmberholdGame g, int seat)
    {
        if (g.Phase == Phase.Select) return new Pad(false, false, false, false, (g.Ticks & 1) == 1, false, false);
        if (g.Phase != Phase.Play || seat >= g.Heroes.Count || g.Casting != null) return default;
        var h = g.Heroes[seat];
        if (h.St is Act.Dead or Act.Down or Act.Hurt or Act.Cast or Act.Jump or Act.Dash) return default;
        var odd = (g.Ticks & 1) == 1;
        var spec = EmberholdGame.Spec(h.Kind);
        bool l = false, r = false, u = false, d = false, a = false, j = false, m = false;
        Pad Out() => new(l, r, u, d, a, j, m);
        var vis = g.Foes.Where(f => f.Kind != FoeKind.Imp && f.St != FoeAct.Die && g.OnScreen(f)).ToList();
        var imp = g.Foes.FirstOrDefault(f => f.Kind == FoeKind.Imp && f.St != FoeAct.Flee && f.X > g.Cam + 2 && f.X < g.Cam + 62);
        float Dist(Body f) => Math.Abs(f.X - h.X) + 2 * Math.Abs(f.Z - h.Z);
        T? Closest<T>(IEnumerable<T> xs) where T : Body => xs.OrderBy(Dist).FirstOrDefault();
        void Go(float tx, float tz, float tol)
        {
            if (tx - h.X > tol) r = true;
            else if (tx - h.X < -tol) l = true;
            if (tz - h.Z > 1) d = true;
            else if (tz - h.Z < -1) u = true;
        }
        void FaceTo(float x)
        {
            if (x > h.X) r = true;
            else l = true;
        }
        bool Facing(float x) => h.Face == (x > h.X ? 1 : -1);

        if (h.Ride != null)
        {
            var t = Closest(vis.Where(EmberholdGame.Hitable));
            if (t == null) { if (g.Lock < 0) r = true; return Out(); }
            var tusk = h.Ride.Kind == MountKind.Tusker;
            var adx = Math.Abs(t.X - h.X);
            if (Math.Abs(t.Z - h.Z) <= 2 && adx <= (tusk ? 30 : 16) && adx >= 4)
            {
                if (!Facing(t.X)) FaceTo(t.X);
                else a = odd;
                return Out();
            }
            Go(t.X + (h.X < t.X ? -1 : 1) * (tusk ? 16 : 10), t.Z, 3);
            return Out();
        }

        var boss = vis.Any(f => f.Boss);
        if (h.St != Act.Atk && ((h.Embers >= 5 && vis.Count(EmberholdGame.Hitable) >= 3) || (boss && h.Embers >= 4 && vis.Any(f => f.Boss && EmberholdGame.Hitable(f)))
                                || (h.Hp <= 3 && h.Embers >= 2 && vis.Count >= 2)))
        {
            m = odd;
            return Out();
        }

        bool InRange(Foe f, int range) => Math.Abs(f.X - h.X) <= range && Math.Abs(f.Z - h.Z) <= 2;
        // Danger: a wind-up, a charge, a dive or an emerging bog mother near us, or a missile coming our way.
        Foe? threat = vis.FirstOrDefault(f =>
        {
            var mt = f.Ride;
            var winding = f.St is FoeAct.Wind or FoeAct.CWind or FoeAct.Charge or FoeAct.Fan || mt is { St: MountAct.Wind or MountAct.Atk };
            var reach = f.Boss || mt != null ? 34 : f.Kind == FoeKind.Slinger ? 60 : 18;
            return winding && Math.Abs(f.X - h.X) < reach && Math.Abs(f.Z - h.Z) <= 4;
        });
        var aerial = g.Foes.FirstOrDefault(f => f.St is FoeAct.Hover or FoeAct.Dive or FoeAct.Under or FoeAct.Emerge && Math.Abs(f.X - h.X) < 12 && Math.Abs(f.Z - h.Z) < 5);
        var missile = g.Hazards.FirstOrDefault(z => Math.Abs(z.X - h.X) < 24 && Math.Abs(z.Z - h.Z) <= 4 && Math.Sign(h.X - z.X) == Math.Sign(z.Vx));
        if (h.St != Act.Atk && (threat != null || aerial != null || missile != null))
        {
            if (threat is { Kind: FoeKind.Grunt or FoeKind.Spear, Ride: null } && InRange(threat, spec.Combo[0].Range))
            {
                if (!Facing(threat.X)) FaceTo(threat.X);
                else a = odd;
                return Out();
            }
            var fromZ = threat?.Z ?? aerial?.Z ?? missile!.Z;
            var fromX = threat?.X ?? aerial?.X ?? missile!.X;
            if (aerial != null) { if (Math.Abs(fromX - h.X) < 10) { if (fromX > h.X) l = true; else r = true; } }
            var up = h.Z > g.Zmax - 3 || (h.Z >= 3 && h.Z <= fromZ);
            if (up) u = true;
            else d = true;
            return Out();
        }

        var near = vis.Any(f => Math.Abs(f.X - h.X) < 16 && Math.Abs(f.Z - h.Z) < 6 && EmberholdGame.Hitable(f));
        var mount = g.Mounts.FirstOrDefault(q => q.Rider == null && q.X > g.Cam + 4 && q.X < g.Cam + 60);
        if (mount != null && !near)
        {
            if (Math.Abs(mount.X - h.X) < 4 && Math.Abs(mount.Z - h.Z) < 2) { j = odd; return Out(); }
            Go(mount.X, mount.Z, 1);
            return Out();
        }
        var item = g.Items.Where(q => q.X > g.Cam && q.X < g.Cam + 64 && (q.Kind == ItemKind.Ember ? h.Embers < EmberholdGame.MaxEmbers : h.Hp < spec.Hp))
            .OrderBy(q => Math.Abs(q.X - h.X) + 2 * Math.Abs(q.Z - h.Z)).FirstOrDefault();
        if (item != null && !near) { Go(item.X, item.Z, 1); return Out(); }

        var pool = vis.Where(EmberholdGame.Hitable).ToList();
        if (imp != null) pool.Add(imp);
        var target = Closest(pool) ?? Closest(vis.Where(f => f.St is not (FoeAct.Hover or FoeAct.Under or FoeAct.Emerge)));
        if (target == null)
        {
            if (g.Lock < 0)
            {
                r = true;
                if (h.Z < 8) d = true;
                else if (h.Z > 14) u = true;
            }
            return Out();
        }
        var range = spec.Combo[0].Range + (target.Boss ? 2 : 0);
        var side = h.X < target.X ? -1 : 1;
        if (EmberholdGame.Hitable(target) && InRange(target, range))
        {
            if (!Facing(target.X)) FaceTo(target.X);
            else a = odd;
            return Out();
        }
        Go(target.X + side * (range - 3), target.Z, 1.2f);
        return Out();
    }
}
