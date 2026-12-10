namespace Morris;

/// <summary>
/// One whole turn: place a man (<see cref="From"/> is <see cref="Hand"/>) or move one, and, when
/// that closes a mill, the rival man taken (<see cref="Remove"/>, else <see cref="None"/>).
/// </summary>
public readonly record struct MMove(int From, int To, int Remove)
{
    public const int Hand = -1;
    public const int None = -1;
    public bool IsPlace => From == Hand;
    public bool Takes => Remove != None;
    public override string ToString() => (IsPlace ? $"@{To}" : $"{From}>{To}") + (Takes ? $"x{Remove}" : "");
}

/// <summary>
/// Nine Men's Morris, standard rules. 24 points on three nested squares, numbered row by row:
/// <code>
///  0-----------1-----------2
///  |   3-------4-------5   |
///  |   |   6---7---8   |   |
///  9--10--11      12--13--14
///  |   |  15--16--17   |   |
///  |  18------19------20   |
/// 21----------22----------23
/// </code>
/// Each side places nine men in turn, then slides them along the lines; a side down to three men
/// may fly to any empty point. Three in a row along a line is a mill, and closing one takes a rival
/// man, one that isn't in a mill unless every one of them is. A side loses when it's down to two
/// men or, on its turn, can't move.
/// </summary>
public sealed class MorrisBoard
{
    public const int Points = 24;
    public const int Men = 9;

    /// <summary>Column and row of each point on a 7×7 grid.</summary>
    public static readonly (int C, int R)[] Grid =
    {
        (0, 0), (3, 0), (6, 0),
        (1, 1), (3, 1), (5, 1),
        (2, 2), (3, 2), (4, 2),
        (0, 3), (1, 3), (2, 3), (4, 3), (5, 3), (6, 3),
        (2, 4), (3, 4), (4, 4),
        (1, 5), (3, 5), (5, 5),
        (0, 6), (3, 6), (6, 6),
    };

    public static readonly int[][] Mills =
    {
        new[] { 0, 1, 2 }, new[] { 3, 4, 5 }, new[] { 6, 7, 8 }, new[] { 9, 10, 11 },
        new[] { 12, 13, 14 }, new[] { 15, 16, 17 }, new[] { 18, 19, 20 }, new[] { 21, 22, 23 },
        new[] { 0, 9, 21 }, new[] { 3, 10, 18 }, new[] { 6, 11, 15 }, new[] { 1, 4, 7 },
        new[] { 16, 19, 22 }, new[] { 8, 12, 17 }, new[] { 5, 13, 20 }, new[] { 2, 14, 23 },
    };

    /// <summary>The two mills through each point (indexes into <see cref="Mills"/>).</summary>
    public static readonly int[][] MillsAt;

    /// <summary>The points joined to each point by a line.</summary>
    public static readonly int[][] Adjacent;

    static MorrisBoard()
    {
        var at = Enumerable.Range(0, Points).Select(_ => new List<int>()).ToArray();
        var adj = Enumerable.Range(0, Points).Select(_ => new List<int>()).ToArray();
        for (var m = 0; m < Mills.Length; m++)
        {
            var line = Mills[m];
            foreach (var p in line) at[p].Add(m);
            for (var i = 0; i < 2; i++)
            {
                adj[line[i]].Add(line[i + 1]);
                adj[line[i + 1]].Add(line[i]);
            }
        }
        MillsAt = at.Select(l => l.ToArray()).ToArray();
        Adjacent = adj.Select(l => l.OrderBy(x => x).ToArray()).ToArray();
    }

    private readonly int[] cells = new int[Points];
    private readonly int[] hand = new int[3];
    private readonly int[] onBoard = new int[3];

    public MorrisBoard()
    {
        hand[1] = hand[2] = Men;
    }

    private MorrisBoard(MorrisBoard other)
    {
        Array.Copy(other.cells, cells, Points);
        Array.Copy(other.hand, hand, 3);
        Array.Copy(other.onBoard, onBoard, 3);
    }

    public MorrisBoard Clone() => new(this);

    public static int Rival(int player) => 3 - player;

    /// <summary>Who stands on a point: 0, 1 or 2.</summary>
    public int this[int point] => cells[point];

    public int InHand(int player) => hand[player];
    public int OnBoard(int player) => onBoard[player];
    public int Alive(int player) => hand[player] + onBoard[player];
    public bool Placing(int player) => hand[player] > 0;
    public bool Flying(int player) => hand[player] == 0 && onBoard[player] == 3;

    /// <summary>For tests and set-ups: puts a man on a point (or clears it) and sets the hands.</summary>
    public void Set(int point, int player)
    {
        if (cells[point] != 0) onBoard[cells[point]]--;
        cells[point] = player;
        if (player != 0) onBoard[player]++;
    }

    public void SetHand(int player, int count) => hand[player] = count;

    public bool IsMill(int mill)
    {
        var l = Mills[mill];
        var o = cells[l[0]];
        return o != 0 && cells[l[1]] == o && cells[l[2]] == o;
    }

    /// <summary>True if the man on <paramref name="point"/> stands in a mill.</summary>
    public bool InMill(int point)
    {
        if (cells[point] == 0) return false;
        foreach (var m in MillsAt[point])
            if (IsMill(m)) return true;
        return false;
    }

    /// <summary>The mills through <paramref name="point"/> that <paramref name="player"/> would have with a man there (and none at <paramref name="vacated"/>).</summary>
    public int MillsMadeAt(int player, int point, int vacated = -1)
    {
        var n = 0;
        foreach (var m in MillsAt[point])
        {
            var all = true;
            foreach (var q in Mills[m])
                if (q != point && (q == vacated || cells[q] != player)) { all = false; break; }
            if (all) n++;
        }
        return n;
    }

    /// <summary>The rival men <paramref name="player"/> may take: any not in a mill, or any at all if every one is.</summary>
    public List<int> Removable(int player)
    {
        var r = Rival(player);
        var loose = new List<int>();
        var all = new List<int>();
        for (var p = 0; p < Points; p++)
        {
            if (cells[p] != r) continue;
            all.Add(p);
            if (!InMill(p)) loose.Add(p);
        }
        return loose.Count > 0 ? loose : all;
    }

    /// <summary>Where the man on <paramref name="from"/> may go: along a line, or anywhere empty when flying.</summary>
    public List<int> Destinations(int player, int from)
    {
        var to = new List<int>();
        if (cells[from] != player || Placing(player)) return to;
        if (Flying(player))
        {
            for (var p = 0; p < Points; p++) if (cells[p] == 0) to.Add(p);
        }
        else
        {
            foreach (var p in Adjacent[from]) if (cells[p] == 0) to.Add(p);
        }
        return to;
    }

    /// <summary>The points <paramref name="player"/> could start a turn from: empty points while placing, else men that can move.</summary>
    public List<int> Sources(int player)
    {
        var list = new List<int>();
        for (var p = 0; p < Points; p++)
        {
            if (Placing(player)) { if (cells[p] == 0) list.Add(p); }
            else if (cells[p] == player && Destinations(player, p).Count > 0) list.Add(p);
        }
        return list;
    }

    public bool CanMove(int player)
    {
        if (Placing(player)) return true;
        for (var p = 0; p < Points; p++)
        {
            if (cells[p] != player) continue;
            if (Flying(player)) return true;
            foreach (var q in Adjacent[p]) if (cells[q] == 0) return true;
        }
        return false;
    }

    /// <summary>Every whole turn open to <paramref name="player"/>, a mill's capture choices included. Mills come first.</summary>
    public List<MMove> Moves(int player)
    {
        var moves = new List<MMove>();
        List<int>? removable = null;
        void Add(int from, int to)
        {
            if (MillsMadeAt(player, to, from) > 0)
            {
                removable ??= Removable(player);
                foreach (var r in removable) moves.Insert(0, new MMove(from, to, r));
                if (removable.Count == 0) moves.Insert(0, new MMove(from, to, MMove.None));
            }
            else moves.Add(new MMove(from, to, MMove.None));
        }
        if (Placing(player))
        {
            for (var p = 0; p < Points; p++) if (cells[p] == 0) Add(MMove.Hand, p);
            return moves;
        }
        for (var p = 0; p < Points; p++)
        {
            if (cells[p] != player) continue;
            foreach (var q in Destinations(player, p)) Add(p, q);
        }
        return moves;
    }

    /// <summary>Places or moves a man; returns how many mills that closed. Any capture comes after, with <see cref="Take"/>.</summary>
    public int Step(int player, int from, int to)
    {
        if (cells[to] != 0) throw new InvalidOperationException($"Point {to} is taken.");
        if (from == MMove.Hand)
        {
            if (hand[player] == 0) throw new InvalidOperationException("No men left to place.");
            hand[player]--;
        }
        else
        {
            if (cells[from] != player) throw new InvalidOperationException($"No man of {player} on {from}.");
            cells[from] = 0;
            onBoard[player]--;
        }
        cells[to] = player;
        onBoard[player]++;
        return MillsMadeAt(player, to);
    }

    public void Take(int point)
    {
        var o = cells[point];
        if (o == 0) throw new InvalidOperationException($"Nothing to take on {point}.");
        cells[point] = 0;
        onBoard[o]--;
    }

    public void Apply(int player, MMove m)
    {
        Step(player, m.From, m.To);
        if (m.Takes) Take(m.Remove);
    }

    /// <summary>True if <paramref name="player"/> has lost on its turn: down to two men, or no move at all.</summary>
    public bool HasLost(int player) => Alive(player) < 3 || !CanMove(player);

    /// <summary>A fingerprint of the position and who is to move, for spotting repeats.</summary>
    public ulong Key(int toMove)
    {
        ulong k = (ulong)toMove;
        for (var p = 0; p < Points; p++) k = k * 3 + (ulong)cells[p];
        return k * 100 + (ulong)(hand[1] * 10 + hand[2]);
    }
}
