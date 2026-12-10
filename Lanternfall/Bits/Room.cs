namespace Lanternfall.Bits;

public class Creature
{
    /// <summary>'c' a beetle (walks the floor, turns at walls and edges), 'e' an ember (bobs up and down).</summary>
    public char Kind;
    public float X, Y, Vy;
    public int Dir = 1, Stun;
    public int Width => Kind == 'c' ? 4 : 3;
    public const int Height = 3;
}

public class Item
{
    /// <summary>o oil, g gem, r b keys, * the Heartstone.</summary>
    public char Kind;
    public string Id = "";
    public int X, Y;
    public bool Gone;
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

    public Room(RoomDef def, ISet<string> taken)
    {
        Def = def;
        for (var ty = 0; ty < Mine.Rows; ty++)
        for (var tx = 0; tx < Mine.Cols; tx++)
        {
            var c = def.Map[ty][tx];
            var id = $"{def.Key}:{tx},{ty}";
            switch (c)
            {
                case 'o' or 'g' or 'r' or 'b' or '*':
                    map[tx, ty] = '.';
                    if (!taken.Contains(id)) Items.Add(new Item { Kind = c, Id = id, X = tx * Mine.Tile, Y = ty * Mine.Tile });
                    break;
                case 'c':
                    map[tx, ty] = '.';
                    Creatures.Add(new Creature { Kind = 'c', X = tx * Mine.Tile, Y = ty * Mine.Tile + 1 });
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
                    break;
            }
        }
    }

    public RoomDef Def { get; }
    public string Key => Def.Key;
    public List<Creature> Creatures { get; } = new();
    public List<Item> Items { get; } = new();
    public List<Flare> Flares { get; } = new();
    /// <summary>How long the caver has stood on each crumbling block.</summary>
    public Dictionary<(int, int), int> Crumbling { get; } = new();
    public HashSet<(int, int)> Crumbled { get; } = new();

    /// <summary>The tile at (tx, ty); outside the room is open air.</summary>
    public char this[int tx, int ty] => tx < 0 || tx >= Mine.Cols || ty < 0 || ty >= Mine.Rows ? '.' : map[tx, ty];
}
