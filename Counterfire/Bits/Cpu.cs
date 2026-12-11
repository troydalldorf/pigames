namespace Counterfire.Bits;

/// <summary>
/// A computer player that works the same controls a person does: it pushes the stick to move its
/// crosshair and taps a silo button when the crosshair is where it wants a burst or a strike. It
/// leads incoming strikes, keeps a few missiles back for defence, goes for the drone when things are
/// quiet and picks on the side's weakest spots. Level 0 is a rookie, 1 a veteran, 2 an ace.
/// </summary>
public sealed class Cpu
{
    private sealed class Goal
    {
        public bool Strike;
        public Missile? M;
        public bool Drone;
        public float X, Y, Err;
        public int Wait, Age;
    }

    private static readonly int[] React = { 34, 20, 12 };
    private static readonly float[] AimErr = { 3.2f, 1.8f, 0.8f };
    private static readonly double[] Defends = { 0.62, 0.8, 0.93 };
    private static readonly int[] CoolMin = { 140, 75, 55 }, CoolSpan = { 130, 85, 65 };
    private static readonly double[] Salvo = { 0.15, 0.4, 0.55 };
    private static readonly int[] Reserve = { 1, 3, 4 };

    private readonly int side;
    private readonly Random r;
    private readonly HashSet<Missile> seen = new();
    private Goal? goal;
    private int cool, lastTick = -1, dt = 1;

    public Cpu(int side, int level, int seed)
    {
        this.side = side;
        Level = level;
        r = new Random(seed);
        cool = 150 + r.Next(120);
    }

    public int Level { get; set; }

    public void Think(Duel d, PlayerInput inp)
    {
        inp.Dx = inp.Dy = 0;
        inp.ClearTaps();
        // Counts in game ticks however often it's asked, so it plays the same from a controller read once a frame.
        dt = lastTick < 0 ? 1 : Math.Clamp(d.Tick - lastTick, 1, 8);
        lastTick = d.Tick;
        var me = d.Sides[side];
        if (!d.Present(side) || d.Phase is not (Phase.Intro or Phase.Play))
        {
            goal = null;
            seen.Clear();
            return;
        }
        var lv = Math.Clamp(Level, 0, 2);

        if (goal == null && d.Phase == Phase.Play) goal = Choose(d, me, lv);
        if (goal == null)
        {
            // Drift back towards the middle of its own half, ready.
            Steer(inp, me, 32, Duel.Yk(side, d.Duelling ? 20 : 30));
            return;
        }

        goal.Age += dt;
        if (goal.Age > 400 || (goal.M != null && (goal.M.Dead || !d.Missiles.Contains(goal.M)))) { goal = null; return; }

        float tx = goal.X, ty = goal.Y;
        var ready = true;
        if (goal.M != null)
        {
            // Lead the strike: where it will be once an interceptor from the nearest loaded silo gets there.
            var m = goal.M;
            var silo = BestSilo(me, m.X);
            if (silo < 0) { goal = null; return; }
            float px = m.X, py = m.Y;
            for (var k = 0; k < 4; k++)
            {
                float dx = px - Duel.SiloX[silo], dy = py - Duel.Yk(side, 3);
                var t = MathF.Sqrt(dx * dx + dy * dy) / Duel.InterceptorSpeed + 3;
                px = m.X + m.Vx * t;
                py = m.Y + m.Vy * t;
            }
            tx = px + goal.Err;
            ty = py;
            if (!d.CanBurst(side, ty))
            {
                ready = false;
                ty = Duel.MidY + (side == 1 ? -2.5f : 2.5f);
            }
            if (Math.Abs(ty - Duel.Base(side)) < 3) ty = Duel.Yk(side, 4);
        }
        else if (goal.Drone && d.Drone != null)
        {
            var dr = d.Drone;
            var silo = BestSilo(me, dr.X);
            if (silo < 0) { goal = null; return; }
            var t = MathF.Abs(Duel.Yk(side, 3) - Duel.MidY) / Duel.InterceptorSpeed + 6;
            tx = dr.X + dr.Vx * t;
            ty = Duel.MidY + (side == 1 ? -1.5f : 1.5f);
        }
        else if (goal.Drone) { goal = null; return; }

        var close = Steer(inp, me, tx, ty);
        if (!close || !ready || d.Phase != Phase.Play) return;
        goal.Wait -= dt;
        if (goal.Wait > 0) return;
        var fire = BestSilo(me, goal.Strike ? tx : tx);
        if (fire >= 0) inp.Fire[fire] = true;
        if (goal.Strike) cool = r.NextDouble() < Salvo[lv] ? 8 + r.Next(16) : CoolMin[lv] + r.Next(CoolSpan[lv]);
        goal = null;
    }

    private Goal? Choose(Duel d, Side me, int lv)
    {
        // Defend: the incoming strike closest to landing that it hasn't decided about yet.
        var threat = d.Missiles.Where(m => m.Strike && m.Side != side && !seen.Contains(m) && d.CanBurst(side, m.Y + m.Vy * 40))
            .OrderBy(m => Math.Abs(m.Y - Duel.Base(side))).FirstOrDefault();
        if (threat != null)
        {
            seen.Add(threat);
            if (r.NextDouble() < Defends[lv] && me.Ammo > 0)
                return new Goal { M = threat, Wait = React[lv], Err = (float)(r.NextDouble() - 0.5) * 2 * AimErr[lv] };
        }
        seen.RemoveWhere(m => m.Dead);
        if (!d.Duelling) return null;

        if (d.Drone != null && me.Ammo > 2 && r.NextDouble() < 0.02 * (lv + 1) * dt)
            return new Goal { Drone = true, Wait = React[lv] / 2 };

        cool -= dt;
        if (cool > 0 || me.Ammo <= Reserve[lv]) return null;
        var o = d.Sides[1 - side];
        var targets = Enumerable.Range(0, 4).Where(c => o.City[c]).Select(Duel.StructOfCity).ToList();
        if (targets.Count == 0) return null;
        var t = targets[r.Next(targets.Count)];
        // The ace goes for the city its opponent is worst placed to defend, sometimes a silo.
        if (lv == 2 && r.NextDouble() < 0.5)
            t = targets.OrderBy(i => o.Silos.Select((q, k) => q.Ammo > 0 && q.Down == 0 ? Math.Abs(Duel.SiloX[k] - Duel.StructX[i]) : 99).Min()).Last();
        else if (r.NextDouble() < 0.1) t = new[] { 0, 3, 6 }[r.Next(3)];
        var y = o.S == 1 ? 9 + (float)r.NextDouble() * 14 : 41 + (float)r.NextDouble() * 14;
        return new Goal { Strike = true, X = Duel.StructX[t] + (float)(r.NextDouble() - 0.5) * 2, Y = y, Wait = 4 };
    }

    private static int BestSilo(Side me, float x)
    {
        var best = -1;
        for (var i = 0; i < 3; i++)
        {
            var q = me.Silos[i];
            if (q.Ammo <= 0 || q.Down > 0) continue;
            if (best < 0 || Math.Abs(Duel.SiloX[i] - x) < Math.Abs(Duel.SiloX[best] - x)) best = i;
        }
        return best;
    }

    private static bool Steer(PlayerInput inp, Side me, float tx, float ty)
    {
        float dx = tx - me.Cx, dy = ty - me.Cy;
        var dead = 0.9f + Math.Min(1f, me.Held / (float)Duel.CursorRampTicks) * 0.4f;
        inp.Dx = dx > dead ? 1 : dx < -dead ? -1 : 0;
        inp.Dy = dy > dead ? 1 : dy < -dead ? -1 : 0;
        return Math.Abs(dx) < 1.6f && Math.Abs(dy) < 1.6f;
    }
}
