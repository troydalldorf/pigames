using System.Drawing;

namespace Tinmarch.Bits;

public enum Cell : byte { Air, Dirt, Steel, Plank, Lava }

/// <summary>The seven jobs a walker can be given, in the order the job board shows them.</summary>
public enum Job { Block, Dig, Ram, Stair, Brolly, Climb, Pop }

/// <summary>What a walker is doing right now.</summary>
public enum Act { Fall, Walk, Block, Dig, Ram, Stair, Climb }

public sealed class Walker
{
    public int Id, X, Y, Dir = 1, Fall, Bricks, Fuse, Step, Spark, Refused, Phase;
    public Act Act = Act.Fall;
    public bool Alive = true, Home, Climber, Brolly;

    /// <summary>Still out on the level: not home and not dead.</summary>
    public bool Active => Alive && !Home;

    public bool Floating => Act == Act.Fall && Brolly && Fall > World.BrollyOpens;
}

/// <summary>A loose pixel (spark, debris, a puff when a walker gets home) or a shockwave ring.</summary>
public sealed class Fx
{
    public float X, Y, VX, VY;
    public Color C;
    public int Life, Max;
    public bool Ring;
}

/// <summary>
/// One level being played: a grid of cells (W × <see cref="H"/>, one per LED) and the walkers on it.
/// Walkers stand with their feet at (X, Y) and are three pixels tall. Everything moves in fixed ticks,
/// 30 a second; walking takes a step every 4 ticks (7.5 pixels a second). Nothing here draws.
/// </summary>
public sealed class World
{
    public const int H = 59, Splat = 20, Bricks = 12, FuseTicks = 90, BrollyOpens = 4, FirstRelease = 20, ShrugSteps = 3;

    public readonly Level Level;
    public readonly int W;
    public readonly Cell[] T;
    public readonly List<Walker> Walkers = new();
    public readonly List<Fx> Fx = new();
    public readonly int[] Charges;
    public int Tick, Released, Home, Lost;
    private int ids, nextRelease = FirstRelease;
    private readonly Random rng;

    /// <summary>Set to finish the level now (the END tile, the time limit).</summary>
    public bool Ended;

    public World(Level level, int seed = 1)
    {
        Level = level;
        W = level.Width;
        T = new Cell[W * H];
        rng = new Random(seed);
        Charges = level.Jobs.ToArray();
        level.Shape(new Shaper(this));
        for (var y = 0; y < H; y++)
        {
            T[y * W] = Cell.Steel;
            T[y * W + W - 1] = Cell.Steel;
        }
        level.Setup?.Invoke(this);
    }

    public Cell At(int x, int y) => x < 0 || x >= W ? Cell.Steel : y < 0 || y >= H ? Cell.Air : T[y * W + x];
    public bool Solid(int x, int y) => At(x, y) is Cell.Dirt or Cell.Steel or Cell.Plank;
    private bool Lava(int x, int y) => At(x, y) == Cell.Lava;

    internal void Set(int x, int y, Cell c)
    {
        if (x >= 0 && x < W && y >= 0 && y < H) T[y * W + x] = c;
    }

    private bool Clear(int x, int y)
    {
        if (x <= 0 || x >= W - 1 || At(x, y) is not (Cell.Dirt or Cell.Plank)) return false;
        T[y * W + x] = Cell.Air;
        return true;
    }

    public bool AllReleased => Released >= Level.Count;
    public bool Over => Ended || AllReleased && !Walkers.Any(w => w.Active);
    public bool Won => Home >= Level.Need;
    public int Out => Walkers.Count(w => w.Active);

    /// <summary>Everyone left is standing as a blocker, so nobody else can get home.</summary>
    public bool OnlyBlockersLeft => AllReleased && Walkers.Any(w => w.Active) && Walkers.Where(w => w.Active).All(w => w.Act == Act.Block);

    public Walker Spawn(int x, int y, int dir, Act act = Act.Fall)
    {
        var w = new Walker { Id = ids++, X = x, Y = y, Dir = dir, Act = act, Phase = ids % 4 };
        Walkers.Add(w);
        return w;
    }

    public void Step()
    {
        if (Over) return;
        Tick++;
        if (!AllReleased && Tick >= nextRelease)
        {
            var h = Level.Hatches[Released % Level.Hatches.Length];
            Spawn(h.X, h.Y + 3, h.Dir);
            Released++;
            nextRelease = Tick + Level.Rate;
        }
        foreach (var w in Walkers)
        {
            if (!w.Active) continue;
            Update(w);
            if (w.Spark > 0) w.Spark--;
            if (w.Refused > 0) w.Refused--;
        }
        for (var i = Fx.Count - 1; i >= 0; i--)
        {
            var f = Fx[i];
            if (--f.Life <= 0) { Fx.RemoveAt(i); continue; }
            if (f.Ring) continue;
            f.X += f.VX;
            f.Y += f.VY;
            f.VY += 0.08f;
        }
    }

    // ---------- Walker rules ----------

    private void Update(Walker w)
    {
        if (w.Fuse > 0 && --w.Fuse == 0) { Explode(w); return; }
        if (Lava(w.X, w.Y) || Lava(w.X, w.Y - 1)) { Kill(w, burn: true); return; }
        var (ex, ey) = Level.Exit;
        if (w.Act != Act.Climb && Math.Abs(w.X - ex) <= 1 && Math.Abs(w.Y - ey) <= 2)
        {
            w.Home = true;
            Home++;
            Burst(ex, ey - 5, Color.FromArgb(125, 255, 160), 6, 0.5f);
            return;
        }
        var t = Tick + w.Phase;
        switch (w.Act)
        {
            case Act.Fall:
                if (t % (w.Brolly && w.Fall > BrollyOpens ? 6 : 2) != 0) return;
                if (Solid(w.X, w.Y + 1))
                {
                    if (w.Fall > Splat && !w.Brolly) { Kill(w); return; }
                    w.Act = Act.Walk;
                    return;
                }
                w.Y++;
                w.Fall++;
                if (w.Y >= H - 1) Kill(w, quiet: true);
                return;
            case Act.Walk:
                if (t % 4 == 0) Walk(w);
                return;
            case Act.Block:
                if (!Solid(w.X, w.Y + 1)) Drop(w);
                return;
            case Act.Climb:
                if (t % 6 != 0) return;
                if (!Solid(w.X + w.Dir, w.Y)) { w.Act = Act.Walk; return; }
                if (Solid(w.X, w.Y - 3)) { w.Dir = -w.Dir; Drop(w); return; }
                w.Y--;
                if (!Solid(w.X + w.Dir, w.Y)) { w.X += w.Dir; w.Act = Act.Walk; }
                return;
            case Act.Dig:
                if (t % 8 != 0) return;
                if (!Solid(w.X, w.Y + 1)) { Drop(w); return; }
                if (At(w.X, w.Y + 1) == Cell.Steel) { w.Act = Act.Walk; return; }
                for (var i = -1; i <= 1; i++) Clear(w.X + i, w.Y + 1);
                w.Y++;
                w.Spark = 4;
                if (w.Y >= H - 1) Kill(w, quiet: true);
                return;
            case Act.Ram:
            {
                if (t % 6 != 0) return;
                if (!Solid(w.X, w.Y + 1)) { Drop(w); return; }
                var any = false;
                for (var c = 1; c <= 4 && !any; c++)
                for (var r = 0; r < 3; r++)
                    if (Solid(w.X + w.Dir * c, w.Y - r)) any = true;
                if (!any) { w.Act = Act.Walk; return; }
                var nx = w.X + w.Dir;
                for (var r = 0; r < 3; r++)
                    if (At(nx, w.Y - r) == Cell.Steel) { w.Act = Act.Walk; w.Dir = -w.Dir; return; }
                for (var r = 0; r < 3; r++) Clear(nx, w.Y - r);
                w.X = nx;
                w.Spark = 4;
                return;
            }
            case Act.Stair:
            {
                if (t % 10 != 0) return;
                // Out of planks: shrug for a moment on the top step (time to hand over another stair).
                if (w.Bricks <= 0) { if (--w.Bricks <= -ShrugSteps) w.Act = Act.Walk; return; }
                var nx = w.X + w.Dir;
                if (Solid(nx, w.Y - 1) || Solid(nx, w.Y - 2) || Solid(nx, w.Y - 3)) { w.Dir = -w.Dir; w.Act = Act.Walk; return; }
                if (Solid(nx, w.Y)) { w.Act = Act.Walk; return; }
                Set(nx, w.Y, Cell.Plank);
                w.X = nx;
                w.Y--;
                w.Bricks--;
                return;
            }
        }
    }

    private static void Drop(Walker w)
    {
        w.Act = Act.Fall;
        w.Fall = 0;
    }

    private bool BlockerAt(int x, int y, Walker me) =>
        Walkers.Any(b => b != me && b.Active && b.Act == Act.Block && b.X == x && Math.Abs(b.Y - y) <= 3);

    private void Walk(Walker w)
    {
        if (!Solid(w.X, w.Y + 1)) { Drop(w); return; }
        var nx = w.X + w.Dir;
        if (BlockerAt(nx, w.Y, w)) { w.Dir = -w.Dir; return; }
        var k = -1;
        for (var s = 0; s <= 2; s++)
            if (!Solid(nx, w.Y - s)) { k = s; break; }
        if (k >= 0 && !Solid(nx, w.Y - k - 1) && !Solid(nx, w.Y - k - 2))
        {
            w.X = nx;
            w.Y -= k;
            w.Step++;
            if (Solid(w.X, w.Y + 1)) return;
            var d = 0;
            while (d < 3 && !Solid(w.X, w.Y + 1 + d)) d++;
            if (d < 3) w.Y += d;
            else Drop(w);
        }
        else if (k < 0 && w.Climber) w.Act = Act.Climb;
        else w.Dir = -w.Dir;
    }

    private void Kill(Walker w, bool burn = false, bool quiet = false)
    {
        w.Alive = false;
        Lost++;
        if (!quiet) Burst(w.X, w.Y - 1, burn ? Color.FromArgb(255, 176, 0) : Color.FromArgb(255, 59, 48), 10, 0.7f);
    }

    private void Explode(Walker w)
    {
        int cx = w.X, cy = w.Y - 1;
        for (var j = -4; j <= 4; j++)
        for (var i = -4; i <= 4; i++)
        {
            if (i * i + j * j > 17) continue;
            if (Clear(cx + i, cy + j) && rng.NextDouble() < 0.35)
                Add(new Fx { X = cx + i, Y = cy + j, VX = i * 0.15f, VY = j * 0.15f - 0.5f, C = Color.FromArgb(134, 83, 42), Life = 20, Max = 20 });
        }
        Add(new Fx { Ring = true, X = cx, Y = cy, Life = 10, Max = 10, C = Color.FromArgb(255, 225, 77) });
        w.Alive = false;
        Lost++;
    }

    private void Burst(int x, int y, Color c, int n, float speed)
    {
        for (var i = 0; i < n; i++)
        {
            var a = rng.NextDouble() * Math.PI * 2;
            var s = (0.3 + rng.NextDouble()) * speed;
            var life = 14 + rng.Next(16);
            Add(new Fx { X = x, Y = y, VX = (float)(Math.Cos(a) * s), VY = (float)(Math.Sin(a) * s) - 0.4f, C = c, Life = life, Max = life });
        }
    }

    private void Add(Fx f)
    {
        if (Fx.Count < 300) Fx.Add(f);
    }

    // ---------- Jobs ----------

    /// <summary>Whether <paramref name="w"/> can take <paramref name="job"/> now, ignoring how many are left.</summary>
    public bool Can(Walker w, Job job)
    {
        if (!w.Active) return false;
        switch (job)
        {
            case Job.Brolly: return !w.Brolly;
            case Job.Climb: return !w.Climber;
            case Job.Pop: return w.Fuse == 0;
        }
        if (w.Act is not (Act.Walk or Act.Dig or Act.Ram or Act.Stair)) return false;
        if (w.Act == ActFor(job) && !(job == Job.Stair && w.Bricks <= 0)) return false;
        return Solid(w.X, w.Y + 1);
    }

    private static Act ActFor(Job job) => job switch
    {
        Job.Block => Act.Block,
        Job.Dig => Act.Dig,
        Job.Ram => Act.Ram,
        _ => Act.Stair,
    };

    /// <summary>Gives the job if one is left and the walker can take it; uses up one.</summary>
    public bool Give(Walker w, Job job)
    {
        if (Charges[(int)job] <= 0 || !Can(w, job)) return false;
        Charges[(int)job]--;
        switch (job)
        {
            case Job.Brolly: w.Brolly = true; break;
            case Job.Climb: w.Climber = true; break;
            case Job.Pop: w.Fuse = FuseTicks; break;
            default:
                w.Act = ActFor(job);
                if (job == Job.Stair) w.Bricks = Bricks;
                break;
        }
        return true;
    }

    public Walker? Find(int id) => id < 0 ? null : Walkers.FirstOrDefault(w => w.Id == id);
}

/// <summary>Draws a level's terrain while it's built.</summary>
public sealed class Shaper
{
    private readonly World world;

    public Shaper(World world) => this.world = world;

    public int W => world.W;

    /// <summary>Fills the rectangle with its top-left corner at (x, y).</summary>
    public void Fill(int x, int y, int w, int h, Cell c)
    {
        for (var j = y; j < y + h; j++)
        for (var i = x; i < x + w; i++)
            world.Set(i, j, c);
    }

    /// <summary>Ground whose top row is <paramref name="top"/>, down to the bottom row but one (which stays open).</summary>
    public void Ground(int x, int w, int top, Cell c = Cell.Dirt) => Fill(x, top, w, World.H - 1 - top, c);
}
