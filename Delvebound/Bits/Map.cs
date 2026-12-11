namespace Delvebound.Bits;

public enum Tile : byte { Wall, Floor, Gate }

public enum Decor : byte { None, Puddle, Mushroom, Rubble }

public enum RoomKind { Start, Fight, Nest, Treasure, Boss }

public enum PropKind { Barrel, Crate, Chest }

public sealed class Prop
{
    public PropKind Kind;
    public float X, Y;
    public bool Broken;
    public int Flash;
}

public sealed class Room
{
    public int Index;
    public RoomKind Kind;
    public string Template = "";
    /// <summary>Tile rectangle, walls included.</summary>
    public int X, Y, W, H;
    public readonly List<(int X, int Y)> Doors = new();
    public readonly List<(int X, int Y)> Nests = new();
    public readonly List<(int X, int Y)> Spores = new();
    public bool Visited, Sealed, Cleared;
    public int Level;
    public int Wave, Waves, WaveDelay;

    public float Cx => (X + W / 2f) * Map.T;
    public float Cy => (Y + H / 2f) * Map.T;

    /// <summary>True when a world point is inside the room's floor, at least <paramref name="inset"/> pixels from its walls.</summary>
    public bool Inside(float x, float y, float inset = 0) =>
        x > (X + 1) * Map.T + inset && x < (X + W - 1) * Map.T - inset && y > (Y + 1) * Map.T + inset && y < (Y + H - 1) * Map.T - inset;
}

/// <summary>
/// A delve's map: 4-pixel tiles, rooms cut from hand-made templates and stitched into a new order
/// on every run along a random walk of cells, joined by 3-tile corridors.
/// </summary>
public sealed class Map
{
    public const int T = 4;
    public const int CellW = 24, CellH = 20;

    public int W, H;
    public Tile[] Tiles = Array.Empty<Tile>();
    public Decor[] Decor = Array.Empty<Decor>();
    public readonly List<Room> Rooms = new();
    public readonly List<(int X, int Y)> Torches = new();
    public readonly List<(int X, int Y)> Mushrooms = new();
    public readonly List<Prop> Props = new();

    public Tile At(int tx, int ty) => tx < 0 || ty < 0 || tx >= W || ty >= H ? Tile.Wall : Tiles[ty * W + tx];
    public Decor DecorAt(int tx, int ty) => tx < 0 || ty < 0 || tx >= W || ty >= H ? Bits.Decor.None : Decor[ty * W + tx];
    public bool Solid(int tx, int ty) => At(tx, ty) != Tile.Floor;
    public bool SolidAt(float x, float y) => Solid((int)MathF.Floor(x / T), (int)MathF.Floor(y / T));
    public void Set(int tx, int ty, Tile t) { if (tx >= 0 && ty >= 0 && tx < W && ty < H) Tiles[ty * W + tx] = t; }

    public Room? RoomAt(float x, float y) => Rooms.FirstOrDefault(r => r.Inside(x, y));

    // ---------- Templates ----------
    // # wall, . floor, T torch on a wall, o pillar, ~ puddle, * glowing mushroom, , rubble,
    // b barrel, k crate, C chest, N nest, S sporeling.

    public static readonly Dictionary<string, string[]> Templates = new()
    {
        ["Landing"] = new[]
        {
            "##T######T##",
            "#..........#",
            "#..,.......#",
            "#.....**...#",
            "#..........#",
            "#..........#",
            "#.b......k.#",
            "#..........#",
            "#....,.....#",
            "############",
        },
        ["Cellar"] = new[]
        {
            "###T########T###",
            "#..............#",
            "#.b..........k.#",
            "#..............#",
            "#...o......o...#",
            "#......,,......#",
            "#......,,......#",
            "#...o......o...#",
            "#..............#",
            "#.k..*......b..#",
            "#..............#",
            "################",
        },
        ["Rootway"] = new[]
        {
            "##T####T####T#####",
            "#................#",
            "#..~~........*...#",
            "#..~~~...........#",
            "#............oo..#",
            "#................#",
            "#................#",
            "#..oo............#",
            "#...........~~~..#",
            "#..*.........~~..#",
            "#b..............b#",
            "##################",
        },
        ["Crossvault"] = new[]
        {
            "###T######T###",
            "#............#",
            "#..o......o..#",
            "#............#",
            "#.....,,.....#",
            "#....*..*....#",
            "#............#",
            "#............#",
            "#....*..*....#",
            "#.....,,.....#",
            "#............#",
            "#..o......o..#",
            "#.k........b.#",
            "##############",
        },
        ["Pillared"] = new[]
        {
            "##T###T#######T##T##",
            "#..................#",
            "#..o...o....o...o..#",
            "#..................#",
            "#.b..............k.#",
            "#..................#",
            "#......,....,......#",
            "#..................#",
            "#..................#",
            "#.k..............b.#",
            "#..................#",
            "#..o...o....o...o..#",
            "#....*........*....#",
            "####################",
        },
        ["Grotto"] = new[]
        {
            "#####T#####T######",
            "#....*......*....#",
            "#..~~~...........#",
            "#.~~~~~......*...#",
            "#..~~~...........#",
            "#................#",
            "#..S.........S...#",
            "#................#",
            "#........~~~~....#",
            "#...*...~~~~~~...#",
            "#........~~~~..*.#",
            "#................#",
            "#.b...*......b...#",
            "##################",
        },
        ["Storeroom"] = new[]
        {
            "##T##T######T##T##",
            "#kk............bb#",
            "#k......,.......b#",
            "#................#",
            "#...kk......bb...#",
            "#................#",
            "#................#",
            "#...bb......kk...#",
            "#................#",
            "#b......,.......k#",
            "#bb............kk#",
            "##################",
        },
        ["Nestden"] = new[]
        {
            "###T########T###",
            "#..............#",
            "#..N.......,...#",
            "#..............#",
            "#.....o..o.....#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#..............#",
            "#.....o..o.....#",
            "#..............#",
            "#...,.......N..#",
            "#.b..........b.#",
            "################",
        },
        ["Hoard"] = new[]
        {
            "##T####T##",
            "#........#",
            "#.*....*.#",
            "#....C...#",
            "#........#",
            "#.b....b.#",
            "#........#",
            "##########",
        },
        ["Belfry"] = new[]
        {
            "###T####T#####T###T###",
            "#....................#",
            "#.*................*.#",
            "#....................#",
            "#...oo..........oo...#",
            "#...oo..........oo...#",
            "#....................#",
            "#....................#",
            "#.........,,.........#",
            "#.........,,.........#",
            "#....................#",
            "#....................#",
            "#...oo..........oo...#",
            "#...oo..........oo...#",
            "#....................#",
            "#.*................*.#",
            "#....................#",
            "######################",
        },
    };

    public static readonly string[] FightTemplates = { "Cellar", "Rootway", "Crossvault", "Pillared", "Grotto", "Storeroom" };

    /// <summary>Builds a delve: a start room, <paramref name="fights"/> fight rooms (one a nest den), the boss, and a hoard room off the path.</summary>
    public static Map Build(Random r, int fights = 6)
    {
        for (var attempt = 0; ; attempt++)
        {
            var path = Walk(r, fights + 2);
            if (path == null) continue;
            var used = new HashSet<(int, int)>(path);
            // The hoard hangs off one of the middle rooms, on a free side.
            (int, int)? hoard = null;
            var hoardParent = -1;
            foreach (var i in Enumerable.Range(2, Math.Max(1, fights - 2)).OrderBy(_ => r.Next()))
            {
                foreach (var (dx, dy) in Dirs.OrderBy(_ => r.Next()))
                {
                    var c = (path[i].Item1 + dx, path[i].Item2 + dy);
                    if (used.Contains(c)) continue;
                    hoard = c;
                    hoardParent = i;
                    break;
                }
                if (hoard != null) break;
            }
            if (hoard == null && attempt < 40) continue;
            return Assemble(r, path, hoard, hoardParent, fights);
        }
    }

    private static readonly (int, int)[] Dirs = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    private static List<(int, int)>? Walk(Random r, int n)
    {
        var path = new List<(int, int)> { (0, 0) };
        var used = new HashSet<(int, int)> { (0, 0) };
        while (path.Count < n)
        {
            var (x, y) = path[^1];
            var options = Dirs.Select(d => (x + d.Item1, y + d.Item2)).Where(c => !used.Contains(c)).ToList();
            // Leave room to keep going: prefer cells with free neighbours of their own.
            options = options.OrderByDescending(c => Dirs.Count(d => !used.Contains((c.Item1 + d.Item1, c.Item2 + d.Item2))) + r.NextDouble() * 1.5).ToList();
            if (options.Count == 0) return null;
            path.Add(options[0]);
            used.Add(options[0]);
        }
        return path;
    }

    private static Map Assemble(Random r, List<(int, int)> path, (int, int)? hoard, int hoardParent, int fights)
    {
        var cells = new List<(int, int)>(path);
        if (hoard != null) cells.Add(hoard.Value);
        int minX = cells.Min(c => c.Item1), minY = cells.Min(c => c.Item2);
        int maxX = cells.Max(c => c.Item1), maxY = cells.Max(c => c.Item2);
        var m = new Map { W = (maxX - minX + 1) * CellW + 2, H = (maxY - minY + 1) * CellH + 2 };
        m.Tiles = new Tile[m.W * m.H];
        m.Decor = new Decor[m.W * m.H];

        var pool = FightTemplates.OrderBy(_ => r.Next()).ToList();
        var nestAt = 3 + r.Next(2);
        for (var i = 0; i < path.Count; i++)
        {
            var kind = i == 0 ? RoomKind.Start : i == path.Count - 1 ? RoomKind.Boss : i == nestAt ? RoomKind.Nest : RoomKind.Fight;
            var template = kind switch
            {
                RoomKind.Start => "Landing",
                RoomKind.Boss => "Belfry",
                RoomKind.Nest => "Nestden",
                _ => pool[(i - 1) % pool.Count],
            };
            m.Place(i, kind, template, path[i].Item1 - minX, path[i].Item2 - minY, r);
        }
        for (var i = 0; i + 1 < path.Count; i++) m.Connect(m.Rooms[i], m.Rooms[i + 1], r);
        if (hoard != null)
        {
            m.Place(m.Rooms.Count, RoomKind.Treasure, "Hoard", hoard.Value.Item1 - minX, hoard.Value.Item2 - minY, r);
            m.Connect(m.Rooms[hoardParent], m.Rooms[^1], r);
        }
        return m;
    }

    private readonly Dictionary<Room, (int Cx, int Cy)> cellOf = new();

    private void Place(int index, RoomKind kind, string template, int cx, int cy, Random r)
    {
        var rows = Templates[template];
        int h = rows.Length, w = rows[0].Length;
        var room = new Room { Index = index, Kind = kind, Template = template, W = w, H = h, X = 1 + cx * CellW + (CellW - w) / 2, Y = 1 + cy * CellH + (CellH - h) / 2 };
        cellOf[room] = (cx, cy);
        Rooms.Add(room);
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++)
        {
            int tx = room.X + i, ty = room.Y + j;
            var ch = rows[j][i];
            var floor = ch is not ('#' or 'T' or 'o');
            Set(tx, ty, floor ? Tile.Floor : Tile.Wall);
            var k = ty * W + tx;
            switch (ch)
            {
                case 'T': Torches.Add((tx, ty)); break;
                case '~': Decor[k] = Bits.Decor.Puddle; break;
                case '*': Decor[k] = Bits.Decor.Mushroom; Mushrooms.Add((tx, ty)); break;
                case ',': Decor[k] = Bits.Decor.Rubble; break;
                case 'b': Props.Add(new Prop { Kind = PropKind.Barrel, X = tx * T + 2, Y = ty * T + 2 }); break;
                case 'k': Props.Add(new Prop { Kind = PropKind.Crate, X = tx * T + 2, Y = ty * T + 2 }); break;
                case 'C': Props.Add(new Prop { Kind = PropKind.Chest, X = tx * T + 2, Y = ty * T + 2 }); break;
                case 'N': room.Nests.Add((tx, ty)); break;
                case 'S': room.Spores.Add((tx, ty)); break;
            }
        }
    }

    /// <summary>Joins two rooms in neighbouring cells with a straight 3-tile corridor, clearing a little way into each.</summary>
    private void Connect(Room a, Room b, Random r)
    {
        var (ax, ay) = cellOf[a];
        var (bx, by) = cellOf[b];
        if (ay == by)
        {
            var (left, right) = ax < bx ? (a, b) : (b, a);
            var row = 1 + ay * CellH + CellH / 2;
            int x0 = left.X + left.W - 3, x1 = right.X + 2;
            for (var x = x0; x <= x1; x++)
            for (var d = -1; d <= 1; d++)
                Clear(x, row + d);
            for (var d = -1; d <= 1; d++)
            {
                left.Doors.Add((left.X + left.W - 1, row + d));
                right.Doors.Add((right.X, row + d));
            }
            // Torches along the corridor's top wall, now and then.
            for (var x = left.X + left.W + 2; x < right.X - 1; x += 5)
                if (r.Next(3) > 0 && Solid(x, row - 2) && !Torches.Contains((x, row - 2)))
                    Torches.Add((x, row - 2));
        }
        else
        {
            var (top, bottom) = ay < by ? (a, b) : (b, a);
            var col = 1 + ax * CellW + CellW / 2;
            int y0 = top.Y + top.H - 3, y1 = bottom.Y + 2;
            for (var y = y0; y <= y1; y++)
            for (var d = -1; d <= 1; d++)
                Clear(col + d, y);
            for (var d = -1; d <= 1; d++)
            {
                top.Doors.Add((col + d, top.Y + top.H - 1));
                bottom.Doors.Add((col + d, bottom.Y));
            }
        }
    }

    private void Clear(int tx, int ty)
    {
        if (tx <= 0 || ty <= 0 || tx >= W - 1 || ty >= H - 1) return;
        Set(tx, ty, Tile.Floor);
        Decor[ty * W + tx] = Bits.Decor.None;
        Torches.Remove((tx, ty));
        Mushrooms.Remove((tx, ty));
        Props.RemoveAll(p => (int)(p.X / T) == tx && (int)(p.Y / T) == ty);
    }

    /// <summary>Breadth-first steps from every floor tile to a goal tile (int.MaxValue where unreachable).</summary>
    public int[] Flow(int gx, int gy)
    {
        var d = new int[W * H];
        Array.Fill(d, int.MaxValue);
        if (Solid(gx, gy)) return d;
        var q = new Queue<int>();
        d[gy * W + gx] = 0;
        q.Enqueue(gy * W + gx);
        while (q.Count > 0)
        {
            var k = q.Dequeue();
            int x = k % W, y = k / W;
            foreach (var (dx, dy) in Dirs)
            {
                int nx = x + dx, ny = y + dy;
                if (Solid(nx, ny)) continue;
                var nk = ny * W + nx;
                if (d[nk] != int.MaxValue) continue;
                d[nk] = d[k] + 1;
                q.Enqueue(nk);
            }
        }
        return d;
    }
}
