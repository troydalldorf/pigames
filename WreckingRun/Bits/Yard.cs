namespace WreckingRun.Bits;

/// <summary>
/// The rules of Wrecking Run: one 64×64 base, seen whole, stepped 60 times a second. Knock the radar
/// down to finish the raid. Everything standing can be broken.
/// </summary>
public sealed partial class Yard
{
    // ---------- Tuning ----------
    public const int N = 64, MaxArmour = 8, MaxFootHp = 2, MaxCharges = 3, StartSpares = 3, MaxSpares = 5;
    public const float DriveSpeed = 0.3f, RubbleSpeed = 0.19f, WalkSpeed = 0.24f, ShellSpeed = 1.15f, ShotSpeed = 1.5f, FoeShotSpeed = 0.55f;
    public const int CannonReload = 48, GunReload = 7, PistolReload = 12, ShellLife = 46, ShotLife = 26;
    public const int WobbleTicks = 45, FallTicks = 26, ChargeFuse = 100, LandTicks = 150, PartnerLandTicks = 420, DownTicks = 240;
    public const float ShellRadius = 2.6f, ChargeRadius = 6, FuelRadius = 8, AimHelp = 0.42f, GunRange = 34;
    public const int ShellDamage = 2, ChargeDamage = 6, FuelDamage = 12;

    /// <summary>
    /// How hard a raid is. The first is for finding out how things work: one turret, two troops, nobody
    /// covering the gate, slow trigger fingers. The third has every post manned; after that it only quickens.
    /// </summary>
    /// <param name="Pace">Stretches the time between a foe's shots; 1 is the standard.</param>
    /// <param name="TroopEvery">Ticks between troops leaving the barracks, at most <paramref name="TroopCap"/> at once.</param>
    /// <param name="ReinforceAfter">Ticks until troops come in from outside, so a raid can't be sat out.</param>
    /// <param name="Spread">How widely foes' shots scatter, in radians.</param>
    /// <param name="Mercy">Ticks a buggy can't be hurt again after a hit.</param>
    public readonly record struct Level((int X, int Y)[] Turrets, (int X, int Y)[] Troops, (int X, int Y)[] Tanks,
        float Pace, int FirstTroop, int TroopEvery, int TroopCap, int ReinforceAfter, bool GarageOpen,
        float Spread = 0.24f, int Mercy = 0);

    public static Level LevelOf(int raid)
    {
        if (raid == 0) return new(new[] { (40, 47) }, new[] { (30, 26), (33, 40) }, Array.Empty<(int, int)>(), 3.4f, 20 * 60, 480, 2, 300 * 60, false, 0.6f, 90);
        if (raid == 1) return new(new[] { (19, 22), (44, 20), (40, 47) }, new[] { (21, 34), (30, 26) }, Array.Empty<(int, int)>(), 1.35f, 8 * 60, 330, 5, 180 * 60, true, 0.36f, 30);
        var turrets = new List<(int, int)> { (19, 22), (19, 41), (44, 20), (40, 47) };
        if (raid >= 3) turrets.Add((61, 21));
        if (raid >= 5) turrets.Add((30, 22));
        return new(turrets.ToArray(), new[] { (20, 30), (21, 34), (30, 26) }, raid >= 4 ? new[] { (36, 41), (37, 21) } : new[] { (36, 41) },
            MathF.Max(0.55f, 1.1f - (raid - 2) * 0.1f), 120, Math.Max(90, 230 - (raid - 2) * 20), 7, 150 * 60, true);
    }
    public const int PrisonerCount = 4;

    public readonly Cell[] Grid = new Cell[N * N];
    public readonly float[] Hp = new float[N * N];
    private readonly byte[] owner = new byte[N * N];
    public readonly List<Building> Buildings = new();
    public readonly List<Foe> Foes = new();
    public readonly List<Round> Rounds = new();
    public readonly List<Fall> Falls = new();
    public readonly List<Charge> Charges = new();
    public readonly List<Prisoner> Prisoners = new();
    public readonly List<Pad> Pads = new();
    public readonly List<Crate> Crates = new();
    public readonly List<Fx> Events = new();
    private readonly List<(int X, int Y, int T, int By)> fuses = new();
    public readonly Driver[] Drivers = { new() { Id = 0 }, new() { Id = 1, FastGun = true } };

    private readonly Random rng;
    /// <summary>With one player, the computer drives the second buggy, and its losses cost no spares.</summary>
    public readonly bool Solo;
    public int Raid, RaidTicks, Spares = StartSpares, Score, Saved, Lost, Broken, Standing0;
    public bool Won, Over, Flipped;
    private int garageCool;
    private Level level;

    public Yard(bool solo, Random rng, int raid = 0)
    {
        Solo = solo;
        this.rng = rng;
        Load(raid);
    }

    public int Levelled => 100 * Broken / Math.Max(1, Standing0);
    public Building this[BuildingKind kind] => Buildings.First(b => b.Kind == kind);
    public Building? At(int x, int y) => Inside(x, y) && owner[y * N + x] is > 0 and var id ? Buildings[id - 1] : null;
    public static bool Inside(int x, int y) => (uint)x < N && (uint)y < N;
    public static bool Solid(Cell c) => c is not (Cell.Open or Cell.Rubble);
    public bool SolidAt(int x, int y) => !Inside(x, y) || Solid(Grid[y * N + x]);
    /// <summary>Raids alternate between the base and its mirror image; this maps a row of the plan to the panel.</summary>
    public int Row(int y, int h = 1) => Flipped ? N - y - h : y;
    private static int R(float v) => (int)MathF.Round(v);
    private void Ev(FxKind kind, float x, float y, int by = -1, float value = 0) => Events.Add(new Fx(kind, x, y, by, value));
    private bool Scoring(int by) => by >= 0 && !Over;
    private void Add(int points, int by) { if (Scoring(by)) Score += points; }

    // ---------- The base ----------

    public void Load(int raid)
    {
        Raid = raid;
        Flipped = raid % 2 == 1;
        RaidTicks = Saved = Lost = Broken = 0;
        Won = false;
        Array.Clear(Grid);
        Array.Clear(Hp);
        Array.Clear(owner);
        Buildings.Clear(); Foes.Clear(); Rounds.Clear(); Falls.Clear(); Charges.Clear(); Prisoners.Clear(); Pads.Clear(); Crates.Clear(); fuses.Clear(); Events.Clear();

        for (var y = 2; y < 62; y++)
        {
            var gate = y is >= 28 and <= 35;
            Fill(14, y, 2, 1, gate ? Cell.Gate : Cell.Fence, gate ? 3 : 4);
        }
        Build(BuildingKind.Barracks, 22, 5, 11, 10, 4, 6);
        Build(BuildingKind.Prison, 22, 47, 11, 10, 4, 6);
        Build(BuildingKind.Chimney, 36, 29, 6, 6, 6, 18);
        Build(BuildingKind.Radar, 48, 26, 12, 12, 24, 5);
        Build(BuildingKind.Garage, 44, 5, 12, 10, 5, 6);
        Fill(44, 40, 2, 8, Cell.Fence, 6);
        Fill(46, 46, 15, 2, Cell.Fence, 6);
        for (var i = 0; i < 3; i++) Fill(48 + i * 4, 41, 3, 3, Cell.Fuel, 1);
        foreach (var (x, y) in new[] { (4, 14), (9, 6), (6, 50), (10, 57), (24, 32), (25, 32), (24, 33), (38, 55), (39, 55), (39, 56), (58, 52) })
            Fill(x, y, 1, 1, Cell.Rock, 4);
        Standing0 = Grid.Count(Solid);

        level = LevelOf(raid);
        foreach (var (x, y) in level.Turrets) AddFoe(FoeKind.Turret, x, Row(y));
        foreach (var (x, y) in level.Troops) AddFoe(FoeKind.Troop, x, Row(y));
        foreach (var (x, y) in level.Tanks) AddFoe(FoeKind.Tank, x, Row(y));
        this[BuildingKind.Barracks].Cool = level.FirstTroop;
        garageCool = 25 * 60;

        foreach (var d in Drivers)
        {
            d.X = 6;
            d.Y = d.Id == 0 ? 38 : 26;
            d.Aim = 0;
            d.OnFoot = d.Out = false;
            d.Down = d.Cool = d.Hurt = 0;
            d.Armour = MaxArmour;
            d.Charges = MaxCharges;
            d.FootHp = MaxFootHp;
            d.Inv = 90;
        }
    }

    private void Fill(int x, int y, int w, int h, Cell c, float hp)
    {
        y = Row(y, h);
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++)
        {
            Grid[(y + j) * N + x + i] = c;
            Hp[(y + j) * N + x + i] = hp;
        }
    }

    private void Build(BuildingKind kind, int x, int y, int w, int h, int post, int reach)
    {
        y = Row(y, h);
        var b = new Building { Id = Buildings.Count + 1, Kind = kind, X = x, Y = y, W = w, H = h, PostMax = post, Reach = reach };
        Array.Fill(b.Posts, post);
        Buildings.Add(b);
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++)
        {
            int ex = Math.Min(i, w - 1 - i), ey = Math.Min(j, h - 1 - j), k = (y + j) * N + x + i;
            Grid[k] = ex < 2 && ey < 2 ? Cell.Post : ex < 1 || ey < 1 ? Cell.Wall : Cell.Roof;
            Hp[k] = 3;
            owner[k] = (byte)b.Id;
        }
    }

    public Foe AddFoe(FoeKind kind, float x, float y)
    {
        var f = new Foe { Kind = kind, X = x, Y = y, Cool = 60 + rng.Next(60), Hp = kind switch { FoeKind.Troop => 2, FoeKind.Turret => 12, _ => 22 } };
        Foes.Add(f);
        return f;
    }

    // ---------- Moving and seeing ----------

    public bool Fits(float x, float y, int half)
    {
        int cx = R(x), cy = R(y);
        for (var j = -half; j <= half; j++)
        for (var i = -half; i <= half; i++)
            if (SolidAt(cx + i, cy + j)) return false;
        // The top and bottom rows hold each player's gauges.
        return cy - half >= 1 && cy + half <= N - 2;
    }

    private bool Move(ref float x, ref float y, float dx, float dy, int half)
    {
        var moved = false;
        if (dx != 0 && Fits(x + dx, y, half)) { x += dx; moved = true; }
        if (dy != 0 && Fits(x, y + dy, half)) { y += dy; moved = true; }
        if (moved || (dx != 0) == (dy != 0)) return moved;
        // Slide round a corner when only one way is held, so doorways don't snag.
        for (var q = 1; q <= 2; q++)
        for (var d = -1; d <= 1; d += 2)
        {
            if (dx != 0 && Fits(x + dx * 2, y + d * q, half) && Fits(x, y + d * 0.3f, half)) { y += d * 0.3f; return true; }
            if (dy != 0 && Fits(x + d * q, y + dy * 2, half) && Fits(x + d * 0.3f, y, half)) { x += d * 0.3f; return true; }
        }
        return false;
    }

    public bool Sees(float x0, float y0, float x1, float y1)
    {
        var n = (int)MathF.Ceiling(Dist(x0, y0, x1, y1));
        for (var i = 1; i < n; i++)
            if (SolidAt(R(x0 + (x1 - x0) * i / n), R(y0 + (y1 - y0) * i / n))) return false;
        return true;
    }

    public static float Dist(float x0, float y0, float x1, float y1) => MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
    public static float AngleGap(float a, float b) => MathF.Abs(MathF.IEEERemainder(a - b, MathF.Tau));

    // ---------- Breaking things ----------

    private void Crush(int x, int y)
    {
        var i = y * N + x;
        if (Solid(Grid[i])) Broken++;
        Grid[i] = Cell.Rubble;
        Hp[i] = 0;
    }

    private void HitCell(int x, int y, float damage, int by)
    {
        if (!Inside(x, y)) return;
        var i = y * N + x;
        var c = Grid[i];
        if (!Solid(c)) return;
        if (c == Cell.Fuel)
        {
            if (damage >= 0.5f || (Hp[i] -= damage) <= 0) LightTank(x, y, by);
            return;
        }
        var b = At(x, y);
        if (c == Cell.Post && b != null)
        {
            // A post takes one hit from each blast, however many of its pixels that covers.
            if (b.Dead || damage < 0.5f) return;
            b.HitPosts |= 1 << ((x >= b.X + b.W / 2 ? 1 : 0) + (y >= b.Y + b.H / 2 ? 2 : 0));
            b.HitDamage = Math.Max(b.HitDamage, (int)damage);
            b.LastHitBy = by;
            return;
        }
        if ((Hp[i] -= damage) > 0) return;
        Crush(x, y);
        Add(5, by);
        Ev(FxKind.CellDown, x, y, by);
        if (b != null && c == Cell.Wall) Open(b, x, y, by);
    }

    private void LightTank(int x, int y, int by)
    {
        // Tanks are 3×3 with a gap between, so walk back to this one's corner.
        while (Inside(x - 1, y) && Grid[y * N + x - 1] == Cell.Fuel) x--;
        while (Inside(x, y - 1) && Grid[(y - 1) * N + x] == Cell.Fuel) y--;
        for (var j = 0; j < 3; j++) for (var i = 0; i < 3; i++) if (Inside(x + i, y + j) && Grid[(y + j) * N + x + i] == Cell.Fuel) Crush(x + i, y + j);
        fuses.Add((x + 1, y + 1, 10, by));
        Add(100, by);
    }

    private void Open(Building b, int x, int y, int by)
    {
        if (b.Breach != null) return;
        b.Breach = (x, y);
        if (b.Kind != BuildingKind.Prison || b.Dead) return;
        Ev(FxKind.PrisonOpen, x, y, by);
        for (var k = 0; k < PrisonerCount; k++) Prisoners.Add(new Prisoner { X = x, Y = y, Wait = 20 + k * 22 });
    }

    /// <summary>Takes the blasts' damage off the posts, and starts a fall where too few are left.</summary>
    private void SettlePosts()
    {
        foreach (var b in Buildings)
        {
            if (b.HitPosts == 0) continue;
            for (var k = 0; k < 4; k++)
            {
                if ((b.HitPosts >> k & 1) == 0 || b.Posts[k] <= 0) continue;
                b.Posts[k] = Math.Max(0, b.Posts[k] - b.HitDamage);
                if (b.Posts[k] > 0) continue;
                int px = b.X + (k % 2 == 1 ? b.W - 2 : 0), py = b.Y + (k >= 2 ? b.H - 2 : 0);
                for (var j = 0; j < 2; j++) for (var i = 0; i < 2; i++) Crush(px + i, py + j);
                Ev(FxKind.PostDown, px + 1, py + 1, b.LastHitBy);
                Open(b, px, py, b.LastHitBy);
            }
            b.HitPosts = b.HitDamage = 0;
            if (b.Dead) continue;
            bool a = b.Posts[0] <= 0, c = b.Posts[1] <= 0, d = b.Posts[2] <= 0, e = b.Posts[3] <= 0;
            if (c && e) Drop(b, 1, 0);
            else if (a && d) Drop(b, -1, 0);
            else if (a && c) Drop(b, 0, -1);
            else if (d && e) Drop(b, 0, 1);
            else if ((a && e) || (c && d)) Drop(b, 0, 0);
        }
    }

    private void Drop(Building b, int dx, int dy, int headStart = 0)
    {
        b.Dead = true;
        Falls.Add(new Fall { Building = b, Dx = dx, Dy = dy, T = headStart, By = b.LastHitBy });
        Ev(FxKind.Wobble, b.X + b.W / 2f, b.Y + b.H / 2f, b.LastHitBy, b.Reach);
    }

    private void Land(Fall f)
    {
        var b = f.Building;
        var (x0, y0, w, h) = f.Strip(b.Reach);
        for (var y = b.Y; y < b.Y + b.H; y++) for (var x = b.X; x < b.X + b.W; x++) Crush(x, y);
        bool Under(float x, float y) => b.Contains(x, y) || (x >= x0 && x < x0 + w && y >= y0 && y < y0 + h);
        for (var y = y0; y < y0 + h; y++)
        for (var x = x0; x < x0 + w; x++)
        {
            if (!Inside(x, y)) continue;
            var hit = At(x, y);
            // The chimney is the one thing heavy enough to finish the radar in a single blow.
            if (b.Kind == BuildingKind.Chimney && hit is { Kind: BuildingKind.Radar, Dead: false })
            {
                hit.LastHitBy = f.By;
                Drop(hit, 0, 0, WobbleTicks - 18);
            }
            if (Solid(Grid[y * N + x])) HitCell(x, y, 12, f.By);
            else if (rng.Next(10) < 6) Grid[y * N + x] = Cell.Rubble;
        }
        foreach (var q in Foes) if (Under(q.X, q.Y)) Damage(q, 99, f.By);
        foreach (var d in Drivers) if (Under(d.X, d.Y)) Harm(d, 4);
        foreach (var p in Prisoners)
        {
            if (p.Gone || !Under(p.X, p.Y)) continue;
            p.Gone = true;
            Lost++;
            Ev(FxKind.PrisonerLost, p.X, p.Y);
        }
        if (b.Kind == BuildingKind.Prison && b.Breach == null)
        {
            Lost += PrisonerCount;
            Ev(FxKind.PrisonerLost, b.X + b.W / 2f, b.Y + b.H / 2f);
        }
        if (b.Kind == BuildingKind.Garage)
        {
            Crates.Add(new Crate { X = b.X + b.W / 2, Y = b.Y + b.H / 2 });
            Ev(FxKind.CrateOut, b.X + b.W / 2, b.Y + b.H / 2);
        }
        var worth = b.Kind switch { BuildingKind.Radar => 2000, BuildingKind.Chimney => 500, _ => 300 };
        Add(worth, f.By);
        Ev(FxKind.Landed, b.X + b.W / 2f + f.Dx * b.Reach / 2f, b.Y + b.H / 2f + f.Dy * b.Reach / 2f, f.By, worth);
        if (b.Kind == BuildingKind.Radar && !Over) Won = true;
    }

    public void Boom(float x, float y, float r, int damage, int by, bool hurtsFoes, bool hurtsDrivers)
    {
        var R0 = (int)MathF.Ceiling(r);
        for (var j = -R0; j <= R0; j++)
        for (var i = -R0; i <= R0; i++)
            if (i * i + j * j <= r * r) HitCell(R(x) + i, R(y) + j, damage, by);
        if (hurtsFoes) foreach (var f in Foes) if (Dist(f.X, f.Y, x, y) < r + f.Radius) Damage(f, (int)(damage * 1.5f), by);
        if (hurtsDrivers) foreach (var d in Drivers) if (Dist(d.X, d.Y, x, y) < r + 1) Harm(d, 2);
        Ev(r >= FuelRadius ? FxKind.FuelBoom : FxKind.Boom, x, y, by, r);
        SettlePosts();
    }

    // ---------- Taking hits ----------

    private void Damage(Foe f, int damage, int by)
    {
        if (f.Hp <= 0) return;
        f.Hp -= damage;
        f.Flash = 4;
        if (f.Hp > 0) return;
        Add(f.Kind switch { FoeKind.Troop => 50, FoeKind.Turret => 200, _ => 400 }, by);
        Ev(FxKind.FoeDown, f.X, f.Y, by, (int)f.Kind);
    }

    public void Harm(Driver d, int damage)
    {
        if (d.Inv > 0 || !d.Standing || Won || Over) return;
        d.Hurt = 8;
        if (d.OnFoot)
        {
            d.Inv = 40;
            Ev(FxKind.Hurt, d.X, d.Y, d.Id);
            if (--d.FootHp > 0) return;
            // With a buggy still to come you're back in four seconds; without one, that was your last stand.
            if (Pads.Any(p => p.Id == d.Id)) { d.Down = DownTicks; Ev(FxKind.RunnerDown, d.X, d.Y, d.Id); }
            else { d.Out = true; Ev(FxKind.Out, d.X, d.Y, d.Id); }
            return;
        }
        d.Armour -= damage;
        if (d.Armour > 0) { d.Inv = level.Mercy; Ev(FxKind.Hurt, d.X, d.Y, d.Id); return; }
        d.Armour = 0;
        d.OnFoot = true;
        d.FootHp = MaxFootHp;
        d.Inv = 90;
        Ev(FxKind.BuggyLost, d.X, d.Y, d.Id);
        var partner = Solo && d.Id == 1;
        if (!partner && Spares == 0) return;
        if (!partner) Spares--;
        Pads.Add(new Pad { Id = d.Id, X = 5, Y = d.Id == 0 ? 40 : 24, T = partner ? PartnerLandTicks : LandTicks });
        Ev(FxKind.BuggyLanding, 5, d.Id == 0 ? 40 : 24, d.Id);
    }

    // ---------- A tick ----------

    public void Step(ReadOnlySpan<DriverInput> inputs)
    {
        Events.Clear();
        RaidTicks++;
        for (var i = 0; i < 2; i++) StepDriver(Drivers[i], inputs[i]);
        foreach (var p in Pads) if (p.T > 0 && --p.T == 0) Ev(FxKind.BuggyLanded, p.X, p.Y, p.Id);
        Pads.RemoveAll(p => p.Used);
        for (var i = Charges.Count - 1; i >= 0; i--)
        {
            var c = Charges[i];
            if (--c.T % 25 == 0 && c.T > 0) Ev(FxKind.ChargeTick, c.X, c.Y, c.Owner, c.T);
            if (c.T > 0) continue;
            Charges.RemoveAt(i);
            Boom(c.X, c.Y, ChargeRadius, ChargeDamage, c.Owner, true, true);
        }
        for (var i = fuses.Count - 1; i >= 0; i--)
        {
            var (x, y, t, by) = fuses[i];
            if (t > 1) { fuses[i] = (x, y, t - 1, by); continue; }
            fuses.RemoveAt(i);
            Boom(x, y, FuelRadius, FuelDamage, by, true, true);
        }
        if (!Won) SpawnFoes();
        foreach (var f in Foes) StepFoe(f);
        foreach (var r in Rounds) StepRound(r);
        Rounds.RemoveAll(r => r.Life <= 0);
        SettlePosts();
        StepPrisoners();
        foreach (var c in Crates)
            foreach (var d in Drivers)
                if (!c.Used && d.Standing && !d.OnFoot && Dist(d.X, d.Y, c.X, c.Y) < 4 && (d.Armour < MaxArmour || d.Charges < MaxCharges))
                {
                    c.Used = true;
                    d.Armour = MaxArmour;
                    d.Charges = MaxCharges;
                    Ev(FxKind.Repaired, d.X, d.Y, d.Id);
                }
        Crates.RemoveAll(c => c.Used);
        for (var i = 0; i < Falls.Count; i++)
        {
            var f = Falls[i];
            if (++f.T < WobbleTicks) continue;
            var k = (f.T - WobbleTicks) / (float)FallTicks;
            f.Length = f.Building.Reach * Math.Min(1, k * k);
            if (f.T >= WobbleTicks + FallTicks) Land(f);
        }
        Falls.RemoveAll(f => f.T >= WobbleTicks + FallTicks);
        SettlePosts();
        Foes.RemoveAll(f => f.Hp <= 0);
        if (!Won && Drivers[0].Out && (Solo || Drivers[1].Out)) Over = true;
    }

    private void StepDriver(Driver d, DriverInput k)
    {
        if (d.Inv > 0) d.Inv--;
        if (d.Hurt > 0) d.Hurt--;
        if (d.Cool > 0) d.Cool--;
        if (d.Out) return;
        if (d.Down > 0)
        {
            if (--d.Down > 0) return;
            (d.X, d.Y, d.FootHp, d.Inv) = (5, d.Id == 0 ? 36 : 28, MaxFootHp, 90);
        }
        if (d.OnFoot)
            foreach (var p in Pads)
                if (p.Id == d.Id && p.T <= 0 && !p.Used && Dist(p.X, p.Y, d.X, d.Y) < 4)
                {
                    p.Used = true;
                    (d.X, d.Y, d.OnFoot, d.Armour, d.Charges, d.Inv) = (p.X, p.Y, false, MaxArmour, MaxCharges, 60);
                    Ev(FxKind.Boarded, d.X, d.Y, d.Id);
                }
        if (k.Dx != 0 || k.Dy != 0)
        {
            var a = MathF.Atan2(k.Dy, k.Dx);
            // Holding fire keeps the gun where it was, so you can drive one way and shoot another.
            if (!k.Fire) d.Aim = a;
            var v = d.OnFoot ? WalkSpeed : Grid[R(d.Y) * N + R(d.X)] == Cell.Rubble ? RubbleSpeed : DriveSpeed;
            Move(ref d.X, ref d.Y, k.Dx == 0 ? 0 : MathF.Cos(a) * v, k.Dy == 0 ? 0 : MathF.Sin(a) * v, d.Half);
        }
        if (k.Fire && d.Cool <= 0 && !Over)
        {
            var light = d.FastGun || d.OnFoot;
            var a = light ? AimAt(d) : d.Aim;
            var v = light ? ShotSpeed : ShellSpeed;
            d.Cool = d.OnFoot ? PistolReload : light ? GunReload : CannonReload;
            var reach = d.OnFoot ? 1 : 2;
            Rounds.Add(new Round { X = d.X + MathF.Cos(a) * reach, Y = d.Y + MathF.Sin(a) * reach, Vx = MathF.Cos(a) * v, Vy = MathF.Sin(a) * v, Life = light ? ShotLife : ShellLife, Owner = d.Id, Friendly = true, Shell = !light });
            Ev(light ? FxKind.Shot : FxKind.Shell, d.X + MathF.Cos(a) * 3, d.Y + MathF.Sin(a) * 3, d.Id);
        }
        if (k.Charge && d.Charges > 0 && !Over)
        {
            d.Charges--;
            Charges.Add(new Charge { X = d.X, Y = d.Y, T = ChargeFuse, Owner = d.Id });
            Ev(FxKind.ChargeSet, d.X, d.Y, d.Id);
        }
        if (k.Swap && !Over)
        {
            (Drivers[0].FastGun, Drivers[1].FastGun) = (Drivers[1].FastGun, Drivers[0].FastGun);
            foreach (var q in Drivers) q.Cool = Math.Max(q.Cool, 15);
            Ev(FxKind.Swapped, d.X, d.Y, d.Id);
        }
    }

    /// <summary>The light guns turn towards the nearest foe roughly ahead; the stick only has eight ways.</summary>
    private float AimAt(Driver d)
    {
        var (best, aim) = (GunRange, d.Aim);
        foreach (var f in Foes)
        {
            var r = Dist(d.X, d.Y, f.X, f.Y);
            var a = MathF.Atan2(f.Y - d.Y, f.X - d.X);
            if (f.Hp > 0 && r < best && AngleGap(a, d.Aim) < AimHelp && Sees(d.X, d.Y, f.X, f.Y)) (best, aim) = (r, a);
        }
        return aim;
    }

    private void SpawnFoes()
    {
        var barracks = this[BuildingKind.Barracks];
        var troops = Foes.Count(f => f.Kind == FoeKind.Troop);
        if (!barracks.Dead && --barracks.Cool <= 0)
        {
            barracks.Cool = Solo ? level.TroopEvery * 5 / 4 : level.TroopEvery;
            if (troops < level.TroopCap && Fits(20, Row(10), 0)) AddFoe(FoeKind.Troop, 20, Row(10));
        }
        if (level.GarageOpen && !this[BuildingKind.Garage].Dead && --garageCool <= 0)
        {
            garageCool = 25 * 60;
            if (Foes.Count(f => f.Kind == FoeKind.Tank) < 2 && Fits(50, Row(18), 2)) AddFoe(FoeKind.Tank, 50, Row(18));
        }
        if (RaidTicks < level.ReinforceAfter || RaidTicks % 120 != 0 || troops >= 14) return;
        if (RaidTicks == level.ReinforceAfter) Ev(FxKind.Reinforcements, 32, 32);
        for (var tries = 0; tries < 20; tries++)
        {
            int x = rng.Next(1, 63), y = rng.Next(2) == 0 ? 1 : 62;
            if (!Fits(x, y, 0) || Drivers.Any(d => d.Standing && Dist(d.X, d.Y, x, y) < 12)) continue;
            AddFoe(FoeKind.Troop, x, y);
            return;
        }
    }

    private void StepFoe(Foe f)
    {
        if (f.Flash > 0) f.Flash--;
        f.Cool--;
        Driver? t = null;
        var near = float.MaxValue;
        foreach (var d in Drivers)
            if (d.Standing && Dist(d.X, d.Y, f.X, f.Y) is var r && r < near) (near, t) = (r, d);
        if (t == null || f.Hp <= 0) return;
        var a = MathF.Atan2(t.Y - f.Y, t.X - f.X);
        var clear = near < 30 && Sees(f.X, f.Y, t.X, t.Y);
        if (clear) f.Aim = a;
        if (f.Kind != FoeKind.Turret && (near > 12 || !clear))
        {
            var v = f.Kind == FoeKind.Tank ? 0.11f : 0.15f;
            var (mx, my) = f.Stuck > 0 ? (f.SideX * v, f.SideY * v) : (MathF.Cos(a) * v, MathF.Sin(a) * v);
            if (f.Stuck > 0) f.Stuck--;
            if (!Move(ref f.X, ref f.Y, mx, my, f.Half))
            {
                var q = rng.NextSingle() * MathF.Tau;
                (f.Stuck, f.SideX, f.SideY) = (50, MathF.Cos(q), MathF.Sin(q));
            }
        }
        if (!clear || f.Cool > 0 || Won) return;
        var pace = level.Pace * (Solo ? 1.25f : 1);
        f.Cool = (int)((f.Kind switch { FoeKind.Troop => 110, FoeKind.Turret => 85, _ => 130 } + rng.Next(40)) * pace);
        a += (rng.NextSingle() - 0.5f) * level.Spread;
        var shell = f.Kind == FoeKind.Tank;
        Rounds.Add(new Round { X = f.X + MathF.Cos(a) * 2.5f, Y = f.Y + MathF.Sin(a) * 2.5f, Vx = MathF.Cos(a) * FoeShotSpeed, Vy = MathF.Sin(a) * FoeShotSpeed, Life = 70, Owner = -1, Shell = shell });
        Ev(shell ? FxKind.FoeShell : FxKind.FoeShot, f.X + MathF.Cos(a) * 3, f.Y + MathF.Sin(a) * 3);
    }

    private void StepRound(Round b)
    {
        b.Life--;
        // Two half steps, so a fast round can't jump a one-pixel wall.
        for (var n = 0; n < 2 && b.Life > 0; n++)
        {
            b.X += b.Vx / 2;
            b.Y += b.Vy / 2;
            int x = R(b.X), y = R(b.Y);
            if (!Inside(x, y)) { b.Life = 0; return; }
            var wall = Solid(Grid[y * N + x]);
            var hit = false;
            if (b.Friendly)
            {
                foreach (var f in Foes)
                {
                    if (f.Hp <= 0 || Dist(f.X, f.Y, b.X, b.Y) >= f.Radius + 1.1f) continue;
                    hit = true;
                    if (!b.Shell) Damage(f, 1, b.Owner);
                    break;
                }
            }
            else
                foreach (var d in Drivers)
                {
                    if (!d.Standing || Dist(d.X, d.Y, b.X, b.Y) >= (d.OnFoot ? 1.2f : 2.7f)) continue;
                    hit = true;
                    if (!b.Shell) Harm(d, 1);
                    break;
                }
            if (!hit && !wall) continue;
            b.Life = 0;
            if (b.Shell) Boom(b.X, b.Y, ShellRadius, ShellDamage, b.Owner, b.Friendly, !b.Friendly);
            else
            {
                if (wall && b.Friendly) HitCell(x, y, 0.15f, b.Owner);
                Ev(FxKind.Spark, b.X, b.Y, b.Owner);
            }
        }
    }

    private void StepPrisoners()
    {
        foreach (var p in Prisoners)
        {
            if (p.Gone) continue;
            if (p.Wait > 0) { p.Wait--; continue; }
            Driver? t = null;
            var near = 24f;
            foreach (var d in Drivers)
                if (d.Standing && !d.OnFoot && Dist(d.X, d.Y, p.X, p.Y) is var r && r < near) (near, t) = (r, d);
            if (t == null) continue;
            if (near < 3.6f)
            {
                p.Gone = true;
                Saved++;
                Add(500, t.Id);
                Ev(FxKind.PrisonerOut, t.X, t.Y, t.Id, Saved);
                continue;
            }
            var a = MathF.Atan2(t.Y - p.Y, t.X - p.X);
            float nx = p.X + MathF.Cos(a) * 0.22f, ny = p.Y + MathF.Sin(a) * 0.22f;
            bool Free(float x, float y) => Inside(R(x), R(y)) && Grid[R(y) * N + R(x)] is Cell.Open or Cell.Rubble or Cell.Roof;
            if (Free(nx, p.Y)) p.X = nx;
            if (Free(p.X, ny)) p.Y = ny;
        }
    }
}
