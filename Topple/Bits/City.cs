namespace Topple.Bits;

public enum Ev { Crack, Break, Topple, Smash, Land, Crumble, Kill, Hurt, Blackout, Roar, EnemyShot, Swing, Jump, Grab, Climb, Stomp, Touchdown, Clear, Dawn, Down, NextBlock, Slam, Shudder }

/// <summary>Something that happened this tick, for the view's effects and sounds.</summary>
public readonly record struct CityEvent(Ev Kind, float X, float Y, int Value = 0, int Hue = 0);

/// <summary>The controls for one tick. Punch, Jump and Roar are presses, not holds.</summary>
public struct CityInput
{
    public int Dx, Dy;
    public bool Punch, Jump, Roar;
}

/// <summary>
/// A tower: a stack of 4×4 blocks, row 0 at the street. Each block has 2 hit points (whole, cracked,
/// gone) and one window, lit while the tower has power. The transformer sits on the roof above column Tr.
/// </summary>
public sealed class Tower
{
    public int X, W, Hue, Tr;
    public bool Powered = true;
    public List<int[]> Cells = new();
    public int Cols => W / City.B;
    public int Rows => Cells.Count;
    public int Intact { get { var n = 0; foreach (var row in Cells) foreach (var v in row) if (v > 0) n++; return n; } }

    /// <summary>The y of the top of column k's highest block, or null when the column is empty.</summary>
    public int? Top(int k)
    {
        for (var r = Cells.Count - 1; r >= 0; r--)
            if (Cells[r][k] > 0) return City.Base - (r + 1) * City.B;
        return null;
    }

    public bool HasTransformer => Powered && Cells.Count > 0 && Cells[^1][Tr] > 0;
}

public sealed class SlabCell
{
    public float Dx, Dy;
    public int Hp;
    public bool Window;
    public bool Gone;
}

/// <summary>The top of a tower that has lost a whole floor, pivoting on its bottom corner as it falls.</summary>
public sealed class Slab
{
    public Tower From = null!;
    public float Px, Py, A, Av = 0.004f;
    public int Dir, Chain, Hue;
    public List<SlabCell> Cells = new();
    public readonly HashSet<Tower> Struck = new();
    public bool Dead;

    /// <summary>Where a point of the slab, relative to the pivot, is now.</summary>
    public (float X, float Y) At(float dx, float dy)
    {
        var a = A * Dir;
        float c = MathF.Cos(a), s = MathF.Sin(a);
        return (Px + dx * c - dy * s, Py + dx * s + dy * c);
    }
}

public enum UnitKind { Tank, Heli, Gunner }

public sealed class Unit
{
    public UnitKind Kind;
    public float X, Y, Ph;
    public int D, Fire;
    public bool Lit, Dead;
    public Tower? Tower;
    public int R, K;
}

public sealed class Shot
{
    public float X, Y, Vx, Vy;
    public int Damage;
    public UnitKind From;
    public bool Dead;
}

public sealed class Ring
{
    public float X, Y, R;
    public bool Cracked;
}

public enum ApeState { Ground, Air, Climb }

/// <summary>Ridgeback. X, Y is the top-left of its 7×10 body; the sprite overhangs it a little.</summary>
public sealed class Ape
{
    public const int W = 7, H = 10;
    public float X, Y, Vx, Vy, Glow = City.MaxGlow, WalkF, ClimbF;
    public int Face = 1, PunchT, HurtT, RoarCd, RoarT, Wx;
    public ApeState State = ApeState.Ground;
    public (float X, float Y) PunchAt;
    public float Cx => X + 3.5f;
    public float Cy => Y + 5f;
}

/// <summary>
/// One run of Topple, a tick at a time (60 a second), with no drawing. A city block of towers stands on
/// a street; Ridgeback climbs and punches them. Clearing a whole floor of a tower makes everything above
/// it topple, pivoting away from the punch, smashing what it sweeps through, which can cut a floor out of
/// the next tower and topple that too (a chain). A tower down to 30% crumbles. Tanks, searchlight
/// helicopters and window gunners shoot back; hits dim the gorilla's silver back (its glow, its health)
/// and rooftop transformers restore it. Flatten the block before dawn to get the next, taller one.
/// </summary>
public sealed class City
{
    public const int TicksPerSecond = 60, Base = 58, Ground = 60, B = 4, Hug = 4;
    public const float MaxGlow = 100;
    public const int ClearTicks = 240;

    private static readonly (int X, int W)[][] Layouts =
    {
        new[] { (8, 12), (28, 8), (44, 12) },
        new[] { (10, 8), (26, 12), (46, 12) },
        new[] { (4, 8), (20, 8), (36, 8), (52, 8) },
        new[] { (8, 8), (24, 12), (44, 8) },
    };
    private static readonly float[] Starts = { 0, 1, 13, 0 };

    private readonly Random rng;
    private List<CityEvent> ev = new();

    public readonly List<Tower> Towers = new();
    public readonly List<Slab> Slabs = new();
    public readonly List<Unit> Units = new();
    public readonly List<Shot> Shots = new();
    public readonly List<Ring> Rings = new();
    public readonly Ape Ape = new();

    public int Block, Tick, BlockTick, NightLeft, NightMax, Score, BestChain, ClearIn;
    public int Kills, Topples, Crumbles, Blackouts, Hits, Punches;
    public readonly Dictionary<string, int> HitBy = new();
    public bool Over, Dawned;
    public bool Clearing => ClearIn > 0;

    public City(int seed)
    {
        rng = new Random(seed);
        StartBlock(1);
    }

    private float Rnd(float a, float b) => a + (float)rng.NextDouble() * (b - a);

    /// <summary>How far through the night we are, 0 at dusk and 1 at sunrise.</summary>
    public float NightDone => 1 - Math.Max(0, NightLeft) / (float)NightMax;

    public void StartBlock(int n)
    {
        Block = n;
        BlockTick = 0;
        Towers.Clear(); Slabs.Clear(); Units.Clear(); Shots.Clear(); Rings.Clear();
        var li = n == 1 ? 0 : rng.Next(Layouts.Length);
        var lay = Layouts[li];
        for (var i = 0; i < lay.Length; i++)
        {
            var (x, w) = lay[i];
            var rows = Math.Min(10, rng.Next(6, 10) + (n - 1) / 2 + (w == 8 ? 1 : 0));
            var t = new Tower { X = x, W = w, Hue = (i + n) % 4 };
            // The street-level floor is the foundation: three hits a block, so the biggest cut is the hardest.
            for (var r = 0; r < rows; r++) t.Cells.Add(Enumerable.Repeat(r == 0 ? 3 : 2, w / B).ToArray());
            t.Tr = rng.Next(t.Cols);
            Towers.Add(t);
        }
        NightMax = NightLeft = Math.Max(90, 150 - (n - 1) * 15) * TicksPerSecond;
        var a = Ape;
        a.X = Starts[li]; a.Y = Ground - Ape.H; a.Vx = a.Vy = 0; a.State = ApeState.Ground; a.Face = 1;
        a.PunchT = a.RoarCd = a.RoarT = 0;
        a.HurtT = 60;
    }

    // ---------- The city's shape ----------

    public Tower? TowerAt(float x)
    {
        foreach (var t in Towers) if (x >= t.X && x < t.X + t.W) return t;
        return null;
    }

    /// <summary>The highest solid point of column x: a tower's top block, or the street.</summary>
    public int ColTop(float x)
    {
        var t = TowerAt(MathF.Floor(x));
        if (t == null) return Ground;
        return t.Top((int)((MathF.Floor(x) - t.X) / B)) ?? Ground;
    }

    public (Tower T, int R, int K)? CellAt(float x, float y)
    {
        foreach (var t in Towers)
            if (x >= t.X && x < t.X + t.W && y < Base && y >= Base - t.Rows * B)
            {
                int r = (int)((Base - 1 - y) / B), k = (int)((x - t.X) / B);
                if (r >= 0 && r < t.Rows && k >= 0 && k < t.Cols) return (t, r, k);
            }
        return null;
    }

    public int IntactLeft => Towers.Sum(t => t.Intact);

    // ---------- Damage ----------

    private bool HitCell(Tower t, int r, int k, int dir, int chain = 1)
    {
        if (r >= t.Rows || t.Cells[r][k] <= 0) return false;
        t.Cells[r][k]--;
        float x = t.X + k * B + 2, y = Base - r * B - 2;
        if (t.Cells[r][k] > 0) ev.Add(new(Ev.Crack, x, y, 0, t.Hue));
        else
        {
            Score += 10 * chain;
            ev.Add(new(Ev.Break, x, y, chain, t.Hue));
            if (r == t.Rows - 1 && k == t.Tr && t.Powered) Blackout(t);
        }
        Check(t, dir, chain);
        return true;
    }

    private void Blackout(Tower t)
    {
        t.Powered = false;
        Ape.Glow = Math.Min(MaxGlow, Ape.Glow + 30);
        Score += 100;
        Blackouts++;
        ev.Add(new(Ev.Blackout, t.X + t.Tr * B + 2, Base - t.Rows * B - 2, 0, t.Hue));
    }

    /// <summary>After damage: a floor with nothing left makes the rest fall; a tower at 30% crumbles.</summary>
    private void Check(Tower t, int dir, int chain)
    {
        var rows = t.Rows;
        for (var r = 0; r < rows - 1; r++)
        {
            if (t.Cells[r].Any(v => v > 0)) continue;
            var above = false;
            for (var rr = r + 1; rr < rows && !above; rr++) above = t.Cells[rr].Any(v => v > 0);
            if (!above) break;
            var s = new Slab { From = t, Dir = dir, Chain = chain, Hue = t.Hue, Px = dir > 0 ? t.X + t.W : t.X, Py = Base - (r + 1) * B };
            for (var rr = r + 1; rr < rows; rr++)
            for (var k = 0; k < t.Cols; k++)
            {
                if (t.Cells[rr][k] > 0)
                    s.Cells.Add(new SlabCell { Dx = t.X + k * B - s.Px, Dy = Base - (rr + 1) * B - s.Py, Hp = t.Cells[rr][k], Window = t.Powered });
                t.Cells[rr][k] = 0;
            }
            t.Cells.RemoveRange(r + 1, rows - r - 1);
            Slabs.Add(s);
            Topples++;
            ev.Add(new(Ev.Topple, s.Px, s.Py, chain, t.Hue));
            return;
        }
        var intact = t.Intact;
        if (intact > 0 && intact <= t.Rows * t.Cols * 0.3f)
        {
            for (var r = 0; r < t.Rows; r++)
            for (var k = 0; k < t.Cols; k++)
            {
                if (t.Cells[r][k] <= 0) continue;
                t.Cells[r][k] = 0;
                Score += 10 * chain;
                ev.Add(new(Ev.Break, t.X + k * B + 2, Base - r * B - 2, chain, t.Hue));
            }
            Crumbles++;
            ev.Add(new(Ev.Crumble, t.X + t.W / 2f, Base - 4, chain, t.Hue));
        }
    }

    private void Kill(Unit u, int chain = 1)
    {
        if (u.Dead) return;
        u.Dead = true;
        Kills++;
        var pts = u.Kind switch { UnitKind.Heli => 150, UnitKind.Tank => 100, _ => 50 };
        Score += pts * chain;
        ev.Add(new(Ev.Kill, u.X, u.Y, (int)u.Kind));
    }

    private void Hurt(float dmg, string by)
    {
        var a = Ape;
        if (a.HurtT > 0 || Over) return;
        a.Glow -= dmg;
        a.HurtT = dmg >= 20 ? 60 : 20;
        Hits++;
        HitBy[by] = HitBy.GetValueOrDefault(by) + 1;
        ev.Add(new(Ev.Hurt, a.Cx, a.Cy, (int)dmg));
    }

    private void Fire(float x, float y, float sp, int dmg, UnitKind from)
    {
        var ang = MathF.Atan2(Ape.Cy - y, Ape.Cx - x);
        Shots.Add(new Shot { X = x, Y = y, Vx = MathF.Cos(ang) * sp, Vy = MathF.Sin(ang) * sp, Damage = dmg, From = from });
        ev.Add(new(Ev.EnemyShot, x, y, (int)from));
    }

    // ---------- The tick ----------

    public void Step(CityInput input, List<CityEvent> events)
    {
        ev = events;
        Tick++;
        if (Over) return;
        if (ClearIn > 0)
        {
            if (--ClearIn == 0)
            {
                StartBlock(Block + 1);
                ev.Add(new(Ev.NextBlock, 32, 32, Block));
            }
            return;
        }
        BlockTick++;
        NightLeft--;
        var a = Ape;
        if (a.HurtT > 0) a.HurtT--;
        if (a.RoarCd > 0) a.RoarCd--;
        if (a.RoarT > 0) a.RoarT--;

        Move(input);
        Punch(input);
        Roar(input);
        Spawn();
        UpdateUnits();
        UpdateShots();
        foreach (var s in Slabs.ToArray()) UpdateSlab(s);
        Slabs.RemoveAll(s => s.Dead);

        if (IntactLeft == 0 && Slabs.Count == 0)
        {
            var bonus = NightLeft / TicksPerSecond * 20;
            Score += bonus;
            a.Glow = Math.Min(MaxGlow, a.Glow + 25);
            ClearIn = ClearTicks;
            Units.Clear(); Shots.Clear();
            ev.Add(new(Ev.Clear, 32, 32, bonus));
        }
        else if (a.Glow <= 0)
        {
            a.Glow = 0;
            Over = true;
            ev.Add(new(Ev.Down, a.Cx, a.Cy));
        }
        else if (NightLeft <= 0)
        {
            Over = Dawned = true;
            ev.Add(new(Ev.Dawn, 32, 40));
        }
    }

    private void Move(CityInput input)
    {
        var a = Ape;
        if (a.State == ApeState.Climb)
        {
            var wt = ColTop(a.Wx);
            void Detach() => a.X = a.Face > 0 ? a.Wx - Ape.W : a.Wx + 1;
            var oy = a.Y;
            if (input.Dy < 0) a.Y -= 0.55f;
            if (input.Dy > 0) a.Y += 0.55f;
            var before = (int)(a.ClimbF / 3);
            a.ClimbF += MathF.Abs(a.Y - oy);
            if ((int)(a.ClimbF / 3) != before) ev.Add(new(Ev.Climb, a.Cx, a.Cy));
            if (input.Dx == -a.Face) { Detach(); a.State = ApeState.Air; a.Vx = -a.Face * 0.6f; a.Vy = -0.5f; }
            else if (wt >= a.Y + Ape.H) { Detach(); a.State = ApeState.Air; }
            else if (a.Y + Ape.H <= wt + 1.5f)
            {
                a.Y = wt - Ape.H;
                a.X = a.Face > 0 ? a.Wx : a.Wx - Ape.W + 1;
                a.State = ApeState.Ground;
                ev.Add(new(Ev.Touchdown, a.Cx, a.Y + Ape.H));
            }
            else if (input.Jump)
            {
                Detach(); a.State = ApeState.Air; a.Vy = -2; a.Vx = -a.Face; a.Face = -a.Face;
                ev.Add(new(Ev.Jump, a.Cx, a.Cy));
            }
            if (a.State == ApeState.Climb && a.Y + Ape.H >= Ground)
            {
                a.Y = Ground - Ape.H;
                if (input.Dy > 0) { Detach(); a.State = ApeState.Ground; }
            }
            return;
        }

        var want = input.Dx * 0.7f;
        a.Vx = want != 0 ? want : a.State == ApeState.Air ? a.Vx * 0.97f : 0;
        if (input.Dx != 0) a.Face = input.Dx;
        if (a.State == ApeState.Ground && input.Jump)
        {
            a.Vy = -2.7f;
            a.State = ApeState.Air;
            ev.Add(new(Ev.Jump, a.Cx, a.Cy));
        }
        var nx = Math.Clamp(a.X + a.Vx, 0, 64 - Ape.W);
        var feet = a.Y + Ape.H;
        int? wall = null;
        for (var x = (int)MathF.Floor(nx); x < nx + Ape.W; x++)
        {
            if (ColTop(x) < feet - 2 && (wall == null || (a.Vx > 0 ? x < wall : x > wall))) wall = x;
        }
        if (wall is int w)
        {
            if (a.Vx != 0)
            {
                a.Face = MathF.Sign(a.Vx) > 0 ? 1 : -1;
                if (a.State != ApeState.Air || a.Vy > -1)
                {
                    a.Wx = w;
                    a.X = a.Face > 0 ? w - Ape.W + Hug : w + 1 - Hug;
                    a.State = ApeState.Climb;
                    a.Vy = 0;
                    a.ClimbF = 0;
                    ev.Add(new(Ev.Grab, a.Cx, a.Cy));
                    return;
                }
                a.X = a.Face > 0 ? w - Ape.W : w + 1;
            }
        }
        else a.X = nx;
        if (a.State == ApeState.Ground) a.WalkF += MathF.Abs(a.Vx);

        var sup = Ground;
        for (var x = (int)MathF.Floor(a.X); x < a.X + Ape.W; x++) sup = Math.Min(sup, ColTop(x));
        if (a.State == ApeState.Ground && a.Y + Ape.H < sup - 0.5f) a.State = ApeState.Air;
        if (a.State == ApeState.Air)
        {
            a.Vy = MathF.Min(3, a.Vy + 0.16f);
            a.Y += a.Vy;
            if (a.Vy >= 0 && a.Y + Ape.H >= sup)
            {
                var hard = a.Vy;
                a.Y = sup - Ape.H;
                a.Vy = 0;
                a.State = ApeState.Ground;
                ev.Add(new(Ev.Land, a.Cx, a.Y + Ape.H, (int)(hard * 10)));
                if (sup == Ground)
                    foreach (var u in Units)
                        if (!u.Dead && u.Kind == UnitKind.Tank && u.X > a.X - 2 && u.X < a.X + Ape.W + 2)
                        {
                            Kill(u);
                            ev.Add(new(Ev.Stomp, u.X, u.Y));
                        }
            }
        }
        else a.Y = sup - Ape.H;
    }

    private void Punch(CityInput input)
    {
        var a = Ape;
        if (input.Punch && a.PunchT <= 0)
        {
            a.PunchT = 12;
            Punches++;
            ev.Add(new(Ev.Swing, a.Cx, a.Cy));
        }
        if (a.PunchT <= 0) return;
        a.PunchT--;
        if (a.PunchT != 8) return;

        float hx, hy;
        int dx = a.Face, dy = 0;
        if (input.Dy < 0 && a.State != ApeState.Climb) { hx = a.X + 3; hy = a.Y - 2; dx = 0; dy = -1; }
        else if (input.Dy > 0 && a.State == ApeState.Ground) { hx = a.X + 3; hy = a.Y + Ape.H + 1; dx = 0; dy = 1; }
        else if (a.State == ApeState.Climb) { hx = a.Face > 0 ? a.Wx + 1 : a.Wx - 1; hy = a.Y + 4; }
        else { hx = a.Face > 0 ? a.X + Ape.W + 1 : a.X - 2; hy = a.Y + 5; }
        a.PunchAt = (hx, hy);

        foreach (var t in Towers)
        {
            if (!t.HasTransformer) continue;
            var tt = t.Top(t.Tr);
            if (tt is int top && MathF.Abs(hx - (t.X + t.Tr * B + 1.5f)) < 4 && MathF.Abs(hy - (top - 1.5f)) < 5) Blackout(t);
        }
        // Tunnel: the first block still standing along the punch, up to 12 px in.
        for (var i = 0; i < 12; i += 2)
        {
            var c = CellAt(hx + dx * i, hy + dy * i);
            if (c is var (t, r, k) && t.Cells[r][k] > 0)
            {
                HitCell(t, r, k, dx != 0 ? dx : a.Face);
                break;
            }
        }
        foreach (var u in Units)
            if (!u.Dead && MathF.Abs(u.X - (hx + dx * 2)) < 6 && MathF.Abs(u.Y - (hy + dy * 2)) < 7) Kill(u);
    }

    private void Roar(CityInput input)
    {
        var a = Ape;
        if (input.Roar && a.RoarCd <= 0 && a.Glow > 15)
        {
            a.Glow -= 15;
            a.RoarCd = 120;
            a.RoarT = 40;
            Rings.Add(new Ring { X = a.Cx, Y = a.Y + 4, R = 2 });
            ev.Add(new(Ev.Roar, a.Cx, a.Cy));
        }
        foreach (var g in Rings)
        {
            g.R += 0.8f;
            foreach (var u in Units) if (!u.Dead && Dist(u.X, u.Y, g.X, g.Y) < g.R) Kill(u);
            foreach (var s in Shots) if (Dist(s.X, s.Y, g.X, g.Y) < g.R) s.Dead = true;
            if (g.R > 14 && !g.Cracked)
            {
                g.Cracked = true;
                var seen = new HashSet<(Tower, int, int)>();
                for (var ang = 0f; ang < 6.28f; ang += 0.2f)
                    if (CellAt(g.X + MathF.Cos(ang) * 12, g.Y + MathF.Sin(ang) * 12) is var (t, r, k) && seen.Add((t, r, k)))
                        HitCell(t, r, k, a.Face);
            }
        }
        Rings.RemoveAll(g => g.R >= 16);
    }

    private static float Dist(float x0, float y0, float x1, float y1) => MathF.Sqrt((x0 - x1) * (x0 - x1) + (y0 - y1) * (y0 - y1));

    /// <summary>How hard the army pushes: rises through the night and with each block.</summary>
    public float Level => 1 + BlockTick / 3600f + (Block - 1) * 0.5f;

    private void Spawn()
    {
        var lvl = Level;
        var t = BlockTick;
        if (t % Math.Max(150, (int)MathF.Round(480 / lvl)) == 0 && Units.Count(u => u.Kind == UnitKind.Tank) < (int)(lvl + 0.5f))
        {
            var d = rng.NextDouble() < 0.5 ? 1 : -1;
            Units.Add(new Unit { Kind = UnitKind.Tank, X = d > 0 ? -4 : 68, Y = 58, D = d, Fire = (int)Rnd(60, 140) });
        }
        if (t > 300 && t % Math.Max(300, (int)MathF.Round(900 / lvl)) == 0 && Units.Count(u => u.Kind == UnitKind.Heli) < (int)lvl)
        {
            var d = rng.NextDouble() < 0.5 ? 1 : -1;
            Units.Add(new Unit { Kind = UnitKind.Heli, X = d > 0 ? -6 : 70, Y = Rnd(9, 16), D = d, Fire = 120, Ph = Rnd(0, 6) });
        }
        if (t % Math.Max(90, (int)MathF.Round(300 / lvl)) == 0)
        {
            var lit = new List<(Tower, int, int)>();
            foreach (var tw in Towers)
                if (tw.Powered)
                    for (var r = 0; r < tw.Rows; r++)
                    for (var k = 0; k < tw.Cols; k++)
                        if (tw.Cells[r][k] == 2) lit.Add((tw, r, k));
            if (lit.Count > 0)
            {
                var (tw, r, k) = lit[rng.Next(lit.Count)];
                Units.Add(new Unit { Kind = UnitKind.Gunner, Tower = tw, R = r, K = k, X = tw.X + k * B + 2, Y = Base - r * B - 2, Fire = 45 });
            }
        }
    }

    private void UpdateUnits()
    {
        var a = Ape;
        float mx = a.Cx, my = a.Y + 4;
        var lvl = Level;
        foreach (var u in Units)
        {
            if (u.Dead) continue;
            switch (u.Kind)
            {
                case UnitKind.Tank:
                    if (MathF.Abs(u.X - mx) > 14 || u.Fire < 30) u.X += u.D * 0.25f;
                    u.D = mx > u.X ? 1 : -1;
                    if (--u.Fire <= 0)
                    {
                        Fire(u.X + u.D * 2, u.Y - 3, 1.1f, 6, UnitKind.Tank);
                        u.Fire = (int)(Rnd(110, 180) / MathF.Min(2, lvl * 0.8f));
                    }
                    break;
                case UnitKind.Heli:
                    u.Ph += 0.03f;
                    var tx = mx + MathF.Sin(u.Ph) * 14;
                    u.X += MathF.Sign(tx - u.X) * 0.35f;
                    u.Y += MathF.Sin(u.Ph * 2) * 0.05f;
                    u.Lit = MathF.Abs(mx - u.X) < 6;
                    if (--u.Fire <= 0)
                    {
                        Fire(u.X, u.Y + 2, 1.3f, 5, UnitKind.Heli);
                        u.Fire = u.Lit ? 45 : 110;
                    }
                    break;
                case UnitKind.Gunner:
                    var t = u.Tower!;
                    if (!t.Powered || u.R >= t.Rows || t.Cells[u.R][u.K] != 2) { u.Dead = true; break; }
                    if (--u.Fire <= 0)
                    {
                        Fire(u.X, u.Y, 1f, 4, UnitKind.Gunner);
                        u.Dead = true;
                    }
                    break;
            }
        }
        Units.RemoveAll(u => u.Dead || u.X < -10 || u.X > 74);
    }

    private void UpdateShots()
    {
        var a = Ape;
        foreach (var s in Shots)
        {
            s.X += s.Vx;
            s.Y += s.Vy;
            if (s.X > a.X && s.X < a.X + Ape.W && s.Y > a.Y && s.Y < a.Y + Ape.H)
            {
                s.Dead = true;
                Hurt(s.Damage, s.From.ToString().ToLowerInvariant());
            }
            if (s.Y > Ground + 2 || s.X < -2 || s.X > 66 || s.Y < 0) s.Dead = true;
        }
        Shots.RemoveAll(s => s.Dead);
    }

    private void UpdateSlab(Slab s)
    {
        s.Av += 0.0025f;
        s.A += s.Av;
        var land = false;
        Tower? struck = null;
        var a = Ape;
        foreach (var c in s.Cells)
        {
            if (c.Gone) continue;
            var (x, y) = s.At(c.Dx + 2, c.Dy + 2);
            if (y >= Base - 1) land = true;
            if (CellAt(x, y) is var (t, r, k) && t != s.From && t.Cells[r][k] > 0)
            {
                // Each hit costs both blocks a point: a falling top cracks what it hits, breaks what was
                // already cracked, and is worn away as it goes. Weaken a floor first and the fall cuts it.
                t.Cells[r][k]--;
                if (t.Cells[r][k] == 0) Score += 10 * (s.Chain + 1);
                if (--c.Hp <= 0) c.Gone = true;
                struck = t;
                ev.Add(new(t.Cells[r][k] == 0 ? Ev.Smash : Ev.Crack, x, y, s.Chain + 1, t.Hue));
                if (s.Struck.Add(t))
                {
                    // The blow shakes the whole tower down to its foundation: every block of the street
                    // floor takes a point. A base that was already cracked gives way, and over it goes.
                    for (var kk = 0; kk < t.Cols; kk++)
                        if (t.Rows > 0 && t.Cells[0][kk] > 0)
                        {
                            t.Cells[0][kk]--;
                            ev.Add(new(t.Cells[0][kk] == 0 ? Ev.Smash : Ev.Crack, t.X + kk * B + 2, Base - 2, s.Chain + 1, t.Hue));
                        }
                    ev.Add(new(Ev.Shudder, t.X + t.W / 2f, Base - 2, s.Chain + 1, t.Hue));
                }
                continue;
            }
            foreach (var u in Units)
                if (!u.Dead && MathF.Abs(x - u.X) < 4 && MathF.Abs(y - u.Y) < 4) Kill(u, s.Chain);
            if (s.A > 0.35f && x > a.X && x < a.X + Ape.W && y > a.Y && y < a.Y + Ape.H) Hurt(20, "falling");
        }
        if (struck != null) Check(struck, s.Dir, s.Chain + 1);
        if (land || s.A > 1.5f || s.Cells.All(c => c.Gone))
        {
            var n = 0;
            foreach (var c in s.Cells)
            {
                if (c.Gone) continue;
                var (x, y) = s.At(c.Dx + 2, c.Dy + 2);
                Score += 10 * s.Chain;
                ev.Add(new(Ev.Break, x, MathF.Min(y, Base - 1), s.Chain, s.Hue));
                n++;
            }
            BestChain = Math.Max(BestChain, s.Chain);
            ev.Add(new(Ev.Slam, s.Px + s.Dir * 8, Base - 1, n, s.Chain));
            s.Dead = true;
        }
    }
}
