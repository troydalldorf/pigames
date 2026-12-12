using static Breakaway.Bits.K;

namespace Breakaway.Bits;

/// <summary>One 4 m slice of the sky highway.</summary>
public sealed class Seg
{
    public int I, Grp = -1, Tun, Split;
    public double Curve, Y0, Y1, FallL, FallR, VL, VR, Bank, Cork, G0, G1;
    public bool Ramp, Edge, Boost, IsCork, Ring, NoRailL, BoostL, Tw;
    public Crane? Crane;
    public Maglev? Mag;
    /// <summary>Island Run: which halves have already splashed into the sea on this fall.</summary>
    public bool SplashL, SplashR;
}

public enum GState { Armed, Warn, Fall, Build, Built }

/// <summary>A tower beside a bridge-out that topples across the deck.</summary>
public sealed class Tower
{
    public int Side, Seg, N = 3;
    public double X0 = ROADW + 2.5, W = 9, Hgt = 34, Th, Drop, Vd, HitT = -1;
}

/// <summary>A run of slabs that breaks away (L, R, B both) or builds itself out of the abyss (A).</summary>
public sealed class Group
{
    public char Side;
    public int Start, N, K;
    public GState State;
    public double T;
    public Tower? Tower;
}

public sealed class Crane
{
    public int Seg;
    public double Ph;
}

public sealed class Maglev
{
    public int Seg, K = -1, Lap;
    public double X = -200;
}

public sealed class SkyDef
{
    public string Kind = "";
    public int Seg;
    public double X, Y;
}

/// <summary>Something beside the highway: a city tower, or on Island Run an islet with palms.</summary>
public sealed class Bld
{
    public int Id, Side, N, Palms;
    public double X0, W, Top, Mound;
    public bool Warm, Sign, Hut;
}

public sealed class TrackData
{
    public required Seg[] Segs;
    public required Group[] Groups;
    public required List<Bld>[] Blds;
    public required Crane[] Cranes;
    public required Maglev[] Maglevs;
    public required SkyDef[] Sky;
    public int N;
    public double Len;
    /// <summary>Island Run: height of the sea (24 m under the lowest deck). Very low elsewhere.</summary>
    public double SeaY = -1e9;

    public Seg SegAt(double d)
    {
        var z = Wrap(d, Len);
        return Segs[(int)Math.Floor(z / SEG) % N];
    }

    public double BaseY(double d)
    {
        var z = Wrap(d, Len);
        var s = Segs[(int)Math.Floor(z / SEG) % N];
        var t = (z - s.I * SEG) / SEG;
        return s.Y0 + (s.Y1 - s.Y0) * t;
    }

    /// <summary>A car straddling the centre line stays up while it is mostly over an intact half.</summary>
    public static double FallUnder(Seg s, double x) => x < -0.1 ? s.FallL : x > 0.1 ? s.FallR : Math.Min(s.FallL, s.FallR);

    public double? GroundY(double d, double x)
    {
        var s = SegAt(d);
        var f = FallUnder(s, x);
        if (f > 1.2) return null;
        return BaseY(d) - f;
    }

    public double GapAt(double d)
    {
        var s = SegAt(d);
        if (s.Split == 0) return 0;
        var z = Wrap(d, Len);
        var t = (z - s.I * SEG) / SEG;
        return s.G0 + (s.G1 - s.G0) * t;
    }

    public bool Doomed(Seg s, char side)
    {
        if (s.Grp < 0) return false;
        var g = Groups[s.Grp];
        if (g.Side == 'A') return false;
        return g.State != GState.Armed && (g.Side == 'B' || g.Side == side);
    }
}

public static class Track
{
    public static readonly string[] Keys = { "neon", "storm", "island" };
    public static readonly string[] Names = { "NEON STRAIT", "STORMLINE", "ISLAND RUN" };

    public static TrackData Build(string track)
    {
        var segs = new List<Seg>();
        var groups = new List<Group>();
        double y = 0, bm = 1; // bm scales how hard curves bank
        static double Ease(double a, double b, double t) => a + (b - a) * (0.5 - Math.Cos(t * Math.PI) / 2);

        Seg Push(double curve, double y0, double y1)
        {
            var s = new Seg { I = segs.Count, Curve = curve, Y0 = y0, Y1 = y1, Bank = Clamp(curve * 0.055 * bm, -0.42, 0.42) };
            segs.Add(s);
            return s;
        }

        void Road(int enter, int hold, int leave, double curve, double rise, Action<Seg, int, int>? f = null)
        {
            int n = enter + hold + leave;
            double y0 = y, y1 = y + rise;
            for (var i = 0; i < n; i++)
            {
                var c = i < enter ? Ease(0, curve, (i + 1.0) / enter)
                    : i < enter + hold ? curve : Ease(curve, 0, (i - enter - hold + 1.0) / leave);
                var s = Push(c, Ease(y0, y1, (double)i / n), Ease(y0, y1, (i + 1.0) / n));
                f?.Invoke(s, i, n);
            }
            y = y1;
        }

        void GroupOf(char side, int n, double curve = 0, int tower = 0)
        {
            groups.Add(new Group
            {
                Side = side, Start = segs.Count, N = n, State = GState.Armed,
                Tower = tower != 0 ? new Tower { Side = tower, Seg = segs.Count + 2 } : null,
            });
            var gi = groups.Count - 1;
            Road(0, n, 0, curve, 0, (s, _, _) => s.Grp = gi);
        }

        void Ramp()
        {
            var b = y;
            for (var i = 0; i < 5; i++) Push(0, b + i * 0.8, b + (i + 1) * 0.8).Ramp = true;
            y = b;
        }

        void Cliff(double drop)
        {
            Road(0, 3, 0, 0, 0, (s, _, _) => s.Edge = true);
            y -= drop;
        }

        void BoostPads(double curve = 0) => Road(0, 10, 0, curve, 0, (s, i, _) => s.Boost = i >= 3 && i < 6);

        // a straight that rolls the world through a full turn; dir picks the way it spins
        void Cork(int n, int dir) => Road(0, n, 0, 0, 0, (s, i, _) =>
        {
            s.IsCork = true;
            s.Cork = dir * Math.PI * 2 * (0.5 - Math.Cos((i + 0.5) / n * Math.PI) / 2);
            s.Ring = i % 3 == 1;
        });

        // a slab run that isn't there until a car is close: it flies up from the abyss
        void BuildRun(int n)
        {
            groups.Add(new Group { Side = 'A', Start = segs.Count, N = n, State = GState.Armed });
            var gi = groups.Count - 1;
            Road(0, n, 0, 0, 0, (s, _, _) =>
            {
                s.Grp = gi;
                s.FallL = 90;
                s.FallR = 90;
            });
        }

        // a straight bored through a tower
        void Tunnel(int lead, int n, int tail)
        {
            Road(0, lead, 0, 0, 0);
            Road(0, n, 0, 0, 0, (s, i, _) => s.Tun = i == 0 ? 2 : 1);
            Road(0, tail, 0, 0, 0);
        }

        var cranes = new List<Crane>();
        var maglevs = new List<Maglev>();
        var sky = new List<SkyDef>();
        // a fork around a tower: left branch has boost pads but no outer rail, right is safe
        const double GAP = 6.5;
        static double Gp(double i, double n) => GAP * (0.5 - Math.Cos(i / n * Math.PI) / 2);

        void Fork(int hold)
        {
            Road(0, 7, 0, 0, 0, (s, i, _) => { s.G0 = Gp(i, 7); s.G1 = Gp(i + 1, 7); s.Split = 1; });
            Road(0, hold, 0, 0, 0, (s, i, _) =>
            {
                s.G0 = GAP; s.G1 = GAP; s.Split = 2; s.NoRailL = true;
                s.BoostL = i % 8 >= 2 && i % 8 < 4;
                s.Tw = i == 0;
            });
            Road(0, 7, 0, 0, 0, (s, i, _) => { s.G0 = Gp(7 - i, 7); s.G1 = Gp(6 - i, 7); s.Split = 1; });
        }

        if (track == "storm")
        {
            // Stormline: steeper banking, a tower that falls across the road, two breakaway lanes
            bm = 1.3;
            sky.Add(new SkyDef { Kind = "heli" });
            Tunnel(10, 14, 6);
            Road(12, 30, 12, 3.0, 14);
            BoostPads();
            Road(10, 20, 10, -3.6, 0);
            Road(0, 6, 0, 0, 0);
            GroupOf('R', 18);
            Road(8, 10, 8, 0, -6);
            Cliff(8);
            Road(0, 12, 0, 0, 0);
            bm = 1.7; Road(14, 34, 14, -2.8, 10); bm = 1.3;
            BoostPads();
            Ramp(); GroupOf('B', 8, 0, -1);
            Road(0, 20, 0, 0, 0);
            Road(10, 20, 10, 4, -8);
            Road(0, 4, 0, 0, 0);
            Fork(18);
            Road(0, 6, 0, 0, 0);
            GroupOf('L', 18);
            Road(10, 30, 10, -2.4, -y);
            cranes.Add(new Crane { Seg = segs.Count + 12, Ph = 0.7 });
            Road(0, 24, 0, 0, 0);
        }
        else if (track == "island")
        {
            // Island Run: a causeway over a sunset sea. Long gentle start, a banked sweeper, both
            // breakaway lanes, a bridge-out jump, a corkscrew, a fork round a sea stack, a cliff,
            // a run that builds itself out of the water, and the crane before the line.
            bm = 1.2;
            sky.Add(new SkyDef { Kind = "blimp", Seg = 70, X = 30, Y = 24 });
            Road(0, 40, 0, 0, 0);
            Road(12, 30, 12, 2.4, 6);
            Road(0, 6, 0, 0, 0);
            GroupOf('L', 18);
            Road(10, 16, 10, -3.0, -4);
            BoostPads();
            Ramp(); GroupOf('B', 8);
            Road(0, 16, 0, 0, 0);
            Cork(18, -1);
            Road(8, 20, 8, 2.8, 8);
            Road(0, 6, 0, 0, 0);
            Fork(18);
            Road(0, 4, 0, 0, 0);
            BoostPads();
            bm = 1.5; Road(10, 16, 10, -3.2, 0); bm = 1.2;
            Cliff(8);
            Road(0, 12, 0, 0, 0);
            BuildRun(14);
            Road(8, 4, 0, 2.4, 0); GroupOf('R', 18, 2.4); Road(0, 4, 8, 2.4, 0);
            Road(10, 36, 10, -1.8, -y);
            cranes.Add(new Crane { Seg = segs.Count + 12, Ph = 1.4 });
            Road(0, 26, 0, 0, 0);
        }
        else
        {
            maglevs.Add(new Maglev { Seg = 22 });
            Road(0, 36, 0, 0, 0);
            Road(10, 30, 10, 2.6, 10);
            sky.Add(new SkyDef { Kind = "blimp", Seg = segs.Count + 30, X = -32, Y = 24 });
            Road(0, 4, 0, 0, 0);
            Fork(20);
            Road(0, 4, 0, 0, 0);
            BoostPads();
            Road(8, 22, 8, -3.2, 0);
            Road(0, 6, 0, 0, 0);
            GroupOf('L', 20);
            Road(10, 18, 10, 3.4, -12);
            BoostPads();
            Ramp(); GroupOf('B', 7);
            Road(0, 14, 0, 0, 0);
            Cork(18, 1);
            bm = 1.6; Road(14, 30, 14, -2.2, 16); bm = 1;
            Cliff(9);
            Road(0, 10, 0, 0, 0);
            BuildRun(14);
            Road(8, 4, 0, 2.6, 0); GroupOf('R', 18, 2.6); Road(0, 4, 8, 2.6, 0);
            Road(10, 12, 10, -4, -4);
            BoostPads();
            Ramp(); GroupOf('B', 8, 0, 1);
            Road(10, 40, 10, 1.8, -y);
            cranes.Add(new Crane { Seg = segs.Count + 12, Ph = 2.1 });
            Road(0, 24, 0, 0, 0);
        }

        // towers rising out of the abyss beside the highway; some close enough to race between
        // (on Island Run the same spots hold islets: a mound, palms, now and then a hut)
        var island = track == "island";
        var blds = segs.Select(_ => new List<Bld>()).ToArray();
        bool NearTower(int i) =>
            groups.Any(g => g.Tower != null && i > g.Start - 10 && i < g.Start + g.N + 6)
            || segs.Skip(Math.Max(0, i - 2)).Take(i + 6 - Math.Max(0, i - 2)).Any(q => q.Tun != 0 || q.IsCork || q.Split != 0)
            || cranes.Any(c => Math.Abs(c.Seg - i) < 5);
        for (var i = 6; i < segs.Count - 24;)
        {
            if (NearTower(i)) { i += 3; continue; }
            void Put1(int side)
            {
                var q = i * 1.7 + side;
                var x0 = ROADW + 2.5 + Math.Pow(Hash(q * 3.7), 2) * 24;
                blds[i].Add(new Bld
                {
                    Id = i * 2 + (side > 0 ? 1 : 0), Side = side, X0 = island ? x0 + 3 : x0, W = 5 + Hash(q * 5.3) * 9,
                    N = 2 + (int)Math.Floor(Hash(q * 6.1) * 3), Top = segs[i].Y0 - 6 + Hash(q * 7.9) * 42,
                    Warm = Hash(q * 8.3) < 0.55, Sign = Hash(q * 9.1) > 0.75,
                    Palms = 1 + (int)Math.Floor(Hash(q * 6.7) * 3), Hut = Hash(q * 9.1) > 0.62, Mound = 3.5 + Hash(q * 7.9) * 4.5,
                });
            }
            var side = Hash(i * 2.11) > 0.5 ? 1 : -1;
            Put1(side);
            if (Hash(i * 4.4) > 0.65) Put1(-side);
            i += 5 + (int)Math.Floor(Hash(i * 9.7) * 9);
        }
        foreach (var c in cranes) segs[c.Seg].Crane = c;
        foreach (var m in maglevs)
        {
            segs[m.Seg].Mag = m;
            m.X = -200;
            m.K = -1;
        }
        var t = new TrackData
        {
            Segs = segs.ToArray(), Groups = groups.ToArray(), Blds = blds, Cranes = cranes.ToArray(), Maglevs = maglevs.ToArray(),
            Sky = sky.ToArray(), N = segs.Count, Len = segs.Count * SEG,
        };
        if (island) t.SeaY = segs.Min(s => Math.Min(s.Y0, s.Y1)) - 24;
        return t;
    }
}
