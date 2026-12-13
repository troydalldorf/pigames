using System.Diagnostics;
using System.Text;

namespace Shunt.Bits;

/// <summary>
/// Makes rooms. <see cref="Pull"/> starts with every crate on a socket and drags them off with random
/// backwards moves (pulls), which can always be undone by pushing, so the room is solvable; the solver
/// then scores it and the hardest of many tries is kept. <see cref="Scatter"/> drops crates at random into
/// a room whose sockets, pits and ice are already drawn, and keeps the hardest layout the solver can solve.
/// </summary>
public static class Generator
{
    public sealed class Made
    {
        public Yard Yard = null!;
        public Solution Solution = null!;
        public int Score;
    }

    /// <summary>
    /// How interesting a solution is: its length, plus extra for every time the robot switches to a
    /// different crate (switching is where the thinking is).
    /// </summary>
    public static int ScoreOf(Yard y, Solution sol)
    {
        var s = y.Start.Clone();
        var switches = 0;
        var lastCrateCell = -1;
        foreach (var d in sol.Moves)
        {
            var m = Rules.Apply(y, s, 0, d);
            if (m.Kind != MoveKind.Push) continue;
            if (m.Path[0] != lastCrateCell) switches++;
            lastCrateCell = m.Fell ? -1 : m.Path[^1];
        }
        return sol.MoveCount + sol.Pushes * 2 + switches * 6;
    }

    /// <summary>The picture of a room's tiles and sockets with a given state, in <see cref="Yard.Parse"/>'s symbols.</summary>
    public static string Picture(Yard y, YardState s)
    {
        var sb = new StringBuilder();
        for (var r = 0; r < y.Height; r++)
        {
            var line = new StringBuilder();
            for (var x = 0; x < y.Width; x++)
            {
                var i = y.Index(x, r);
                var crate = s.CrateAt(i) >= 0 ? s.Crates[s.CrateAt(i)].Kind : (CrateKind?)null;
                var sock = y.Sockets[i];
                var ice = y.Tiles[i] == Tile.Ice;
                char ch;
                if (y.Tiles[i] == Tile.Wall) ch = '#';
                else if (y.Tiles[i] == Tile.Out) ch = ' ';
                else if (y.Tiles[i] == Tile.Pit) ch = s.PitOpen(y, i) ? '^' : ' ';
                else if (s.BotAt(i) == 0) ch = sock == Socket.Plain ? '+' : '@';
                else if (s.BotAt(i) == 1) ch = '&';
                else if (s.PalletAt(i) >= 0) ch = sock == Socket.Plain ? 'P' : 'H';
                else if (crate == CrateKind.Orange) ch = 'o';
                else if (crate == CrateKind.Blue) ch = 'b';
                else if (crate == CrateKind.Plain) ch = sock == Socket.Plain ? (ice ? '%' : '*') : ice ? '=' : '$';
                else if (sock == Socket.Plain) ch = ice ? ':' : '.';
                else if (sock == Socket.Orange) ch = 'O';
                else if (sock == Socket.Blue) ch = 'B';
                else ch = ice ? '~' : ' ';
                line.Append(ch);
            }
            sb.Append(line.ToString().TrimEnd()).Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }

    /// <summary>Floor cells of a shape (walls and outside are taken from the picture; its crates are ignored).</summary>
    private static List<int> FloorCells(Yard y) =>
        Enumerable.Range(0, y.Cells).Where(i => y.Tiles[i] == Tile.Floor).ToList();

    /// <summary>
    /// Pull-made room in <paramref name="shape"/> (walls and floor, plus a robot to mark the inside) with
    /// <paramref name="crates"/> crates. Tries until <paramref name="budget"/> runs out (at least once);
    /// returns the best, or null if none worked.
    /// </summary>
    public static Made? Pull(string shape, int crates, Random rng, TimeSpan budget, int minTries = 1, int nodeLimit = 60_000,
        string name = "", bool dark = false)
    {
        var shapeYard = Yard.Parse(shape);
        var floor = FloorCells(shapeYard);
        var watch = Stopwatch.StartNew();
        Made? best = null;
        for (var attempt = 0; attempt < minTries || watch.Elapsed < budget; attempt++)
        {
            if (attempt > minTries * 50 && best == null && watch.Elapsed > budget) break;
            var sockets = Pick(floor, crates, rng);
            if (sockets == null) return null;
            var cratesAt = new HashSet<int>(sockets);
            var free = floor.Where(c => !cratesAt.Contains(c)).ToList();
            if (free.Count == 0) return null;
            var player = free[rng.Next(free.Count)];
            var pulls = rng.Next(crates * 8, crates * 30);
            for (var k = 0; k < pulls; k++)
            {
                var reach = Region(shapeYard, cratesAt, player);
                var options = new List<(int Crate, int Dir)>();
                foreach (var c in cratesAt)
                for (var d = 0; d < 4; d++)
                {
                    var p = shapeYard.Step(c, d);
                    if (p < 0 || !reach.Contains(p)) continue;
                    var q = shapeYard.Step(p, d);
                    if (q < 0 || shapeYard.Tiles[q] != Tile.Floor || cratesAt.Contains(q)) continue;
                    options.Add((c, d));
                }
                if (options.Count == 0) break;
                var (cc, dd) = options[rng.Next(options.Count)];
                var to = shapeYard.Step(cc, dd);
                cratesAt.Remove(cc);
                cratesAt.Add(to);
                player = shapeYard.Step(to, dd);
            }
            var region = Region(shapeYard, cratesAt, player).ToList();
            player = region[rng.Next(region.Count)];
            var made = Build(shapeYard, sockets, cratesAt, player, name, dark, nodeLimit);
            if (made != null && (best == null || made.Score > best.Score)) best = made;
        }
        return best;
    }

    /// <summary>
    /// Scatter-made room: <paramref name="shape"/> has its sockets, pits and ice drawn (and a robot to mark
    /// the inside); <paramref name="crates"/> crates and the robot are placed at random. Keeps the hardest solvable.
    /// </summary>
    public static Made? Scatter(string shape, int crates, Random rng, TimeSpan budget, int minTries = 1, int nodeLimit = 60_000,
        string name = "", bool dark = false)
    {
        var shapeYard = Yard.Parse(shape);
        var spots = Enumerable.Range(0, shapeYard.Cells)
            .Where(i => shapeYard.Tiles[i] is Tile.Floor or Tile.Ice && shapeYard.Sockets[i] == Socket.None).ToList();
        var sockets = Enumerable.Range(0, shapeYard.Cells).Where(i => shapeYard.Sockets[i] == Socket.Plain).ToList();
        var watch = Stopwatch.StartNew();
        Made? best = null;
        for (var attempt = 0; attempt < minTries || watch.Elapsed < budget; attempt++)
        {
            var picked = Pick(spots, crates + 1, rng);
            if (picked == null) return null;
            var player = picked[0];
            if (shapeYard.Tiles[player] != Tile.Floor) continue;
            var made = Build(shapeYard, sockets, new HashSet<int>(picked.Skip(1)), player, name, dark, nodeLimit);
            if (made != null && (best == null || made.Score > best.Score)) best = made;
        }
        return best;
    }

    private static Made? Build(Yard shape, IEnumerable<int> sockets, HashSet<int> crates, int player, string name, bool dark, int nodeLimit)
    {
        var state = new YardState(new[] { player }, crates.Select((c, i) => new Crate(c, CrateKind.Plain, i)), Array.Empty<Pallet>(), 0);
        var tiles = Retile(shape, sockets);
        var picture = Picture(tiles, state);
        Yard y;
        try { y = Yard.Parse(picture, name, dark); }
        catch (ArgumentException) { return null; }
        // Rooms where a crate starts seated, or the robot is shut in a corner of the room, aren't wanted.
        if (y.Start.Crates.Any(c => Rules.Seated(y, c))) return null;
        if (y.Tiles.Count(t => t != Tile.Out) != shape.Tiles.Count(t => t != Tile.Out)) return null;
        var sol = Solver.Solve(y, y.Start, nodeLimit);
        if (sol.Status != SolveStatus.Solved) return null;
        var final = Yard.Parse(picture, name, dark, sol.MoveCount);
        return new Made { Yard = final, Solution = sol, Score = ScoreOf(final, sol) };
    }

    /// <summary>A copy of the shape's tiles with sockets exactly at <paramref name="sockets"/>.</summary>
    private static Yard Retile(Yard shape, IEnumerable<int> sockets)
    {
        var set = new HashSet<int>(sockets);
        var sb = new StringBuilder();
        for (var r = 0; r < shape.Height; r++)
        {
            for (var x = 0; x < shape.Width; x++)
            {
                var i = shape.Index(x, r);
                var ice = shape.Tiles[i] == Tile.Ice;
                sb.Append(shape.Tiles[i] switch
                {
                    Tile.Wall => '#',
                    Tile.Out => ' ',
                    Tile.Pit => '^',
                    _ => set.Contains(i) ? (ice ? ':' : '.') : ice ? '~' : ' ',
                });
            }
            sb.Append('\n');
        }
        // Parse needs a robot to find the inside; any inside floor cell will do.
        var chars = sb.ToString().ToCharArray();
        var marker = Enumerable.Range(0, shape.Cells).First(i => shape.Tiles[i] == Tile.Floor && !set.Contains(i));
        chars[shape.Y(marker) * (shape.Width + 1) + shape.X(marker)] = '@';
        var yard = Yard.Parse(new string(chars));
        return yard;
    }

    private static HashSet<int> Region(Yard y, HashSet<int> crates, int from)
    {
        var seen = new HashSet<int> { from };
        var stack = new Stack<int>();
        stack.Push(from);
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            for (var d = 0; d < 4; d++)
            {
                var n = y.Step(c, d);
                if (n < 0 || seen.Contains(n) || y.Tiles[n] != Tile.Floor || crates.Contains(n)) continue;
                seen.Add(n);
                stack.Push(n);
            }
        }
        return seen;
    }

    private static List<int>? Pick(List<int> from, int count, Random rng)
    {
        if (from.Count < count) return null;
        var copy = from.ToList();
        for (var i = 0; i < count; i++)
        {
            var j = i + rng.Next(copy.Count - i);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }
        return copy.Take(count).ToList();
    }
}
