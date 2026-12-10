namespace Runback;

/// <summary>
/// One checker moved: from a point to a point in the mover's own numbering (24 is their far end,
/// 1 the deepest point of their home board). From 25 is the bar; To 0 is borne off.
/// </summary>
public readonly record struct BgMove(int From, int To, int Die, bool Hit)
{
    public const int Bar = 25;
    public const int Off = 0;
    public override string ToString() => $"{(From == Bar ? "BAR" : From.ToString())}>{(To == Off ? "OFF" : To.ToString())}";
}

/// <summary>
/// Backgammon rules, with no drawing or timing. Players are 1 and 2; each counts the points in their
/// own numbering, so their point p is their rival's point 25 - p. Index 25 holds a player's checkers on
/// the bar and index 0 the ones borne off.
///
/// Full rules: checkers on the bar must enter first, a point with two or more rival checkers is
/// closed, a lone rival checker (a blot) is hit and sent to the bar, doubles play four times, a turn
/// must use as many dice as it can and, when only one of two dice can be used, the larger one if it
/// can. Bearing off needs every checker home; a die larger than needed bears off from the highest
/// point only when no checker sits higher.
/// </summary>
public sealed class BgBoard
{
    public const int Checkers = 15;
    private readonly int[,] pts = new int[3, 26];

    public BgBoard(bool empty = false)
    {
        if (empty) return;
        for (var p = 1; p <= 2; p++)
        {
            pts[p, 24] = 2;
            pts[p, 13] = 5;
            pts[p, 8] = 3;
            pts[p, 6] = 5;
        }
    }

    public static int Rival(int p) => 3 - p;

    public int this[int player, int point] => pts[player, point];
    public int OnBar(int player) => pts[player, BgMove.Bar];
    public int BorneOff(int player) => pts[player, BgMove.Off];

    /// <summary>The rival's checkers on the mover's point <paramref name="point"/> (1..24).</summary>
    public int RivalAt(int player, int point) => pts[Rival(player), 25 - point];

    public void Set(int player, int point, int count) => pts[player, point] = count;

    public BgBoard Clone()
    {
        var b = new BgBoard(true);
        Array.Copy(pts, b.pts, pts.Length);
        return b;
    }

    public int Pips(int player)
    {
        var sum = 0;
        for (var i = 1; i <= 25; i++) sum += pts[player, i] * i;
        return sum;
    }

    public bool AllHome(int player)
    {
        if (pts[player, BgMove.Bar] > 0) return false;
        for (var i = 7; i <= 24; i++)
            if (pts[player, i] > 0) return false;
        return true;
    }

    /// <summary>The mover's highest occupied point (25 if on the bar, 0 if none left).</summary>
    public int Rearmost(int player)
    {
        for (var i = 25; i >= 1; i--)
            if (pts[player, i] > 0) return i;
        return 0;
    }

    public bool IsOver => pts[1, 0] == Checkers || pts[2, 0] == Checkers;
    public int Winner => pts[1, 0] == Checkers ? 1 : pts[2, 0] == Checkers ? 2 : 0;

    /// <summary>What the winner scores: 1, 2 for a gammon, 3 for a backgammon.</summary>
    public int Score()
    {
        var w = Winner;
        if (w == 0) return 0;
        var l = Rival(w);
        if (pts[l, 0] > 0) return 1;
        // A backgammon: the loser still has a checker on the bar or in the winner's home board.
        if (pts[l, BgMove.Bar] > 0) return 3;
        for (var i = 19; i <= 24; i++)
            if (pts[l, i] > 0) return 3;
        return 2;
    }

    /// <summary>Every legal move of one checker by one die, ignoring the other dice.</summary>
    public List<BgMove> SingleMoves(int player, int die)
    {
        var list = new List<BgMove>();
        if (pts[player, BgMove.Bar] > 0)
        {
            var to = 25 - die;
            var rival = RivalAt(player, to);
            if (rival <= 1) list.Add(new BgMove(BgMove.Bar, to, die, rival == 1));
            return list;
        }
        var home = AllHome(player);
        var rear = home ? Rearmost(player) : 0;
        for (var from = 24; from >= 1; from--)
        {
            if (pts[player, from] == 0) continue;
            var to = from - die;
            if (to >= 1)
            {
                var rival = RivalAt(player, to);
                if (rival <= 1) list.Add(new BgMove(from, to, die, rival == 1));
            }
            else if (home && (to == 0 || from == rear))
            {
                list.Add(new BgMove(from, BgMove.Off, die, false));
            }
        }
        return list;
    }

    /// <summary>Plays one move (assumed legal), hitting a blot if there is one.</summary>
    public void Apply(int player, BgMove m)
    {
        pts[player, m.From]--;
        if (m.To != BgMove.Off && RivalAt(player, m.To) == 1)
        {
            pts[Rival(player), 25 - m.To] = 0;
            pts[Rival(player), BgMove.Bar]++;
        }
        pts[player, m.To]++;
    }

    public string Key()
    {
        var c = new char[52];
        for (var i = 0; i < 26; i++)
        {
            c[i] = (char)('A' + pts[1, i]);
            c[26 + i] = (char)('A' + pts[2, i]);
        }
        return new string(c);
    }

    /// <summary>The most dice the player can use from here.</summary>
    public int MaxPlayable(int player, IReadOnlyList<int> dice) => MaxPlayable(player, dice, new Dictionary<string, int>());

    private int MaxPlayable(int player, IReadOnlyList<int> dice, Dictionary<string, int> memo)
    {
        if (dice.Count == 0) return 0;
        var key = Key() + string.Concat(dice);
        if (memo.TryGetValue(key, out var known)) return known;
        var best = 0;
        foreach (var d in dice.Distinct())
        {
            var rest = Without(dice, d);
            foreach (var m in SingleMoves(player, d))
            {
                var b = Clone();
                b.Apply(player, m);
                best = Math.Max(best, 1 + b.MaxPlayable(player, rest, memo));
                if (best == dice.Count) break;
            }
            if (best == dice.Count) break;
        }
        memo[key] = best;
        return best;
    }

    /// <summary>
    /// The moves that may be played next with the dice left, under the whole-turn rules: each must
    /// keep the most dice usable, and if only one die of two can be used it must be the larger.
    /// </summary>
    public List<BgMove> LegalMoves(int player, IReadOnlyList<int> dice)
    {
        var result = new List<BgMove>();
        if (dice.Count == 0) return result;
        var memo = new Dictionary<string, int>();
        var max = MaxPlayable(player, dice, memo);
        if (max == 0) return result;
        foreach (var d in dice.Distinct().OrderByDescending(d => d))
        {
            var rest = Without(dice, d);
            foreach (var m in SingleMoves(player, d))
            {
                var b = Clone();
                b.Apply(player, m);
                if (1 + b.MaxPlayable(player, rest, memo) == max) result.Add(m);
            }
        }
        if (max == 1 && dice.Count == 2 && dice[0] != dice[1])
        {
            var high = Math.Max(dice[0], dice[1]);
            if (result.Any(m => m.Die == high)) result.RemoveAll(m => m.Die != high);
        }
        return result;
    }

    /// <summary>Every distinct position the player can end the turn in, with one way to get there.</summary>
    public List<(List<BgMove> Moves, BgBoard Final)> Turns(int player, IReadOnlyList<int> dice)
    {
        var finals = new Dictionary<string, (List<BgMove>, BgBoard)>();
        var seen = new HashSet<string>();
        void Walk(BgBoard b, List<int> left, List<BgMove> path)
        {
            if (!seen.Add(b.Key() + string.Concat(left.OrderBy(d => d)))) return;
            var moves = b.LegalMoves(player, left);
            if (moves.Count == 0)
            {
                finals.TryAdd(b.Key(), (path.ToList(), b));
                return;
            }
            foreach (var m in moves)
            {
                var next = b.Clone();
                next.Apply(player, m);
                path.Add(m);
                Walk(next, Without(left, m.Die), path);
                path.RemoveAt(path.Count - 1);
            }
        }
        Walk(Clone(), Expand(dice), new List<BgMove>());
        return finals.Values.ToList();
    }

    /// <summary>Two dice as the moves they give: four of a kind for doubles.</summary>
    public static List<int> Expand(IReadOnlyList<int> dice) =>
        dice.Count == 2 && dice[0] == dice[1] ? new List<int> { dice[0], dice[0], dice[0], dice[0] } : dice.ToList();

    public static List<int> Without(IReadOnlyList<int> dice, int die)
    {
        var list = dice.ToList();
        list.Remove(die);
        return list;
    }
}
