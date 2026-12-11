namespace Shatterbelt.Bits;

public enum FieldMode { Solo, Coop, Duel }

public enum FxKind
{
    Fire, Hit, Break, Chain, Blast, ShipDown, ShipUp, Blink, Breaker, OrePick, MeterFull, Power, ShieldPop,
    Heat, Plate, CoreHit, MotherDown, Spit, Swallowed, ExtraLife, Revive,
}

public struct Fx
{
    public FxKind Kind;
    public float X, Y, X2, Y2;
    public int Value, Owner, Tier;
    public Mat Mat;
}

/// <summary>
/// Every rule of Shatterbelt on a 64×64 field that wraps at the edges, stepped 60 times a second.
/// The game around it reads the controllers, times the ticks and draws; this only moves things and
/// reports what happened in <see cref="Events"/>, so the sim can play it headless.
/// </summary>
public sealed class Field
{
    public const int W = 64;
    public const int OreFull = 12, ExtraLifeEvery = 10000, CoopLives = 5, SoloLives = 3, DuelTarget = 5;
    public const int MaxShots = 4, ShotLife = 46, FireCool = 7, HeldCool = 12, TurnRepeat = 4;
    public const float Thrust = 0.017f, Drag = 0.994f, MaxSpeed = 0.8f, ShotSpeed = 1.05f;
    public const int BlinkCool = 120, BlinkDistance = 12, RespawnTicks = 100, SpawnInv = 150, PowerTicks = 600;
    public const int OreLife = 600, HeatWindow = 60, BeaconTicks = 300, ChainDelay = 9;
    public const float WellX = 32, WellY = 32;

    public readonly FieldMode Mode;
    public readonly Ship[] Ships;
    public readonly List<Rock> Rocks = new();
    public readonly List<Shot> Shots = new();
    public readonly List<Ore> Ores = new();
    public readonly List<Wave> Waves = new();
    public readonly List<Beacon> Beacons = new();
    public readonly List<Fx> Events = new();
    private readonly List<(Rock Rock, int At, int By)> fuse = new();
    private readonly Random random;

    public Mother? Mother { get; private set; }
    public Sector Sector { get; private set; } = Sector.Get(1);
    public int Tick { get; private set; }
    public int TeamLives { get; private set; } = CoopLives;
    public bool Well => Sector.Special == Special.Well && Mode != FieldMode.Duel;
    public bool Dark => Sector.Special == Special.Eclipse && Mode != FieldMode.Duel;
    public bool Cleared => Mode != FieldMode.Duel && Rocks.Count == 0 && Mother == null && fuse.Count == 0;
    public int Swallowed { get; private set; }
    public int RocksBroken { get; private set; }

    /// <summary>The game is over: every ship is out, or someone reached five kills in the duel.</summary>
    public bool Over => Mode == FieldMode.Duel ? Ships.Any(s => s.Kills >= DuelTarget) : Ships.All(s => s.Out);

    public int TeamScore => Ships.Sum(s => s.Score);

    public Field(FieldMode mode, Random random)
    {
        Mode = mode;
        this.random = random;
        Ships = mode == FieldMode.Solo ? new[] { new Ship { Id = 0 } } : new[] { new Ship { Id = 0 }, new Ship { Id = 1 } };
        foreach (var s in Ships) s.Lives = mode == FieldMode.Solo ? SoloLives : 0;
        if (mode == FieldMode.Duel)
        {
            (Ships[0].HomeX, Ships[0].HomeY, Ships[0].HomeHeading) = (32, 54, 12);
            (Ships[1].HomeX, Ships[1].HomeY, Ships[1].HomeHeading) = (32, 10, 4);
            foreach (var s in Ships) s.Shield = true;
        }
        foreach (var s in Ships) PlaceHome(s);
    }

    private float R01 => (float)random.NextDouble();

    // ---------- Sectors ----------

    /// <summary>Clears the field and lays out a sector. Ships keep their score, ore and lives.</summary>
    public void Load(Sector sector)
    {
        Sector = sector;
        Rocks.Clear();
        Shots.Clear();
        Ores.Clear();
        Waves.Clear();
        fuse.Clear();
        Mother = null;
        if (Mode != FieldMode.Duel)
        {
            var homeY = Well ? 54f : sector.Special == Special.Mother ? 50 : 40;
            if (Mode == FieldMode.Solo) (Ships[0].HomeX, Ships[0].HomeY, Ships[0].HomeHeading) = (32, homeY, 12);
            else
            {
                (Ships[0].HomeX, Ships[0].HomeY, Ships[0].HomeHeading) = (24, homeY, 12);
                (Ships[1].HomeX, Ships[1].HomeY, Ships[1].HomeHeading) = (40, homeY, 12);
            }
        }
        foreach (var s in Ships)
        {
            if (s.Out) continue;
            if (s.Alive && Mode != FieldMode.Duel) PlaceHome(s);
            s.Inv = Math.Max(s.Inv, SpawnInv);
        }
        if (Mode == FieldMode.Duel)
        {
            Add(3, 3, Mat.Stone);
            Add(1, 3, Mat.Iron);
            Add(1, 2, Mat.Gem);
            return;
        }
        if (sector.Special == Special.Mother)
        {
            var m = new Mother { X = 32, Y = 22, Vx = 0.04f, Vy = 0.025f, Spin = 0.012f, CoreMax = 8 + 4 * sector.Cycle, SpitTimer = 300 };
            m.Core = m.CoreMax;
            Array.Fill(m.Plate, 2 + sector.Cycle);
            Mother = m;
            Add(2, 2, Mat.Stone);
            return;
        }
        if (sector.Special == Special.Volatile)
        {
            Add(sector.Big, 3, Mat.Stone);
            var (cx, cy) = FreeSpot(16);
            var vx = (R01 - 0.5f) * 0.12f;
            var vy = (R01 - 0.5f) * 0.12f;
            for (var i = 0; i < sector.Volt; i++)
            {
                var a = i * MathF.PI * 2 / sector.Volt;
                var ring = i % 2 == 0 ? 9f : 5f;
                Rocks.Add(MakeRock(Wrap(cx + MathF.Cos(a) * ring), Wrap(cy + MathF.Sin(a) * ring), i < 2 ? 3 : 2, Mat.Volt, vx, vy));
            }
            Add(sector.Gems, 2, Mat.Gem);
            return;
        }
        var stone = Math.Max(1, sector.Big - sector.Ice - sector.Iron - sector.Volt);
        Add(stone, 3, Mat.Stone);
        Add(sector.Ice, 3, Mat.Ice);
        Add(sector.Iron, 3, Mat.Iron);
        Add(sector.Volt, 2, Mat.Volt);
        Add(sector.Gems, 2, Mat.Gem);
    }

    private void Add(int count, int tier, Mat mat)
    {
        for (var i = 0; i < count; i++)
        {
            var (x, y) = FreeSpot(20);
            Rocks.Add(MakeRock(x, y, tier, mat));
        }
    }

    /// <summary>A place at least <paramref name="clear"/> from every ship, out of the well and clear of the mother rock.</summary>
    private (float, float) FreeSpot(float clear)
    {
        for (var tries = 0; ; tries++)
        {
            float x = R01 * W, y = R01 * W;
            var c = tries > 200 ? clear / 2 : clear;
            if (Ships.Any(s => !s.Out && Dist(x, y, s.X, s.Y) < c)) continue;
            if (Ships.Any(s => !s.Out && Dist(x, y, s.HomeX, s.HomeY) < c)) continue;
            if (Well && Dist(x, y, WellX, WellY) < 14) continue;
            if (Mother != null && Dist(x, y, Mother.X, Mother.Y) < 18) continue;
            return (x, y);
        }
    }

    public Rock MakeRock(float x, float y, int tier, Mat mat, float? vx = null, float? vy = null)
    {
        var n = 7 + tier * 2;
        var r = tier switch { 1 => 2.3f, 2 => 4.2f, _ => 7f };
        var verts = new float[n];
        for (var i = 0; i < n; i++) verts[i] = r * (0.74f + R01 * 0.36f);
        var speed = (0.55f - tier * 0.1f) * (0.6f + R01 * 0.6f) * 0.5f * Sector.Speed;
        var a = R01 * MathF.PI * 2;
        return new Rock
        {
            X = x, Y = y, Tier = tier, Mat = mat, R = r, Verts = verts,
            Vx = vx ?? MathF.Cos(a) * speed, Vy = vy ?? MathF.Sin(a) * speed,
            Angle = R01 * 7, Spin = (R01 - 0.5f) * 0.03f,
            Hp = mat == Mat.Iron ? 3 : mat == Mat.Gem ? 2 : 1,
            Born = Tick,
        };
    }

    // ---------- The tick ----------

    public void Step(ShipInput[] inputs)
    {
        Events.Clear();
        Tick++;
        for (var i = 0; i < Ships.Length; i++) StepShip(Ships[i], i < inputs.Length ? inputs[i] : default);
        StepShots();
        StepFuse();
        StepRocks();
        if (Mother != null) StepMother();
        StepOre();
        StepWaves();
        StepBeacons();
        if (Mode == FieldMode.Duel) Refill();
    }

    private void StepShip(Ship s, ShipInput input)
    {
        if (s.Out) return;
        if (s.Dead > 0)
        {
            if (Mode == FieldMode.Coop && Beacons.Any(b => b.Ship == s.Id)) return;
            if (s.Dead > 1) { s.Dead--; return; }
            // Wait for the home spot to clear, for a while.
            if (!HomeClear(s) && s.Inv > -240) { s.Inv--; return; }
            Respawn(s, s.HomeX, s.HomeY, s.HomeHeading);
            return;
        }
        if (s.Inv > 0) s.Inv--;
        if (s.Cool > 0) s.Cool--;
        if (s.BlinkCool > 0) s.BlinkCool--;
        if (s.PowerTicks > 0 && --s.PowerTicks == 0) s.Power = Power.None;
        if (Tick - s.HeatAt > HeatWindow) s.Heat = 1;

        if (input.Turn != 0)
        {
            if (s.TurnHold % TurnRepeat == 0) s.Heading = (s.Heading + input.Turn + 16) % 16;
            s.TurnHold++;
        }
        else s.TurnHold = 0;

        s.Thrusting = input.Thrust;
        if (s.Thrusting)
        {
            s.Vx += MathF.Cos(s.Angle) * Thrust;
            s.Vy += MathF.Sin(s.Angle) * Thrust;
        }
        if (Well) Pull(ref s.Vx, ref s.Vy, s.X, s.Y, 1.5f);
        s.Vx *= Drag;
        s.Vy *= Drag;
        var v = MathF.Sqrt(s.Vx * s.Vx + s.Vy * s.Vy);
        if (v > MaxSpeed)
        {
            s.Vx *= MaxSpeed / v;
            s.Vy *= MaxSpeed / v;
        }
        s.X = Wrap(s.X + s.Vx);
        s.Y = Wrap(s.Y + s.Vy);

        if (input.FirePressed && s.Cool <= HeldCool - FireCool) s.Cool = 0;
        if ((input.Fire || input.FirePressed) && s.Cool == 0) TryFire(s);
        if (input.Blink) TryBlink(s);
        if (input.Breaker) TryBreaker(s);

        if (Well && Dist(s.X, s.Y, WellX, WellY) < 2.5f)
        {
            Kill(s);
            Events.Add(new Fx { Kind = FxKind.Swallowed, X = WellX, Y = WellY, Owner = s.Id });
        }
    }

    private bool HomeClear(Ship s) =>
        Rocks.All(r => Dist(r.X, r.Y, s.HomeX, s.HomeY) > r.R + 9) &&
        (Mother == null || Dist(Mother.X, Mother.Y, s.HomeX, s.HomeY) > Mother.ShellOut + 6);

    private void PlaceHome(Ship s)
    {
        s.X = s.HomeX;
        s.Y = s.HomeY;
        s.Heading = s.HomeHeading;
        s.Vx = s.Vy = 0;
    }

    private void Respawn(Ship s, float x, float y, int heading)
    {
        s.Dead = 0;
        s.X = x;
        s.Y = y;
        s.Heading = heading;
        s.Vx = s.Vy = 0;
        s.Inv = SpawnInv;
        s.Heat = 1;
        s.Cool = 20;
        // In the duel every life starts with a shield, so a kill takes two hits.
        if (Mode == FieldMode.Duel) s.Shield = true;
        Events.Add(new Fx { Kind = FxKind.ShipUp, X = x, Y = y, Owner = s.Id });
    }

    public int ShotsInFlight(int owner) => Shots.Count(b => b.Owner == owner);

    private void TryFire(Ship s)
    {
        var spread = s.Power == Power.Spread;
        if (ShotsInFlight(s.Id) >= (spread ? MaxShots * 2 + 1 : MaxShots)) return;
        foreach (var d in spread ? new[] { -1, 0, 1 } : new[] { 0 })
        {
            var a = s.Angle + d * 0.22f;
            Shots.Add(new Shot
            {
                X = s.X + MathF.Cos(a) * 3, Y = s.Y + MathF.Sin(a) * 3, Px = s.X, Py = s.Y,
                Vx = MathF.Cos(a) * ShotSpeed + s.Vx * 0.6f, Vy = MathF.Sin(a) * ShotSpeed + s.Vy * 0.6f,
                Life = ShotLife, Owner = s.Id, Pierce = s.Power == Power.Pierce,
            });
        }
        s.Cool = HeldCool;
        Events.Add(new Fx { Kind = FxKind.Fire, X = s.X + MathF.Cos(s.Angle) * 3, Y = s.Y + MathF.Sin(s.Angle) * 3, Owner = s.Id });
    }

    private void TryBlink(Ship s)
    {
        if (s.BlinkCool > 0) return;
        var (fx, fy) = (s.X, s.Y);
        s.X = Wrap(s.X + MathF.Cos(s.Angle) * BlinkDistance);
        s.Y = Wrap(s.Y + MathF.Sin(s.Angle) * BlinkDistance);
        s.Inv = Math.Max(s.Inv, 16);
        s.BlinkCool = BlinkCool;
        Events.Add(new Fx { Kind = FxKind.Blink, X = fx, Y = fy, X2 = s.X, Y2 = s.Y, Owner = s.Id });
    }

    private void TryBreaker(Ship s)
    {
        if (!s.BreakerReady) return;
        s.Ore = 0;
        Waves.Add(new Wave { X = s.X, Y = s.Y, R = 2, Max = 30, Grow = 1, Breaker = true, Owner = s.Id, Born = Tick });
        Events.Add(new Fx { Kind = FxKind.Breaker, X = s.X, Y = s.Y, Owner = s.Id });
    }

    private void StepShots()
    {
        foreach (var b in Shots)
        {
            b.Px = b.X;
            b.Py = b.Y;
            if (Well) Pull(ref b.Vx, ref b.Vy, b.X, b.Y, 7);
            b.X = Wrap(b.X + b.Vx);
            b.Y = Wrap(b.Y + b.Vy);
            b.Life--;
            foreach (var r in Rocks)
            {
                if (Dist(r.X, r.Y, b.X, b.Y) >= r.HitR + 0.5f) continue;
                if (b.Pierce && r.Tier == 1)
                {
                    BreakRock(r, b.Owner);
                    break;
                }
                HitRock(r, b);
                b.Life = 0;
                break;
            }
            if (b.Life > 0 && Mother != null) HitMother(b);
            if (b.Life > 0 && Mode == FieldMode.Duel)
            {
                var rival = Ships[1 - b.Owner];
                if (rival.Alive && Dist(rival.X, rival.Y, b.X, b.Y) < 1.8f)
                {
                    Hurt(rival);
                    b.Life = 0;
                }
            }
            if (b.Life > 0 && Well && Dist(b.X, b.Y, WellX, WellY) < 2) b.Life = 0;
        }
        Shots.RemoveAll(b => b.Life <= 0);
    }

    private void HitRock(Rock r, Shot b)
    {
        r.Hp--;
        r.Flash = 4;
        // The shot knocks the rock back: more for small ones.
        var k = 0.1f / r.Tier;
        r.Vx += b.Vx * k;
        r.Vy += b.Vy * k;
        if (r.Mat == Mat.Iron) r.Heat = Math.Min(1, r.Heat + 0.4f);
        if (r.Hp <= 0) BreakRock(r, b.Owner);
        else Events.Add(new Fx { Kind = FxKind.Hit, X = b.X, Y = b.Y, Mat = r.Mat, Tier = r.Tier, Owner = b.Owner });
    }

    /// <summary>Points for breaking a rock, before the heat multiplier.</summary>
    public static int Points(int tier, Mat mat)
    {
        if (mat == Mat.Gem) return 200;
        var p = tier switch { 1 => 100, 2 => 50, _ => 20 };
        return mat == Mat.Iron ? p * 2 : p;
    }

    public void BreakRock(Rock r, int by)
    {
        if (!Rocks.Remove(r)) return;
        RocksBroken++;
        Events.Add(new Fx { Kind = FxKind.Break, X = r.X, Y = r.Y, Mat = r.Mat, Tier = r.Tier, Owner = by });
        if (by >= 0 && by < Ships.Length)
        {
            var s = Ships[by];
            s.Heat = Tick - s.HeatAt <= HeatWindow ? Math.Min(8, s.Heat + 1) : 1;
            s.HeatAt = Tick;
            if (s.Heat >= 3) Events.Add(new Fx { Kind = FxKind.Heat, X = r.X, Y = r.Y, Value = s.Heat, Owner = by });
            Award(s, Points(r.Tier, r.Mat) * s.Heat);
        }

        var drops = r.Tier + (random.Next(2) == 0 ? 1 : 0);
        for (var j = 0; j < drops; j++)
        {
            var a = R01 * MathF.PI * 2;
            Ores.Add(new Ore { X = r.X, Y = r.Y, Vx = MathF.Cos(a) * 0.18f + r.Vx, Vy = MathF.Sin(a) * 0.18f + r.Vy, Life = OreLife, Gem = r.Mat == Mat.Gem && j == 0 });
        }

        if (r.Mat == Mat.Volt)
        {
            var reach = 11 + r.Tier * 2;
            Waves.Add(new Wave { X = r.X, Y = r.Y, R = 1, Max = 9 + r.Tier * 2, Grow = 0.6f, Owner = by, Tier = r.Tier, Born = Tick });
            Events.Add(new Fx { Kind = FxKind.Blast, X = r.X, Y = r.Y, Tier = r.Tier, Owner = by });
            foreach (var o in Rocks)
                if (o.Mat == Mat.Volt && Dist(o.X, o.Y, r.X, r.Y) < reach && fuse.All(f => f.Rock != o))
                {
                    fuse.Add((o, Tick + ChainDelay, by));
                    Events.Add(new Fx { Kind = FxKind.Chain, X = r.X, Y = r.Y, X2 = r.X + Delta(o.X - r.X), Y2 = r.Y + Delta(o.Y - r.Y) });
                }
        }

        if (r.Tier > 1)
        {
            var n = r.Mat == Mat.Ice ? 3 : 2;
            for (var j = 0; j < n; j++)
            {
                var a = R01 * MathF.PI * 2;
                var sp = r.Mat == Mat.Ice ? 0.36f : 0.2f + R01 * 0.1f;
                var child = MakeRock(r.X, r.Y, r.Tier - 1, r.Mat == Mat.Gem ? Mat.Stone : r.Mat, r.Vx + MathF.Cos(a) * sp, r.Vy + MathF.Sin(a) * sp);
                if (r.Mat == Mat.Ice) child.Melt = 300 + random.Next(120);
                Rocks.Add(child);
            }
        }
    }

    private void Award(Ship s, int points)
    {
        s.Score += points;
        if (Mode == FieldMode.Duel) return;
        var total = Mode == FieldMode.Coop ? TeamScore : s.Score;
        var tracker = Ships[0];
        while (total >= tracker.NextLifeAt)
        {
            tracker.NextLifeAt = NextLife(tracker.NextLifeAt);
            if (Mode == FieldMode.Coop) TeamLives = Math.Min(9, TeamLives + 1);
            else s.Lives = Math.Min(9, s.Lives + 1);
            Events.Add(new Fx { Kind = FxKind.ExtraLife, X = s.X, Y = s.Y, Owner = s.Id });
        }
    }

    /// <summary>Extra ships at 10k, 30k, 60k and 100k, then every 100k: heat makes scores climb fast.</summary>
    public static int NextLife(int at) => at switch { < 30000 => 30000, < 60000 => 60000, < 100000 => 100000, _ => at + 100000 };

    private void StepFuse()
    {
        for (var i = fuse.Count - 1; i >= 0; i--)
        {
            var (rock, at, by) = fuse[i];
            if (!Rocks.Contains(rock)) { fuse.RemoveAt(i); continue; }
            if (Tick < at) continue;
            fuse.RemoveAt(i);
            BreakRock(rock, by);
        }
    }

    private void StepRocks()
    {
        for (var i = Rocks.Count - 1; i >= 0; i--)
        {
            if (i >= Rocks.Count) continue;
            var r = Rocks[i];
            if (Well)
            {
                Pull(ref r.Vx, ref r.Vy, r.X, r.Y, 1.6f);
                if (Dist(r.X, r.Y, WellX, WellY) < 2.5f)
                {
                    Rocks.RemoveAt(i);
                    Swallowed++;
                    Events.Add(new Fx { Kind = FxKind.Swallowed, X = WellX, Y = WellY, Mat = r.Mat, Tier = r.Tier, Owner = -1 });
                    continue;
                }
            }
            r.X = Wrap(r.X + r.Vx);
            r.Y = Wrap(r.Y + r.Vy);
            r.Angle += r.Spin;
            if (r.Flash > 0) r.Flash--;
            r.Heat *= 0.997f;
            var v = MathF.Sqrt(r.Vx * r.Vx + r.Vy * r.Vy);
            var max = (r.Tier == 1 ? 0.55f : 0.4f) * Sector.Speed;
            if (v > max)
            {
                r.Vx *= max / v;
                r.Vy *= max / v;
            }
            if (r.Melt > 0 && --r.Melt == 0)
            {
                Rocks.RemoveAt(i);
                Events.Add(new Fx { Kind = FxKind.Hit, X = r.X, Y = r.Y, Mat = Mat.Ice, Tier = 0, Owner = -1 });
                continue;
            }
            foreach (var s in Ships)
                if (s.Alive && Dist(r.X, r.Y, s.X, s.Y) < r.HitR + 1.2f)
                    Hurt(s);
        }
    }

    private void HitMother(Shot b)
    {
        var m = Mother!;
        var dx = Delta(b.X - m.X);
        var dy = Delta(b.Y - m.Y);
        var d = MathF.Sqrt(dx * dx + dy * dy);
        if (d < Mother.CoreR)
        {
            b.Life = 0;
            m.Core--;
            m.Flash = 5;
            Award(Ships[b.Owner], 100);
            Events.Add(new Fx { Kind = FxKind.CoreHit, X = b.X, Y = b.Y, Value = m.Core, Owner = b.Owner });
            if (m.Core <= 0) KillMother(b.Owner);
            return;
        }
        if (d is > Mother.ShellIn and < Mother.ShellOut)
        {
            var i = m.PlateAt(MathF.Atan2(dy, dx));
            if (m.Plate[i] <= 0) return;
            b.Life = 0;
            DamagePlate(i, b.Owner, b.X, b.Y);
        }
    }

    private void DamagePlate(int i, int by, float x, float y)
    {
        var m = Mother!;
        if (--m.Plate[i] > 0)
        {
            Events.Add(new Fx { Kind = FxKind.Hit, X = x, Y = y, Mat = Mat.Iron, Tier = 3, Owner = by });
            return;
        }
        Award(Ships[by], 50);
        var a = m.Angle + (i + 0.5f) * MathF.PI * 2 / Mother.Plates;
        var px = Wrap(m.X + MathF.Cos(a) * 11.5f);
        var py = Wrap(m.Y + MathF.Sin(a) * 11.5f);
        Rocks.Add(MakeRock(px, py, 1, Mat.Stone, MathF.Cos(a) * 0.25f + m.Vx, MathF.Sin(a) * 0.25f + m.Vy));
        Events.Add(new Fx { Kind = FxKind.Plate, X = px, Y = py, Owner = by });
    }

    private void KillMother(int by)
    {
        var m = Mother!;
        Mother = null;
        Award(Ships[by], 2500);
        Events.Add(new Fx { Kind = FxKind.MotherDown, X = m.X, Y = m.Y, Owner = by });
        for (var i = 0; i < 4; i++) Rocks.Add(MakeRock(m.X, m.Y, 2, i == 0 ? Mat.Gem : Mat.Stone));
        for (var i = 0; i < 10; i++)
        {
            var a = R01 * MathF.PI * 2;
            Ores.Add(new Ore { X = m.X, Y = m.Y, Vx = MathF.Cos(a) * 0.3f, Vy = MathF.Sin(a) * 0.3f, Life = OreLife });
        }
    }

    private void StepMother()
    {
        var m = Mother!;
        m.X = Wrap(m.X + m.Vx);
        m.Y = Wrap(m.Y + m.Vy);
        m.Angle += m.Spin;
        if (m.Flash > 0) m.Flash--;
        // Every few seconds it spits a small rock out through a gap in its shell.
        if (--m.SpitTimer <= 0)
        {
            m.SpitTimer = 300 / (1 + Sector.Cycle);
            var gaps = Enumerable.Range(0, Mother.Plates).Where(i => m.Plate[i] <= 0).ToList();
            if (gaps.Count > 0)
            {
                var i = gaps[random.Next(gaps.Count)];
                var a = m.Angle + (i + 0.5f) * MathF.PI * 2 / Mother.Plates;
                Rocks.Add(MakeRock(Wrap(m.X + MathF.Cos(a) * 14), Wrap(m.Y + MathF.Sin(a) * 14), 1, Mat.Stone, MathF.Cos(a) * 0.3f, MathF.Sin(a) * 0.3f));
                Events.Add(new Fx { Kind = FxKind.Spit, X = m.X, Y = m.Y });
            }
        }
        foreach (var s in Ships)
        {
            if (!s.Alive) continue;
            var dx = Delta(s.X - m.X);
            var dy = Delta(s.Y - m.Y);
            var d = MathF.Sqrt(dx * dx + dy * dy);
            if (d >= Mother.ShellOut + 1) continue;
            // The shell shoves ships away; touching the shell or core is fatal.
            if (d > 0.01f)
            {
                s.Vx += dx / d * 0.15f;
                s.Vy += dy / d * 0.15f;
            }
            if (d < Mother.ShellOut) Hurt(s);
        }
    }

    private void StepOre()
    {
        foreach (var o in Ores)
        {
            Ship? near = null;
            var nd = float.MaxValue;
            foreach (var s in Ships)
            {
                if (!s.Alive) continue;
                var d = Dist(s.X, s.Y, o.X, o.Y);
                if (d < nd) { nd = d; near = s; }
            }
            if (near != null && nd < 9)
            {
                o.Vx += Delta(near.X - o.X) / nd * 0.03f;
                o.Vy += Delta(near.Y - o.Y) / nd * 0.03f;
            }
            if (near != null && nd < 2.6f)
            {
                o.Life = 0;
                Collect(near, o);
                continue;
            }
            o.Vx *= 0.985f;
            o.Vy *= 0.985f;
            o.X = Wrap(o.X + o.Vx);
            o.Y = Wrap(o.Y + o.Vy);
            o.Life--;
        }
        Ores.RemoveAll(o => o.Life <= 0);
    }

    private void Collect(Ship s, Ore o)
    {
        if (o.Gem)
        {
            var pick = random.Next(3);
            if (pick == 2)
            {
                s.Shield = true;
                Events.Add(new Fx { Kind = FxKind.Power, X = o.X, Y = o.Y, Value = 2, Owner = s.Id });
            }
            else
            {
                s.Power = pick == 0 ? Power.Spread : Power.Pierce;
                s.PowerTicks = PowerTicks;
                Events.Add(new Fx { Kind = FxKind.Power, X = o.X, Y = o.Y, Value = pick, Owner = s.Id });
            }
            return;
        }
        Award(s, 5);
        if (s.Ore >= OreFull) return;
        s.Ore++;
        Events.Add(new Fx { Kind = s.Ore == OreFull ? FxKind.MeterFull : FxKind.OrePick, X = o.X, Y = o.Y, Value = s.Ore, Owner = s.Id });
    }

    private void StepWaves()
    {
        // Index loop: a blast can set off a volatile rock, which adds a wave of its own.
        var count = Waves.Count;
        for (var wi = 0; wi < count; wi++)
        {
            var w = Waves[wi];
            w.R += w.Grow;
            for (var i = Rocks.Count - 1; i >= 0; i--)
            {
                if (i >= Rocks.Count) continue;
                var r = Rocks[i];
                if (r.Born >= w.Born || MathF.Abs(Dist(r.X, r.Y, w.X, w.Y) - w.R) >= r.R + 1) continue;
                if (w.Breaker) BreakRock(r, w.Owner);
                else if (r.Mat == Mat.Volt && fuse.All(f => f.Rock != r)) fuse.Add((r, Tick + 3, w.Owner));
            }
            if (!w.Breaker && w.R < w.Max * 0.8f)
                foreach (var s in Ships)
                    if (s.Alive && MathF.Abs(Dist(s.X, s.Y, w.X, w.Y) - w.R) < 1.5f)
                        Hurt(s);
            if (w.Breaker && Mother != null)
            {
                var m = Mother;
                if (MathF.Abs(Dist(m.X, m.Y, w.X, w.Y) - w.R) < 1)
                {
                    // The shockwave cracks the plates facing it.
                    var a = MathF.Atan2(Delta(w.Y - m.Y), Delta(w.X - m.X));
                    for (var k = -2; k <= 2; k++)
                    {
                        var i = (m.PlateAt(a) + k + Mother.Plates) % Mother.Plates;
                        if (Mother != null && m.Plate[i] > 0) DamagePlate(i, w.Owner, m.X + MathF.Cos(a) * 12, m.Y + MathF.Sin(a) * 12);
                    }
                }
            }
        }
        Waves.RemoveAll(w => w.R >= w.Max);
    }

    private void StepBeacons()
    {
        for (var i = Beacons.Count - 1; i >= 0; i--)
        {
            var b = Beacons[i];
            var ship = Ships[b.Ship];
            var partner = Ships[1 - b.Ship];
            if (partner.Alive && Dist(partner.X, partner.Y, b.X, b.Y) < 4)
            {
                Beacons.RemoveAt(i);
                Respawn(ship, b.X, b.Y, partner.Heading);
                Events.Add(new Fx { Kind = FxKind.Revive, X = b.X, Y = b.Y, Owner = ship.Id });
                continue;
            }
            if (--b.Ticks > 0) continue;
            Beacons.RemoveAt(i);
            if (TeamLives > 0)
            {
                TeamLives--;
                ship.Dead = 1;
            }
            else ship.Out = true;
        }
    }

    /// <summary>A ship is hit: a shield soaks it, otherwise it's destroyed.</summary>
    public void Hurt(Ship s)
    {
        if (!s.Alive || s.Inv > 0) return;
        if (s.Shield)
        {
            s.Shield = false;
            s.Inv = 60;
            Events.Add(new Fx { Kind = FxKind.ShieldPop, X = s.X, Y = s.Y, Owner = s.Id });
            return;
        }
        Kill(s);
    }

    private void Kill(Ship s)
    {
        if (!s.Alive) return;
        Events.Add(new Fx { Kind = FxKind.ShipDown, X = s.X, Y = s.Y, Owner = s.Id });
        s.Dead = RespawnTicks;
        s.Inv = 0;
        s.Power = Power.None;
        s.PowerTicks = 0;
        s.Shield = false;
        s.Heat = 1;
        s.Thrusting = false;
        switch (Mode)
        {
            case FieldMode.Solo:
                s.Lives--;
                s.Ore = 0;
                if (s.Lives <= 0) s.Out = true;
                break;
            case FieldMode.Coop:
                s.Ore = 0;
                Beacons.Add(new Beacon { X = s.X, Y = s.Y, Ticks = BeaconTicks, Ship = s.Id });
                break;
            case FieldMode.Duel:
                Ships[1 - s.Id].Kills++;
                s.Ore /= 2;
                break;
        }
    }

    private void Refill()
    {
        if (Tick % 240 != 0) return;
        var mass = Rocks.Sum(r => r.Tier);
        if (mass >= 9) return;
        var (x, y) = FreeSpot(20);
        Rocks.Add(MakeRock(x, y, 3, random.Next(4) == 0 ? Mat.Iron : random.Next(6) == 0 ? Mat.Volt : Mat.Stone));
        if (random.Next(3) == 0)
        {
            (x, y) = FreeSpot(20);
            Rocks.Add(MakeRock(x, y, 2, Mat.Gem));
        }
    }

    // ---------- Geometry on the wrapped field ----------

    /// <summary>The gravity well's pull: the same law for everything, scaled by <paramref name="k"/>.</summary>
    private static void Pull(ref float vx, ref float vy, float x, float y, float k)
    {
        var dx = WellX - x;
        var dy = WellY - y;
        var d2 = dx * dx + dy * dy + 30;
        var d = MathF.Sqrt(d2);
        vx += dx / d * k * 0.75f / d2;
        vy += dy / d * k * 0.75f / d2;
    }

    public static float Wrap(float v) => (v % W + W) % W;
    public static float Delta(float d) => d > W / 2f ? d - W : d < -W / 2f ? d + W : d;

    public static float Dist(float x1, float y1, float x2, float y2)
    {
        var dx = Delta(x1 - x2);
        var dy = Delta(y1 - y2);
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}
