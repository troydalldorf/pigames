namespace Hearthstead.Bits;

/// <summary>
/// The computer rival. It plays through the same stick and buttons as a person (it walks, climbs, digs
/// and jumps down the well), only a bit slower, and in Hide and Seek it only knows what a person could.
/// </summary>
public sealed partial class Round
{
    private const double RivalDig = .5, RivalWalk = .8;

    private static double TurnTo(Player p, double x, double y, double z)
    {
        double dx = x - p.X, dz = z - p.Z, e = Wrap(Math.Atan2(dx, dz) - p.Yaw), t = Math.Atan2((y - p.Y - p.Side * .72) * p.Side, Far(dx, dz));
        p.Yaw += e * Math.Min(1, 6 * Dt);
        p.Pitch += (t - p.Pitch) * Math.Min(1, 6 * Dt);
        return Math.Abs(e) + Math.Abs(t - p.Pitch);
    }

    /// <summary>Steers towards a spot, through the well if it's on the other side. Returns the distance left.</summary>
    public double Drive(Player p, double tx, double tz, int side)
    {
        var m = p.Mind;
        var cross = side != p.Side;
        if (cross) (tx, tz) = (World.WellX + .5, 24.5);
        double dx = tx - p.X, dz = tz - p.Z, d = Far(dx, dz), want = Math.Atan2(dx, dz);
        if (!cross)
        {
            // Walk round the well, not into it.
            double qx = World.WellX + .5 - p.X, qz = 24.5 - p.Z, q = Far(qx, qz), off = Wrap(want - Math.Atan2(qx, qz));
            if (p.Grounded && q < 4.6 && d > q && Math.Abs(off) < .9) want += (off < 0 ? -1 : 1) * (1.15 - Math.Abs(off) * .5);
        }
        if (m.Unstick > 0) want += m.Veer;
        var e = Wrap(want - p.Yaw) * p.Side;
        p.Pad.Right = e > .1;
        p.Pad.Left = e < -.1;
        p.Pad.Up = Math.Abs(e) < .7 && d > .35;
        if (m.Unstick <= 0) p.Pitch *= 1 - 3 * Dt;
        if (m.Unstick <= 0 && (m.CheckTime += Dt) > .6)
        {
            m.CheckTime = 0;
            if (Far(p.X - m.LastX, p.Z - m.LastZ) < .4 && p.Grounded && d > .6)
            {
                // Takes turns: dig straight ahead, then step round to one side.
                m.Unstick = 1.6;
                m.Veer = m.Stuck % 2 == 0 ? 0 : Random.Next(2) == 0 ? 1.2 : -1.2;
                if (++m.Stuck > 5)
                {
                    m.Stuck = 0;
                    Spawn(p, (int)p.X, (int)p.Z, p.Side);
                }
            }
            else m.Stuck = 0;
            (m.LastX, m.LastZ) = (p.X, p.Z);
        }
        if (m.Unstick > 0)
        {
            m.Unstick -= Dt;
            if (m.Veer != 0) p.Pad.Red = m.Unstick % .4 < .2;
            else
            {
                if (InTheWay(p, want) is { } b)
                {
                    p.Pad.Left = p.Pad.Right = false;
                    p.Pad.Up = TurnTo(p, b.X + .5, b.Y + .5, b.Z + .5) < .5;
                }
                else p.Pitch = .7; // Nothing beside it, so a ceiling: dig up.
                p.Pad.Green = true;
            }
        }
        return cross ? 99 : d;
    }

    /// <summary>The block the body (not just the eyes) would walk into that way, head height first, or null.</summary>
    private (int X, int Y, int Z)? InTheWay(Player p, double heading)
    {
        double sx = Math.Sin(heading) * .25, sz = Math.Cos(heading) * .25;
        foreach (var up in new[] { .7, -.7, 1.5 })
        foreach (var (a, b) in new[] { (0, 0), (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            int x = (int)Math.Floor(p.X + sx + a * World.HalfWide), y = (int)Math.Floor(p.Y + up * p.Side), z = (int)Math.Floor(p.Z + sz + b * World.HalfWide);
            if (World.Solid(x, y, z) && World.Cells[World.At(x, y, z)] != Blocks.Hearth) return (x, y, z);
        }
        return null;
    }

    private void Think(Player p)
    {
        p.Pad = default;
        if (p.Locked || p.Masked || p.Dead > 0) return;
        switch (Kind)
        {
            case GameKind.GoldRush: ThinkRush(p); break;
            case GameKind.Paintball: ThinkPaint(p); break;
            case GameKind.HideAndSeek when p.Id != Hider: ThinkSeek(p); break;
        }
    }

    private void ThinkRush(Player p)
    {
        var m = p.Mind;
        // Home with the lot, or with what there is when time's short or an ore was out of reach.
        if (HasAll(p) || p.Carried.Sum() > 0 && (Length - Time < 40 || m.Skip.Count > 0))
        {
            Drive(p, 24.5, 24.5, 1);
            return;
        }
        if ((m.Rest -= Dt) > 0) return;
        m.OreTime += Dt;
        m.OreTotal += Dt;
        if (m.OreTotal > 25) m.OreTime = 11;
        if (m.Ore < 0 || World.Cells[m.Ore] != m.OreKind || Need(p, m.OreKind) == 0 || m.OreTime > 10)
        {
            if (chain.Any(c => c.Player == p)) return;
            if (m.OreTime > 10) m.Skip.Add(m.Ore);
            var had = m.Ore >= 0;
            m.OreTime = m.OreTotal = 0;
            m.Ore = -1;
            var best = double.MaxValue;
            for (var i = 0; i < World.N; i++)
            {
                var b = World.Cells[i];
                if (!Blocks.IsOre(b) || Need(p, b) == 0 || m.Skip.Contains(i)) continue;
                var (x, y, z) = World.Where(i);
                var s = y >= World.Core ? 1 : -1;
                var cost = Far(x - p.X, z - p.Z) + (s == p.Side ? 0 : 26) + (s > 0 ? Math.Max(0, World.TopAt(x, z) - y) * 4 : 0);
                if (cost < best) (best, m.Ore, m.OreKind) = (cost, i, b);
            }
            if (had) m.Rest = 3 + Random.NextDouble() * 3; // Has a look round first.
            return;
        }
        var (ox, oy, oz) = World.Where(m.Ore);
        var side = oy >= World.Core ? 1 : -1;
        var d = Far(ox + .5 - p.X, oz + .5 - p.Z);
        if (side == p.Side && d < 2.6 && p.Grounded) p.Pad.Green = TurnTo(p, ox + .5, oy + .5, oz + .5) < .25;
        else
        {
            if (side != p.Side || d > 6) m.OreTime = Math.Min(m.OreTime, 3);
            Drive(p, ox + .5, oz + .5, side);
        }
    }

    private void ThinkPaint(Player p)
    {
        var m = p.Mind;
        var q = Rival(p)!;
        var d = Far(q.X - p.X, q.Z - p.Z);
        m.Wait -= Dt;
        m.WrongSide = q.Side != p.Side ? m.WrongSide + Dt : 0;
        var clear = q.Side == p.Side && d < 15 && Sees(p, q);
        if (clear && m.Wait is < 0 and > -1.7 && q.Safe <= 0)
        {
            var e = Wrap(Math.Atan2(q.X - p.X, q.Z - p.Z) + Math.Sin(Clock * 2.3) * .12 - p.Yaw) * p.Side;
            p.Pad.Right = e > .05;
            p.Pad.Left = e < -.05;
            p.Pad.Green = Math.Abs(e) < .16;
            p.Pad.Up = d > 7;
            return;
        }
        if (m.Wait < (clear ? -1.7 : -1) || !m.HasGoal)
        {
            m.HasGoal = true;
            m.Wait = 1 + Random.NextDouble();
            var t = Random.NextDouble() * Math.Tau;
            (m.GoalX, m.GoalZ) = Pull(q.X + Math.Cos(t) * 5, q.Z + Math.Sin(t) * 5, 10);
        }
        Drive(p, m.GoalX, m.GoalZ, m.WrongSide > 4 ? q.Side : p.Side);
    }

    private static (double, double) Pull(double x, double z, double max)
    {
        var r = Far(x - 24, z - 24);
        return r > max ? (24 + (x - 24) * max / r, 24 + (z - 24) * max / r) : (x, z);
    }

    private void ThinkSeek(Player p)
    {
        var m = p.Mind;
        var q = Rival(p)!;
        double flat = Far(q.X - p.X, q.Z - p.Z), d = Math.Sqrt(flat * flat + (q.Y - p.Y) * (q.Y - p.Y));
        var same = q.Side == p.Side;
        if (!m.Locked && same)
        {
            var clear = d < 14 && Sees(p, q);
            if (clear && !q.Masked)
                m.Locked = d < 11 && Math.Abs(Wrap(Math.Atan2(q.X - p.X, q.Z - p.Z) - p.Yaw)) < .8;
            else
            {
                // Up close a disguise looks a little off, and a dug-in hider leaves a patch of fresh wall.
                var chance = q.Masked ? d < 2.6 ? .1 : d < 5 ? .02 : 0 : d < 5.5 ? .16 : 0;
                m.Locked = Random.NextDouble() < chance * Dt;
            }
        }
        if (d > 13 || !same) m.Locked = false;
        if (m.Locked)
        {
            if (flat < 2.7) p.Pad.Green = TurnTo(p, q.X, q.Masked ? q.Y - q.Side * .45 : q.Y, q.Z) < .4;
            else Drive(p, q.X, q.Z, q.Side);
            return;
        }
        if (!m.HasGoal || m.Arrived || (m.GoalTime -= Dt) < 0)
        {
            double r = Random.NextDouble() * (m.HasGuess ? 5 : 10), t = Random.NextDouble() * Math.Tau;
            (m.GoalX, m.GoalZ) = Pull((m.HasGuess ? m.GuessX : 24) + Math.Cos(t) * r, (m.HasGuess ? m.GuessZ : 24) + Math.Sin(t) * r, 11);
            (m.GoalSide, m.GoalTime, m.Arrived, m.HasGoal) = (m.GuessSide, 6, false, true);
        }
        if (Drive(p, m.GoalX, m.GoalZ, m.GoalSide) < 1) m.Arrived = true;
    }

    /// <summary>The computer picks a spot, on either side, and copies a block next to it.</summary>
    public void HideComputer(Player p)
    {
        for (var i = 0; i < 300; i++)
        {
            double a = Random.NextDouble() * Math.Tau, r = 4 + Random.NextDouble() * 8;
            var side = Random.NextDouble() < .35 ? -1 : 1;
            if (!PutAt(p, (int)(24 + Math.Cos(a) * r), (int)(24 + Math.Sin(a) * r), side)) continue;
            int x = (int)p.X, y = (int)Math.Floor(p.Y - side * .6), z = (int)p.Z;
            byte id = 0;
            foreach (var (u, v) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (2, 0), (0, 2) })
                if (World.Solid(x + u, y, z + v) && World.Cells[World.At(x + u, y, z + v)] is not Blocks.Dirt and var b) id = b;
            if (id == 0 && i < 200) continue;
            if (Mask(p, id == 0 ? side > 0 ? Blocks.Stone : Blocks.Slate : id)) return;
        }
    }
}
