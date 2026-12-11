namespace Lanternfall.Bits;

public class Creature
{
    /// <summary>'c' a beetle (walks the floor, turns at walls and edges), 'e' an ember (bobs up and down),
    /// 'f' an eel (swims just under the water's surface and leaps out of it now and then).</summary>
    public char Kind;
    public float X, Y, Vy;
    public int Dir = 1, Stun;
    /// <summary>An eel: ticks until its next leap, and whether it's in the air.</summary>
    public int Timer;
    public bool Leaping;
    /// <summary>Under water (a beetle or an ember) or with no water to swim in (an eel): out of the game for now.</summary>
    public bool Out;
    public int Width => Kind == 'e' ? 3 : 4;
    public const int Height = 3;
}

public class Item
{
    /// <summary>o oil, n flares, g gem, r b y keys, p the pick, k cork boots, j the grapple, v the lift, * the Heartstone.</summary>
    public char Kind;
    public string Id = "";
    public int X, Y;
    public bool Gone;
}

/// <summary>An ore bucket hanging from an overhead cable: it runs to one end, waits, and runs back. Its rim
/// is a floor you can ride.</summary>
public class Bucket
{
    public const int Wide = 6, Drop = 9, WaitTicks = 45;
    public const float Pace = 0.35f;
    /// <summary>Left edge, and the y of its rim (the top you stand on).</summary>
    public float X, Y;
    public float MinX, MaxX, Dx;
    public int Dir = 1, Wait;
    /// <summary>The y of the cable it hangs from.</summary>
    public int CableY;
}

public class Flare
{
    public float X, Y, Vx, Vy;
    public int Life;
    public bool Landed;
}

/// <summary>
/// A room while the caver is in it. Leaving and coming back rebuilds it from its <see cref="RoomDef"/>:
/// crumbled floors are whole again and creatures are back where they started. What was picked up,
/// opened or lit is remembered by the game, not here.
/// </summary>
public class Room
{
    private readonly char[,] map = new char[Mine.Cols, Mine.Rows];

    public Room(RoomDef def, ISet<string> taken, ISet<string>? broken = null, ISet<string>? ropes = null)
    {
        Def = def;
        for (var ty = 0; ty < Mine.Rows; ty++)
        for (var tx = 0; tx < Mine.Cols; tx++)
        {
            var c = def.Map[ty][tx];
            var id = $"{def.Key}:{tx},{ty}";
            switch (c)
            {
                case '.' when ropes != null && ropes.Contains(id):
                    map[tx, ty] = '|';
                    break;
                case '%' or '&' or 'x' when broken != null && broken.Contains(id):
                    map[tx, ty] = '.';
                    break;
                case 'u':
                    map[tx, ty] = '=';
                    var (a, b) = (tx, tx);
                    while (a > 0 && def.Map[ty][a - 1] is '=' or 'u') a--;
                    while (b < Mine.Cols - 1 && def.Map[ty][b + 1] is '=' or 'u') b++;
                    var min = a * Mine.Tile;
                    var max = (b + 1) * Mine.Tile - Bucket.Wide;
                    var x = Math.Clamp(tx * Mine.Tile, min, max);
                    Buckets.Add(new Bucket { X = x, Y = ty * Mine.Tile + 1 + Bucket.Drop, CableY = ty * Mine.Tile + 1, MinX = min, MaxX = max,
                        Dir = x - min < max - x ? 1 : -1, Wait = Bucket.WaitTicks });
                    break;
                case 'o' or 'n' or 'g' or 'r' or 'b' or 'y' or 'p' or 'k' or 'j' or 'v' or '*':
                    map[tx, ty] = '.';
                    if (!taken.Contains(id)) Items.Add(new Item { Kind = c, Id = id, X = tx * Mine.Tile, Y = ty * Mine.Tile });
                    break;
                case 'c':
                    map[tx, ty] = '.';
                    Creatures.Add(new Creature { Kind = 'c', X = tx * Mine.Tile, Y = ty * Mine.Tile + 1 });
                    break;
                case 'f':
                    map[tx, ty] = '.';
                    Creatures.Add(new Creature { Kind = 'f', X = tx * Mine.Tile, Y = ty * Mine.Tile, Dir = tx % 2 == 0 ? 1 : -1, Timer = 90 + tx * 13 % 70 });
                    break;
                case 'e':
                    map[tx, ty] = '.';
                    Creatures.Add(new Creature { Kind = 'e', X = tx * Mine.Tile + 0.5f, Y = ty * Mine.Tile, Vy = 0.5f });
                    break;
                case 'S':
                    map[tx, ty] = '.';
                    break;
                default:
                    map[tx, ty] = c;
                    if (c == 'w') Vents.Add((tx, ty));
                    break;
            }
        }
    }

    public RoomDef Def { get; }
    public string Key => Def.Key;
    public List<Creature> Creatures { get; } = new();
    public List<Item> Items { get; } = new();
    public List<Flare> Flares { get; } = new();
    public List<Bucket> Buckets { get; } = new();
    /// <summary>The steam vents' grates.</summary>
    public List<(int Tx, int Ty)> Vents { get; } = new();
    /// <summary>How long the caver has stood on each crumbling block.</summary>
    public Dictionary<(int, int), int> Crumbling { get; } = new();
    public HashSet<(int, int)> Crumbled { get; } = new();

    /// <summary>Changes a tile for as long as the caver is in the room (cracked rock broken by the pick).</summary>
    public void Set(int tx, int ty, char c) => map[tx, ty] = c;

    /// <summary>The tile at (tx, ty); outside the room is open air.</summary>
    public char this[int tx, int ty] => tx < 0 || tx >= Mine.Cols || ty < 0 || ty >= Mine.Rows ? '.' : map[tx, ty];
}
