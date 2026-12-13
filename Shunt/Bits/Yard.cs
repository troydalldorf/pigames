namespace Shunt.Bits;

public enum Tile : byte
{
    /// <summary>Not part of the room: the background shows through.</summary>
    Out,
    Wall,
    Floor,
    /// <summary>Crates slide across ice until something stops them. Robots walk on it normally.</summary>
    Ice,
    /// <summary>A hole. Robots can't enter it; a crate pushed in fills it for good and is gone.</summary>
    Pit,
}

/// <summary>Which crates a socket takes: any plain crate, or one player's colour in a duel.</summary>
public enum Socket : byte { None, Plain, Orange, Blue }

/// <summary>What a crate is. Plain crates go on plain sockets; coloured ones (duels) on their own colour.</summary>
public enum CrateKind : byte { Plain, Orange, Blue }

/// <summary>
/// A room: its tiles, sockets and starting state, parsed from a picture.
///
///   #  wall           .  socket        $  crate        *  crate on a socket
///   @  robot 1        +  robot 1 on a socket            &  robot 2
///   ^  pit            ~  ice           :  socket on ice =  crate on ice
///   o  orange crate   O  orange socket b  blue crate     B  blue socket
///   H  pallet half    P  pallet half on a socket (two adjacent halves make a pallet)
///
/// Floor that a robot can't reach from robot 1's start, walls and crates ignored, is outside the room.
/// </summary>
public sealed class Yard
{
    public const int MaxCells = 128;

    private Yard(int width, int height)
    {
        Width = width;
        Height = height;
        Tiles = new Tile[width * height];
        Sockets = new Socket[width * height];
        PitIndex = new int[width * height];
    }

    public int Width { get; }
    public int Height { get; }
    public int Cells => Width * Height;
    public Tile[] Tiles { get; }
    public Socket[] Sockets { get; }
    /// <summary>For each cell, its pit's number (a bit in <see cref="YardState.Filled"/>), or -1.</summary>
    public int[] PitIndex { get; }
    public int[] Pits { get; private set; } = Array.Empty<int>();
    public YardState Start { get; private set; } = null!;
    public string Name { get; init; } = "";
    public bool Dark { get; init; }
    /// <summary>The fewest moves known to solve the room (0 if unknown).</summary>
    public int Par { get; init; }
    public string Picture { get; private set; } = "";

    public int PlainSockets { get; private set; }
    public bool HasIce { get; private set; }

    public int X(int cell) => cell % Width;
    public int Y(int cell) => cell / Width;
    public int Index(int x, int y) => y * Width + x;
    public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    /// <summary>The cell one step from <paramref name="cell"/> in direction 0 up, 1 right, 2 down, 3 left, or -1 off the grid.</summary>
    public int Step(int cell, int dir)
    {
        int x = X(cell) + Dx[dir], y = Y(cell) + Dy[dir];
        return Inside(x, y) ? Index(x, y) : -1;
    }

    public static readonly int[] Dx = { 0, 1, 0, -1 };
    public static readonly int[] Dy = { -1, 0, 1, 0 };

    /// <summary>Walls, outside and off-grid cells stop everything.</summary>
    public bool Solid(int cell) => cell < 0 || Tiles[cell] is Tile.Wall or Tile.Out;

    public static Yard Parse(string picture, string name = "", bool dark = false, int par = 0)
    {
        var rows = picture.Replace("\r", "").Split('\n');
        while (rows.Length > 0 && rows[^1].Trim().Length == 0) rows = rows[..^1];
        var w = rows.Max(r => r.Length);
        var h = rows.Length;
        if (w * h > MaxCells) throw new ArgumentException($"Room '{name}' is {w}x{h}: more than {MaxCells} cells.");
        var y0 = new Yard(w, h) { Name = name, Dark = dark, Par = par };
        y0.Picture = string.Join('\n', rows);
        var bots = new int[2] { -1, -1 };
        var crates = new List<Crate>();
        var halves = new List<int>();
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var c = x < rows[y].Length ? rows[y][x] : ' ';
            var i = y * w + x;
            y0.Tiles[i] = c switch
            {
                '#' => Tile.Wall,
                '^' => Tile.Pit,
                '~' or ':' or '=' or '%' => Tile.Ice,
                _ => Tile.Floor,
            };
            y0.Sockets[i] = c switch
            {
                '.' or '*' or '+' or ':' or '%' or 'P' => Socket.Plain,
                'O' => Socket.Orange,
                'B' => Socket.Blue,
                _ => Socket.None,
            };
            switch (c)
            {
                case '$' or '*' or '=' or '%': crates.Add(new Crate(i, CrateKind.Plain, crates.Count)); break;
                case 'o': crates.Add(new Crate(i, CrateKind.Orange, crates.Count)); break;
                case 'b': crates.Add(new Crate(i, CrateKind.Blue, crates.Count)); break;
                case '@' or '+': bots[0] = i; break;
                case '&': bots[1] = i; break;
                case 'H' or 'P': halves.Add(i); break;
            }
        }
        if (bots[0] < 0) throw new ArgumentException($"Room '{name}' has no robot.");

        // Outside: floor that can't be reached from robot 1.
        var seen = new bool[w * h];
        var stack = new Stack<int>();
        stack.Push(bots[0]);
        seen[bots[0]] = true;
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            for (var d = 0; d < 4; d++)
            {
                var n = y0.Step(c, d);
                if (n < 0 || seen[n] || y0.Tiles[n] == Tile.Wall) continue;
                seen[n] = true;
                stack.Push(n);
            }
        }
        for (var i = 0; i < w * h; i++)
            if (!seen[i] && y0.Tiles[i] != Tile.Wall) y0.Tiles[i] = Tile.Out;
        // Walls with no room cell beside them (including diagonally) are scenery: drop them too.
        var keep = new bool[w * h];
        for (var i = 0; i < w * h; i++)
        {
            if (y0.Tiles[i] != Tile.Wall) continue;
            for (var dy = -1; dy <= 1 && !keep[i]; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                int nx = y0.X(i) + dx, ny = y0.Y(i) + dy;
                if (!y0.Inside(nx, ny)) continue;
                var t = y0.Tiles[y0.Index(nx, ny)];
                if (t is not (Tile.Wall or Tile.Out)) { keep[i] = true; break; }
            }
        }
        for (var i = 0; i < w * h; i++)
            if (y0.Tiles[i] == Tile.Wall && !keep[i]) y0.Tiles[i] = Tile.Out;

        var pits = new List<int>();
        for (var i = 0; i < w * h; i++)
        {
            y0.PitIndex[i] = -1;
            if (y0.Tiles[i] != Tile.Pit) continue;
            y0.PitIndex[i] = pits.Count;
            pits.Add(i);
        }
        if (pits.Count > 30) throw new ArgumentException($"Room '{name}' has more than 30 pits.");
        y0.Pits = pits.ToArray();
        y0.PlainSockets = y0.Sockets.Count(s => s == Socket.Plain);
        y0.HasIce = y0.Tiles.Any(t => t == Tile.Ice);

        // Pallets: pair each half with the next one to its right, else below.
        var pallets = new List<Pallet>();
        var used = new HashSet<int>();
        foreach (var a in halves)
        {
            if (used.Contains(a)) continue;
            var right = a % w < w - 1 ? a + 1 : -1;
            var below = a + w < w * h ? a + w : -1;
            var b = right >= 0 && halves.Contains(right) && !used.Contains(right) ? right
                : below >= 0 && halves.Contains(below) && !used.Contains(below) ? below : -1;
            if (b < 0) throw new ArgumentException($"Room '{name}': a pallet half at {a % w},{a / w} has no partner.");
            used.Add(a);
            used.Add(b);
            pallets.Add(new Pallet(a, b));
        }

        y0.Start = new YardState(bots[1] >= 0 ? bots : new[] { bots[0] }, crates, pallets, 0);
        return y0;
    }
}

/// <summary>A crate. <see cref="Id"/> stays with it as it moves (its number in the room's starting list).</summary>
public readonly record struct Crate(int Cell, CrateKind Kind, int Id = 0);

/// <summary>A two-cell crate: <see cref="A"/> is the top or left half.</summary>
public readonly record struct Pallet(int A, int B)
{
    public bool Horizontal => B == A + 1;
    public bool Covers(int cell) => cell == A || cell == B;
    public int Other(int cell) => cell == A ? B : A;
}
