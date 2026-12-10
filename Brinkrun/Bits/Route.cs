namespace Brinkrun.Bits;

public enum ItemKind { Spark, Gem, Block, Pipe, Vent, Bolt, Gate }

/// <summary>Something on a segment's deck, at distance S along it, in lane -1, 0 or 1.</summary>
public sealed class Item
{
    public ItemKind Kind;
    public int Lane;
    public float S, Len, H;
    /// <summary>A vent's place in its 105-tick cycle.</summary>
    public int Offset;
    public bool Got, Smashed, Hit;
    /// <summary>The tick a lightning bolt struck, or -1 while it's only a warning.</summary>
    public int Struck = -1;
}

public enum Branch { None, River, Gem }

/// <summary>
/// One straight stretch of catwalk. It starts at (X, Z), heading Dir (0 north, 1 east, 2 south,
/// 3 west), and ends Len metres on at a corner that turns left (-1), right (+1) or both ways.
/// Each segment's content comes only from its own seed, which comes from its parent's, so two
/// players given the same first seed run the same course however far apart they are.
/// </summary>
public sealed class Segment
{
    public const float Lane = 1.6f, Half = 2.4f, Beam = 0.8f;
    public const float DistrictLength = 650, Window = 11, Perfect = 3.2f;
    private static readonly int[] Dx = { 0, 1, 0, -1 }, Dz = { 1, 0, -1, 0 };

    public Segment? Parent;
    public readonly float X, Z;
    public readonly int Dir, Fx, Fz, Rx, Rz;
    public readonly uint Seed;
    /// <summary>How far along the route this segment starts.</summary>
    public readonly float GDist;
    public readonly int District;
    /// <summary>The sum of every turn so far. Kept to -1..1, so the route always heads north overall and never crosses itself.</summary>
    public readonly int Rot;
    public readonly bool Gate, First;
    public readonly Branch Role;
    public readonly float SStart;
    public float Len;
    public int[] Opts = Array.Empty<int>();
    public readonly List<Item> Items = new();
    public readonly List<(float A, float B)> Gaps = new(), Beams = new();
    public List<(int Opt, Segment Seg)>? Kids;

    private Segment(Segment? parent, float x, float z, int dir, uint seed, float gDist, int district, int rot, bool gate, Branch role)
    {
        Parent = parent;
        X = x;
        Z = z;
        Dir = dir;
        Fx = Dx[dir];
        Fz = Dz[dir];
        Rx = Dx[(dir + 1) % 4];
        Rz = Dz[(dir + 1) % 4];
        Seed = seed;
        GDist = gDist;
        District = district;
        Rot = rot;
        Gate = gate;
        First = parent == null;
        Role = role;
        SStart = First ? -14 : Half;
        Fill();
    }

    public static Segment Start(uint seed) => new(null, 0, 0, 0, seed, 0, 0, 0, false, Branch.None);

    public static float SpeedAt(float distance) => MathF.Min(19, 9 + distance / 280);

    public (float X, float Z) World(float s, float u) => (X + Fx * s + Rx * u, Z + Fz * s + Rz * u);

    public float HalfAt(float s)
    {
        foreach (var (a, b) in Beams)
            if (s >= a && s <= b) return Beam;
        return Half;
    }

    public bool HasGround(float s, float u)
    {
        if (s < SStart) return First ? s >= -14 : s >= -Half;
        if (s > Len + Half) return false;
        foreach (var (a, b) in Gaps)
            if (s > a && s < b) return false;
        return MathF.Abs(u) <= HalfAt(s) + 0.25f;
    }

    public bool InGap(float s)
    {
        foreach (var (a, b) in Gaps)
            if (s > a && s < b) return true;
        return false;
    }

    public Segment KidFor(int opt) => Kids!.First(k => k.Opt == opt).Seg;

    /// <summary>Makes sure the route is built at least <paramref name="ahead"/> metres past this segment's start, down every branch.</summary>
    public void Ensure(float ahead)
    {
        if (ahead <= 0) return;
        if (Kids == null) MakeKids();
        foreach (var (_, kid) in Kids!) kid.Ensure(ahead - kid.Len);
    }

    private void MakeKids()
    {
        Kids = new List<(int, Segment)>();
        foreach (var opt in Opts)
        {
            var (ex, ez) = World(Len, 0);
            var dir = (Dir + (opt > 0 ? 1 : 3)) % 4;
            var gDist = GDist + Len;
            var gate = !Gate && gDist >= (District + 1) * DistrictLength;
            var district = Gate ? District + 1 : District;
            var role = Opts.Length > 1 ? opt < 0 ? Branch.River : Branch.Gem : Branch.None;
            Kids.Add((opt, new Segment(this, ex, ez, dir, Rng.Hash(Seed, (uint)(opt + 7)), gDist, district, Rot + opt, gate, role)));
        }
    }

    /// <summary>Lays out this segment: its length, its corner, and a row of hazards every second or so of running.</summary>
    private void Fill()
    {
        var r = new Rng(Seed);
        Len = First ? 80 : Gate ? 64 : 46 + (int)(r.Next() * 34);
        if (Rot == 0 && !Gate && !First && r.Next() < 0.32) Opts = new[] { -1, 1 };
        else if (Rot == 0) Opts = new[] { r.Next() < 0.5 ? -1 : 1 };
        else Opts = new[] { Rot > 0 ? -1 : 1 };

        if (Gate)
        {
            Items.Add(new Item { Kind = ItemKind.Gate, S = 22 });
            SparkRun(0, 30, 10);
            return;
        }
        var k = District % 4;
        var loop = District / 4;
        float s = First ? 32 : Half + 9;
        if (Role == Branch.River)
        {
            SparkRun(0, Half + 3, 14);
            s += 20;
        }
        if (Role == Branch.Gem) Items.Add(new Item { Kind = ItemKind.Gem, Lane = 0, S = Half + 10, H = 0.8f });
        var end = Len - 14;
        (string Kind, int Weight)[] weights =
        {
            ("gap", 3), ("pipe", 3), ("block", 4),
            ("beam", k == 1 ? 6 : loop > 0 ? 2 : 0),
            ("vent", k == 2 ? 6 : loop > 0 ? 2 : 0),
            ("bolt", k == 3 ? 5 : loop > 0 ? 2 : 0),
        };
        var total = weights.Sum(w => w.Weight);
        while (s < end - 2)
        {
            var v = SpeedAt(GDist + s);
            var spacing = Math.Clamp(v * 1.05f, 11, 19) + (float)r.Next() * 4;
            var pick = r.Next() * total;
            var type = "block";
            foreach (var (t, w) in weights)
                if ((pick -= w) < 0) { type = t; break; }
            switch (type)
            {
                case "gap":
                {
                    var gl = Math.Clamp(2.2f + v * 0.11f, 2.4f, 4.2f);
                    Gaps.Add((s, s + gl));
                    var lane = (int)(r.Next() * 3) - 1;
                    float[] at = { 0.25f, 0.5f, 0.75f };
                    for (var i = 0; i < 3; i++)
                        Items.Add(new Item { Kind = ItemKind.Spark, Lane = lane, S = s - 0.8f + (gl + 1.6f) * at[i], H = i == 1 ? 1.5f : 1.1f });
                    s += gl;
                    break;
                }
                case "pipe":
                {
                    Items.Add(new Item { Kind = ItemKind.Pipe, S = s });
                    if (r.Next() < 0.6)
                    {
                        var lane = (int)(r.Next() * 3) - 1;
                        for (var i = -1; i <= 1; i++) Items.Add(new Item { Kind = ItemKind.Spark, Lane = lane, S = s + i * 1.4f, H = 0.35f });
                    }
                    s += 0.5f;
                    break;
                }
                case "block":
                {
                    var free = (int)(r.Next() * 3) - 1;
                    var two = r.Next() < 0.45 + 0.1 * loop;
                    // One box: the lane beside the free one (the centre one if that's free).
                    var single = free == 0 ? (r.Next() < 0.5 ? -1 : 1) : 0;
                    for (var lane = -1; lane <= 1; lane++)
                    {
                        if (lane == free) continue;
                        if (!two && lane != single) continue;
                        Items.Add(new Item { Kind = ItemKind.Block, Lane = lane, S = s, Len = 1.2f });
                    }
                    if (r.Next() < 0.7) SparkRun(free, s - 3, 5);
                    s += 1.2f;
                    break;
                }
                case "beam":
                {
                    if (s + 18 > end)
                    {
                        s += 4;
                        continue;
                    }
                    var bl = 10 + (int)(r.Next() * 7);
                    Beams.Add((s, s + bl));
                    SparkRun(0, s + 1, (int)(bl / 1.6f));
                    s += bl;
                    break;
                }
                case "vent":
                {
                    var free = (int)(r.Next() * 3) - 1;
                    var off = (int)(r.Next() * 105);
                    for (var lane = -1; lane <= 1; lane++)
                        if (lane != free)
                            Items.Add(new Item { Kind = ItemKind.Vent, Lane = lane, S = s, Len = 1.4f, Offset = (off + (lane + 1) * 35) % 105 });
                    SparkRun(free, s - 2, 4);
                    s += 1.4f;
                    break;
                }
                default:
                {
                    var lane = (int)(r.Next() * 3) - 1;
                    Items.Add(new Item { Kind = ItemKind.Bolt, Lane = lane, S = s });
                    SparkRun(lane == 0 ? (r.Next() < 0.5 ? -1 : 1) : 0, s - 4, 6);
                    break;
                }
            }
            s += spacing;
        }
    }

    private void SparkRun(int lane, float s0, int n, float h = 0.6f)
    {
        for (var i = 0; i < n; i++) Items.Add(new Item { Kind = ItemKind.Spark, Lane = lane, S = s0 + i * 1.6f, H = h });
    }

    /// <summary>0 idle, 1 warning, 2 erupting, on a 105-tick cycle.</summary>
    public static int VentState(Item vent, int tick)
    {
        var p = (tick + vent.Offset) % 105;
        return p < 55 ? 0 : p < 75 ? 1 : 2;
    }
}

/// <summary>A small seeded generator (mulberry32) and an integer hash, so courses repeat exactly from a seed.</summary>
public struct Rng
{
    private uint a;

    public Rng(uint seed)
    {
        a = seed;
    }

    public double Next()
    {
        unchecked
        {
            a += 0x6D2B79F5;
            var t = a;
            t = (t ^ (t >> 15)) * (t | 1);
            t ^= t + (t ^ (t >> 7)) * (t | 61);
            return (t ^ (t >> 14)) / 4294967296.0;
        }
    }

    public static uint Hash(uint a, uint b, uint c = 0)
    {
        unchecked
        {
            var h = (a ^ 0x9e3779b9) * 0x85ebca6b ^ (b + 0x632be5ab) * 0xc2b2ae35 ^ (c + 0x1b873593) * 0x27d4eb2f;
            h ^= h >> 13;
            h *= 0x5bd1e995;
            h ^= h >> 15;
            return h;
        }
    }
}
