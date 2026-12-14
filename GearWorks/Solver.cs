namespace GearWorks;

/// <summary>Exhaustive search over pegs × inventory parts. A part that isn't driven does nothing,
/// so every solution can be built by adding, one at a time, parts that mesh with something already
/// turning; the search grows the train that way, breadth first by part count, merging arrangements
/// reached in different orders. Overlaps, locks, ringing bells and wrong-speed machines are pruned:
/// adding parts can never repair them.</summary>
public static class Solver
{
    public sealed record Report(int MinParts, IReadOnlyList<byte[]> MinSolutions, long States,
        int AllSolutions, int Irreducible, bool Complete);

    /// <summary>Find the fewest parts that solve the bench and every arrangement with that many.
    /// With <paramref name="all"/>, keep going to the inventory limit and also count every solution
    /// (and those with no removable part).</summary>
    public static Report Solve(GearLevel l, bool all = false, long maxStates = 3_000_000)
    {
        var frontier = new List<byte[]> { new byte[l.Holes.Count] };
        var seen = new HashSet<string> { Key(frontier[0]) };
        var minSolutions = new List<byte[]>();
        int minParts = -1, allSolutions = 0, irreducible = 0;
        long states = 1;
        bool complete = true;
        for (int parts = 1; parts <= l.TotalStock && frontier.Count > 0; parts++)
        {
            var next = new List<byte[]>();
            foreach (var s in frontier)
            {
                var trace = Transmission.Trace(l, s);
                var left = l.Remaining(s);
                for (int h = 0; h < l.Holes.Count; h++)
                {
                    if (s[h] != 0) continue;
                    foreach (var p in l.Options)
                    {
                        if (left[p.Kind] <= 0 || !MeshesDriven(l, s, trace, h, p) || l.Blocker(s, h, p) != -1) continue;
                        var s2 = (byte[])s.Clone(); s2[h] = p.Code;
                        if (!seen.Add(Key(s2))) continue;
                        if (++states > maxStates) { complete = false; goto done; }
                        var r = Transmission.Trace(l, s2);
                        if (Transmission.Dead(l, r)) continue;
                        if (r.Solved)
                        {
                            allSolutions++;
                            if (minParts < 0 || minParts == parts) { minParts = parts; minSolutions.Add(s2); }
                            if (all && Irreducible(l, s2)) irreducible++;
                        }
                        next.Add(s2);
                    }
                }
            }
            if (minParts > 0 && !all) break;
            frontier = next;
        }
        done:
        return new(minParts, minSolutions, states, allSolutions, irreducible, complete);
    }

    private static bool Irreducible(GearLevel l, byte[] s)
    {
        for (int h = 0; h < s.Length; h++)
        {
            if (s[h] == 0) continue;
            var t = (byte[])s.Clone(); t[h] = 0;
            if (Transmission.Trace(l, t).Solved) return false;
        }
        return true;
    }

    /// <summary>Would part <paramref name="p"/> on peg <paramref name="h"/> mesh with a turning gear?</summary>
    public static bool MeshesDriven(GearLevel l, byte[] s, TransmissionResult trace, int h, Piece p)
    {
        int node = l.F + h;
        foreach (int k in l.NearOfHole[h])
        {
            var (a, b, d2) = l.Near[k];
            int other = a == node ? b : a;
            if (trace.Speeds[other] is null) continue;
            var o = l.PieceAt(s, other);
            for (int deck = 0; deck < 2; deck++)
            {
                int ra = p.Radius((Deck)deck), rb = o.Radius((Deck)deck);
                if (ra > 0 && rb > 0 && d2 == (ra + rb) * (ra + rb)) return true;
            }
        }
        return false;
    }

    public static string Key(byte[] s)
    {
        Span<char> c = stackalloc char[s.Length];
        for (int i = 0; i < s.Length; i++) c[i] = (char)('A' + s[i]);
        return new string(c);
    }

    /// <summary>One helpful edit towards the stored solution sharing the most parts with the bench:
    /// take away a part that isn't in it, else add a missing part (one that will be driven, when
    /// possible). Null when the bench already matches. No search: cheap on the Pi.</summary>
    public static (int Hole, Piece Piece)? Hint(GearLevel l, byte[] s)
    {
        if (l.Solutions.Count == 0) return null;
        byte[] best = l.Solutions[0]; int bestScore = int.MinValue;
        foreach (var sol in l.Solutions)
        {
            int score = 0;
            for (int h = 0; h < s.Length; h++)
                if (s[h] != 0) score += s[h] == sol[h] ? 2 : -1;
            if (score > bestScore) { bestScore = score; best = sol; }
        }
        for (int h = 0; h < s.Length; h++)
            if (s[h] != 0 && s[h] != best[h]) return (h, Piece.None);
        var trace = Transmission.Trace(l, s);
        int fallback = -1;
        for (int h = 0; h < s.Length; h++)
        {
            if (best[h] == 0 || s[h] == best[h]) continue;
            if (MeshesDriven(l, s, trace, h, Piece.FromCode(best[h]))) return (h, Piece.FromCode(best[h]));
            if (fallback < 0) fallback = h;
        }
        return fallback < 0 ? null : (fallback, Piece.FromCode(best[fallback]));
    }
}
