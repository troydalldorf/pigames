namespace WreckingRun.Bits;

/// <summary>
/// Drives a buggy with nothing but the stick and buttons. With the cannon it works through the base:
/// gate, barracks, prison, then the chimney onto the radar. With the fast gun it covers its partner
/// and picks up prisoners. As a person's partner it stays close rather than winning the raid for them.
/// </summary>
public sealed class Bot
{
    private const int N = Yard.N;
    private readonly bool partner;
    private readonly short[] far = new short[N * N];
    private readonly bool[] open = new bool[N * N];
    private readonly int[] queue = new int[N * N];
    private int goalX = -1, goalY, goalHalf, routedAt = -999, routedRaid = -1;

    public Bot(bool partner = false) => this.partner = partner;

    public DriverInput Decide(Yard y, int id)
    {
        var me = y.Drivers[id];
        var mate = y.Drivers[1 - id];
        var k = new DriverInput();
        if (!me.Standing || y.Won || y.Over) return k;

        if (Flee(y, me, ref k)) return k;

        // With the only other driver out of the raid, somebody has to carry the cannon.
        if (me.FastGun && mate.Out && !partner && !me.OnFoot) { k.Swap = true; return k; }

        Foe? foe = null;
        var range = me.FastGun || me.OnFoot ? 28f : 16f;
        foreach (var f in y.Foes)
            if (f.Hp > 0 && Yard.Dist(f.X, f.Y, me.X, me.Y) is var r && r < range && y.Sees(me.X, me.Y, f.X, f.Y)) (range, foe) = (r, f);
        var light = me.FastGun || me.OnFoot;

        if (me.OnFoot)
        {
            var pad = y.Pads.FirstOrDefault(p => p.Id == id);
            if (pad != null) Go(y, me, (int)pad.X, (int)pad.Y, ref k);
            else if (foe == null) Follow(y, me, mate, ref k);
            if (foe != null) Shoot(me, MathF.Atan2(foe.Y - me.Y, foe.X - me.X), light, ref k);
            return k;
        }

        if (foe != null)
        {
            var a = MathF.Atan2(foe.Y - me.Y, foe.X - me.X);
            // The cannon only has the stick's eight ways, so it leaves foes it can't line up on.
            if (light || Yard.AngleGap(a, Snap(a)) < 0.16f)
            {
                if (light && mate.Standing) Follow(y, me, mate, ref k);
                Shoot(me, a, light, ref k);
                return k;
            }
        }

        var crate = y.Crates.FirstOrDefault();
        if (crate != null && me.Armour <= Yard.MaxArmour / 2) { Go(y, me, (int)crate.X, (int)crate.Y, ref k); return k; }

        if (me.FastGun)
        {
            var waiting = y.Prisoners.FirstOrDefault(p => !p.Gone && p.Wait <= 0);
            if (waiting != null && Go(y, me, (int)waiting.X, (int)waiting.Y, ref k) >= 0) return k;
            Follow(y, me, mate, ref k);
            return k;
        }

        if (partner && mate.Standing && Yard.Dist(mate.X, mate.Y, me.X, me.Y) > 26) { Follow(y, me, mate, ref k); return k; }
        Demolish(y, me, ref k);
        return k;
    }

    private static bool Flee(Yard y, Driver me, ref DriverInput k)
    {
        foreach (var f in y.Falls)
        {
            if (f.Dx == 0 && f.Dy == 0) continue;
            var (x, t, w, h) = f.Strip(f.Building.Reach);
            if (me.X <= x - 4 || me.X >= x + w + 4 || me.Y <= t - 4 || me.Y >= t + h + 4) continue;
            if (f.Dx != 0) k.Dy = me.Y < t + h / 2f ? -1 : 1;
            else k.Dx = me.X < x + w / 2f ? -1 : 1;
            return true;
        }
        foreach (var c in y.Charges)
        {
            if (Yard.Dist(c.X, c.Y, me.X, me.Y) >= 9) continue;
            k.Dx = me.X > c.X ? 1 : -1;
            k.Dy = Math.Sign(me.Y - c.Y);
            return true;
        }
        return false;
    }

    private void Demolish(Yard y, Driver me, ref DriverInput k)
    {
        // Plan rows turn over with the base, and "up the plan" turns with them.
        var down = y.Flipped ? -MathF.PI / 2 : MathF.PI / 2;
        int top = y.Flipped ? 2 : 0, bottom = 2 - top;
        if (me.X < 14)
        {
            var shut = 0;
            for (var row = 29; row <= 34; row++) if (y.SolidAt(14, row) || y.SolidAt(15, row)) shut = row;
            if (shut > 0) { From(y, me, 8, Math.Clamp(shut, 30, 33), 0, ref k); return; }
        }
        var barracks = y[BuildingKind.Barracks];
        if (!barracks.Dead) { From(y, me, barracks.Posts[bottom] > 0 ? 23 : 31, y.Row(23), -down, ref k); return; }
        var prison = y[BuildingKind.Prison];
        if (!prison.Dead && prison.Breach == null) { From(y, me, 27, y.Row(41), down, ref k); return; }
        if (!prison.Dead && y.Prisoners.Any(p => !p.Gone)) { Go(y, me, 27, y.Row(43), ref k); return; }
        if (!y[BuildingKind.Chimney].Dead) { From(y, me, 41, y.Row(21), down, ref k); return; }
        var radar = y[BuildingKind.Radar];
        if (!radar.Dead && y.Falls.Count == 0) From(y, me, radar.Posts[top] > 0 ? 49 : 58, y.Row(19), down, ref k);
    }

    /// <summary>Goes to a spot and fires from it.</summary>
    private void From(Yard y, Driver me, int x, int row, float aim, ref DriverInput k)
    {
        var left = Go(y, me, x, row, ref k);
        if (left < 0 || left >= 2) return;
        k.Dx = k.Dy = 0;
        Shoot(me, aim, false, ref k);
    }

    private void Follow(Yard y, Driver me, Driver mate, ref DriverInput k)
    {
        if (!mate.Standing) return;
        int x = Math.Max(4, (int)mate.X - 3), row = (int)mate.Y + (mate.Y > 32 ? -7 : 7);
        if (Yard.Dist(x, row, me.X, me.Y) > 7) Go(y, me, x, row, ref k);
    }

    private static float Snap(float a) => MathF.Round(a / (MathF.PI / 4)) * (MathF.PI / 4);

    /// <summary>Fires if the gun already points the right way; otherwise lets go of fire and pushes the stick that way.</summary>
    private static void Shoot(Driver me, float a, bool light, ref DriverInput k)
    {
        if (Yard.AngleGap(me.Aim, a) < (light ? Yard.AimHelp - 0.01f : 0.17f)) { k.Fire = true; return; }
        a = Snap(a);
        k.Dx = (int)MathF.Round(MathF.Cos(a));
        k.Dy = (int)MathF.Round(MathF.Sin(a));
    }

    /// <summary>Sets the stick along the shortest way there. Returns the steps left, or -1 with no way through.</summary>
    private int Go(Yard y, Driver me, int x, int row, ref DriverInput k)
    {
        if (x != goalX || row != goalY || me.Half != goalHalf || y.Raid != routedRaid || Math.Abs(y.RaidTicks - routedAt) > 24)
        {
            (goalX, goalY, goalHalf, routedRaid, routedAt) = (x, row, me.Half, y.Raid, y.RaidTicks);
            Flood(y);
        }
        int cx = (int)MathF.Round(me.X), cy = (int)MathF.Round(me.Y);
        var here = far[cy * N + cx];
        if (here <= 0) return here;
        var best = here;
        for (var j = -1; j <= 1; j++)
        for (var i = -1; i <= 1; i++)
        {
            if ((i == 0 && j == 0) || !Yard.Inside(cx + i, cy + j)) continue;
            var d = far[(cy + j) * N + cx + i];
            if (d < 0 || d >= best || (i != 0 && j != 0 && (far[cy * N + cx + i] < 0 || far[(cy + j) * N + cx] < 0))) continue;
            (best, k.Dx, k.Dy) = (d, i, j);
        }
        return here;
    }

    private void Flood(Yard y)
    {
        Array.Fill(far, (short)-1);
        for (var j = 0; j < N; j++) for (var i = 0; i < N; i++) open[j * N + i] = y.Fits(i, j, goalHalf);
        int head = 0, tail = 0;
        // The spot itself may be blocked; start from the nearest ring around it that isn't.
        for (var r = 0; r < 5 && tail == 0; r++)
        for (var j = -r; j <= r; j++)
        for (var i = -r; i <= r; i++)
            if (Yard.Inside(goalX + i, goalY + j) && (goalY + j) * N + goalX + i is var s && open[s] && far[s] < 0) { far[s] = 0; queue[tail++] = s; }
        while (head < tail)
        {
            var s = queue[head++];
            int i = s % N, j = s / N;
            if (i > 0) Visit(s - 1);
            if (i < N - 1) Visit(s + 1);
            if (j > 0) Visit(s - N);
            if (j < N - 1) Visit(s + N);
            void Visit(int t) { if (open[t] && far[t] < 0) { far[t] = (short)(far[s] + 1); queue[tail++] = t; } }
        }
    }
}
