namespace Breachline.Bits;

/// <summary>
/// Every rule of Breachline, stepped 60 times a second. The map runs left to right; the camera
/// shows 64 columns of it and only ever moves forward. Screen y is map y.
/// </summary>
public partial class Field
{
    // ---------- Tuning ----------
    public const float WalkSpeed = 0.28f, BulletSpeed = 1.2f, EnemyBulletSpeed = 0.55f, EnemySpeed = 0.15f;
    public const int FireEvery = 8, BulletLife = 52, MaxBullets = 6, GrenadeCooldown = 40, GrenadeFlight = 40, MaxGrenades = 5;
    public const int GrenadeRegen = 1200, DownTicks = 300, ReviveTicks = 75, RespawnInv = 120, SpreadTicks = 720, FlareCooldown = 240;
    public const float GrenadeRange = 18, GrenadeRadius = 7;
    public const int FuelTicks = 2400, BurnTicks = 180, VersusTarget = 5;

    public readonly FieldMode Mode;
    private readonly Random rng;
    public readonly Soldier[] Soldiers;
    public readonly List<Enemy> Enemies = new();
    public readonly List<Bullet> Bullets = new();
    public readonly List<Lob> Lobs = new();
    public readonly List<Shell> Shells = new();
    public readonly List<Flare> Flares = new();
    public readonly List<Pow> Pows = new();
    public readonly List<Fx> Events = new();
    private readonly List<(float X, float Y, int T)> pendingBlasts = new();

    public float Cam;
    public int Tick, SectorTicks;
    public bool SectorDone, Over, Won;
    private int spawnCool, gift;

    public Field(FieldMode mode, Random rng)
    {
        Mode = mode;
        this.rng = rng;
        Soldiers = mode == FieldMode.Solo ? new[] { new Soldier { Id = 0 } } : new[] { new Soldier { Id = 0 }, new Soldier { Id = 1 } };
        // Two players can pick each other up, so their extra lives come later.
        if (mode == FieldMode.Coop) foreach (var s in Soldiers) s.NextLife = 50000;
    }

    public bool Versus => Mode == FieldMode.Versus;
    public int TeamScore => Soldiers.Sum(s => s.Score);
    /// <summary>Solo faces about half the enemies two players do.</summary>
    private float Pressure => Mode == FieldMode.Solo ? 0.5f : 1;
    public bool Locked => Gate != null && Cam >= Gate.X - 44 - 0.01f;
    public bool OnScreen(float x) => x > Cam - 1 && x < Cam + 63;
    public Soldier? Partner(Soldier s) => Soldiers.Length > 1 ? Soldiers[1 - s.Id] : null;

    // ---------- Loading ----------

    public void LoadSector(int index)
    {
        ClearMoving();
        Generate(Sector.All[index]);
        if (Gate != null) Fill(Gate.GunX - 2, Gate.GunY - 2, 5, 5, Cell.Gate);
        Cam = 0;
        SectorTicks = 0;
        SectorDone = false;
        spawnCool = 200;
        foreach (var s in Soldiers)
        {
            if (s.Out) continue;
            s.Down = s.Revive = 0;
            s.Riding = null;
            s.Grenades = Math.Max(s.Grenades, MaxGrenades);
            s.Inv = 90;
            s.Fx = 1;
            s.Fy = 0;
            var x = 10f + s.Id * 5;
            (s.X, s.Y) = FindFree(x, PathY(x) + (Soldiers.Length == 1 ? 0 : s.Id == 0 ? 6 : -6));
        }
    }

    public void LoadArena(int arena)
    {
        ClearMoving();
        BuildArena(arena);
        Cam = 0;
        foreach (var s in Soldiers) Home(s);
    }

    private void ClearMoving()
    {
        Enemies.Clear(); Bullets.Clear(); Lobs.Clear(); Shells.Clear(); Flares.Clear(); Pows.Clear(); pendingBlasts.Clear();
    }

    private void Home(Soldier s)
    {
        (s.X, s.Y) = s.Id == 0 ? (32f, 56f) : (31f, 7f);
        s.Fx = 0;
        s.Fy = s.Id == 0 ? -1 : 1;
        s.Down = 0;
        s.Inv = 90;
        s.Armour = 1;
    }

    /// <summary>The nearest spot to (x, y) where a soldier fits, searching outward.</summary>
    public (float X, float Y) FindFree(float x, float y)
    {
        for (var r = 0; r < 30; r++)
        for (var a = 0; a < Math.Max(1, r * 6); a++)
        {
            var t = a * MathF.PI * 2 / Math.Max(1, r * 6);
            float px = MathF.Round(x + MathF.Cos(t) * r) + 0.5f, py = MathF.Round(y + MathF.Sin(t) * r) + 0.5f;
            if (px > Cam + 2 && px < Cam + 61 && BodyFree(px, py)) return (px, py);
        }
        return (x, y);
    }

    // ---------- Collision ----------

    private bool Walk(float x, float y)
    {
        var iy = (int)MathF.Floor(y);
        return iy >= 2 && iy <= 61 && Walkable(At(x, y));
    }

    /// <summary>A soldier is 3×3: all four corners must be on open ground.</summary>
    public bool BodyFree(float x, float y) => Walk(x - 1, y - 1) && Walk(x + 1, y - 1) && Walk(x - 1, y + 1) && Walk(x + 1, y + 1);

    private float MinX => Versus ? 1.5f : Cam + 1.5f;
    private float MaxX => Versus ? 62.5f : Math.Min(Cam + 62f, Length - 1.5f);

    private bool MoveBody(ref float x, ref float y, float dx, float dy, bool clamp)
    {
        var moved = false;
        if (dx != 0)
        {
            var nx = x + dx;
            if ((!clamp || (nx >= MinX && nx <= MaxX)) && BodyFree(nx, y)) { x = nx; moved = true; }
        }
        if (dy != 0)
        {
            var ny = y + dy;
            if (BodyFree(x, ny)) { y = ny; moved = true; }
        }
        return moved;
    }

    // ---------- The tick ----------

    public void Step(ReadOnlySpan<SoldierInput> inputs)
    {
        Events.Clear();
        Tick++;
        SectorTicks++;
        for (var i = 0; i < Soldiers.Length; i++) StepSoldier(Soldiers[i], i < inputs.Length ? inputs[i] : default);
        if (Vehicle != null) StepVehicle(inputs);
        if (Gate != null) StepGate();
        if (!Versus) Director();
        for (var i = Enemies.Count - 1; i >= 0; i--)
            if (i < Enemies.Count) StepEnemy(Enemies[i]);
        StepBullets();
        StepLobs();
        StepShells();
        for (var i = pendingBlasts.Count - 1; i >= 0; i--)
        {
            var (x, y, t) = pendingBlasts[i];
            if (t > 1) { pendingBlasts[i] = (x, y, t - 1); continue; }
            pendingBlasts.RemoveAt(i);
            Explode(x, y, 8, -1, Blast.Neutral);
        }
        Flares.RemoveAll(f => --f.Life <= 0);
        foreach (var p in Pows) { p.X -= 0.3f; p.Life--; }
        Pows.RemoveAll(p => p.Life <= 0);
        if (Crate != null)
        {
            if (Crate.Cool > 0) Crate.Cool--;
            else
                foreach (var s in Soldiers)
                    if (s.OnFoot && MathF.Abs(s.X - 32) < 2.5f && MathF.Abs(s.Y - 32) < 2.5f)
                    {
                        s.Spread = 600;
                        s.Grenades = Math.Min(MaxGrenades, s.Grenades + 2);
                        Crate.Cool = 720;
                        Ev(FxKind.Pickup, 32, 32, s.Id, 0);
                        break;
                    }
        }
        if (!Versus) StepCamera();
        CheckEnd();
    }

    private void Ev(FxKind kind, float x, float y, int owner = -1, int value = 0) => Events.Add(new Fx(kind, x, y, owner, value));

    private void CheckEnd()
    {
        if (Versus)
        {
            if (Soldiers.Any(s => s.Kills >= VersusTarget)) Over = true;
            return;
        }
        if (Soldiers.All(s => s.Out)) Over = true;
        if (Gate != null)
        {
            if (Gate.GunDead) Won = true;
        }
        else if (Cam >= Length - 64.5f && Soldiers.Any(s => s.Standing && s.X >= Length - 14)) SectorDone = true;
    }

    private void StepCamera()
    {
        float min = float.MaxValue, sum = 0;
        var n = 0;
        foreach (var s in Soldiers)
        {
            if (s.Out) continue;
            min = Math.Min(min, s.X);
            sum += s.X;
            n++;
        }
        if (n == 0) return;
        var target = Math.Min(sum / n - 24, min - 4);
        target = Math.Min(target, Gate != null ? Gate.X - 44 : Length - 64);
        if (target > Cam) Cam += Math.Min(0.3f, target - Cam);
    }

    // ---------- Soldiers ----------

    private void StepSoldier(Soldier s, SoldierInput inp)
    {
        if (s.Out) return;
        if (s.Cool > 0) s.Cool--;
        if (s.GrenadeCool > 0) s.GrenadeCool--;
        if (s.FlareCool > 0) s.FlareCool--;
        if (s.Inv > 0) s.Inv--;
        if (s.Spread > 0) s.Spread--;
        if (Tick % GrenadeRegen == 0 && s.Grenades < MaxGrenades) s.Grenades++;
        if (!Versus && s.Score >= s.NextLife)
        {
            s.NextLife += Mode == FieldMode.Coop ? 50000 : s.NextLife switch { 10000 => 15000, 25000 => 20000, 45000 => 25000, _ => 30000 };
            if (s.Lives < 9) s.Lives++;
            Ev(FxKind.ExtraLife, s.X, s.Y, s.Id);
        }
        s.Firing = false;

        if (s.Down > 0)
        {
            if (Versus)
            {
                if (--s.Down == 0) Home(s);
                return;
            }
            var p = Partner(s);
            if (p != null && p.OnFoot && MathF.Abs(p.X - s.X) < 5.5f && MathF.Abs(p.Y - s.Y) < 5.5f)
            {
                if (++s.Revive >= ReviveTicks)
                {
                    s.Down = s.Revive = 0;
                    s.Inv = 120;
                    Ev(FxKind.Revived, s.X, s.Y, s.Id);
                }
            }
            else
            {
                s.Revive = Math.Max(0, s.Revive - 2);
                if (--s.Down == 0) LoseLife(s);
            }
            return;
        }

        if (s.Riding != null)
        {
            if (inp.Action) Bail(s);
            return;
        }

        if (!inp.Fire && (inp.Dx != 0 || inp.Dy != 0)) { s.Fx = inp.Dx; s.Fy = inp.Dy; }
        var sp = WalkSpeed * (inp.Dx != 0 && inp.Dy != 0 ? 0.7071f : 1);
        MoveBody(ref s.X, ref s.Y, inp.Dx * sp, inp.Dy * sp, true);
        if (!Versus) s.X = Math.Clamp(s.X, Cam + 1.5f, Cam + 62f);

        if (inp.Fire)
        {
            s.Firing = true;
            if (s.Cool <= 0) FireGun(s);
        }
        if (inp.Grenade && s.GrenadeCool <= 0 && s.Grenades > 0)
        {
            var (fx, fy) = Dir(s.Fx, s.Fy);
            var tx = s.X + fx * GrenadeRange;
            var ty = Math.Clamp(s.Y + fy * GrenadeRange, 3, 60);
            if (!Versus) tx = Math.Clamp(tx, Cam + 1, Cam + 63);
            Lobs.Add(new Lob { Kind = LobKind.Grenade, X0 = s.X, Y0 = s.Y, X1 = tx, Y1 = ty, Dur = GrenadeFlight, Owner = s.Id });
            s.Grenades--;
            s.GrenadeCool = GrenadeCooldown;
            Ev(FxKind.Throw, s.X, s.Y, s.Id);
        }
        if (inp.Action)
        {
            var v = Vehicle;
            if (v != null && !v.Dead && v.Burn == 0 && MathF.Abs(v.X - s.X) < 8 && MathF.Abs(v.Y - s.Y) < 7 && (v.Driver < 0 || v.Gunner < 0)) Board(s, v);
            else if (Night && s.FlareCool <= 0)
            {
                var (fx, fy) = Dir(s.Fx, s.Fy);
                Lobs.Add(new Lob { Kind = LobKind.Flare, X0 = s.X, Y0 = s.Y, X1 = Math.Clamp(s.X + fx * 22, Cam + 2, Cam + 62), Y1 = Math.Clamp(s.Y + fy * 22, 4, 59), Dur = 36, Owner = s.Id });
                s.FlareCool = FlareCooldown;
                Ev(FxKind.Throw, s.X, s.Y, s.Id, 1);
            }
        }
    }

    public static (float X, float Y) Dir(int fx, int fy)
    {
        if (fx == 0 && fy == 0) return (1, 0);
        var l = MathF.Sqrt(fx * fx + fy * fy);
        return (fx / l, fy / l);
    }

    private void FireGun(Soldier s)
    {
        if (Bullets.Count(b => b.Owner == s.Id) >= MaxBullets + (s.Spread > 0 ? 6 : 0)) return;
        var (fx, fy) = Dir(s.Fx, s.Fy);
        void One(float a)
        {
            float c = MathF.Cos(a), sn = MathF.Sin(a);
            float vx = fx * c - fy * sn, vy = fx * sn + fy * c;
            Bullets.Add(new Bullet { X = s.X + vx * 2, Y = s.Y + vy * 2, Vx = vx * BulletSpeed, Vy = vy * BulletSpeed, Life = BulletLife, Owner = s.Id });
        }
        One(0);
        if (s.Spread > 0) { One(-0.3f); One(0.3f); }
        s.Cool = FireEvery;
        Ev(FxKind.Shot, s.X + fx * 3, s.Y + fy * 3, s.Id);
    }

    public int HurtCause;

    public void Hurt(Soldier s, int by)
    {
        if (!s.Standing || s.Inv > 0 || s.Riding != null) return;
        if (s.Armour > 0)
        {
            s.Armour = 0;
            s.Inv = 60;
            Ev(FxKind.Armour, s.X, s.Y, s.Id);
            return;
        }
        Ev(FxKind.Down, s.X, s.Y, s.Id, HurtCause);
        s.Spread = 0;
        if (Versus)
        {
            s.Down = 60;
            var o = Soldiers[1 - s.Id];
            o.Kills++;
            o.Score++;
            return;
        }
        var p = Partner(s);
        if (Mode == FieldMode.Coop && p != null && !p.Out)
        {
            s.Down = DownTicks;
            s.Revive = 0;
            return;
        }
        LoseLife(s);
    }

    private void LoseLife(Soldier s)
    {
        s.Lives--;
        s.Down = 0;
        if (s.Lives <= 0)
        {
            s.Out = true;
            Ev(FxKind.Out, s.X, s.Y, s.Id);
            return;
        }
        Ev(FxKind.LifeLost, s.X, s.Y, s.Id, s.Lives);
        s.Inv = RespawnInv;
        var x = Cam + 8;
        (s.X, s.Y) = FindFree(x, PathY(x));
    }

    // ---------- The half-track ----------

    private void Board(Soldier s, Vehicle v)
    {
        if (v.Driver < 0) v.Driver = s.Id;
        else v.Gunner = s.Id;
        s.Riding = v;
        (s.X, s.Y) = (v.X, v.Y);
        Ev(FxKind.Board, v.X, v.Y, s.Id, v.Driver == s.Id ? 0 : 1);
    }

    private void Bail(Soldier s)
    {
        var v = s.Riding!;
        foreach (var (ox, oy) in new[] { (0, -6), (0, 6), (-7, 0), (7, 0), (-7, -6), (-7, 6), (7, -6), (7, 6), (0, -9), (0, 9) })
            if (BodyFree(v.X + ox, v.Y + oy) && v.X + ox > Cam + 2 && v.X + ox < Cam + 61)
            {
                (s.X, s.Y) = (v.X + ox, v.Y + oy);
                break;
            }
        if (v.Driver == s.Id)
        {
            v.Driver = v.Gunner;
            v.Gunner = -1;
        }
        else if (v.Gunner == s.Id) v.Gunner = -1;
        s.Riding = null;
        s.Inv = 45;
        Ev(FxKind.Bail, s.X, s.Y, s.Id);
    }

    private bool VehicleFits(float nx, float ny)
    {
        int x0 = (int)MathF.Floor(nx - Vehicle.HalfW), x1 = (int)MathF.Floor(nx + Vehicle.HalfW);
        int y0 = (int)MathF.Floor(ny - Vehicle.HalfH), y1 = (int)MathF.Floor(ny + Vehicle.HalfH);
        if (y0 < 2 || y1 > 61 || nx - Vehicle.HalfW < Cam + 0.5f || nx + Vehicle.HalfW > Math.Min(Cam + 63, Length - 1)) return false;
        for (var x = x0; x <= x1; x++)
        for (var y = y0; y <= y1; y++)
            if (At(x, y) is not (Cell.Open or Cell.Bridge or Cell.Bag or Cell.Drum)) return false;
        return true;
    }

    private void StepVehicle(ReadOnlySpan<SoldierInput> inputs)
    {
        var v = Vehicle!;
        if (v.Dead) return;
        if (v.Hit > 0) v.Hit--;
        if (v.Flash > 0) v.Flash--;
        if (v.Cool > 0) v.Cool--;
        if (v.GunCool > 0) v.GunCool--;
        if (v.Burn > 0)
        {
            if (--v.Burn == 0)
            {
                Wreck(v);
                return;
            }
            if (v.Burn % 30 == 0) Ev(FxKind.Burning, v.X, v.Y, -1, v.Burn);
        }

        if (v.Driver >= 0)
        {
            var inp = v.Driver < inputs.Length ? inputs[v.Driver] : default;
            var sp = 0.32f * (inp.Dx != 0 && inp.Dy != 0 ? 0.7071f : 1);
            var moved = false;
            if (inp.Dx != 0 && VehicleFits(v.X + inp.Dx * sp, v.Y)) { v.X += inp.Dx * sp; moved = true; }
            if (inp.Dy != 0 && VehicleFits(v.X, v.Y + inp.Dy * sp)) { v.Y += inp.Dy * sp; moved = true; }
            if (moved)
            {
                v.Track += sp;
                Crush(v);
            }
            v.Fuel -= 1f / FuelTicks;
            if (v.Fuel <= 0 && v.Burn == 0)
            {
                v.Fuel = 0;
                v.Burn = BurnTicks;
                Ev(FxKind.Burning, v.X, v.Y, -1, v.Burn);
            }
            if (inp.Fire && v.GunCool <= 0)
            {
                Bullets.Add(new Bullet { X = v.X + 5, Y = v.Y, Vx = BulletSpeed, Vy = 0, Life = BulletLife, Owner = v.Driver });
                v.GunCool = 10;
                Ev(FxKind.Shot, v.X + 5, v.Y, v.Driver);
            }
        }

        if (v.Gunner >= 0)
        {
            var inp = v.Gunner < inputs.Length ? inputs[v.Gunner] : default;
            if (inp.Dx != 0 || inp.Dy != 0) TurnTurret(v, MathF.Atan2(inp.Dy, inp.Dx), 0.07f);
            if (inp.Fire && v.Cool <= 0) FireShell(v, 38, v.Gunner, 40);
        }
        else if (v.Driver >= 0)
        {
            // Alone, the turret looks after itself, at half the rate.
            var t = NearestEnemy(v.X, v.Y, 44);
            if (t != null)
            {
                var err = TurnTurret(v, MathF.Atan2(t.Y - v.Y, t.X - v.X), 0.05f);
                if (MathF.Abs(err) < 0.15f && v.Cool <= 0)
                    FireShell(v, MathF.Sqrt((t.X - v.X) * (t.X - v.X) + (t.Y - v.Y) * (t.Y - v.Y)) - 4, v.Driver, 80);
            }
        }
        foreach (var s in Soldiers)
            if (s.Riding == v) (s.X, s.Y) = (v.X, v.Y);
    }

    private static float TurnTurret(Vehicle v, float want, float rate)
    {
        var d = want - v.Turret;
        while (d > MathF.PI) d -= MathF.PI * 2;
        while (d < -MathF.PI) d += MathF.PI * 2;
        v.Turret += Math.Clamp(d, -rate, rate);
        return d;
    }

    private void FireShell(Vehicle v, float range, int owner, int cool)
    {
        float c = MathF.Cos(v.Turret), s = MathF.Sin(v.Turret);
        Shells.Add(new Shell { X = v.X - 1 + c * 5, Y = v.Y + s * 5, Vx = c, Vy = s, Life = (int)Math.Clamp(range, 8, 40), Owner = owner });
        v.Cool = cool;
        v.Flash = 4;
        Ev(FxKind.Shell, v.X - 1 + c * 6, v.Y + s * 6, owner);
    }

    private void Crush(Vehicle v)
    {
        int x0 = (int)MathF.Floor(v.X - Vehicle.HalfW), x1 = (int)MathF.Floor(v.X + Vehicle.HalfW);
        int y0 = (int)MathF.Floor(v.Y - Vehicle.HalfH), y1 = (int)MathF.Floor(v.Y + Vehicle.HalfH);
        for (var x = x0; x <= x1; x++)
        for (var y = y0; y <= y1; y++)
        {
            var c = At(x, y);
            if (c == Cell.Bag)
            {
                var bag = Bags.FirstOrDefault(b => b.Alive && x >= b.X && x < b.X + b.W && y >= b.Y && y < b.Y + b.H);
                if (bag != null)
                {
                    bag.Alive = false;
                    Fill(bag.X, bag.Y, bag.W, bag.H, Cell.Open);
                    Ev(FxKind.Crush, bag.X + bag.W / 2f, bag.Y + bag.H / 2f, v.Driver);
                }
            }
            else if (c == Cell.Drum) Detonate(x, y);
        }
        for (var i = Enemies.Count - 1; i >= 0; i--)
        {
            if (i >= Enemies.Count) continue;
            var e = Enemies[i];
            if (MathF.Abs(e.X - v.X) > Vehicle.HalfW + 1.5f || MathF.Abs(e.Y - v.Y) > Vehicle.HalfH + 1.5f) continue;
            if (e.Kind == EnemyKind.Jeep)
            {
                Kill(e, v.Driver);
                Explode(e.X, e.Y, 6, -1, Blast.Neutral);
                VehicleDamage(v, 0.1f);
            }
            else
            {
                Ev(FxKind.Crush, e.X, e.Y, v.Driver);
                Kill(e, v.Driver);
            }
        }
    }

    private void VehicleDamage(Vehicle v, float amount)
    {
        v.Hit = 6;
        v.Fuel = Math.Max(0, v.Fuel - amount);
        Ev(FxKind.VehicleHit, v.X, v.Y);
        if (v.Fuel <= 0 && v.Burn == 0 && v.Driver >= 0)
        {
            v.Burn = BurnTicks;
            Ev(FxKind.Burning, v.X, v.Y, -1, v.Burn);
        }
    }

    private void Wreck(Vehicle v)
    {
        v.Dead = true;
        foreach (var s in Soldiers)
            if (s.Riding == v)
            {
                s.Riding = null;
                (s.X, s.Y) = FindFree(v.X, v.Y - 6);
                s.Inv = 0;
                Hurt(s, -1);
            }
        v.Driver = v.Gunner = -1;
        Explode(v.X, v.Y, 10, -1, Blast.Neutral);
    }

    // ---------- Enemies ----------

    private (float X, float Y)? Target(float x, float y)
    {
        (float, float)? best = null;
        var bd = float.MaxValue;
        foreach (var s in Soldiers)
        {
            if (!s.OnFoot) continue;
            var d = (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y);
            if (d < bd) { bd = d; best = (s.X, s.Y); }
        }
        var v = Vehicle;
        if (v != null && !v.Dead && v.Driver >= 0)
        {
            var d = (v.X - x) * (v.X - x) + (v.Y - y) * (v.Y - y);
            if (d < bd) best = (v.X, v.Y);
        }
        return best;
    }

    public Enemy? NearestEnemy(float x, float y, float range)
    {
        Enemy? best = null;
        var bd = range * range;
        foreach (var e in Enemies)
        {
            if (!OnScreen(e.X)) continue;
            var d = (e.X - x) * (e.X - x) + (e.Y - y) * (e.Y - y);
            if (d < bd) { bd = d; best = e; }
        }
        return best;
    }

    private int Mobile => Enemies.Count(e => e.Kind is EnemyKind.Rifle or EnemyKind.Grenadier);

    private void Director()
    {
        var sec = Sector!;
        var cap = (int)MathF.Round(sec.Cap * Pressure);
        foreach (var b in Bunkers)
        {
            if (!b.Alive || b.X < Cam || b.X > Cam + 57) continue;
            if (--b.Cool > 0) continue;
            b.Cool = (int)(220 / Pressure);
            if (Mobile >= cap + 2) continue;
            var (ex, ey) = (b.X + 3.5f, b.Top ? b.Y + 8.5f : b.Y - 2.5f);
            if (BodyFree(ex, ey)) Enemies.Add(NewSoldier(EnemyKind.Rifle, ex, ey));
        }
        if (Locked || SectorTicks < 150 || --spawnCool > 0) return;
        spawnCool = (int)((sec.SpawnEvery + rng.Next(60)) / Pressure);

        foreach (var lane in JeepLanes)
            if (lane > Cam + 30 && lane < Cam + 60 && !Enemies.Any(e => e.Kind == EnemyKind.Jeep) && rng.NextDouble() < 0.4)
            {
                var down = rng.Next(2) == 0;
                Enemies.Add(new Enemy { Kind = EnemyKind.Jeep, X = lane + 0.5f, Y = down ? -4 : 67, Vy = down ? 0.45f : -0.45f, Hp = 4, Cool = 40 });
                return;
            }

        if (Mobile >= cap) return;
        for (var tries = 0; tries < 8; tries++)
        {
            float x, y;
            if (rng.NextDouble() < 0.7) { x = Math.Min(Cam + 66, Length - 3) + 0.5f; y = 5 + rng.Next(54) + 0.5f; }
            else { x = Cam + 34 + rng.Next(26) + 0.5f; y = rng.Next(2) == 0 ? 3.5f : 60.5f; }
            if (!BodyFree(x, y)) continue;
            Enemies.Add(NewSoldier(rng.NextDouble() < sec.GrenadierShare ? EnemyKind.Grenadier : EnemyKind.Rifle, x, y));
            break;
        }
    }

    private Enemy NewSoldier(EnemyKind kind, float x, float y) => new()
    {
        Kind = kind, X = x, Y = y, Cool = 60 + rng.Next(90),
        Keep = kind == EnemyKind.Grenadier ? 20 : 12 + rng.Next(12), Side = rng.Next(2) == 0 ? -1 : 1,
    };

    private void StepEnemy(Enemy e)
    {
        e.Age++;
        if (e.Flash > 0) e.Flash--;
        if (e.Kind == EnemyKind.Jeep)
        {
            e.Y += e.Vy;
            foreach (var s in Soldiers)
                if (s.OnFoot && MathF.Abs(s.X - e.X) < 3 && MathF.Abs(s.Y - e.Y) < 3.5f) { HurtCause = 2; Hurt(s, -1); }
            if (e.Y < -8 || e.Y > 71) { Enemies.Remove(e); return; }
        }
        else if (e.X < Cam - 6) { Enemies.Remove(e); return; }

        var t = Target(e.X, e.Y);
        e.Aiming = false;
        if (t == null) return;
        var (tx, ty) = t.Value;
        float dx = tx - e.X, dy = ty - e.Y, d = MathF.Max(0.01f, MathF.Sqrt(dx * dx + dy * dy));
        if (e.Kind != EnemyKind.Jeep) { e.Fx = dx / d; e.Fy = dy / d; }

        if (e.Kind is EnemyKind.Rifle or EnemyKind.Grenadier)
        {
            if (d > e.Keep)
            {
                if (!MoveBody(ref e.X, ref e.Y, dx / d * EnemySpeed, dy / d * EnemySpeed, false))
                    if (!MoveBody(ref e.X, ref e.Y, 0, e.Side * EnemySpeed, false)) e.Side = -e.Side;
            }
            else if ((Tick + e.Age) % 160 < 70 && !MoveBody(ref e.X, ref e.Y, 0, e.Side * 0.1f, false)) e.Side = -e.Side;
        }

        if (e.Kind == EnemyKind.Sniper) e.Aiming = d < 52 && OnScreen(e.X);
        if (--e.Cool > 0) return;
        var visible = e.Kind == EnemyKind.Jeep ? e.Y > 1 && e.Y < 62 && OnScreen(e.X) : OnScreen(e.X) && e.X < Cam + 62;
        if (!visible) { e.Cool = 10; return; }
        var harder = 1 + (Sector?.Index ?? 0) * 0.1f;
        switch (e.Kind)
        {
            case EnemyKind.Rifle:
                if (d > 48) { e.Cool = 20; return; }
                Shoot(e, tx, ty, EnemyBulletSpeed, 0.25f);
                e.Cool = (int)((120 + rng.Next(120)) / harder);
                break;
            case EnemyKind.Grenadier:
                if (d > 34) { e.Cool = 20; return; }
                Lobs.Add(new Lob { Kind = LobKind.EnemyGrenade, X0 = e.X, Y0 = e.Y, X1 = tx + rng.Next(-3, 4), Y1 = ty + rng.Next(-3, 4), Dur = 60, Owner = -1 });
                e.Cool = (int)((210 + rng.Next(60)) / harder);
                e.Flash = 3;
                break;
            case EnemyKind.Sniper:
                if (d > 52) { e.Cool = 30; return; }
                Shoot(e, tx, ty, 1.0f, 0.04f);
                e.Cool = 240 + rng.Next(80);
                break;
            case EnemyKind.Mortar:
                Lobs.Add(new Lob { Kind = LobKind.Mortar, X0 = e.X, Y0 = e.Y, X1 = tx, Y1 = ty, Dur = 100, Owner = -1 });
                e.Cool = 260 + rng.Next(80);
                e.Flash = 4;
                Ev(FxKind.Throw, e.X, e.Y, -1, 2);
                break;
            case EnemyKind.Jeep:
                Shoot(e, tx, ty, 0.6f, 0.2f);
                e.Cool = 50;
                break;
        }
    }

    private void Shoot(Enemy e, float tx, float ty, float speed, float jitter)
    {
        var a = MathF.Atan2(ty - e.Y, tx - e.X) + ((float)rng.NextDouble() * 2 - 1) * jitter;
        Bullets.Add(new Bullet { X = e.X + MathF.Cos(a) * 2, Y = e.Y + MathF.Sin(a) * 2, Vx = MathF.Cos(a) * speed, Vy = MathF.Sin(a) * speed, Life = 150, Owner = -1 });
        e.Flash = 3;
        Ev(FxKind.EnemyShot, e.X, e.Y);
    }

    private static int Worth(EnemyKind k) => k switch
    {
        EnemyKind.Rifle => 100, EnemyKind.Grenadier => 150, EnemyKind.Jeep => 500, _ => 300,
    };

    private void Kill(Enemy e, int owner)
    {
        if (!Enemies.Remove(e)) return;
        var worth = Worth(e.Kind);
        if (owner >= 0 && owner < Soldiers.Length) Soldiers[owner].Score += worth;
        Mark(e.X, e.Y, 0, 120);
        Ev(FxKind.Kill, e.X, e.Y, owner, worth);
        if (e.Kind == EnemyKind.Jeep) Explode(e.X, e.Y, 5, -1, Blast.Neutral);
    }

    // ---------- The gate ----------

    private void StepGate()
    {
        var g = Gate!;
        if (g.GunFlash > 0) g.GunFlash--;
        foreach (var p in g.Ports)
        {
            if (p.Flash > 0) p.Flash--;
            if (!p.Alive || p.X > Cam + 62) continue;
            if (--p.Cool > 0) continue;
            var t = Target(p.X, p.Y);
            p.Cool = 120 + rng.Next(70);
            if (t == null) continue;
            var a = MathF.Atan2(t.Value.Y - p.Y, t.Value.X - p.X) + ((float)rng.NextDouble() * 2 - 1) * 0.15f;
            Bullets.Add(new Bullet { X = p.X - 2, Y = p.Y, Vx = MathF.Cos(a) * 0.6f, Vy = MathF.Sin(a) * 0.6f, Life = 150, Owner = -1 });
            p.Flash = 6;
            Ev(FxKind.EnemyShot, p.X, p.Y);
        }
        if (!g.Open && g.Ports.All(p => !p.Alive))
        {
            g.Open = true;
            Fill(g.X, 27, 6, 10, Cell.Open);
            Mark(g.X + 3, 32, 4, 200);
            Ev(FxKind.GateOpen, g.X + 3, 32);
        }
        if (!g.Open || g.GunDead) return;
        if (--g.GunCool <= 0)
        {
            g.GunCool = 110;
            g.GunFlash = 6;
            var t = Target(g.GunX, g.GunY);
            if (t != null)
            {
                var a0 = MathF.Atan2(t.Value.Y - g.GunY, t.Value.X - g.GunX);
                for (var i = -2; i <= 2; i++)
                {
                    var a = a0 + i * 0.22f;
                    Bullets.Add(new Bullet { X = g.GunX + MathF.Cos(a) * 3, Y = g.GunY + MathF.Sin(a) * 3, Vx = MathF.Cos(a) * 0.5f, Vy = MathF.Sin(a) * 0.5f, Life = 160, Owner = -1 });
                }
                Ev(FxKind.EnemyShot, g.GunX, g.GunY, -1, 1);
            }
        }
        if (--g.SpawnCool <= 0)
        {
            g.SpawnCool = (int)(260 / Pressure);
            if (Mobile < (int)MathF.Round(5 * Pressure))
            {
                var (x, y) = (g.X + 8.5f, 29.5f + rng.Next(6));
                if (BodyFree(x, y)) Enemies.Add(NewSoldier(EnemyKind.Rifle, x, y));
            }
        }
    }

    private void HitGun(int damage, int owner)
    {
        var g = Gate!;
        if (g.GunDead) return;
        g.GunHp -= damage;
        g.GunFlash = 4;
        Ev(FxKind.GunHit, g.GunX, g.GunY, owner);
        if (g.GunHp > 0) return;
        if (owner >= 0 && owner < Soldiers.Length) Soldiers[owner].Score += 5000;
        Ev(FxKind.GunDown, g.GunX, g.GunY, owner, 5000);
        Mark(g.GunX, g.GunY, 4, 220);
    }

    private void HitPort(Port p, int damage, int owner)
    {
        if (!p.Alive) return;
        p.Hp -= damage;
        p.Flash = 4;
        if (p.Alive) return;
        if (owner >= 0 && owner < Soldiers.Length) Soldiers[owner].Score += 1000;
        Ev(FxKind.PortDown, p.X, p.Y, owner, 1000);
        Mark(p.X + 1, p.Y, 2, 200);
    }

    // ---------- Shots, throws and blasts ----------

    private void StepBullets()
    {
        for (var i = Bullets.Count - 1; i >= 0; i--)
        {
            var b = Bullets[i];
            b.X += b.Vx;
            b.Y += b.Vy;
            if (--b.Life <= 0 || b.Y < 1 || b.Y > 62.9f || b.X < Cam - 2 || b.X > Cam + 66) { Bullets.RemoveAt(i); continue; }
            if (BulletHits(b)) Bullets.RemoveAt(i);
        }
    }

    private bool BulletHits(Bullet b)
    {
        if (b.Owner >= 0)
        {
            if (Versus)
            {
                var o = Soldiers[1 - b.Owner];
                if (o.Standing && o.Inv <= 0 && MathF.Abs(o.X - b.X) < 1.6f && MathF.Abs(o.Y - b.Y) < 1.6f)
                {
                    Hurt(o, b.Owner);
                    return true;
                }
            }
            foreach (var e in Enemies)
            {
                var hit = e.Kind == EnemyKind.Jeep
                    ? MathF.Abs(e.X - b.X) < 2.5f && MathF.Abs(e.Y - b.Y) < 3.5f
                    : MathF.Abs(e.X - b.X) < 1.7f && MathF.Abs(e.Y - b.Y) < 1.7f;
                if (!hit) continue;
                if (--e.Hp <= 0) Kill(e, b.Owner);
                else e.Flash = 3;
                return true;
            }
            if (Gate != null)
            {
                foreach (var p in Gate.Ports)
                    if (p.Alive && MathF.Abs(p.X - b.X) < 2 && MathF.Abs(p.Y - b.Y) < 2)
                    {
                        HitPort(p, 1, b.Owner);
                        return true;
                    }
                if (!Gate.GunDead && MathF.Abs(Gate.GunX - b.X) < 3 && MathF.Abs(Gate.GunY - b.Y) < 3)
                {
                    if (Gate.Open) HitGun(1, b.Owner);
                    else Ev(FxKind.Ricochet, b.X, b.Y);
                    return true;
                }
            }
        }
        else
        {
            var v = Vehicle;
            if (v != null && !v.Dead && v.Driver >= 0 && MathF.Abs(v.X - b.X) < 4.5f && MathF.Abs(v.Y - b.Y) < 3.5f)
            {
                VehicleDamage(v, 0.015f);
                return true;
            }
            foreach (var s in Soldiers)
                if (s.OnFoot && s.Inv <= 0 && MathF.Abs(s.X - b.X) < 1.5f && MathF.Abs(s.Y - b.Y) < 1.5f)
                {
                    HurtCause = 0;
                    Hurt(s, -1);
                    return true;
                }
        }
        var c = At(b.X, b.Y);
        if (!StopsShots(c)) return false;
        if (b.Owner >= 0 && c == Cell.Cage) OpenCage((int)MathF.Floor(b.X), (int)MathF.Floor(b.Y), b.Owner);
        else if (c == Cell.Drum) Detonate((int)MathF.Floor(b.X), (int)MathF.Floor(b.Y));
        else Ev(FxKind.Ricochet, b.X - b.Vx, b.Y - b.Vy);
        return true;
    }

    private void StepLobs()
    {
        for (var i = Lobs.Count - 1; i >= 0; i--)
        {
            var l = Lobs[i];
            if (++l.T < l.Dur) continue;
            Lobs.RemoveAt(i);
            var wet = At(l.X1, l.Y1) == Cell.Water;
            if (wet && l.Kind != LobKind.Flare)
            {
                Ev(FxKind.Splash, l.X1, l.Y1);
                continue;
            }
            switch (l.Kind)
            {
                case LobKind.Grenade: Explode(l.X1, l.Y1, GrenadeRadius, l.Owner, Blast.Friendly); break;
                case LobKind.EnemyGrenade: Explode(l.X1, l.Y1, 4.5f, -1, Blast.Hostile); break;
                case LobKind.Mortar: Explode(l.X1, l.Y1, 5.5f, -1, Blast.Hostile); break;
                case LobKind.Flare:
                    Flares.Add(new Flare { X = l.X1, Y = l.Y1, Life = 300 });
                    Ev(FxKind.Flare, l.X1, l.Y1, l.Owner);
                    break;
            }
        }
    }

    private void StepShells()
    {
        for (var i = Shells.Count - 1; i >= 0; i--)
        {
            var s = Shells[i];
            s.X += s.Vx;
            s.Y += s.Vy;
            var hit = StopsShots(At(s.X, s.Y)) || s.Y < 2 || s.Y > 61 || Enemies.Any(e => MathF.Abs(e.X - s.X) < 2 && MathF.Abs(e.Y - s.Y) < 2);
            if (--s.Life > 0 && !hit) continue;
            Shells.RemoveAt(i);
            Explode(s.X - s.Vx, s.Y - s.Vy, 6, s.Owner, Blast.Friendly);
        }
    }

    public enum Blast { Friendly, Hostile, Neutral }

    private void Explode(float x, float y, float r, int owner, Blast kind)
    {
        Ev(r >= 9 ? FxKind.BigBoom : FxKind.Boom, x, y, owner, (int)r);
        Mark(x, y, (int)(r / 2.5f), 150);
        if (kind != Blast.Hostile)
        {
            for (var i = Enemies.Count - 1; i >= 0; i--)
            {
                if (i >= Enemies.Count) continue;
                var e = Enemies[i];
                if (Dist(e.X, e.Y, x, y) >= r + 1) continue;
                if (e.Kind == EnemyKind.Jeep && (e.Hp -= 3) > 0) { e.Flash = 4; continue; }
                Kill(e, owner);
            }
            foreach (var b in Bunkers)
            {
                if (!b.Alive || x < b.X - r || x > b.X + 7 + r || y < b.Y - r || y > b.Y + 6 + r) continue;
                if (kind == Blast.Neutral && owner < 0 && Dist(b.X + 3.5f, b.Y + 3, x, y) > r) continue;
                b.Alive = false;
                Fill(b.X, b.Y, 7, 6, Cell.Open);
                Mark(b.X + 3.5f, b.Y + 3, 3, 170);
                if (owner >= 0 && owner < Soldiers.Length) Soldiers[owner].Score += 500;
                Ev(FxKind.BunkerDown, b.X + 3.5f, b.Y + 3, owner, 500);
            }
            foreach (var c in Cages)
                if (!c.Open && Dist(c.X + 2.5f, c.Y + 2.5f, x, y) < r + 2.5f) OpenCage(c.X, c.Y, owner);
            if (Gate != null && owner >= 0)
            {
                foreach (var p in Gate.Ports)
                    if (p.Alive && Dist(p.X, p.Y, x, y) < r + 2) HitPort(p, 6, owner);
                if (Gate.Open && !Gate.GunDead && Dist(Gate.GunX, Gate.GunY, x, y) < r + 4) HitGun(8, owner);
            }
        }
        if (kind != Blast.Friendly || Versus)
            foreach (var s in Soldiers)
                if (s.OnFoot && s.Id != owner && Dist(s.X, s.Y, x, y) < r) { HurtCause = 10 + (int)kind; Hurt(s, owner); }
        if (kind != Blast.Friendly && Vehicle is { Dead: false, Driver: >= 0 } v && MathF.Abs(v.X - x) < r + 4 && MathF.Abs(v.Y - y) < r + 3)
            VehicleDamage(v, 0.06f);
        foreach (var d in Drums)
            if (d.Alive && Dist(d.X + 1, d.Y + 1, x, y) < r + 1) Detonate(d.X, d.Y);
    }

    private void Detonate(int cx, int cy)
    {
        var d = Drums.FirstOrDefault(d => d.Alive && cx >= d.X && cx < d.X + 2 && cy >= d.Y && cy < d.Y + 2);
        if (d == null) return;
        d.Alive = false;
        Fill(d.X, d.Y, 2, 2, Cell.Open);
        pendingBlasts.Add((d.X + 1, d.Y + 1, 6));
    }

    private void OpenCage(int cx, int cy, int owner)
    {
        var c = Cages.FirstOrDefault(c => !c.Open && cx >= c.X - 3 && cx < c.X + 8 && cy >= c.Y - 3 && cy < c.Y + 8);
        if (c == null) return;
        c.Open = true;
        Fill(c.X, c.Y, 5, 5, Cell.Open);
        Pows.Add(new Pow { X = c.X + 2.5f, Y = c.Y + 2.5f, Life = 120 });
        if (owner >= 0 && owner < Soldiers.Length) Soldiers[owner].Score += 1000;
        Ev(FxKind.Freed, c.X + 2.5f, c.Y + 2.5f, owner, 1000);
        var s = Soldiers.Where(s => s.Standing).OrderBy(s => Dist(s.X, s.Y, c.X, c.Y)).FirstOrDefault();
        if (s == null) return;
        var kind = gift++ % 3;
        switch (kind)
        {
            case 0: s.Spread = SpreadTicks; break;
            case 1: s.Armour = 1; break;
            default: s.Grenades = MaxGrenades; break;
        }
        Ev(FxKind.Pickup, s.X, s.Y, s.Id, kind);
    }

    private void Mark(float x, float y, int r, int dark)
    {
        int cx = (int)MathF.Floor(x), cy = (int)MathF.Floor(y);
        for (var j = -r; j <= r; j++)
        for (var i = -r; i <= r; i++)
        {
            if (i * i + j * j > r * r + 0.5f) continue;
            int px = cx + i, py = cy + j;
            if (px < 0 || px >= Length || py < 0 || py > 63) continue;
            var k = px * 64 + py;
            Scorch[k] = (byte)Math.Max(Scorch[k], dark - (i * i + j * j) * 12);
        }
    }

    private static float Dist(float ax, float ay, float bx, float by) => MathF.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
}
