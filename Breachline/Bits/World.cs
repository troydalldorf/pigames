namespace Breachline.Bits;

/// <summary>The map: a grid of cells one pixel each, 64 rows tall and as long as the sector, plus the
/// objects drawn on it. Generated from the sector's seed, so a sector is the same every run.</summary>
public partial class Field
{
    public Cell[] Grid = Array.Empty<Cell>();
    /// <summary>Scorch marks left by explosions and the fallen, 0..255, drawn darker.</summary>
    public byte[] Scorch = Array.Empty<byte>();
    public int Length = 64;
    public readonly List<Tree> Trees = new();
    public readonly List<Bag> Bags = new();
    public readonly List<River> Rivers = new();
    public readonly List<Bunker> Bunkers = new();
    public readonly List<Cage> Cages = new();
    public readonly List<Drum> Drums = new();
    public readonly List<Block> Blocks = new();
    public readonly List<int> JeepLanes = new();
    public Gate? Gate;
    public Vehicle? Vehicle;
    public Crate? Crate;
    public Sector? Sector;
    public int Arena = -1;
    private readonly List<(int A, int B)> noBuild = new();

    public Cell At(int x, int y) => x < 0 || x >= Length || y < 0 || y > 63 ? Cell.Rock : Grid[x * 64 + y];
    public Cell At(float x, float y) => At((int)MathF.Floor(x), (int)MathF.Floor(y));
    private void Set(int x, int y, Cell c) { if (x >= 0 && x < Length && y >= 0 && y < 64) Grid[x * 64 + y] = c; }
    private void Fill(int x, int y, int w, int h, Cell c) { for (var i = 0; i < w; i++) for (var j = 0; j < h; j++) Set(x + i, y + j, c); }

    public static bool Walkable(Cell c) => c is Cell.Open or Cell.Bridge;
    public static bool StopsShots(Cell c) => c is not (Cell.Open or Cell.Bridge or Cell.Water);

    public bool Night => Sector?.Night == true;

    /// <summary>The dirt track through the sector, which the bots and the half-track follow.</summary>
    public float PathY(float x)
    {
        if (Sector == null) return 32;
        return Sector.Index switch
        {
            2 => 32 + 6 * MathF.Sin(x / 57) + 2 * MathF.Sin(x / 19),
            3 => Gate != null && x > Gate.X - 90 ? 32 : 32 + 9 * MathF.Sin(x / 50),
            _ => 32 + 13 * MathF.Sin(x / 41) + 2 * MathF.Sin(x / 13),
        };
    }

    public int CanyonTop(int x) => 5 + (int)(4 * (1 + MathF.Sin(x / 23f)) + 1.5f * (1 + MathF.Sin(x / 9f + 1)));
    public int CanyonBottom(int x) => 58 - (int)(4 * (1 + MathF.Sin(x / 27f + 2)) + 1.5f * (1 + MathF.Sin(x / 11f)));

    private void Reset(int length)
    {
        Length = length;
        Grid = new Cell[length * 64];
        Scorch = new byte[length * 64];
        Trees.Clear(); Bags.Clear(); Rivers.Clear(); Bunkers.Clear(); Cages.Clear(); Drums.Clear(); Blocks.Clear();
        JeepLanes.Clear(); noBuild.Clear();
        Gate = null; Vehicle = null; Crate = null;
    }

    private bool Free(int x, int y, int w, int h, int margin = 1)
    {
        if (y - margin < 3 || y + h + margin > 61 || x - margin < 0 || x + w + margin > Length) return false;
        foreach (var (a, b) in noBuild) if (x + w + margin > a && x - margin < b) return false;
        for (var i = -margin; i < w + margin; i++)
        for (var j = -margin; j < h + margin; j++)
            if (At(x + i, y + j) != Cell.Open) return false;
        return true;
    }

    private bool OffPath(float x, float y, float m) => MathF.Abs(y - PathY(x)) > m;

    private void Generate(Sector s)
    {
        Reset(s.Length);
        Sector = s;
        Arena = -1;
        var r = new Random(s.Seed);
        int Rn(int a, int b) => r.Next(a, b);

        if (s.Night)
            for (var x = 0; x < Length; x++)
            {
                int top = CanyonTop(x), bottom = CanyonBottom(x);
                for (var y = 0; y < 64; y++) if (y < top || y > bottom) Set(x, y, Cell.Rock);
            }

        var end = Length - 64;
        if (s.HasGate)
        {
            var gx = Length - 30;
            Gate = new Gate { X = gx, GunX = gx + 13, GunY = 32 };
            Fill(gx, 0, 6, 64, Cell.Gate);
            foreach (var py in new[] { 10, 21, 42, 53 }) Gate.Ports.Add(new Port { X = gx - 1, Y = py, Cool = 60 + Rn(0, 90) });
            end = gx - 40;
        }
        if (s.HasTrack)
        {
            Vehicle = new Vehicle { X = 180, Y = MathF.Round(PathY(180)) };
            noBuild.Add((160, 204));
        }

        for (var k = 1; k * 64 < end; k++)
        {
            var x0 = k * 64;
            River? river = null;
            if ((s.Index == 0 && k % 3 == 1) || (s.Index == 1 && k == 5))
            {
                river = new River { X = x0 + 28, W = 8, B = Math.Clamp((int)MathF.Round(PathY(x0 + 32)) - 4, 6, 50) };
                Rivers.Add(river);
                for (var x = river.X; x < river.X + river.W; x++)
                for (var y = 0; y < 64; y++)
                    Set(x, y, y >= river.B && y < river.B + 8 ? Cell.Bridge : Cell.Water);
                noBuild.Add((river.X - 6, river.X + river.W + 6));
            }
            if (s.Index == 1 && k % 4 == 2)
            {
                JeepLanes.Add(x0 + 40);
                noBuild.Add((x0 + 34, x0 + 47));
            }

            // Bunkers first: they need the most room.
            var bunker = s.Index switch { 0 => k % 2 == 0, 1 => k % 2 == 1, 2 => k % 3 == 1, _ => k % 2 == 1 };
            if (bunker)
                for (var tries = 0; tries < 12; tries++)
                {
                    var x = x0 + Rn(6, 50);
                    var top = r.Next(2) == 0;
                    var y = s.Night ? (top ? CanyonTop(x + 3) + 1 : CanyonBottom(x + 3) - 6) : top ? 5 : 53;
                    if (s.Night) { Fill(x, y, 7, 6, Cell.Open); }
                    if (!Free(x, y, 7, 6, s.Night ? 0 : 1) || !OffPath(x + 3, y + 3, 9)) continue;
                    if (Rivers.Any(rv => x + 7 > rv.X - 12 && x < rv.X + rv.W + 18)) continue;
                    Fill(x, y, 7, 6, Cell.Bunker);
                    Bunkers.Add(new Bunker { X = x, Y = y, Top = y < 32, Cool = 60 });
                    break;
                }

            var cage = s.Index switch { 0 => k % 3 == 2, 1 => k % 4 == 3, 2 => k % 3 == 2, _ => false };
            if (cage)
                for (var tries = 0; tries < 12; tries++)
                {
                    var x = x0 + Rn(10, 50);
                    var y = r.Next(2) == 0 ? 10 + (s.Night ? 6 : 0) : 48 - (s.Night ? 6 : 0);
                    if (!Free(x, y, 5, 5, 2) || !OffPath(x + 2, y + 2, 7)) continue;
                    Fill(x, y, 5, 5, Cell.Cage);
                    Cages.Add(new Cage { X = x, Y = y });
                    break;
                }

            var mortar = (s.Index == 1 && k % 3 == 0 && k >= 2) || (s.Index == 3 && (k == 2 || k == 4));
            if (mortar)
                for (var tries = 0; tries < 12; tries++)
                {
                    var cx = x0 + Rn(20, 44);
                    var cy = r.Next(2) == 0 ? 12 : 51;
                    if (!Free(cx - 5, cy - 5, 11, 11, 0) || !OffPath(cx, cy, 11)) continue;
                    for (var a = 0; a < 40; a++)
                    {
                        var t = a / 40f * MathF.PI * 2;
                        if (MathF.Abs(MathF.Cos(t) + 1) < 0.35f) continue; // the gap faces back the way you came
                        int bx = cx + (int)MathF.Round(MathF.Cos(t) * 4), by = cy + (int)MathF.Round(MathF.Sin(t) * 4);
                        if (At(bx, by) == Cell.Bag) continue;
                        Set(bx, by, Cell.Bag);
                        Bags.Add(new Bag { X = bx, Y = by, W = 1, H = 1 });
                    }
                    Enemies.Add(new Enemy { Kind = EnemyKind.Mortar, X = cx, Y = cy, Cool = 150 + Rn(0, 120), Hp = 1 });
                    break;
                }

            if (s.Night)
            {
                var x = x0 + Rn(18, 48);
                var top = k % 2 == 0;
                var y = top ? CanyonTop(x) + 1 : CanyonBottom(x) - 1;
                Fill(x - 2, y - 1, 5, 3, Cell.Open);
                Enemies.Add(new Enemy { Kind = EnemyKind.Sniper, X = x, Y = y, Cool = 200 + Rn(0, 120), Fy = top ? 1 : -1, Fx = 0 });
                for (var n = 0; n < 3; n++)
                {
                    int bx = x0 + Rn(4, 60), by = Rn(14, 50), br = Rn(2, 4);
                    if (!Free(bx - br, by - br, br * 2 + 1, br * 2 + 1, 1) || !OffPath(bx, by, br + 6)) continue;
                    Disk(bx, by, br, Cell.Rock);
                    Trees.Add(new Tree { X = bx, Y = by, R = -br }); // a negative radius marks a boulder
                }
            }

            if (s.Index == 3)
                for (var n = 0; n < 2; n++)
                {
                    int bx = x0 + Rn(4, 56), by = Rn(6, 54);
                    if (!Free(bx, by, 4, 4, 1) || !OffPath(bx + 2, by + 2, 8)) continue;
                    Fill(bx, by, 4, 4, Cell.Rock);
                    Blocks.Add(new Block { X = bx, Y = by, W = 4, H = 4 });
                }

            if (s.Index == 1)
                for (var n = 0; n < 2; n++)
                {
                    int cx = x0 + Rn(6, 54), cy = r.Next(2) == 0 ? Rn(6, 16) : Rn(45, 55), count = Rn(3, 6);
                    for (var d = 0; d < count; d++)
                    {
                        int dx = cx + d % 3 * 3, dy = cy + d / 3 * 3;
                        if (!Free(dx, dy, 2, 2, 0) || !OffPath(dx + 1, dy + 1, 7)) continue;
                        Fill(dx, dy, 2, 2, Cell.Drum);
                        Drums.Add(new Drum { X = dx, Y = dy });
                    }
                }

            var trees = s.Index switch { 0 => 10, 1 => 4, 3 => 2, _ => 0 };
            for (var n = 0; n < trees; n++)
            {
                int tx = x0 + Rn(0, 64), ty = Rn(4, 60), tr = r.NextDouble() < 0.4 ? 3 : 2;
                if (!Free(tx - tr, ty - tr, tr * 2 + 1, tr * 2 + 1, 0) || !OffPath(tx, ty, tr + 6)) continue;
                Disk(tx, ty, tr, Cell.Tree);
                Trees.Add(new Tree { X = tx, Y = ty, R = tr });
            }

            var bags = s.Index switch { 0 => 1 + r.Next(2), 1 => 2, 2 => 1, _ => 3 };
            for (var n = 0; n < bags; n++)
            {
                var flat = s.Index == 3 && r.Next(2) == 0;
                int w = flat ? 7 : 2, h = flat ? 2 : 7, bx = x0 + Rn(6, 56), by = Rn(6, 52);
                if (!Free(bx, by, w, h, 1) || !OffPath(bx + w / 2f, by + h / 2f, 7)) continue;
                Fill(bx, by, w, h, Cell.Bag);
                Bags.Add(new Bag { X = bx, Y = by, W = w, H = h });
            }
        }
    }

    private void Disk(int cx, int cy, int r, Cell c)
    {
        for (var j = -r; j <= r; j++)
        for (var i = -r; i <= r; i++)
            if (i * i + j * j <= r * r + 0.5f) Set(cx + i, cy + j, c);
    }

    // ---------- Firefight arenas: anything placed is copied turned 180°, so both seats get the same field ----------

    public static readonly string[] ArenaNames = { "CLEARING", "FORD", "YARD" };

    private void BuildArena(int a)
    {
        Reset(64);
        Sector = null;
        Arena = a;
        void Rect(int x, int y, int w, int h, Cell c)
        {
            Fill(x, y, w, h, c);
            Fill(64 - x - w, 64 - y - h, w, h, c);
            if (c == Cell.Bag) { Bags.Add(new Bag { X = x, Y = y, W = w, H = h }); Bags.Add(new Bag { X = 64 - x - w, Y = 64 - y - h, W = w, H = h }); }
            if (c == Cell.Rock) { Blocks.Add(new Block { X = x, Y = y, W = w, H = h }); Blocks.Add(new Block { X = 64 - x - w, Y = 64 - y - h, W = w, H = h }); }
            if (c == Cell.Drum) { Drums.Add(new Drum { X = x, Y = y }); Drums.Add(new Drum { X = 64 - x - w, Y = 64 - y - h }); }
        }
        void Tr(int x, int y, int r)
        {
            Disk(x, y, r, Cell.Tree);
            Disk(63 - x, 63 - y, r, Cell.Tree);
            Trees.Add(new Tree { X = x, Y = y, R = r });
            Trees.Add(new Tree { X = 63 - x, Y = 63 - y, R = r });
        }
        switch (a)
        {
            case 0:
                Rect(6, 44, 10, 2, Cell.Bag); Rect(46, 37, 2, 9, Cell.Bag); Rect(24, 38, 7, 2, Cell.Bag); Rect(2, 26, 2, 6, Cell.Bag);
                Tr(13, 31, 3); Tr(53, 53, 2); Tr(38, 50, 2);
                break;
            case 1:
                Fill(0, 29, 64, 6, Cell.Water);
                foreach (var bx in new[] { 2, 28, 54 }) Fill(bx, 29, 8, 6, Cell.Bridge);
                Rect(19, 40, 2, 7, Cell.Bag); Rect(8, 44, 8, 2, Cell.Bag); Rect(40, 42, 2, 6, Cell.Bag);
                Tr(30, 49, 2); Tr(52, 44, 3);
                break;
            default:
                Rect(12, 40, 4, 4, Cell.Rock); Rect(30, 46, 4, 4, Cell.Rock); Rect(48, 38, 4, 4, Cell.Rock); Rect(22, 30, 4, 4, Cell.Rock);
                Rect(6, 30, 2, 2, Cell.Drum); Rect(40, 52, 2, 2, Cell.Drum); Rect(18, 52, 2, 2, Cell.Drum);
                Rect(52, 48, 2, 6, Cell.Bag);
                break;
        }
        Crate = new Crate { X = 31, Y = 31 };
    }
}
