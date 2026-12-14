using GearWorks;

/// <summary>Offline level designer (`dotnet run --project tests/GearWorksSim -- design [n]`). It grows
/// an intended gear train from the motor (pieces, compound shafts, diagonals), puts machines at the
/// ends, adds bells, stray fixed idlers and bolts where a wrong choice would hit them, then adds
/// decoy pegs one at a time, keeping each only if the solver still finds the same minimum part count
/// and no more than a few minimal solutions. Of many seeds it keeps the bench with the largest search.
/// The printed specs are pasted into GearWorks/Workshop.cs; the game never runs this.</summary>
static class Designer
{
    public sealed record Draft(string Name, string Lesson, int Hall, int Parts, int Compounds = 0, int Machines = 1,
        int Bells = 0, int Idlers = 0, bool SecondMotor = false, int Diagonals = 0, int Bolts = 0, int Bars = 0,
        string Slack = "", int Holes = 12, int MaxSolutions = 2, int MotorSize = 0, string MachineSizes = "",
        int Seed = 1, int Tries = 500, int MaxRatio = 9, int MaxIrreducible = 3);

    sealed class Node
    {
        public int X, Y, Front, Rear, Parent = -1;
        public FixtureKind? Fixed; // null: a placed part
        public Deck In;
        public Ratio Speed;
        public int R(Deck d) => 2 * (d == Deck.Front ? Front : Rear);
        public int Max => 2 * Math.Max(Front, Rear);
    }

    static readonly Dictionary<string, int> Why = new();
    static string? Fail(string why) { Why[why] = Why.GetValueOrDefault(why) + 1; return null; }

    static readonly (int, int)[] Diag = { (6, 8), (8, 6), (-6, 8), (-8, 6), (6, -8), (8, -6), (-6, -8), (-8, -6) };

    public static string? Build(Draft d, TextWriter log)
    {
        string? best = null; long bestStates = -1; string bestNote = "";
        for (int t = 0; t < d.Tries; t++)
        {
            var rng = new Random(d.Seed * 7919 + t * 104729);
            var spec = Attempt(d, rng, out long states, out string note);
            if (spec == null) continue;
            if (states > bestStates) { best = spec; bestStates = states; bestNote = note; }
        }
        log.WriteLine($"// {d.Name}: {bestNote}" + (best == null ? " rejected: " + string.Join(", ", Why.Select(w => $"{w.Key} {w.Value}")) : ""));
        Why.Clear();
        return best;
    }

    static string? Attempt(Draft d, Random rng, out long states, out string note)
    {
        states = 0; note = "";
        var nodes = new List<Node>();
        int motorSize = d.MotorSize > 0 ? d.MotorSize : rng.Next(1, 4);
        // One train runs across the bench from a motor near one side; several branch from the middle.
        int mx = d.Machines == 1 || d.SecondMotor ? (rng.Next(2) == 0 ? rng.Next(9, 20) : rng.Next(44, 55)) : rng.Next(18, 46);
        nodes.Add(new Node { X = mx, Y = rng.Next(16, 48), Front = motorSize, Fixed = FixtureKind.Motor, Speed = new Ratio(1) });
        if (d.SecondMotor)
        {
            Node? m2 = null;
            for (int k = 0; k < 200 && m2 == null; k++)
            {
                var c = new Node { X = rng.Next(10, 54), Y = rng.Next(14, 50), Front = rng.Next(1, 4), Fixed = FixtureKind.Motor, Speed = new Ratio(-1) };
                int dx = c.X - nodes[0].X, dy = c.Y - nodes[0].Y;
                if (dx * dx + dy * dy >= 26 * 26 && Fits(nodes, c, -1)) m2 = c;
            }
            if (m2 == null) return Fail("motor2");
            nodes.Add(m2);
        }
        // Split the parts between the machines' chains; mark which parts are compound shafts.
        var lengths = new int[d.Machines];
        for (int i = 0; i < d.Parts; i++) lengths[i < d.Machines ? i : rng.Next(d.Machines)]++;
        int compoundsLeft = d.Compounds;
        var machineSizes = d.MachineSizes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => " SML".IndexOf(s[0])).ToArray();
        int diagonals = 0, part = 0;
        for (int m = 0; m < d.Machines; m++)
        {
            // A chain starts at a motor or branches off a placed part already in the train.
            int anchor = d.SecondMotor && m == d.Machines - 1 ? 1 :
                m == 0 || rng.Next(3) == 0 ? 0 : PickBranch(nodes, rng);
            int at = anchor;
            for (int k = 0; k <= lengths[m]; k++)
            {
                bool last = k == lengths[m];
                Node? child = null;
                // A part fed through a rear deck must be a compound; otherwise compounds are
                // spread at random over the parts still to place.
                bool makeCompound = !last && (OutDeck(nodes[at]) == Deck.Rear ||
                    (compoundsLeft > 0 && rng.Next(d.Parts - part) < compoundsLeft));
                if (makeCompound && compoundsLeft == 0) return Fail("rear");
                for (int tries = 0; tries < 60 && child == null; tries++)
                {
                    var parent = nodes[at];
                    Deck deck = OutDeck(parent);
                    var c = new Node { Parent = at, In = deck };
                    if (last)
                    {
                        c.Fixed = FixtureKind.Machine;
                        int size = m < machineSizes.Length ? machineSizes[m] : rng.Next(1, 4);
                        if (deck == Deck.Front) c.Front = size; else c.Rear = size;
                    }
                    else if (makeCompound)
                    {
                        int a = rng.Next(1, 4), b = rng.Next(1, 4);
                        while (b == a) b = rng.Next(1, 4);
                        c.Front = a; c.Rear = b;
                    }
                    else c.Front = rng.Next(1, 4);
                    int s = parent.R(deck) + c.R(deck);
                    var dirs = new List<(int, int)> { (s, 0), (-s, 0), (0, s), (0, -s) };
                    bool wantDiag = s == 10 && diagonals < d.Diagonals;
                    if (s == 10) dirs.AddRange(Diag);
                    var (ox, oy) = wantDiag && rng.Next(3) > 0 ? Diag[rng.Next(8)] : dirs[rng.Next(dirs.Count)];
                    c.X = parent.X + ox; c.Y = parent.Y + oy;
                    if (!Fits(nodes, c, at)) continue;
                    // Spread out: don't fold back towards the motor too often.
                    if (k > 0 && Dist2(c, nodes[anchor]) < Dist2(parent, nodes[anchor]) && rng.Next(d.Machines == 1 ? 8 : 3) > 0) continue;
                    c.Speed = parent.Speed.Mesh(parent.R(deck), c.R(deck));
                    if (Math.Abs(c.Speed.N) > d.MaxRatio || c.Speed.D > d.MaxRatio) continue;
                    if (ox != 0 && oy != 0) diagonals++;
                    child = c;
                }
                if (child == null) return Fail("grow");
                nodes.Add(child); at = nodes.Count - 1;
                if (!last) { part++; if (makeCompound) compoundsLeft--; }
            }
        }
        if (diagonals < d.Diagonals) return Fail("diagonals");
        if (compoundsLeft > 0) return Fail("compounds");
        // Machines must not share a target (each must be a distinct reading) unless intended.
        var solutionPieces = nodes.Where(n => n.Fixed == null).ToList();
        var fixtures = nodes.Where(n => n.Fixed != null).ToList();
        var obstacles = new List<Obstacle>();

        // Bells and stray idlers are lures: a peg that a turning part could drive (it meshes only
        // that part), with the bell or idler meshing whatever would sit on that peg. Fitting the
        // natural-looking gear there rings the bell, or sends power round a stray idler.
        var lures = new List<Node>();
        for (int b = 0; b < d.Bells + d.Idlers; b++)
        {
            Node? f = null; Node? lure = null;
            var driven = Enumerable.Range(0, nodes.Count).Where(i => nodes[i].Fixed is null or FixtureKind.Motor).ToList();
            for (int k = 0; k < 400 && f == null; k++)
            {
                int hi = driven[rng.Next(driven.Count)];
                var host = nodes[hi];
                if (host.Front == 0) continue;
                int a = rng.Next(1, 4), size = rng.Next(1, 4);
                var c = new Node { Front = a };
                var (ox, oy) = Offset(rng, host.R(Deck.Front) + 2 * a);
                c.X = host.X + ox; c.Y = host.Y + oy;
                if (!Fits(nodes, c, hi) || lures.Any(l => Dist2(l, c) < 16)) continue;
                var (bx, by) = Offset(rng, 2 * a + 2 * size);
                var bell = new Node { X = c.X + bx, Y = c.Y + by, Front = size, Fixed = b < d.Bells ? FixtureKind.Bell : FixtureKind.Idler };
                if (!Fits(nodes, bell, -1) || Dist2(bell, c) < 25 || lures.Any(l => Dist2(l, bell) < (bell.Max + 3) * (bell.Max + 3))) continue;
                f = bell; lure = c;
            }
            if (f == null) return Fail("bell");
            nodes.Add(f); fixtures.Add(f); lures.Add(lure!);
        }
        for (int b = 0; b < d.Bolts + d.Bars; b++)
        {
            Obstacle? o = null;
            for (int k = 0; k < 300 && o == null; k++)
            {
                var host = nodes[rng.Next(nodes.Count)];
                int x = host.X + rng.Next(-13, 14), y = host.Y + rng.Next(-13, 14);
                var c = b < d.Bolts ? new Obstacle(true, x, y, rng.Next(1, 3), 0) :
                    rng.Next(2) == 0 ? new Obstacle(false, x, y, 2, rng.Next(6, 13)) : new Obstacle(false, x, y, rng.Next(6, 13), 2);
                if (c.Bolt ? x - c.W < 2 || x + c.W > 61 || y - c.W < 9 || y + c.W > 54 :
                    x < 2 || x + c.W > 61 || y < 9 || y + c.H > 54) continue;
                if (nodes.Concat(lures).Any(n => c.Hits(n.X, n.Y, n.Max + 1) || c.Hits(n.X, n.Y, 3))) continue;
                o = c;
            }
            if (o == null) return Fail("bolt");
            obstacles.Add(o);
        }
        // Labels: a side of each machine where the text box doesn't cover any gear.
        var labels = new Dictionary<Node, (int, int)>();
        foreach (var m in fixtures.Where(f => f.Fixed == FixtureKind.Machine))
        {
            string text = m.Speed.Size;
            int w = TinyWidth(text), r = m.Max + 2;
            var options = new[] { (-w / 2, -r - 6), (-w / 2, r + 2), (r + 2, -2), (-r - 2 - w, -2) };
            (int, int)? found = null;
            foreach (var (lx, ly) in options.OrderBy(_ => rng.Next()))
            {
                int x0 = m.X + lx, y0 = m.Y + ly;
                if (x0 < 1 || x0 + w > 63 || y0 < 8 || y0 + 5 > 56) continue;
                if (nodes.Concat(lures).Any(n => BoxNear(x0, y0, w, n.X, n.Y, n.Max + 1)) || labels.Any(l => BoxOverlap(x0, y0, w, l.Key.X + l.Value.Item1, l.Key.Y + l.Value.Item2, TinyWidth(l.Key.Speed.Size))))
                    continue;
                found = (lx, ly); break;
            }
            if (found == null) return Fail("label");
            labels[m] = found.Value;
        }

        var holes = solutionPieces.Concat(lures).Select(n => (n.X, n.Y)).ToList();
        string Inv(IEnumerable<Node> pieces, string slack)
        {
            var counts = new int[Inventory.Kinds];
            foreach (var p in pieces) counts[new Piece(p.Front, p.Rear).Kind]++;
            foreach (var item in slack.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int split = item.IndexOfAny("0123456789".ToCharArray());
                counts[Array.IndexOf(Inventory.Names, item[..split])] += int.Parse(item[split..]);
            }
            return string.Join(" ", Enumerable.Range(0, Inventory.Kinds).Where(k => counts[k] > 0).Select(k => Inventory.Names[k] + counts[k]));
        }
        string inv = Inv(solutionPieces, d.Slack);
        string Spec(List<(int X, int Y)> hs, IEnumerable<string> sols)
        {
            var parts = new List<string>();
            foreach (var f in fixtures)
            {
                string size = f.Front > 0 ? Piece.Letter(f.Front).ToString() : "r" + Piece.Letter(f.Rear);
                parts.Add(f.Fixed switch
                {
                    FixtureKind.Motor => $"motor {f.X},{f.Y} {size}" + (f.Speed == new Ratio(1) ? "" : $" {f.Speed.N}/{f.Speed.D}"),
                    FixtureKind.Machine => $"out {f.X},{f.Y} {size} {f.Speed.N}/{f.Speed.D} {(Machine)(rng.Next(3))} {labels[f].Item1},{labels[f].Item2}",
                    FixtureKind.Bell => $"bell {f.X},{f.Y} {size}",
                    _ => $"idler {f.X},{f.Y} {size}",
                });
            }
            foreach (var o in obstacles) parts.Add(o.Bolt ? $"bolt {o.X},{o.Y} {o.W}" : $"bar {o.X},{o.Y} {o.W} {o.H}");
            parts.Add("inv " + inv);
            parts.Add("holes " + string.Join(" ", hs.OrderBy(h => h.Y).ThenBy(h => h.X).Select(h => $"{h.X},{h.Y}")));
            parts.AddRange(sols);
            return string.Join("; ", parts);
        }
        // The machine styles are drawn once so the spec is stable between calls of Spec().
        int styleSeed = rng.Next();
        string Final(List<(int X, int Y)> hs, IEnumerable<string> sols) { rng = new Random(styleSeed); return Spec(hs, sols); }

        GearLevel Make(List<(int X, int Y)> hs) => new(d.Name, d.Lesson, d.Hall, Final(hs, Array.Empty<string>()));
        var level = Make(holes);
        var report = Solver.Solve(level, maxStates: 400_000);
        if (!report.Complete) return Fail("base search");
        if (report.MinParts != d.Parts) return Fail($"shortcut {report.MinParts}");
        if (report.MinSolutions.Count > d.MaxSolutions) return Fail("base solutions");

        // Decoy pegs: integer points at an exact mesh distance from something already on the bench.
        var anchors = nodes.Select(n => (n.X, n.Y)).ToList();
        var candidates = new HashSet<(int, int)>();
        foreach (var (ax, ay) in anchors.Concat(holes))
        foreach (int s in new[] { 4, 6, 8, 10, 12 })
        {
            var dirs = new List<(int, int)> { (s, 0), (-s, 0), (0, s), (0, -s) };
            if (s == 10) dirs.AddRange(Diag);
            foreach (var (ox, oy) in dirs) candidates.Add((ax + ox, ay + oy));
        }
        var order = candidates.OrderBy(_ => rng.Next()).ToList();
        foreach (var (cx, cy) in order)
        {
            if (holes.Count >= d.Holes) break;
            if (cx - 3 < GearLevel.BenchLeft || cx + 3 > GearLevel.BenchRight || cy - 3 < GearLevel.BenchTop || cy + 3 > GearLevel.BenchBottom) continue;
            if (holes.Any(h => (h.X - cx) * (h.X - cx) + (h.Y - cy) * (h.Y - cy) < 16)) continue;
            if (fixtures.Any(f => (f.X - cx) * (f.X - cx) + (f.Y - cy) * (f.Y - cy) < (f.Max + 3) * (f.Max + 3))) continue;
            if (obstacles.Any(o => o.Hits(cx, cy, 3))) continue;
            if (labels.Any(l => BoxNear(l.Key.X + l.Value.Item1, l.Key.Y + l.Value.Item2, TinyWidth(l.Key.Speed.Size), cx, cy, 2))) continue;
            holes.Add((cx, cy));
            var trial = Make(holes);
            if (!Connected(trial)) { holes.RemoveAt(holes.Count - 1); continue; }
            var r = Solver.Solve(trial, maxStates: 600_000);
            if (!r.Complete || r.MinParts != d.Parts || r.MinSolutions.Count > d.MaxSolutions) holes.RemoveAt(holes.Count - 1);
        }
        if (holes.Count < d.Holes * 3 / 4) return Fail("few decoys");
        level = Make(holes);
        if (!Connected(level)) return Fail("unreachable");
        report = Solver.Solve(level, all: true, maxStates: 3_000_000);
        if (!report.Complete) return Fail("final search");
        if (report.Irreducible > d.MaxIrreducible) return Fail("irreducible");
        states = report.States;
        var sols = report.MinSolutions.Select(s => "sol " + string.Join(" ",
            Enumerable.Range(0, s.Length).Where(h => s[h] != 0).Select(h => $"{level.Holes[h].X},{level.Holes[h].Y}={Piece.FromCode(s[h]).Name.Replace("/", "")}")));
        note = $"{holes.Count} pegs, par {report.MinParts}, {report.MinSolutions.Count} min solutions, {report.AllSolutions} all ({report.Irreducible} irreducible), {states} states";
        return Final(holes, sols);
    }

    /// <summary>Can the stick get from every peg to every other?</summary>
    public static bool Connected(GearLevel l)
    {
        var dirs = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
        for (int start = 0; start < l.Holes.Count; start++)
        {
            var seen = new HashSet<int> { start }; var q = new Queue<int>(); q.Enqueue(start);
            while (q.TryDequeue(out int h))
                foreach (var (dx, dy) in dirs) { int n = l.Neighbor(h, dx, dy); if (seen.Add(n)) q.Enqueue(n); }
            if (seen.Count != l.Holes.Count) return false;
        }
        return true;
    }

    static int PickBranch(List<Node> nodes, Random rng)
    {
        var placed = Enumerable.Range(0, nodes.Count).Where(i => nodes[i].Fixed == null || nodes[i].Fixed == FixtureKind.Motor).ToList();
        return placed[rng.Next(placed.Count)];
    }

    static Deck OutDeck(Node n)
    {
        if (n.Fixed == FixtureKind.Motor) return n.Front > 0 ? Deck.Front : Deck.Rear;
        if (n.Front > 0 && n.Rear > 0) return n.In == Deck.Front ? Deck.Rear : Deck.Front;
        return n.Front > 0 ? Deck.Front : Deck.Rear;
    }

    static (int, int) Offset(Random rng, int s)
    {
        var dirs = new List<(int, int)> { (s, 0), (-s, 0), (0, s), (0, -s) };
        if (s == 10) dirs.AddRange(Diag);
        return dirs[rng.Next(dirs.Count)];
    }

    static int Dist2(Node a, Node b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    /// <summary>In the bench, no overlap with anything, and the only mesh is with the parent.</summary>
    static bool Fits(List<Node> nodes, Node c, int parent)
    {
        int tip = c.Max + 1;
        if (c.X - tip < GearLevel.BenchLeft || c.X + tip > GearLevel.BenchRight || c.Y - tip < GearLevel.BenchTop || c.Y + tip > GearLevel.BenchBottom) return false;
        for (int i = 0; i < nodes.Count; i++)
        {
            var o = nodes[i];
            int d2 = Dist2(o, c);
            if (d2 < 25) return false;
            // Fixtures never overlap each other, even in different decks: it would be unreadable.
            if (o.Fixed != null && c.Fixed != null && d2 < (o.Max + c.Max + 3) * (o.Max + c.Max + 3)) return false;
            for (int deck = 0; deck < 2; deck++)
            {
                int ra = c.R((Deck)deck), rb = o.R((Deck)deck);
                if (ra == 0 || rb == 0) continue;
                int s = ra + rb;
                if (d2 == s * s) { if (i != parent) return false; }
                else if (d2 < (s + 2) * (s + 2)) return false;
            }
        }
        return true;
    }

    static int TinyWidth(string s) => s.Length * 4 - 1;
    static bool BoxNear(int x0, int y0, int w, int cx, int cy, int r)
    {
        int ex = Math.Max(0, Math.Max(x0 - 1 - cx, cx - (x0 + w)));
        int ey = Math.Max(0, Math.Max(y0 - 1 - cy, cy - (y0 + 5)));
        return ex * ex + ey * ey <= r * r;
    }
    static bool BoxOverlap(int x0, int y0, int w, int x1, int y1, int w1) =>
        x0 <= x1 + w1 + 1 && x1 <= x0 + w + 1 && y0 <= y1 + 6 && y1 <= y0 + 6;
}
