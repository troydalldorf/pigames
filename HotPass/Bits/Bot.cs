namespace HotPass.Bits;

/// <summary>
/// A computer cook. Each time it's free it looks over the kitchen and takes the most urgent job it
/// can reach: fire first, then food coming off the heat, plates ready to serve, chopping, moving
/// loose food on, plates, and fetching what the tickets still need. It works through the same
/// stick and buttons as a player. Across a pass it hands food over by leaving it on the counter.
/// Used for the 1P sous-chef (slowed) and by the sim for both seats.
/// </summary>
public sealed class Bot
{
    private sealed class Job
    {
        public float Pri;
        public int D, Sx, Sy, Gx, Gy;
        public char Act; // 'r' red, 'c' chop, 's' spray
        public Part? Want;
        public bool WantPlate;
        public List<(int X, int Y)> Path = new();
    }

    private readonly int reactTicks;
    private Job? job;
    private int cool, wait, pulse, stuck, dodgeT;
    private (int X, int Y) dodge;
    private float lastX, lastY;

    /// <summary>How long it pauses on arriving before it acts, in ticks. The sous-chef is slower than the sim's bots.</summary>
    public Bot(int reactTicks = 8, int startDelay = 0, int seed = 0)
    {
        this.reactTicks = reactTicks;
        cool = startDelay;
        random = new Random(seed);
    }

    private readonly Random random;
    private int react;

    public bool Busy => job != null;
    public (int X, int Y)? Target => job == null ? null : (job.Sx, job.Sy);
    private Part? WantPart => job?.Want;
    private bool WantsPlate => job?.WantPlate == true;

    public ChefInput Think(Kitchen k, Chef c, Bot? partner)
    {
        var input = new ChefInput();
        if (k.Over) return input;
        if (dodgeT > 0)
        {
            dodgeT--;
            input.Dx = dodge.X;
            input.Dy = dodge.Y;
            return input;
        }
        if (cool > 0) { cool--; return input; }
        if (job != null && job.Pri > 0 && k.Ticks % 30 == 0 && c.Hold == null && k.Fires > 0) job = null;
        if (job == null)
        {
            job = Plan(k, c, partner);
            wait = 0;
            // Like a person, it isn't equally quick every time.
            react = reactTicks + random.Next(reactTicks / 2 + 1);
            stuck = 0;
            if (job == null) { cool = 15; return input; }
        }
        var j = job;
        var eps = Kitchen.Walk * c.Speed * 0.6f;
        while (j.Path.Count > 0 && MathF.Abs(j.Path[0].X + 0.5f - c.X) <= eps && MathF.Abs(j.Path[0].Y + 0.5f - c.Y) <= eps) j.Path.RemoveAt(0);
        if (j.Path.Count > 0)
        {
            var (tx, ty) = j.Path[0];
            float gx = tx + 0.5f, gy = ty + 0.5f, ddx = gx - c.X, ddy = gy - c.Y;
            input.Dx = MathF.Abs(ddx) > eps ? Math.Sign(ddx) : 0;
            input.Dy = MathF.Abs(ddy) > eps ? Math.Sign(ddy) : 0;
            // Blocked by the other cook: after a while give up and plan again.
            if (MathF.Abs(c.X - lastX) + MathF.Abs(c.Y - lastY) < 0.005f)
            {
                if (++stuck > 30 + c.Seat * 12)
                {
                    // Step aside, across the way it was going, then plan again.
                    job = null;
                    var (px, py) = input.Dx != 0 ? (0, 1) : (1, 0);
                    int fx = (int)MathF.Floor(c.X), fy = (int)MathF.Floor(c.Y);
                    var side = k.Floor(fx + px, fy + py) && (k.Ticks / 97 % 2 == 0 || !k.Floor(fx - px, fy - py)) ? 1 : -1;
                    dodge = (px * side, py * side);
                    dodgeT = 18;
                }
            }
            else stuck = 0;
            lastX = c.X;
            lastY = c.Y;
            return input;
        }
        // At the spot: face the station, pause, act.
        input.Dx = j.Sx - j.Gx;
        input.Dy = j.Sy - j.Gy;
        if (wait < react) { wait++; return input; }
        switch (j.Act)
        {
            case 'r':
                // Press for one tick, then let go and plan again.
                if (pulse == 0) { input.Red = true; pulse = 1; }
                else { pulse = 0; job = null; }
                break;
            case 'c':
            {
                var s = k.At(j.Sx, j.Sy);
                if (c.Hold == null && s is { Item: { Prep: Prep.Raw } it } && it.Choppable && s.Fire <= 0) input.Green = true;
                else job = null;
                break;
            }
            case 's':
            {
                var s = k.At(j.Sx, j.Sy);
                if (c.Hold?.Kind == ItemKind.Extinguisher && s is { Fire: > 0 }) input.Green = true;
                else job = null;
                break;
            }
        }
        return input;
    }

    // ---------- Planning ----------

    private int[] dist = Array.Empty<int>(), prev = Array.Empty<int>();

    private void Flood(Kitchen k, Chef c, Chef? other)
    {
        var n = k.W * k.H;
        if (dist.Length != n) { dist = new int[n]; prev = new int[n]; }
        Array.Fill(dist, -1);
        Array.Fill(prev, -1);
        int sx = (int)MathF.Floor(c.X), sy = (int)MathF.Floor(c.Y);
        var s0 = sy * k.W + sx;
        dist[s0] = 0;
        // The other cook's tile counts as a wall, so paths go round them instead of into them.
        if (other != null)
        {
            int bx = (int)MathF.Floor(other.X), by = (int)MathF.Floor(other.Y);
            if ((bx != sx || by != sy) && k.Floor(bx, by)) dist[by * k.W + bx] = int.MaxValue;
        }
        var q = new Queue<int>();
        q.Enqueue(s0);
        while (q.Count > 0)
        {
            var v = q.Dequeue();
            int x = v % k.W, y = v / k.W;
            foreach (var (dx, dy) in dirs)
            {
                int nx = x + dx, ny = y + dy;
                if (!k.Floor(nx, ny) || dist[ny * k.W + nx] >= 0) continue;
                dist[ny * k.W + nx] = dist[v] + 1;
                prev[ny * k.W + nx] = v;
                q.Enqueue(ny * k.W + nx);
            }
        }
    }

    private (int Gx, int Gy, int D)? Reach(Kitchen k, int sx, int sy)
    {
        (int, int, int)? best = null;
        foreach (var (dx, dy) in dirs)
        {
            int gx = sx + dx, gy = sy + dy;
            if (!k.Floor(gx, gy)) continue;
            var d = dist[gy * k.W + gx];
            if (d >= 0 && d != int.MaxValue && (best == null || d < best.Value.Item3)) best = (gx, gy, d);
        }
        return best;
    }

    private static readonly (int, int)[] MirrorDirs = Kitchen.Dirs.Select(d => (-d.Item1, -d.Item2)).ToArray();
    private (int, int)[] dirs = Kitchen.Dirs;
    private List<Tile>? mirrored;

    private Job? Plan(Kitchen k, Chef c, Bot? partner)
    {
        // In Stall War the far seat searches in mirror order, so ties break the same way on both halves.
        var mirror = k.Versus && c.Seat == 1;
        dirs = mirror ? MirrorDirs : Kitchen.Dirs;
        var stations = k.Stations;
        if (mirror) stations = mirrored ??= Enumerable.Reverse(k.Stations).ToList();
        var other = k.Chefs.FirstOrDefault(o => o != c);
        Flood(k, c, other);
        var cands = new List<Job>();
        bool Taken(Tile t) => partner?.Target is { } p && p.X == t.X && p.Y == t.Y;
        bool Mine(Tile t) => !k.Versus || k.Side(t.X) == c.Seat;
        bool Can(char ch) => stations.Any(t => t.Ch == ch && Reach(k, t.X, t.Y) != null);
        void Add(float pri, Tile t, char act, Part? want = null, bool plate = false)
        {
            if (Reach(k, t.X, t.Y) is not { } r) return;
            cands.Add(new Job { Pri = pri, D = r.D, Sx = t.X, Sy = t.Y, Gx = r.Gx, Gy = r.Gy, Act = act, Want = want, WantPlate = plate });
        }
        void FreeSpot(float pri, bool wantPass, bool avoidPass)
        {
            Job? best = null;
            foreach (var t in stations)
            {
                if (!t.IsCounter || t.Item != null || t.Fire > 0 || Taken(t)) continue;
                if (Reach(k, t.X, t.Y) is not { } r) continue;
                var d = r.D + (wantPass && t.Ch != '=' ? 20 : 0) + (avoidPass && t.Ch == '=' ? 20 : 0) + (t.Ch == 'E' ? 4 : 0);
                if (best == null || d < best.D) best = new Job { Pri = pri, D = d, Sx = t.X, Sy = t.Y, Gx = r.Gx, Gy = r.Gy, Act = 'r' };
            }
            if (best != null) cands.Add(best);
        }
        bool FreeOf(char ch) => stations.Any(b => b.Ch == ch && b.Item == null && b.Fire <= 0 && Reach(k, b.X, b.Y) != null);

        var fires = stations.Where(t => t.Fire > 0 && Reach(k, t.X, t.Y) != null).ToList();
        var h = c.Hold;
        if (h == null)
        {
            if (fires.Count > 0 && other?.Hold?.Kind != ItemKind.Extinguisher)
                foreach (var t in stations)
                    if (t.Item?.Kind == ItemKind.Extinguisher && t.Fire <= 0) Add(0, t, 'r');
            foreach (var t in stations)
            {
                var it = t.Item;
                if (it == null || t.Fire > 0 || it.Kind == ItemKind.Extinguisher || Taken(t) || !Mine(t)) continue;
                if (t.Ch is 'P' or 'R' && it.Prep == Prep.Done) { Add(1, t, 'r'); continue; }
                if (it.Kind == ItemKind.Plate)
                {
                    if (k.Matching(it.Parts) >= 0 && Can('H')) Add(2, t, 'r');
                    else if (it.Parts.Count > 0 && !k.Orders.Any(o => o.Recipe.Fits(it.Parts)) && Can('X')) Add(2.5f, t, 'r');
                    continue;
                }
                if (it.Prep == Prep.Burnt) { if (Can('X')) Add(4, t, 'r'); continue; }
                if (t.Ch == 'B' && it.Prep == Prep.Raw && it.Choppable) { Add(3, t, 'c'); continue; }
                if (t.Ch is 'P' or 'R') continue;
                if (it.IsComponent)
                {
                    if (stations.Any(p => p.Item?.Kind == ItemKind.Plate && p.Fire <= 0 && k.CanAdd(p.Item.Parts, it.Part) && Reach(k, p.X, p.Y) != null)) Add(4, t, 'r');
                    else if (t.Ch != '=' && !Can('S') && stations.Any(p => p.Ch == '=' && p.Item == null && Reach(k, p.X, p.Y) != null)) Add(4, t, 'r');
                    continue;
                }
                if (it.Choppable && t.Ch != 'B' && FreeOf('B')) Add(4, t, 'r');
                if (it.Part == Part.Noodles && FreeOf('P')) Add(4, t, 'r');
                if (it.Part == Part.Meat && FreeOf('R')) Add(4, t, 'r');
            }
            var plates = stations.Count(t => t.Item?.Kind == ItemKind.Plate && Mine(t));
            foreach (var o in k.Chefs)
                if (o == c || !k.Versus)
                    if (o.Hold?.Kind == ItemKind.Plate || (o != c && partner?.WantsPlate == true)) plates++;
            if (plates < Math.Min(k.Orders.Count, 2))
                foreach (var t in stations)
                    if (t.Ch == 'S') Add(5, t, 'r', plate: true);
            var need = new int[4];
            foreach (var o in k.Orders.Take(3)) { need[(int)o.Recipe.A]++; need[(int)o.Recipe.B]++; }
            void Count(Item? it)
            {
                if (it == null) return;
                if (it.Kind == ItemKind.Plate) foreach (var p in it.Parts) need[(int)p]--;
                else if (it.Kind == ItemKind.Food && it.Prep != Prep.Burnt) need[(int)it.Part]--;
            }
            foreach (var t in stations) if (Mine(t)) Count(t.Item);
            foreach (var t in k.Throws) Count(t.Item);
            foreach (var o in k.Chefs)
                if (o == c || !k.Versus)
                {
                    Count(o.Hold);
                    if (o != c && partner?.WantPart is { } w) need[(int)w]--;
                }
            for (var p = 0; p < 4; p++)
                if (need[p] > 0)
                {
                    var crate = "TGNM"[p];
                    foreach (var t in stations)
                        if (t.Ch == crate) Add(6, t, 'r', (Part)p);
                }
        }
        else if (h.Kind == ItemKind.Extinguisher)
        {
            if (fires.Count > 0) foreach (var t in fires) Add(0, t, 's');
            else
            {
                foreach (var t in stations) if (t.Ch == 'E' && t.Item == null) Add(1, t, 'r');
                if (cands.Count == 0) FreeSpot(1, false, false);
            }
        }
        else if (h.Kind == ItemKind.Plate)
        {
            if (k.Matching(h.Parts) >= 0) { foreach (var t in stations) if (t.Ch == 'H') Add(0, t, 'r'); }
            else if (h.Parts.Count > 0 && !k.Orders.Any(o => o.Recipe.Fits(h.Parts))) { foreach (var t in stations) if (t.Ch == 'X') Add(0, t, 'r'); }
            if (cands.Count == 0) FreeSpot(1, false, true);
        }
        else if (h.Prep == Prep.Burnt)
        {
            foreach (var t in stations) if (t.Ch == 'X') Add(0, t, 'r');
        }
        else if (h.Prep == Prep.Done)
        {
            foreach (var t in stations)
                if (t.Item?.Kind == ItemKind.Plate && t.Fire <= 0 && k.CanAdd(t.Item.Parts, h.Part)) Add(0, t, 'r');
            if (cands.Count == 0) FreeSpot(1, !Can('S'), false);
        }
        else
        {
            var st = h.Part switch { Part.Noodles => 'P', Part.Meat => 'R', _ => 'B' };
            foreach (var t in stations)
                if (t.Ch == st && t.Item == null && t.Fire <= 0 && !Taken(t)) Add(0, t, 'r');
            if (cands.Count == 0) FreeSpot(1, true, false);
        }
        if (cands.Count == 0) return null;
        var best = cands.OrderBy(j => j.Pri).ThenBy(j => j.D).First();
        var v = best.Gy * k.W + best.Gx;
        while (v >= 0 && dist[v] > 0)
        {
            best.Path.Insert(0, (v % k.W, v / k.W));
            v = prev[v];
        }
        // Start from the middle of the tile it's standing on, so turns are clean.
        best.Path.Insert(0, ((int)MathF.Floor(c.X), (int)MathF.Floor(c.Y)));
        return best;
    }
}
