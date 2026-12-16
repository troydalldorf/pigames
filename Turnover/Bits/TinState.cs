namespace Turnover.Bits;

public enum Death { None, Squashed, Singed }

/// <summary>One thing the baker can do between rests. A hop goes up one cell, then one or two across.</summary>
public enum TinAction { Left, Right, Up, HopLeft1, HopLeft2, HopRight1, HopRight2, Cw, Ccw }

/// <summary>
/// A tin as it stands: a 12x12 grid seen the way up it is now, and the baker in it. Cells are the
/// characters rooms are written in: '#' girder, 'o' sweet, '*' gold cherry, 'B' sugar cube, 'x' candle, '.' air.
/// </summary>
public sealed class TinState
{
    public const int N = 12;
    public readonly char[] Cells = new char[N * N];
    public int X, Y, Turns;
    /// <summary>Quarter turns clockwise from how the room is written, 0 to 3.</summary>
    public int Rot;
    public int Face = 1;
    public bool Cherry;
    public Death Dead;

    public char this[int x, int y]
    {
        get => Cells[y * N + x];
        set => Cells[y * N + x] = value;
    }

    public int SweetsLeft
    {
        get
        {
            var n = 0;
            foreach (var c in Cells) if (c == 'o') n++;
            return n;
        }
    }

    public bool Cleared => Dead == Death.None && SweetsLeft == 0;

    public static TinState Parse(string[] rows)
    {
        if (rows.Length != N || rows.Any(r => r.Length != N)) throw new ArgumentException($"a tin is {N} rows of {N}");
        var s = new TinState { X = -1 };
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
        {
            var c = rows[y][x];
            if (c == '@') { s.X = x; s.Y = y; c = '.'; }
            s[x, y] = c;
        }
        if (s.X < 0) throw new ArgumentException("no baker (@) in the tin");
        return s;
    }

    public TinState Clone()
    {
        var s = new TinState { X = X, Y = Y, Turns = Turns, Rot = Rot, Face = Face, Cherry = Cherry, Dead = Dead };
        Array.Copy(Cells, s.Cells, Cells.Length);
        return s;
    }

    /// <summary>Where a cell of the tin as it stands now was when the room was written (so a sweet keeps its looks).</summary>
    public (int X, int Y) Home(int x, int y)
    {
        for (var i = 0; i < Rot; i++) (x, y) = (y, N - 1 - x);
        return (x, y);
    }

    /// <summary>What matters to the solver, hashed: cells, baker, cherry. Not the turns taken.</summary>
    public ulong Key()
    {
        var h = 14695981039346656037UL;
        foreach (var c in Cells) h = (h ^ c) * 1099511628211UL;
        h = (h ^ (ulong)(Y * N + X)) * 1099511628211UL;
        h = (h ^ (Cherry ? 2UL : 1UL)) * 1099511628211UL;
        return h ^ (h >> 29);
    }
}
