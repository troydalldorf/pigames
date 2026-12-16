namespace Turnover.Bits;

/// <summary>A cube that moved one cell this beat: where it is now and where it came from, for the animation.</summary>
public readonly record struct CubeMove(int X, int Y, int FromX, int FromY);

/// <summary>
/// The rules, shared by the game, the solver and the forge. The baker walks, pushes a cube, or hops up one cell
/// and up to two across; a turn spins the whole tin a quarter; then everything loose falls a cell at a time.
/// Sweets and candles are stuck where they are. A cube falling onto a sweet squashes it; a candle singes the baker.
/// </summary>
public static class TinRules
{
    private const int N = TinState.N;

    public static bool Open(char c) => c is '.' or 'o' or '*' or 'x';

    private static void Enter(TinState s, int x, int y)
    {
        s.X = x;
        s.Y = y;
        switch (s[x, y])
        {
            case 'o': s[x, y] = '.'; break;
            case '*': s[x, y] = '.'; s.Cherry = true; break;
            case 'x': s.Dead = Death.Singed; break;
        }
    }

    /// <summary>One step left (-1) or right (1), pushing a single cube if there's air behind it. False if blocked.</summary>
    public static bool Walk(TinState s, int d, List<CubeMove>? moves = null)
    {
        s.Face = d;
        var nx = s.X + d;
        var c = s[nx, s.Y];
        if (c == 'B')
        {
            if (s[nx + d, s.Y] != '.') return false;
            s[nx + d, s.Y] = 'B';
            s[nx, s.Y] = '.';
            moves?.Add(new CubeMove(nx + d, s.Y, nx, s.Y));
        }
        else if (!Open(c)) return false;
        Enter(s, nx, s.Y);
        return true;
    }

    /// <summary>The start of a hop: up one cell.</summary>
    public static bool Rise(TinState s)
    {
        if (!Open(s[s.X, s.Y - 1])) return false;
        Enter(s, s.X, s.Y - 1);
        return true;
    }

    /// <summary>One cell sideways in the air. Cubes can't be pushed from a hop.</summary>
    public static bool Drift(TinState s, int d)
    {
        s.Face = d;
        if (!Open(s[s.X + d, s.Y])) return false;
        Enter(s, s.X + d, s.Y);
        return true;
    }

    /// <summary>Spins the tin a quarter turn: 1 clockwise, -1 the other way. Nothing falls yet.</summary>
    public static void Turn(TinState s, int dir)
    {
        var old = (char[])s.Cells.Clone();
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
            s[x, y] = dir > 0 ? old[(N - 1 - x) * N + y] : old[x * N + (N - 1 - y)];
        (s.X, s.Y) = dir > 0 ? (N - 1 - s.Y, s.X) : (s.Y, N - 1 - s.X);
        s.Rot = (s.Rot + (dir > 0 ? 1 : 3)) % 4;
        s.Turns++;
    }

    /// <summary>Everything loose falls one cell, bottom row first so stacks fall together. False once all is at rest.</summary>
    public static bool Fall(TinState s, List<CubeMove>? moves = null)
    {
        var moved = false;
        for (var y = N - 2; y >= 0 && s.Dead == Death.None; y--)
        {
            for (var x = 0; x < N; x++)
            {
                if (s[x, y] != 'B' || s.X == x && s.Y == y + 1) continue;
                var below = s[x, y + 1];
                if (below is not ('.' or 'o' or '*')) continue;
                if (below == 'o') s.Dead = Death.Squashed;
                // A cherry is optional, so a cube just rests on it: losing it would spoil a star without a word.
                if (below == '*') continue;
                s[x, y] = '.';
                s[x, y + 1] = 'B';
                moves?.Add(new CubeMove(x, y + 1, x, y));
                moved = true;
            }
            if (s.Y != y || s.Dead != Death.None || !Open(s[s.X, y + 1])) continue;
            Enter(s, s.X, y + 1);
            moved = true;
        }
        return moved;
    }

    public static void Settle(TinState s)
    {
        while (s.Dead == Death.None && Fall(s)) { }
    }

    /// <summary>A whole action from rest to rest, on a copy. Null if it does nothing.</summary>
    public static TinState? Apply(TinState from, TinAction a)
    {
        var s = from.Clone();
        switch (a)
        {
            case TinAction.Left: if (!Walk(s, -1)) return null; break;
            case TinAction.Right: if (!Walk(s, 1)) return null; break;
            case TinAction.Cw: Turn(s, 1); break;
            case TinAction.Ccw: Turn(s, -1); break;
            default:
                if (!Rise(s)) return null;
                var (d, far) = a switch
                {
                    TinAction.HopLeft1 => (-1, 1),
                    TinAction.HopLeft2 => (-1, 2),
                    TinAction.HopRight1 => (1, 1),
                    TinAction.HopRight2 => (1, 2),
                    _ => (0, 0),
                };
                for (var i = 0; i < far; i++)
                    if (s.Dead != Death.None || !Drift(s, d)) break;
                break;
        }
        Settle(s);
        return s;
    }
}
