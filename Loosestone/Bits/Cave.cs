namespace Loosestone.Bits;

public enum Cell : byte { Empty, Dirt, Steel, Brick, Stone, Gem, Prop, Exit, Miner, Bug, Charge, Boom }

/// <summary>Something that happened during a world step, for the game's effects and counters.</summary>
public readonly record struct Happening(string What, int X, int Y, Cell Kind = Cell.Empty);

/// <summary>
/// One cave: a grid of cells, the miner in it, and the rules. The world moves in steps (7.5 a second):
/// first the miner acts, then everything else is scanned from the bottom row up. Stones and gems fall
/// into empty cells and roll off round things; a stone that's already falling kills what it lands on,
/// a gem that lands on the miner is collected. Glowbugs follow the wall on their left, and a crushed bug
/// bursts into gems. Charges blast 3x3 when their fuse runs out, setting off bugs and charges in the
/// blast. Steel and the lift survive everything.
/// </summary>
public sealed class Cave
{
    public static readonly (int Dx, int Dy)[] Dirs = { (0, -1), (1, 0), (0, 1), (-1, 0) };   // up, right, down, left
    public const int FuseSteps = 22, BoomSteps = 5, PushSteps = 2, SettleSteps = 40;

    public readonly int W, H;
    public readonly CaveSpec Spec;
    public readonly Cell[] G;
    public readonly bool[] Fall;
    public readonly sbyte[] Mx, My;   // how the thing now in each cell moved there this step, for sliding it across
    public readonly byte[] Timer;      // charge fuse and blast steps
    private readonly bool[] done;
    private readonly byte[] bugDir;
    private readonly Cell[] result;
    private readonly List<(int X, int Y, Cell Result)> chain = new();
    private bool quiet;

    public int StartX { get; private set; }
    public int StartY { get; private set; }
    public int ExitX { get; private set; }
    public int ExitY { get; private set; }
    public int Tries { get; private set; }
    public bool Valid { get; private set; }
    public (int Gems, bool Exit, int Bugs) Reachability { get; private set; }

    // The miner.
    public int Mi { get; private set; }
    public int MinerX => Mi % W;
    public int MinerY => Mi / W;
    public bool Dead { get; private set; }
    public bool Hidden { get; set; } = true;
    public bool Escaped { get; private set; }
    public string Why { get; private set; } = "";
    public int Face { get; private set; } = 1;
    public int FacingX { get; private set; } = 1;
    public bool Stride { get; private set; }
    public int ReachShow { get; private set; }
    public int Gems { get; private set; }
    public int Props { get; set; }
    public int Charges { get; set; }
    public bool Open { get; private set; }
    public double TimeLeft { get; set; }
    public int Steps { get; private set; }
    private int push;

    // What the miner does on the next step.
    public int WantDir = -1;
    public bool Reach, PropPress, ChargePress;

    public readonly List<Happening> Events = new();

    private Cave(CaveSpec spec)
    {
        Spec = spec;
        W = spec.Width;
        H = spec.Height;
        var n = W * H;
        G = new Cell[n];
        Fall = new bool[n];
        Mx = new sbyte[n];
        My = new sbyte[n];
        Timer = new byte[n];
        done = new bool[n];
        bugDir = new byte[n];
        result = new Cell[n];
    }

    public Cell this[int x, int y] => x < 0 || y < 0 || x >= W || y >= H ? Cell.Steel : G[y * W + x];
    public bool BugFacing(int i, out int dir) { dir = bugDir[i]; return G[i] == Cell.Bug; }

    /// <summary>Generates the cave from its seed, trying the next seed until the lift and enough gems can be reached by digging alone.</summary>
    public static Cave Build(CaveSpec spec, int seed)
    {
        Cave cave = null!;
        for (var tries = 0; tries < 80; tries++)
        {
            cave = new Cave(spec);
            cave.Generate(new Random(seed * 7919 + tries * 131 + 1));
            cave.quiet = true;
            for (var k = 0; k < SettleSteps; k++) cave.Step(settle: true);
            cave.quiet = false;
            cave.Tries = tries + 1;
            var r = cave.Reachability = cave.Reachable();
            cave.Valid = r.Exit && r.Gems + r.Bugs * 6 >= spec.Quota + 3 && cave.G[cave.Mi] == Cell.Miner;
            if (cave.Valid) break;
        }
        Array.Clear(cave.Mx);
        Array.Clear(cave.My);
        cave.Events.Clear();
        cave.Steps = 0;
        cave.Props = spec.Props;
        cave.Charges = spec.Charges;
        cave.TimeLeft = spec.Time;
        return cave;
    }

    private void Generate(Random r)
    {
        var s = Spec;
        void Set(int x, int y, Cell c)
        {
            if (x > 0 && y > 0 && x < W - 1 && y < H - 1) G[y * W + x] = c;
        }
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            var i = y * W + x;
            if (x == 0 || y == 0 || x == W - 1 || y == H - 1)
            {
                G[i] = Cell.Steel;
                continue;
            }
            var v = r.NextDouble();
            G[i] = v < s.Stone ? Cell.Stone : v < s.Stone + s.Gem ? Cell.Gem : v < s.Stone + s.Gem + s.Pocket ? Cell.Empty : Cell.Dirt;
        }
        for (var k = 0; k < s.Walls; k++)
        {
            int len = 4 + r.Next(8), x0 = 2 + r.Next(W - 6), y0 = 3 + r.Next(H - 6);
            var down = r.NextDouble() < 0.3;
            for (var j = 0; j < len; j++)
                if (down) Set(x0, y0 + j, Cell.Brick);
                else Set(x0 + j, y0, Cell.Brick);
        }
        for (var k = 0; k < s.Vaults; k++)
        {
            int x0 = 8 + r.Next(W - 14), y0 = 3 + r.Next(H - 8);
            for (var dy = 0; dy < 5; dy++)
            for (var dx = 0; dx < 5; dx++)
                Set(x0 + dx, y0 + dy, dx % 4 != 0 && dy % 4 != 0 ? Cell.Gem : Cell.Brick);
        }
        for (var k = 0; k < s.Bugs; k++)
        {
            int w = 3 + r.Next(3), h = 2 + r.Next(2);
            int x0 = Math.Min(W - 2 - w, W > 30 ? 10 + r.Next(Math.Max(1, W - 14 - w)) : 2 + r.Next(Math.Max(1, W - 4 - w)));
            int y0 = W > 30 ? 3 + r.Next(Math.Max(1, H - 6 - h)) : 8 + r.Next(Math.Max(1, H - 11 - h));
            for (var dy = 0; dy < h; dy++)
            for (var dx = 0; dx < w; dx++)
                Set(x0 + dx, y0 + dy, Cell.Empty);
            Set(x0, y0 + h - 1, Cell.Bug);
        }
        StartX = 2;
        StartY = 1;
        for (var dy = 0; dy < 3; dy++)
        for (var dx = -1; dx < 3; dx++)
            Set(StartX + dx, StartY + dy, Cell.Dirt);
        Set(StartX, StartY, Cell.Miner);
        Mi = StartY * W + StartX;
        if (s.ExitLow)
        {
            ExitX = 2 + r.Next(W - 4);
            ExitY = H - 3 - r.Next(3);
        }
        else
        {
            ExitX = W - 3 - r.Next(4);
            ExitY = 4 + r.Next(H - 7);
        }
        for (var dy = -1; dy < 2; dy++)
        for (var dx = -1; dx < 2; dx++)
            Set(ExitX + dx, ExitY + dy, Cell.Dirt);
        G[ExitY * W + ExitX] = Cell.Exit;
    }

    private (int Gems, bool Exit, int Bugs) Reachable()
    {
        var seen = new bool[W * H];
        var q = new Stack<int>();
        q.Push(Mi);
        seen[Mi] = true;
        int gems = 0, bugs = 0;
        var exit = false;
        while (q.Count > 0)
        {
            var i = q.Pop();
            foreach (var (dx, dy) in Dirs)
            {
                var j = i + dx + dy * W;
                if (seen[j]) continue;
                var c = G[j];
                if (c == Cell.Exit)
                {
                    exit = true;
                    seen[j] = true;
                    continue;
                }
                if (c is not (Cell.Empty or Cell.Dirt or Cell.Gem or Cell.Bug)) continue;
                seen[j] = true;
                if (c == Cell.Gem) gems++;
                if (c == Cell.Bug) bugs++;
                q.Push(j);
            }
        }
        return (gems, exit, bugs);
    }

    // ---------- The world step ----------

    public void Step(bool settle = false)
    {
        Steps++;
        Array.Clear(Mx);
        Array.Clear(My);
        Array.Clear(done);
        chain.Clear();
        if (!settle) MinerStep();
        for (var y = H - 2; y >= 1; y--)
        for (var x = 1; x < W - 1; x++)
        {
            var i = y * W + x;
            if (done[i]) continue;
            switch (G[i])
            {
                case Cell.Stone or Cell.Gem:
                    FallStep(x, y, i, G[i]);
                    break;
                case Cell.Bug:
                    if (!settle) BugStep(i);
                    break;
                case Cell.Charge:
                    if (--Timer[i] == 0) Explode(x, y, Cell.Empty, "BLOWN UP");
                    break;
                case Cell.Boom:
                    if (--Timer[i] == 0) G[i] = result[i];
                    break;
            }
        }
        for (var k = 0; k < chain.Count; k++) Explode(chain[k].X, chain[k].Y, chain[k].Result, "BLOWN UP");
        if (settle || Dead || Hidden) return;
        foreach (var (dx, dy) in Dirs)
            if (G[Mi + dx + dy * W] == Cell.Bug)
            {
                Explode(MinerX, MinerY, Cell.Empty, "BITTEN");
                break;
            }
    }

    private void Move(int i, int j, int dx, int dy)
    {
        G[j] = G[i];
        G[i] = Cell.Empty;
        Fall[j] = Fall[i];
        Fall[i] = false;
        bugDir[j] = bugDir[i];
        Timer[j] = Timer[i];
        Mx[j] = (sbyte)dx;
        My[j] = (sbyte)dy;
        done[j] = true;
    }

    private void FallStep(int x, int y, int i, Cell c)
    {
        int b = i + W;
        var below = G[b];
        if (below == Cell.Empty)
        {
            Move(i, b, 0, 1);
            Fall[b] = true;
            return;
        }
        if (Fall[i] && !quiet)
        {
            if (below == Cell.Miner && !Dead)
            {
                if (c == Cell.Gem)
                {
                    G[i] = Cell.Empty;
                    Fall[i] = false;
                    Collect(x, y);
                    return;
                }
                Explode(x, y + 1, Cell.Empty, "CRUSHED");
                return;
            }
            if (below == Cell.Bug)
            {
                Explode(x, y + 1, Cell.Gem, "");
                return;
            }
        }
        if (below is Cell.Stone or Cell.Gem && !Fall[b])
            foreach (var d in new[] { -1, 1 })
                if (G[i + d] == Cell.Empty && G[b + d] == Cell.Empty)
                {
                    Move(i, i + d, d, 0);
                    Fall[i + d] = true;
                    return;
                }
        if (!Fall[i]) return;
        Fall[i] = false;
        if (!quiet) Events.Add(new("LAND", x, y, c));
    }

    private void BugStep(int i)
    {
        int d = bugDir[i], left = (d + 3) % 4;
        int Off(int k) => Dirs[k].Dx + Dirs[k].Dy * W;
        if (G[i + Off(left)] == Cell.Empty)
        {
            bugDir[i] = (byte)left;
            Move(i, i + Off(left), Dirs[left].Dx, Dirs[left].Dy);
        }
        else if (G[i + Off(d)] == Cell.Empty) Move(i, i + Off(d), Dirs[d].Dx, Dirs[d].Dy);
        else bugDir[i] = (byte)((d + 1) % 4);
    }

    /// <summary>Blasts the 3x3 around (cx, cy). The blast cools to <paramref name="res"/>: empty, or gems from a bug.</summary>
    public void Explode(int cx, int cy, Cell res, string why)
    {
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
        {
            int x = cx + dx, y = cy + dy, j = y * W + x;
            var c = G[j];
            if (c is Cell.Steel or Cell.Exit) continue;
            if (c == Cell.Miner && !Hidden) Kill(why == "" ? "BLOWN UP" : why);
            if ((dx != 0 || dy != 0) && c == Cell.Bug) chain.Add((x, y, Cell.Gem));
            if ((dx != 0 || dy != 0) && c == Cell.Charge) chain.Add((x, y, Cell.Empty));
            G[j] = Cell.Boom;
            result[j] = res;
            Timer[j] = BoomSteps;
            done[j] = true;
            Fall[j] = false;
            Mx[j] = My[j] = 0;
        }
        if (!quiet) Events.Add(new(res == Cell.Gem ? "BUGGEM" : "BOOM", cx, cy));
    }

    public Cell BoomResult(int i) => result[i];

    private void Kill(string why)
    {
        if (Dead) return;
        Dead = true;
        Why = why;
        Events.Add(new("DEATH", MinerX, MinerY));
    }

    /// <summary>The clock ran out, or the player gave up: the miner blows up where he stands.</summary>
    public void Detonate(string why)
    {
        if (!Dead && !Hidden) Explode(MinerX, MinerY, Cell.Empty, why);
    }

    private void Collect(int x, int y)
    {
        Gems++;
        Events.Add(new("GEM", x, y));
        if (Open || Gems < Spec.Quota) return;
        Open = true;
        Events.Add(new("OPEN", ExitX, ExitY));
    }

    // ---------- The miner ----------

    private void Place(Cell what)
    {
        if ((what == Cell.Prop ? Props : Charges) <= 0) return;
        var (dx, dy) = Dirs[Face];
        var j = Mi + dx + dy * W;
        if (G[j] is not (Cell.Empty or Cell.Dirt)) return;
        G[j] = what;
        Timer[j] = FuseSteps;
        Fall[j] = false;
        if (what == Cell.Prop) Props--;
        else Charges--;
        Events.Add(new(what == Cell.Prop ? "PROP" : "CHARGE", j % W, j / W));
    }

    private void StepTo(int j, int dx, int dy)
    {
        G[j] = Cell.Miner;
        G[Mi] = Cell.Empty;
        Mx[j] = (sbyte)dx;
        My[j] = (sbyte)dy;
        done[j] = true;
        Mi = j;
        Stride = !Stride;
    }

    private void MinerStep()
    {
        var prop = PropPress;
        var charge = ChargePress;
        PropPress = ChargePress = false;
        var d = WantDir;
        WantDir = -1;
        if (Dead || Hidden || Escaped) return;
        if (prop) Place(Cell.Prop);
        if (charge) Place(Cell.Charge);
        if (ReachShow > 0) ReachShow--;
        if (d < 0)
        {
            push = 0;
            return;
        }
        Face = d;
        if (d == 1) FacingX = 1;
        if (d == 3) FacingX = -1;
        var (dx, dy) = Dirs[d];
        int j = Mi + dx + dy * W;
        var c = G[j];
        if (Reach)
        {
            ReachShow = 3;
            if (c == Cell.Dirt)
            {
                G[j] = Cell.Empty;
                Events.Add(new("DIG", j % W, j / W));
            }
            else if (c == Cell.Gem)
            {
                G[j] = Cell.Empty;
                Collect(j % W, j / W);
            }
            else if (c == Cell.Prop)
            {
                G[j] = Cell.Empty;
                Props++;
                Events.Add(new("TAKE", j % W, j / W));
            }
            return;
        }
        switch (c)
        {
            case Cell.Empty or Cell.Dirt:
                if (c == Cell.Dirt) Events.Add(new("DIG", j % W, j / W));
                StepTo(j, dx, dy);
                break;
            case Cell.Gem:
                G[j] = Cell.Empty;
                Collect(j % W, j / W);
                StepTo(j, dx, dy);
                break;
            case Cell.Exit when Open:
                G[Mi] = Cell.Empty;
                Mi = j;
                Hidden = true;
                Escaped = true;
                Events.Add(new("EXIT", j % W, j / W));
                break;
            case Cell.Stone when dy == 0 && G[j + dx] == Cell.Empty && !Fall[j]:
                if (++push >= PushSteps)
                {
                    Move(j, j + dx, dx, 0);
                    StepTo(j, dx, dy);
                    push = 0;
                    Events.Add(new("PUSH", j % W, j / W));
                }
                break;
            default:
                push = 0;
                break;
        }
    }

    /// <summary>Puts the miner in at the start (after the cave's intro).</summary>
    public void Arrive() => Hidden = false;

    /// <summary>A rival crushed a bug: shake three stones loose a few rows above the miner.</summary>
    public void Rockfall()
    {
        if (Dead || Hidden) return;
        var row = Math.Max(1, MinerY - 4);
        var dropped = 0;
        for (var dx = -1; dx <= 1; dx++)
        {
            var x = MinerX + dx;
            if (x < 1 || x >= W - 1) continue;
            var j = row * W + x;
            if (G[j] is not (Cell.Empty or Cell.Dirt)) continue;
            G[j] = Cell.Stone;
            Fall[j] = true;
            dropped++;
        }
        if (dropped > 0) Events.Add(new("ROCKFALL", MinerX, row));
    }

    /// <summary>For tests: put a cell straight into the grid.</summary>
    public void Poke(int x, int y, Cell c, bool falling = false)
    {
        var i = y * W + x;
        G[i] = c;
        Fall[i] = falling;
        Timer[i] = c == Cell.Charge ? (byte)FuseSteps : (byte)0;
        if (c == Cell.Miner)
        {
            if (G[Mi] == Cell.Miner && Mi != i) G[Mi] = Cell.Empty;
            Mi = i;
        }
    }
}
