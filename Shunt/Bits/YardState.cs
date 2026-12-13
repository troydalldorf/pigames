namespace Shunt.Bits;

/// <summary>Where everything movable is: the robots, crates and pallets, and which pits are filled.</summary>
public sealed class YardState
{
    public YardState(int[] bots, IEnumerable<Crate> crates, IEnumerable<Pallet> pallets, uint filled)
    {
        Bots = bots;
        Crates = crates.ToList();
        Pallets = pallets.ToList();
        Filled = filled;
    }

    public int[] Bots { get; }
    public List<Crate> Crates { get; }
    public List<Pallet> Pallets { get; }
    /// <summary>One bit per pit (see <see cref="Yard.PitIndex"/>): set once a crate has filled it.</summary>
    public uint Filled { get; set; }

    public YardState Clone() => new((int[])Bots.Clone(), Crates, Pallets, Filled);

    public int CrateAt(int cell)
    {
        for (var i = 0; i < Crates.Count; i++)
            if (Crates[i].Cell == cell) return i;
        return -1;
    }

    public int PalletAt(int cell)
    {
        for (var i = 0; i < Pallets.Count; i++)
            if (Pallets[i].Covers(cell)) return i;
        return -1;
    }

    public int BotAt(int cell) => Array.IndexOf(Bots, cell);

    public int CrateById(int id)
    {
        for (var i = 0; i < Crates.Count; i++)
            if (Crates[i].Id == id) return i;
        return -1;
    }

    public bool PitOpen(Yard yard, int cell) => yard.PitIndex[cell] >= 0 && (Filled >> yard.PitIndex[cell] & 1) == 0;

    /// <summary>A text key for the whole state, for searches over states.</summary>
    public string Key()
    {
        var crates = Crates.Select(c => c.Cell * 4 + (int)c.Kind).OrderBy(c => c);
        var pallets = Pallets.Select(p => p.A * 2 + (p.Horizontal ? 0 : 1)).OrderBy(p => p);
        return $"{string.Join(',', Bots)}|{string.Join(',', crates)}|{string.Join(',', pallets)}|{Filled}";
    }
}

public enum MoveKind
{
    Blocked,
    Walk,
    Push,
    PalletPush,
    /// <summary>The robot leant on a pallet broadside: it needs the other robot pushing the other half.</summary>
    NeedsPartner,
}

/// <summary>What one move did, for the game's animation, sound and score.</summary>
public sealed class Move
{
    public MoveKind Kind;
    public int Bot;
    public int Dir;
    public int From, To;
    /// <summary>A crate push: the cells the crate passed through, from where it stood to where it stopped (or the pit).</summary>
    public int[] Path = Array.Empty<int>();
    public CrateKind CrateKind;
    public int CrateId = -1;
    public bool Fell;
    /// <summary>The crate ended on a socket that takes it.</summary>
    public bool Seated;
    /// <summary>The crate was seated before the push.</summary>
    public bool Unseated;
    public int Pallet = -1;
    public Pallet PalletFrom, PalletTo;
    public int OtherBotFrom = -1, OtherBotTo = -1;
    public int Slid => Math.Max(0, Path.Length - 2);
}

public static class Rules
{
    public static bool Takes(Socket s, CrateKind k) => s switch
    {
        Socket.Plain => k == CrateKind.Plain,
        Socket.Orange => k == CrateKind.Orange,
        Socket.Blue => k == CrateKind.Blue,
        _ => false,
    };

    /// <summary>Can a crate move into this cell? (An open pit is fine: it falls in.)</summary>
    private static bool CrateCanEnter(Yard y, YardState s, int cell) =>
        !y.Solid(cell) && s.CrateAt(cell) < 0 && s.PalletAt(cell) < 0 && s.BotAt(cell) < 0;

    private static bool PalletCanEnter(Yard y, YardState s, int cell, int pallet) =>
        !y.Solid(cell) && !s.PitOpen(y, cell) && s.CrateAt(cell) < 0 && s.BotAt(cell) < 0 &&
        (s.PalletAt(cell) is var p && (p < 0 || p == pallet));

    /// <summary>Moves robot <paramref name="bot"/> one step, changing <paramref name="s"/>. Returns what happened.</summary>
    public static Move Apply(Yard y, YardState s, int bot, int dir)
    {
        var m = new Move { Bot = bot, Dir = dir, From = s.Bots[bot], To = s.Bots[bot] };
        var t = y.Step(s.Bots[bot], dir);
        if (y.Solid(t) || s.PitOpen(y, t) || s.BotAt(t) >= 0) return m;

        var ci = s.CrateAt(t);
        if (ci >= 0)
        {
            var crate = s.Crates[ci];
            var c = y.Step(t, dir);
            if (!CrateCanEnter(y, s, c)) return m;
            var path = new List<int> { t, c };
            s.Crates.RemoveAt(ci);
            var fell = false;
            while (true)
            {
                if (s.PitOpen(y, c))
                {
                    s.Filled |= 1u << y.PitIndex[c];
                    fell = true;
                    break;
                }
                if (y.Tiles[c] != Tile.Ice) break;
                var n = y.Step(c, dir);
                // Bots block a slide too (the pushing robot is behind it, so it never blocks itself).
                if (!CrateCanEnter(y, s, n) || n == t) break;
                c = n;
                path.Add(c);
            }
            if (!fell) s.Crates.Add(crate with { Cell = c });
            s.Bots[bot] = t;
            m.Kind = MoveKind.Push;
            m.To = t;
            m.Path = path.ToArray();
            m.CrateKind = crate.Kind;
            m.CrateId = crate.Id;
            m.Fell = fell;
            m.Seated = !fell && Takes(y.Sockets[c], crate.Kind);
            m.Unseated = Takes(y.Sockets[t], crate.Kind);
            return m;
        }

        var pi = s.PalletAt(t);
        if (pi >= 0)
        {
            var p = s.Pallets[pi];
            var other = p.Other(t);
            if (other == y.Step(t, dir))
            {
                // End-on: the far end leads.
                var lead = y.Step(other, dir);
                if (!PalletCanEnter(y, s, lead, pi)) return m;
                var moved = Shift(y, p, dir);
                s.Pallets[pi] = moved;
                s.Bots[bot] = t;
                m.Kind = MoveKind.PalletPush;
                m.To = t;
                m.Pallet = pi;
                m.PalletFrom = p;
                m.PalletTo = moved;
                m.Seated = PalletSeated(y, moved);
                m.Unseated = PalletSeated(y, p);
                return m;
            }
            if (other == y.Step(t, (dir + 2) % 4)) return m; // can't happen: the robot stood on it
            m.Kind = MoveKind.NeedsPartner;
            m.Pallet = pi;
            return m;
        }

        s.Bots[bot] = t;
        m.Kind = MoveKind.Walk;
        m.To = t;
        return m;
    }

    /// <summary>
    /// Both robots push a pallet broadside together: each stands against one half, pushing the same way.
    /// Returns a blocked move if they aren't placed for it or the way is shut.
    /// </summary>
    public static Move ApplyPair(Yard y, YardState s, int dir)
    {
        var m = new Move { Bot = 0, Dir = dir, From = s.Bots[0], To = s.Bots[0] };
        if (s.Bots.Length < 2) return m;
        int a = y.Step(s.Bots[0], dir), b = y.Step(s.Bots[1], dir);
        if (a < 0 || b < 0) return m;
        var pi = s.PalletAt(a);
        if (pi < 0 || s.PalletAt(b) != pi || a == b) return m;
        var p = s.Pallets[pi];
        if (y.Step(p.A, dir) == p.B || y.Step(p.B, dir) == p.A) return m; // that's end-on, not broadside
        if (!PalletCanEnter(y, s, y.Step(p.A, dir), pi) || !PalletCanEnter(y, s, y.Step(p.B, dir), pi)) return m;
        var moved = Shift(y, p, dir);
        s.Pallets[pi] = moved;
        m.Kind = MoveKind.PalletPush;
        m.To = a;
        m.OtherBotFrom = s.Bots[1];
        m.OtherBotTo = b;
        s.Bots[0] = a;
        s.Bots[1] = b;
        m.Pallet = pi;
        m.PalletFrom = p;
        m.PalletTo = moved;
        m.Seated = PalletSeated(y, moved);
        m.Unseated = PalletSeated(y, p);
        return m;
    }

    private static Pallet Shift(Yard y, Pallet p, int dir)
    {
        int a = y.Step(p.A, dir), b = y.Step(p.B, dir);
        return a < b ? new Pallet(a, b) : new Pallet(b, a);
    }

    public static bool PalletSeated(Yard y, Pallet p) => y.Sockets[p.A] == Socket.Plain && y.Sockets[p.B] == Socket.Plain;

    public static bool Seated(Yard y, Crate c) => Takes(y.Sockets[c.Cell], c.Kind);

    /// <summary>Plain sockets all filled (1P and co-op): crates or pallet halves on every one.</summary>
    public static bool Solved(Yard y, YardState s)
    {
        for (var i = 0; i < y.Cells; i++)
        {
            if (y.Sockets[i] != Socket.Plain) continue;
            var ci = s.CrateAt(i);
            if (ci >= 0 && s.Crates[ci].Kind == CrateKind.Plain) continue;
            if (s.PalletAt(i) >= 0) continue;
            return false;
        }
        return y.PlainSockets > 0;
    }

    /// <summary>Plain sockets filled so far.</summary>
    public static int SeatedCount(Yard y, YardState s)
    {
        var n = 0;
        for (var i = 0; i < y.Cells; i++)
            if (y.Sockets[i] == Socket.Plain && (s.CrateAt(i) is var c && c >= 0 && s.Crates[c].Kind == CrateKind.Plain || s.PalletAt(i) >= 0)) n++;
        return n;
    }

    /// <summary>In a duel: how many of this colour's sockets hold a crate of that colour.</summary>
    public static int DuelSeated(Yard y, YardState s, CrateKind kind)
    {
        var socket = kind == CrateKind.Orange ? Socket.Orange : Socket.Blue;
        var n = 0;
        foreach (var c in s.Crates)
            if (c.Kind == kind && y.Sockets[c.Cell] == socket) n++;
        return n;
    }

    public static int DuelSockets(Yard y, CrateKind kind)
    {
        var socket = kind == CrateKind.Orange ? Socket.Orange : Socket.Blue;
        return y.Sockets.Count(s => s == socket);
    }

    /// <summary>
    /// A crate that can never move again usefully: off a socket that takes it, with a wall (or an open pit's
    /// far side, no) on one side and one at right angles. Cheap and exact enough for a warning.
    /// </summary>
    public static bool Cornered(Yard y, Crate c)
    {
        if (Takes(y.Sockets[c.Cell], c.Kind) || y.Tiles[c.Cell] == Tile.Ice) return false;
        bool W(int d) => y.Solid(y.Step(c.Cell, d));
        return (W(0) || W(2)) && (W(1) || W(3));
    }
}
