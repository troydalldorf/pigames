namespace Tetris.Bits;

/// <summary>What a player is doing during one step. Presses are true only on the step the button went down.</summary>
public struct BoardInput
{
    public bool Left, Right, Down;
    public bool RotateClockwise, RotateAnticlockwise, HardDrop, Hold;
}

/// <summary>The falling piece.</summary>
public sealed class ActivePiece
{
    public int Type, Rotation, X, Y;
}

/// <summary>Something the board did this step, for effects and sound to react to.</summary>
public abstract record BoardEvent;
public sealed record PieceLocked(int Type, (int X, int Y)[] Cells) : BoardEvent;
public sealed record HardDropped(int Type, (int X, int Y)[] Cells, int FromY, int Rows) : BoardEvent;
public sealed record LinesCleared(int[] Rows, int Count, bool TSpin, bool BackToBack, int Combo, bool Perfect, int Points) : BoardEvent;
public sealed record TSpinNoLines : BoardEvent;
public sealed record LevelUp(int Level) : BoardEvent;
public sealed record ToppedOut : BoardEvent;

/// <summary>
/// One player's board and its rules, with no drawing: movement, rotation with wall kicks, lock
/// delay, hold, the next-piece queue, line clears, scoring and levels. Runs in fixed steps of
/// 1/30 s; every timing below is in steps. See the Tetris Redesign page for the rules.
/// </summary>
public sealed class TetrisBoard
{
    public const int Columns = 10;
    public const int StepsPerSecond = 30;

    private const int SlideDelay = 5;       // 167 ms before a held stick starts sliding...
    private const int SlideEvery = 2;       // ...then a column every 67 ms.
    private const int LockDelay = 15;       // 500 ms on the stack before a piece locks.
    private const int MaxLockResets = 15;   // Moves that restart the lock timer, so a piece can't stall forever.
    public const int ClearSteps = 10;       // The pause while full rows clear.

    // Steps per row at each level, 1 to 15: one row a second, up to 30 a second.
    private static readonly int[] Gravity = { 30, 25, 20, 16, 12, 9, 7, 5, 4, 3, 2, 2, 1, 1, 1 };

    // Rotation offsets tried in order: in place, sideways one then two, then up a row.
    private static readonly (int X, int Y)[] Kicks =
        { (0, 0), (-1, 0), (1, 0), (-2, 0), (2, 0), (0, -1), (-1, -1), (1, -1) };

    private readonly Random random;
    private readonly List<int> bag = new();
    private readonly List<int> queue = new();
    private readonly List<BoardEvent> events = new();

    private int gravityCounter;
    private int lockCounter;
    private int lockResets;
    private int slideDirection;
    private int slideCounter;
    private bool lastMoveWasRotation;
    private int clearCounter;

    public TetrisBoard(int rows = 20, Random? random = null)
    {
        Rows = rows;
        Cells = new int[rows, Columns];
        this.random = random ?? new Random();
        FillQueue();
        Spawn(TakeNext());
    }

    public int Rows { get; }

    /// <summary>Cells[y, x]: 0 empty, 1-7 a locked piece (its number + 1), or <see cref="Pieces.Garbage"/>.</summary>
    public int[,] Cells { get; }

    public ActivePiece? Current { get; private set; }
    public int HoldPiece { get; private set; } = -1;
    public bool CanHold { get; private set; } = true;
    public IReadOnlyList<int> Next => queue;

    public int Score { get; private set; }
    public int Lines { get; private set; }
    public int Level { get; private set; } = 1;
    public int Combo { get; private set; } = -1;
    public bool BackToBack { get; private set; }
    public bool IsToppedOut { get; private set; }

    /// <summary>Rows being cleared, while the clear pause runs; null otherwise.</summary>
    public int[]? ClearingRows { get; private set; }
    public int ClearProgress => ClearSteps - clearCounter;

    /// <summary>Events since the last call; the caller reacts to them (effects, sound).</summary>
    public List<BoardEvent> TakeEvents()
    {
        var copy = events.ToList();
        events.Clear();
        return copy;
    }

    /// <summary>The highest row with anything in it, or Rows when the board is empty.</summary>
    public int StackTop
    {
        get
        {
            for (var y = 0; y < Rows; y++)
                for (var x = 0; x < Columns; x++)
                    if (Cells[y, x] != 0) return y;
            return Rows;
        }
    }

    public bool Fits(int type, int rotation, int x, int y)
    {
        foreach (var (cx, cy) in Pieces.Cells[type][rotation])
        {
            var bx = x + cx;
            var by = y + cy;
            if (bx < 0 || bx >= Columns || by >= Rows) return false;
            if (by >= 0 && Cells[by, bx] != 0) return false;
        }
        return true;
    }

    /// <summary>Where the current piece would land if hard-dropped now.</summary>
    public int GhostY()
    {
        var p = Current!;
        var y = p.Y;
        while (Fits(p.Type, p.Rotation, p.X, y + 1)) y++;
        return y;
    }

    public void Step(BoardInput input)
    {
        if (IsToppedOut) return;

        if (ClearingRows != null)
        {
            if (--clearCounter > 0) return;
            CollapseClearedRows();
            Spawn(TakeNext());
            return;
        }

        if (Current == null) return;

        if (input.Hold && CanHold)
        {
            DoHold();
            if (Current == null) return;
        }
        if (input.RotateClockwise) Rotate(1);
        if (input.RotateAnticlockwise) Rotate(-1);
        Slide(input);

        if (input.HardDrop)
        {
            HardDrop();
            return;
        }

        var p = Current;
        var stepsPerRow = Gravity[Math.Min(Level, Gravity.Length) - 1];
        gravityCounter += input.Down ? Math.Max(stepsPerRow, 1) : 1;
        if (Fits(p.Type, p.Rotation, p.X, p.Y + 1))
        {
            lockCounter = 0;
            if (gravityCounter >= stepsPerRow)
            {
                gravityCounter = 0;
                p.Y++;
                lastMoveWasRotation = false;
                if (input.Down) Score += 1;
            }
        }
        else
        {
            gravityCounter = 0;
            if (++lockCounter >= LockDelay) Lock();
        }
    }

    private void Slide(BoardInput input)
    {
        var direction = (input.Right ? 1 : 0) - (input.Left ? 1 : 0);
        if (direction != slideDirection)
        {
            slideDirection = direction;
            slideCounter = 0;
            if (direction != 0) TryMove(direction);
            return;
        }
        if (direction == 0) return;
        slideCounter++;
        if (slideCounter >= SlideDelay && (slideCounter - SlideDelay) % SlideEvery == 0) TryMove(direction);
    }

    private void TryMove(int dx)
    {
        var p = Current!;
        if (!Fits(p.Type, p.Rotation, p.X + dx, p.Y)) return;
        p.X += dx;
        lastMoveWasRotation = false;
        RestartLockIfGrounded();
    }

    private void Rotate(int direction)
    {
        var p = Current!;
        var rotation = (p.Rotation + direction + 4) % 4;
        foreach (var (kx, ky) in Kicks)
        {
            if (!Fits(p.Type, rotation, p.X + kx, p.Y + ky)) continue;
            p.Rotation = rotation;
            p.X += kx;
            p.Y += ky;
            lastMoveWasRotation = true;
            RestartLockIfGrounded();
            return;
        }
    }

    private void RestartLockIfGrounded()
    {
        var p = Current!;
        if (Fits(p.Type, p.Rotation, p.X, p.Y + 1) || lockResets >= MaxLockResets) return;
        lockCounter = 0;
        lockResets++;
    }

    private void DoHold()
    {
        var type = Current!.Type;
        CanHold = false;
        var held = HoldPiece;
        HoldPiece = type;
        Spawn(held >= 0 ? held : TakeNext());
    }

    private void HardDrop()
    {
        var p = Current!;
        var fromY = p.Y;
        var landY = GhostY();
        var rows = landY - fromY;
        p.Y = landY;
        Score += 2 * rows;
        events.Add(new HardDropped(p.Type, CellsOf(p), fromY, rows));
        Lock();
    }

    private (int X, int Y)[] CellsOf(ActivePiece p) =>
        Pieces.Cells[p.Type][p.Rotation].Select(c => (p.X + c.X, p.Y + c.Y)).ToArray();

    private bool IsTSpin()
    {
        var p = Current!;
        if (p.Type != Pieces.T || !lastMoveWasRotation) return false;
        var corners = 0;
        foreach (var (dx, dy) in new[] { (0, 0), (2, 0), (0, 2), (2, 2) })
        {
            var x = p.X + dx;
            var y = p.Y + dy;
            if (x < 0 || x >= Columns || y >= Rows || (y >= 0 && Cells[y, x] != 0)) corners++;
        }
        return corners >= 3;
    }

    private void Lock()
    {
        var p = Current!;
        var tSpin = IsTSpin();
        var cells = CellsOf(p);
        Current = null;
        CanHold = true;

        if (cells.Any(c => c.Y < 0))
        {
            TopOut();
            return;
        }
        foreach (var (x, y) in cells) Cells[y, x] = p.Type + 1;
        events.Add(new PieceLocked(p.Type, cells));

        var full = Enumerable.Range(0, Rows).Where(RowIsFull).ToArray();
        var count = full.Length;
        if (count == 0)
        {
            Combo = -1;
            if (tSpin)
            {
                Score += 400 * Level;
                events.Add(new TSpinNoLines());
            }
            Spawn(TakeNext());
            return;
        }

        var points = tSpin ? new[] { 0, 800, 1200, 1600 }[Math.Min(count, 3)] : new[] { 0, 100, 300, 500, 800 }[count];
        var difficult = count == 4 || tSpin;
        var backToBack = difficult && BackToBack;
        if (backToBack) points = points * 3 / 2;
        BackToBack = difficult;
        Combo++;
        points *= Level;
        if (Combo > 0) points += 50 * Combo * Level;

        var perfect = true;
        for (var y = 0; y < Rows && perfect; y++)
            if (!full.Contains(y))
                for (var x = 0; x < Columns; x++)
                    if (Cells[y, x] != 0) { perfect = false; break; }
        if (perfect) points += 1000 * Level;

        Score += points;
        Lines += count;
        events.Add(new LinesCleared(full, count, tSpin, backToBack, Combo, perfect, points));

        var level = Math.Min(15, 1 + Lines / 10);
        if (level > Level)
        {
            Level = level;
            events.Add(new LevelUp(level));
        }

        ClearingRows = full;
        clearCounter = ClearSteps;
    }

    private bool RowIsFull(int y)
    {
        for (var x = 0; x < Columns; x++)
            if (Cells[y, x] == 0) return false;
        return true;
    }

    private void CollapseClearedRows()
    {
        var keep = Enumerable.Range(0, Rows).Where(y => !ClearingRows!.Contains(y)).ToArray();
        var copy = (int[,])Cells.Clone();
        Array.Clear(Cells);
        var target = Rows - 1;
        for (var i = keep.Length - 1; i >= 0; i--, target--)
            for (var x = 0; x < Columns; x++)
                Cells[target, x] = copy[keep[i], x];
        ClearingRows = null;
    }

    private void Spawn(int type)
    {
        var top = Pieces.Cells[type][0].Min(c => c.Y);
        Current = new ActivePiece { Type = type, Rotation = 0, X = 3, Y = -top };
        gravityCounter = 0;
        lockCounter = 0;
        lockResets = 0;
        lastMoveWasRotation = false;
        if (!Fits(type, 0, 3, Current.Y))
        {
            Current = null;
            TopOut();
        }
    }

    private void TopOut()
    {
        IsToppedOut = true;
        events.Add(new ToppedOut());
    }

    private int TakeNext()
    {
        var next = queue[0];
        queue.RemoveAt(0);
        FillQueue();
        return next;
    }

    // Each run of seven contains every piece once, so droughts are short.
    private void FillQueue()
    {
        while (queue.Count < 3)
        {
            if (bag.Count == 0)
            {
                bag.AddRange(Enumerable.Range(0, Pieces.Count));
                for (var i = bag.Count - 1; i > 0; i--)
                {
                    var j = random.Next(i + 1);
                    (bag[i], bag[j]) = (bag[j], bag[i]);
                }
            }
            queue.Add(bag[^1]);
            bag.RemoveAt(bag.Count - 1);
        }
    }
}
