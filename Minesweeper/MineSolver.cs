using System.Diagnostics;

namespace Minesweeper;

/// <summary>
/// Solves a minefield the way a careful person would, using only what's on show: a number whose
/// mines are all found clears the rest; a number with exactly as many hidden cells as mines left
/// flags them; two overlapping numbers are compared (the "1-2" patterns); and at the very end, the
/// count of mines left. It never guesses.
///
/// The board generator uses it to make boards that can be cleared from the first dig without a
/// guess, and the hint uses it to find a cell that's provably safe.
/// </summary>
public sealed class MineSolver
{
    private const byte Unknown = 0, Safe = 1, Mine = 2;

    private readonly MineField field;
    private readonly byte[] known;
    private int knownMines;
    private int unknown;
    private readonly List<Constraint> constraints = new();
    private readonly Dictionary<int, Constraint> byCentre = new();
    private readonly List<int> newSafe = new();
    private readonly List<int> newMines = new();

    private sealed class Constraint
    {
        public int Centre;
        public int[] Cells = Array.Empty<int>();
        public int Need;
    }

    private MineSolver(MineField field)
    {
        this.field = field;
        known = new byte[field.Cells];
        unknown = field.Cells;
    }

    /// <summary>How many cells the last <see cref="IsNoGuess"/> worked out.</summary>
    public int Solved => field.Cells - unknown;

    /// <summary>
    /// True if a player who digs <paramref name="start"/> first can clear the whole board without
    /// guessing. <paramref name="solved"/> says how far the solver got.
    /// </summary>
    public static bool IsNoGuess(MineField field, int start, out int solved)
    {
        var solver = new MineSolver(field);
        solver.Open(start);
        while (solver.unknown > 0 && solver.Round()) { }
        solved = solver.Solved;
        return solver.unknown == 0;
    }

    /// <summary>
    /// A hidden, unflagged cell that what's on show proves safe, nearest to <paramref name="near"/>;
    /// null if there isn't one. Ignores the player's flags (they may be wrong).
    /// </summary>
    public static int? FindSafe(MineField field, int near)
    {
        var solver = new MineSolver(field);
        for (var c = 0; c < field.Cells; c++)
        {
            if (field.State(c) != CellState.Revealed) continue;
            solver.Mark(c, field.IsMine(c) ? Mine : Safe);
        }
        for (var round = 0; round < 400; round++)
        {
            if (!solver.Deduce()) return null;
            var safe = solver.newSafe.Where(c => field.State(c) != CellState.Revealed).ToList();
            if (safe.Count > 0)
            {
                int nx = near % field.Width, ny = near / field.Width;
                return safe.OrderBy(c => Math.Max(Math.Abs(c % field.Width - nx), Math.Abs(c / field.Width - ny)))
                    .ThenBy(c => c).First();
            }
            foreach (var m in solver.newMines) solver.Mark(m, Mine);
        }
        return null;
    }

    /// <summary>
    /// The hint: a provably safe cell if there is one, otherwise (the solver isn't all-knowing) the
    /// nearest safe cell touching what's open, so a hint never comes up empty.
    /// </summary>
    public static int? Hint(MineField field, int near)
    {
        var safe = FindSafe(field, near);
        if (safe != null || !field.Laid) return safe;
        int nx = near % field.Width, ny = near / field.Width;
        var frontier = Enumerable.Range(0, field.Cells)
            .Where(c => field.State(c) != CellState.Revealed && !field.IsMine(c))
            .OrderBy(c => field.Neighbours(c).Any(o => field.State(o) == CellState.Revealed) ? 0 : 1)
            .ThenBy(c => Math.Max(Math.Abs(c % field.Width - nx), Math.Abs(c / field.Width - ny)))
            .ToList();
        return frontier.Count > 0 ? frontier[0] : null;
    }

    /// <summary>
    /// Makes a board that can be cleared without guessing from <paramref name="start"/>, trying
    /// boards until one passes or <paramref name="budgetMs"/> runs out (then it keeps the one the
    /// solver got furthest with).
    /// </summary>
    public static GeneratedBoard Generate(int width, int height, int mines, int start, Random random, double budgetMs)
    {
        var watch = Stopwatch.StartNew();
        var field = new MineField(width, height, mines);
        int[]? best = null;
        var bestSolved = -1;
        var attempts = 0;
        while (true)
        {
            attempts++;
            field.Lay(start, random);
            if (IsNoGuess(field, start, out var solved))
                return new GeneratedBoard(field.Mines().ToArray(), true, attempts, watch.Elapsed.TotalMilliseconds);
            if (solved > bestSolved)
            {
                bestSolved = solved;
                best = field.Mines().ToArray();
            }
            if (watch.Elapsed.TotalMilliseconds >= budgetMs)
                return new GeneratedBoard(best!, false, attempts, watch.Elapsed.TotalMilliseconds);
        }
    }

    // ---------- Working ----------

    private void Mark(int cell, byte what)
    {
        if (known[cell] != Unknown) return;
        known[cell] = what;
        unknown--;
        if (what == Mine) knownMines++;
    }

    /// <summary>Opens a safe cell from the truth, flooding out from blanks as the game does.</summary>
    private void Open(int cell)
    {
        if (known[cell] != Unknown) return;
        var stack = new Stack<int>();
        Mark(cell, Safe);
        stack.Push(cell);
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            if (field.Numbers[c] != 0) continue;
            foreach (var o in field.Neighbours(c))
            {
                if (known[o] != Unknown) continue;
                Mark(o, Safe);
                stack.Push(o);
            }
        }
    }

    /// <summary>One round of deductions, applied. False if nothing more can be worked out.</summary>
    private bool Round()
    {
        if (!Deduce()) return false;
        foreach (var m in newMines) Mark(m, Mine);
        foreach (var s in newSafe) Open(s);
        return true;
    }

    /// <summary>Fills <see cref="newSafe"/> and <see cref="newMines"/>, trying the simplest rules first.</summary>
    private bool Deduce()
    {
        newSafe.Clear();
        newMines.Clear();
        constraints.Clear();
        byCentre.Clear();

        // Each number on its own.
        var safeSet = new HashSet<int>();
        var mineSet = new HashSet<int>();
        var hidden = new List<int>(8);
        for (var c = 0; c < field.Cells; c++)
        {
            if (known[c] != Safe || field.Numbers[c] == 0) continue;
            hidden.Clear();
            var mines = 0;
            foreach (var o in field.Neighbours(c))
            {
                if (known[o] == Unknown) hidden.Add(o);
                else if (known[o] == Mine) mines++;
            }
            if (hidden.Count == 0) continue;
            var need = field.Numbers[c] - mines;
            if (need == 0) safeSet.UnionWith(hidden);
            else if (need == hidden.Count) mineSet.UnionWith(hidden);
            else
            {
                var k = new Constraint { Centre = c, Cells = hidden.ToArray(), Need = need };
                constraints.Add(k);
                byCentre[c] = k;
            }
        }
        if (safeSet.Count + mineSet.Count > 0) return Finish(safeSet, mineSet);

        // Two numbers that share cells.
        foreach (var a in constraints)
        {
            int ax = a.Centre % field.Width, ay = a.Centre / field.Width;
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int bx = ax + dx, by = ay + dy;
                if (bx < 0 || by < 0 || bx >= field.Width || by >= field.Height) continue;
                if (!byCentre.TryGetValue(by * field.Width + bx, out var b)) continue;
                // a's cells hold at most a.Need of b's mines, so b \ a holds at least b.Need - a.Need.
                // If that's every cell of b \ a, they're all mines and a's mines are all shared, so
                // a \ b is clear. (With b \ a empty, it's the subset case: a \ b is clear.)
                var onlyB = b.Cells.Where(x => Array.IndexOf(a.Cells, x) < 0).ToArray();
                if (b.Need - a.Need != onlyB.Length) continue;
                var onlyA = a.Cells.Where(x => Array.IndexOf(b.Cells, x) < 0).ToArray();
                if (onlyA.Length + onlyB.Length == 0) continue;
                mineSet.UnionWith(onlyB);
                safeSet.UnionWith(onlyA);
            }
        }
        if (safeSet.Count + mineSet.Count > 0) return Finish(safeSet, mineSet);

        // The count of mines left.
        var left = field.MineCount - knownMines;
        if (unknown > 0 && (left == 0 || left == unknown))
        {
            for (var c = 0; c < field.Cells; c++)
                if (known[c] == Unknown) (left == 0 ? safeSet : mineSet).Add(c);
            return Finish(safeSet, mineSet);
        }
        return false;
    }

    private bool Finish(HashSet<int> safeSet, HashSet<int> mineSet)
    {
        newSafe.AddRange(safeSet);
        newMines.AddRange(mineSet);
        return true;
    }
}

public sealed record GeneratedBoard(int[] Mines, bool NoGuess, int Attempts, double Ms);
