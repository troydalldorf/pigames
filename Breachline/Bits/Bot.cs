namespace Breachline.Bits;

/// <summary>
/// A computer soldier for the sim: it lines up eight-way shots, pushes forward, revives its
/// partner, frees prisoners, grenades bunkers and mortar pits, rides the half-track and takes the
/// gate. <c>blunder</c> is how often it loses its head for half a second.
/// </summary>
public sealed class Bot
{
    private readonly Random rng;
    private readonly float blunder;
    private int dodge, dodgeDy, daze, dazeDx, dazeDy, still, anchorTick, escape, escDx, escDy, push, camTick;
    private float lastX, lastY, anchorX, anchorY, lastCam;

    public Bot(Random rng, float blunder = 0.1f)
    {
        this.rng = rng;
        this.blunder = blunder;
    }

    public SoldierInput Decide(Field f, int id)
    {
        var s = f.Soldiers[id];
        if (s.Out || s.Down > 0) return default;
        if (s.Riding != null) return Ride(f, s, s.Riding);
        if (daze > 0)
        {
            daze--;
            return new SoldierInput { Dx = dazeDx, Dy = dazeDy };
        }
        if (rng.NextDouble() < blunder * 0.01)
        {
            daze = 30;
            (dazeDx, dazeDy) = (rng.Next(3) - 1, rng.Next(3) - 1);
        }

        if (escape > 0)
        {
            escape--;
            return new SoldierInput { Dx = escDx, Dy = escDy };
        }
        // Wedged for two seconds: head off in any open direction for a moment.
        if (MathF.Abs(s.X - anchorX) + MathF.Abs(s.Y - anchorY) > 3) (anchorX, anchorY, anchorTick) = (s.X, s.Y, f.Tick);
        else if (f.Tick - anchorTick > 120 && (s.Partner(f) is not { Down: > 0 }))
        {
            anchorTick = f.Tick;
            for (var tries = 0; tries < 12; tries++)
            {
                (escDx, escDy) = (rng.Next(3) - 1, rng.Next(3) - 1);
                if ((escDx != 0 || escDy != 0) && f.BodyFree(s.X + escDx * 3, s.Y + escDy * 3)) break;
            }
            escape = 40;
        }
        // The front hasn't moved for ten seconds: stop trading shots and push on.
        if (f.Cam > lastCam + 4 || f.Versus || f.Locked) (lastCam, camTick) = (f.Cam, f.Tick);
        else if (f.Tick - camTick > 600) { push = 300; camTick = f.Tick; }
        if (push > 0) push--;

        var inp = f.Versus ? Duel(f, s) : Push(f, s);
        if (Evade(f, s, ref inp)) return inp;

        // Walked into something: slide round it for a moment.
        var moved = MathF.Abs(s.X - lastX) + MathF.Abs(s.Y - lastY) > 0.05f;
        (lastX, lastY) = (s.X, s.Y);
        if (!moved && (inp.Dx != 0 || inp.Dy != 0)) still++;
        else still = 0;
        if (still > 8 && dodge == 0)
        {
            dodge = 20 + rng.Next(20);
            dodgeDy = s.Y > 44 ? -1 : s.Y < 20 ? 1 : rng.Next(2) == 0 ? -1 : 1;
            if (!f.BodyFree(s.X, s.Y + dodgeDy * 2)) dodgeDy = -dodgeDy;
            still = 0;
        }
        if (dodge > 0)
        {
            dodge--;
            inp.Dy = dodgeDy;
            if (dodge % 10 < 4) inp.Dx = 0;
        }
        return inp;
    }

    /// <summary>Steps out of a marked landing spot, or sideways from a shot that would hit.</summary>
    private bool Evade(Field f, Soldier s, ref SoldierInput inp)
    {
        if (rng.NextDouble() < blunder * 2) return false;
        foreach (var l in f.Lobs)
        {
            if (l.Kind is not (LobKind.EnemyGrenade or LobKind.Mortar) && !(f.Versus && l.Owner != s.Id && l.Kind == LobKind.Grenade)) continue;
            float dx = s.X - l.X1, dy = s.Y - l.Y1;
            if (dx * dx + dy * dy > 49 || l.Dur - l.T > 45) continue;
            var (mx, my) = (Math.Sign(dx == 0 ? 1 : dx), Math.Sign(dy == 0 ? (s.Y < 32 ? 1 : -1) : dy));
            if (!f.BodyFree(s.X + mx * 2, s.Y + my * 2)) (mx, my) = (-mx, my);
            inp = new SoldierInput { Dx = mx, Dy = my, Fire = inp.Fire };
            return true;
        }
        foreach (var b in f.Bullets)
        {
            if (b.Owner == s.Id || (!f.Versus && b.Owner >= 0)) continue;
            float rx = s.X - b.X, ry = s.Y - b.Y, v2 = b.Vx * b.Vx + b.Vy * b.Vy;
            var t = (rx * b.Vx + ry * b.Vy) / v2;
            if (t < 0 || t > 22) continue;
            float cx = b.X + b.Vx * t - s.X, cy = b.Y + b.Vy * t - s.Y;
            if (cx * cx + cy * cy > 4) continue;
            // Sidestep across the shot's path.
            float px = -b.Vy, py = b.Vx;
            if (px * cx + py * cy > 0) { px = -px; py = -py; }
            int sx = MathF.Abs(px) > 0.3f * MathF.Sqrt(v2) ? Math.Sign(px) : 0, sy = MathF.Abs(py) > 0.3f * MathF.Sqrt(v2) ? Math.Sign(py) : 0;
            if (!f.BodyFree(s.X + sx * 2, s.Y + sy * 2)) { sx = -sx; sy = -sy; }
            inp = new SoldierInput { Dx = sx, Dy = sy, Fire = inp.Fire };
            return true;
        }
        return false;
    }

    private static (int, int) Q8(float dx, float dy)
    {
        var a = MathF.Round(MathF.Atan2(dy, dx) / (MathF.PI / 4)) * (MathF.PI / 4);
        return ((int)MathF.Round(MathF.Cos(a)), (int)MathF.Round(MathF.Sin(a)));
    }

    /// <summary>Moves to line up an eight-way shot at (tx, ty) and fires once it's lined up.</summary>
    private static SoldierInput Engage(Soldier s, float tx, float ty, float keep)
    {
        var inp = new SoldierInput();
        float dx = tx - s.X, dy = ty - s.Y, ax = MathF.Abs(dx), ay = MathF.Abs(dy), d = MathF.Sqrt(dx * dx + dy * dy);
        float e1 = ay, e2 = ax, e3 = MathF.Abs(ax - ay) / 1.4f, m = MathF.Min(e1, MathF.Min(e2, e3));
        if (m == e1) inp.Dy = Math.Sign(dy);
        else if (m == e2) inp.Dx = Math.Sign(dx);
        else if (ax > ay) { if (d > keep) inp.Dx = Math.Sign(dx); else inp.Dy = -Math.Sign(dy); }
        else { if (d > keep) inp.Dy = Math.Sign(dy); else inp.Dx = -Math.Sign(dx); }
        if (m < 1.2f) { inp.Dx = 0; inp.Dy = 0; }
        if (d < keep * 0.7f) { inp.Dx = -Math.Sign(dx); }
        if (m < 2f)
        {
            // Face the target, then hold fire so the facing stays put.
            var (fx, fy) = Q8(dx, dy);
            if (s.Fx != fx || s.Fy != fy) return new SoldierInput { Dx = fx, Dy = fy };
            inp.Fire = true;
        }
        return inp;
    }

    private SoldierInput Push(Field f, Soldier s)
    {
        var o = f.Partner(s);
        if (o != null && o.Down > 0 && !o.Out)
        {
            var near = f.NearestEnemy(s.X, s.Y, 9);
            if (near != null && MathF.Abs(o.X - s.X) < 4 && MathF.Abs(o.Y - s.Y) < 4) { var e = Engage(s, near.X, near.Y, 6); e.Dx = e.Dy = 0; return e; }
            return new SoldierInput { Dx = MathF.Abs(o.X - s.X) > 1.5f ? Math.Sign(o.X - s.X) : 0, Dy = MathF.Abs(o.Y - s.Y) > 1.5f ? Math.Sign(o.Y - s.Y) : 0 };
        }

        var v = f.Vehicle;
        if (v != null && !v.Dead && v.Burn == 0 && v.Fuel > 0.3f && (v.Driver < 0 || v.Gunner < 0) && MathF.Abs(v.X - s.X) < 34)
        {
            var close = f.NearestEnemy(s.X, s.Y, 14);
            if (close != null) return Engage(s, close.X, close.Y, 10);
            var go = new SoldierInput { Dx = MathF.Abs(v.X - s.X) > 2 ? Math.Sign(v.X - s.X) : 0, Dy = MathF.Abs(v.Y + (s.Y < v.Y ? -5 : 5) - s.Y) > 1 ? Math.Sign(v.Y + (s.Y < v.Y ? -5 : 5) - s.Y) : 0 };
            if (MathF.Abs(v.X - s.X) < 7 && MathF.Abs(v.Y - s.Y) < 6) go.Action = true;
            return go;
        }

        // The gate: knock out the ports from in front, then go in for the gun.
        var g = f.Gate;
        if (g != null && f.Locked)
        {
            var port = g.Ports.Where(p => p.Alive).OrderBy(p => MathF.Abs(p.Y - s.Y)).FirstOrDefault();
            var threat = f.NearestEnemy(s.X, s.Y, 16);
            if (threat != null) return Engage(s, threat.X, threat.Y, 10);
            if (port != null)
            {
                if (s.Grenades > 0 && MathF.Abs(port.Y - s.Y) < 3 && port.X - s.X is > 14 and < 21 && rng.Next(20) == 0)
                    return new SoldierInput { Dx = 1, Grenade = true };
                var inp = Engage(s, port.X, port.Y, 18);
                if (port.X - s.X < 14) inp.Dx = -1;
                return inp;
            }
            if (!g.GunDead)
            {
                if (s.X < g.X - 2) return Toward(s, s.X < g.X - 10 || MathF.Abs(s.Y - 32) < 2 ? g.X + 2 : g.X - 8, 32);
                if (s.Grenades > 0 && rng.Next(30) == 0) return new SoldierInput { Dx = 1, Grenade = true };
                return Engage(s, g.GunX, g.GunY, 8);
            }
        }

        var t = f.NearestEnemy(s.X, s.Y, push > 0 ? 10 : 36);
        if (t != null && t.Kind is EnemyKind.Mortar or EnemyKind.Sniper && s.Grenades > 0 && s.GrenadeCool == 0)
        {
            var d = MathF.Sqrt((t.X - s.X) * (t.X - s.X) + (t.Y - s.Y) * (t.Y - s.Y));
            if (d is > 13 and < 22)
            {
                var (fx, fy) = Q8(t.X - s.X, t.Y - s.Y);
                var (ux, uy) = Field.Dir(fx, fy);
                float lx = s.X + ux * Field.GrenadeRange - t.X, ly = s.Y + uy * Field.GrenadeRange - t.Y;
                if (lx * lx + ly * ly < 20) return new SoldierInput { Dx = fx, Dy = fy, Grenade = true };
            }
        }
        if (t != null) return Engage(s, t.X, t.Y, t.Kind == EnemyKind.Jeep ? 16 : 12);

        foreach (var b in f.Bunkers)
        {
            if (!b.Alive || !f.OnScreen(b.X) || s.Grenades == 0 || s.GrenadeCool > 0) continue;
            float bx = b.X + 3.5f, by = b.Y + 3;
            var (fx, fy) = Q8(bx - s.X, by - s.Y);
            var (ux, uy) = Field.Dir(fx, fy);
            float lx = s.X + ux * Field.GrenadeRange - bx, ly = s.Y + uy * Field.GrenadeRange - by;
            if (lx * lx + ly * ly < 25) return new SoldierInput { Dx = fx, Dy = fy, Grenade = true };
            if (MathF.Abs(bx - s.X) < 26) return Toward(s, bx - (by < 32 ? 9 : 9), by < 32 ? by + 13 : by - 13);
        }
        foreach (var c in f.Cages)
            if (!c.Open && f.OnScreen(c.X) && MathF.Abs(c.X - s.X) < 34)
                return Engage(s, c.X + 2.5f, c.Y + 2.5f, 10);

        var flareAhead = f.Flares.Any(fl => fl.X > s.X && fl.X < s.X + 30) || f.Lobs.Any(l => l.Kind == LobKind.Flare);
        var lane = Lane(f, s);
        var adv = new SoldierInput { Dx = 1, Dy = MathF.Abs(lane - s.Y) > 1.5f ? Math.Sign(lane - s.Y) : 0 };
        if (o != null && !o.Out && s.X > o.X + 14) adv.Dx = 0;
        if (s.X > f.Cam + 44) adv.Dx = 0;
        if (f.Night && !flareAhead && s.FlareCool == 0 && rng.Next(40) == 0) { adv.Dx = 1; adv.Dy = 0; adv.Action = true; }
        return adv;
    }

    private static SoldierInput Toward(Soldier s, float x, float y) => new()
    {
        Dx = MathF.Abs(x - s.X) > 1 ? Math.Sign(x - s.X) : 0,
        Dy = MathF.Abs(y - s.Y) > 1 ? Math.Sign(y - s.Y) : 0,
    };

    /// <summary>Which row to walk along: beside the track, or right on it near a river so it finds the bridge.</summary>
    private static float Lane(Field f, Soldier s)
    {
        var path = f.PathY(s.X + 6);
        for (var x = 1; x < 14; x++)
            if (f.At(s.X + x, s.Y) == Cell.Water || f.At(s.X + x, path) == Cell.Water || f.At(s.X + x, path) == Cell.Bridge)
                return path;
        var offset = f.Soldiers.Length == 1 ? 0 : s.Id == 0 ? 6 : -6;
        return Math.Clamp(path + offset, 6, 57);
    }

    private SoldierInput Duel(Field f, Soldier s)
    {
        var o = f.Soldiers[1 - s.Id];
        var c = f.Crate;
        if (c != null && c.Cool == 0 && s.Spread == 0 && (!o.Standing || rng.Next(3) == 0) && MathF.Abs(s.X - 32) + MathF.Abs(s.Y - 32) < 26)
            return Toward(s, 32, 32);
        if (!o.Standing) return Toward(s, 32 + (s.Id == 0 ? 6 : -6), s.Id == 0 ? 44 : 20);
        var inp = Engage(s, o.X, o.Y, 14);
        if (s.Grenades > 0 && s.GrenadeCool == 0 && rng.Next(90) == 0)
        {
            var d = MathF.Sqrt((o.X - s.X) * (o.X - s.X) + (o.Y - s.Y) * (o.Y - s.Y));
            if (d is > 12 and < 24)
            {
                var (fx, fy) = Q8(o.X - s.X, o.Y - s.Y);
                return new SoldierInput { Dx = fx, Dy = fy, Grenade = true };
            }
        }
        if (dodge == 0 && rng.NextDouble() < 0.02) { dodge = 8 + rng.Next(14); dodgeDy = 0; }
        if (dodge > 0) { inp.Dx = s.Id == 0 ? 1 : -1; inp.Fire = false; }
        return inp;
    }

    private SoldierInput Ride(Field f, Soldier s, Vehicle v)
    {
        var mate = f.Partner(s);
        if (v.Burn > 0 || v.Fuel < 0.08f || (mate is { Down: > 0, Out: false } && mate.Riding == null)) return new SoldierInput { Action = rng.Next(4) == 0 };
        var inp = new SoldierInput();
        if (v.Driver == s.Id)
        {
            var ahead = v.X < f.Cam + 34 || f.Soldiers.All(x => x.Riding == v || x.Out);
            if (v.X > f.Cam + 50) ahead = false;
            inp.Dx = ahead ? 1 : 0;
            var want = f.PathY(v.X + 10);
            inp.Dy = MathF.Abs(want - v.Y) > 1 ? Math.Sign(want - v.Y) : 0;
            var moved = MathF.Abs(v.X - lastX) + MathF.Abs(v.Y - lastY) > 0.05f;
            (lastX, lastY) = (v.X, v.Y);
            if (!moved && inp.Dx != 0) still++;
            else still = 0;
            if (still > 20) { dodge = 30; dodgeDy = v.Y > 32 ? -1 : 1; still = 0; }
            if (dodge > 0) { dodge--; inp.Dy = dodgeDy; }
            inp.Fire = f.Enemies.Any(e => e.X > v.X && e.X < v.X + 40 && MathF.Abs(e.Y - v.Y) < 2.5f);
        }
        else
        {
            var t = f.NearestEnemy(v.X, v.Y, 40);
            if (t != null)
            {
                (inp.Dx, inp.Dy) = Q8(t.X - v.X, t.Y - v.Y);
                var a = MathF.Atan2(inp.Dy, inp.Dx) - v.Turret;
                while (a > MathF.PI) a -= MathF.PI * 2;
                while (a < -MathF.PI) a += MathF.PI * 2;
                inp.Fire = MathF.Abs(a) < 0.2f;
            }
        }
        return inp;
    }
}

internal static class BotExtensions
{
    public static Soldier? Partner(this Soldier s, Field f) => f.Partner(s);
}
