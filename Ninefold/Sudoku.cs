using System.Numerics;

namespace Ninefold;

/// <summary>
/// The rules of a 9x9 Sudoku and the puzzle maker. Cells are numbered 0 to 80 across the rows;
/// a cell holding 0 is empty. Units 0-8 are rows, 9-17 columns and 18-26 boxes.
/// </summary>
public static class Sudoku
{
    public const int Cells = 81;
    public static readonly int[][] Units = new int[27][];
    /// <summary>For each cell: its row, column and box.</summary>
    public static readonly int[][] CellUnits = new int[Cells][];
    /// <summary>For each cell: the 20 other cells that share a unit with it.</summary>
    public static readonly int[][] Peers = new int[Cells][];

    static Sudoku()
    {
        for (var r = 0; r < 9; r++) Units[r] = Enumerable.Range(0, 9).Select(c => r * 9 + c).ToArray();
        for (var c = 0; c < 9; c++) Units[9 + c] = Enumerable.Range(0, 9).Select(r => r * 9 + c).ToArray();
        for (var b = 0; b < 9; b++)
        {
            int r0 = b / 3 * 3, c0 = b % 3 * 3;
            Units[18 + b] = Enumerable.Range(0, 9).Select(k => (r0 + k / 3) * 9 + c0 + k % 3).ToArray();
        }
        for (var i = 0; i < Cells; i++)
        {
            CellUnits[i] = new[] { i / 9, 9 + i % 9, 18 + i / 27 * 3 + i % 9 / 3 };
            Peers[i] = CellUnits[i].SelectMany(u => Units[u]).Distinct().Where(j => j != i).ToArray();
        }
    }

    public static int Row(int cell) => cell / 9;
    public static int Col(int cell) => cell % 9;

    /// <summary>The digits still possible in a cell, as bits 1 to 9.</summary>
    public static int Candidates(int[] g, int cell)
    {
        var m = 0x3FE;
        foreach (var p in Peers[cell]) m &= ~(1 << g[p]);
        return m;
    }

    /// <summary>True if no row, column or box the cell is in already holds the digit.</summary>
    public static bool Allowed(int[] g, int cell, int digit)
    {
        foreach (var p in Peers[cell])
            if (g[p] == digit) return false;
        return true;
    }

    public static bool Complete(int[] g, int unit)
    {
        foreach (var c in Units[unit])
            if (g[c] == 0) return false;
        return true;
    }

    public static void Shuffle<T>(T[] a, Random random)
    {
        for (var i = a.Length - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (a[i], a[j]) = (a[j], a[i]);
        }
    }

    private static int Count(int m) => BitOperations.PopCount((uint)m);

    /// <summary>Counts solutions, stopping at <paramref name="limit"/>. Leaves the grid as it found it.</summary>
    public static int CountSolutions(int[] g, int limit = 2)
    {
        int best = -1, bestMask = 0, bestN = 10;
        for (var i = 0; i < Cells; i++)
        {
            if (g[i] != 0) continue;
            var m = Candidates(g, i);
            var n = Count(m);
            if (n >= bestN) continue;
            (best, bestMask, bestN) = (i, m, n);
            if (n == 0) return 0;
        }
        if (best < 0) return 1;
        var total = 0;
        for (var d = 1; d <= 9 && total < limit; d++)
        {
            if ((bestMask & (1 << d)) == 0) continue;
            g[best] = d;
            total += CountSolutions(g, limit - total);
        }
        g[best] = 0;
        return total;
    }

    /// <summary>Fills the empty cells with a random valid solution. False if there's none.</summary>
    public static bool Fill(int[] g, Random random)
    {
        int best = -1, bestMask = 0, bestN = 10;
        for (var i = 0; i < Cells; i++)
        {
            if (g[i] != 0) continue;
            var m = Candidates(g, i);
            var n = Count(m);
            if (n < bestN) (best, bestMask, bestN) = (i, m, n);
        }
        if (best < 0) return true;
        var digits = Enumerable.Range(1, 9).Where(d => (bestMask & (1 << d)) != 0).ToArray();
        Shuffle(digits, random);
        foreach (var d in digits)
        {
            g[best] = d;
            if (Fill(g, random)) return true;
        }
        g[best] = 0;
        return false;
    }

    /// <summary>
    /// The next cell that plain logic fills: a cell with one candidate left, or a digit with only one
    /// place left in a row, column or box. Unit is the unit that forces it (the cell's row for the first kind).
    /// </summary>
    public static (int Cell, int Digit, int Unit)? Single(int[] g)
    {
        for (var i = 0; i < Cells; i++)
        {
            if (g[i] != 0) continue;
            var m = Candidates(g, i);
            if (Count(m) == 1) return (i, BitOperations.TrailingZeroCount(m), CellUnits[i][0]);
        }
        for (var u = 0; u < 27; u++)
        for (var d = 1; d <= 9; d++)
        {
            int spot = -1, spots = 0;
            var present = false;
            foreach (var c in Units[u])
            {
                if (g[c] == d) { present = true; break; }
                if (g[c] == 0 && (Candidates(g, c) & (1 << d)) != 0) { spot = c; spots++; }
            }
            if (!present && spots == 1) return (spot, d, u);
        }
        return null;
    }

    /// <summary>True if singles alone solve it: no guessing, no advanced techniques.</summary>
    public static bool SolvableBySingles(int[] g)
    {
        var w = (int[])g.Clone();
        while (Single(w) is { } s) w[s.Cell] = s.Digit;
        return w.All(v => v != 0);
    }

    /// <summary>
    /// A puzzle with one solution that singles solve, with about <paramref name="givens"/> digits shown
    /// (more if no further cell can be taken away).
    /// </summary>
    public static (int[] Puzzle, int[] Solution) Make(int givens, Random random)
    {
        var sol = new int[Cells];
        Fill(sol, random);
        var g = (int[])sol.Clone();
        var order = Enumerable.Range(0, Cells).ToArray();
        Shuffle(order, random);
        var shown = Cells;
        foreach (var i in order)
        {
            if (shown <= givens) break;
            var v = g[i];
            g[i] = 0;
            if (CountSolutions((int[])g.Clone()) != 1 || !SolvableBySingles(g)) g[i] = v;
            else shown--;
        }
        return (g, sol);
    }
}
