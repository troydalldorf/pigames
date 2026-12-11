namespace Delvebound.Bits;

public enum FieldMode { Solo, Coop }

/// <summary>One seat's controls for a tick: the stick and which buttons are held.</summary>
public struct HeroInput
{
    public int Dx, Dy;
    public bool Red, Green, Blue;
}

public enum FxKind
{
    Swing, Hit, Kill, Hurt, Down, Revived, Lantern, LevelUp, Loot, Pickup, Spark, Heal, Ammo, Melt,
    Shot, ShotHit, Roll, Relic, Spawn, Seal, Unseal, RoomClear, Chest, Break, Zap, Chain, Toll, Summon,
    Rubble, Crack, BossDown, Puff, Blink, Charged, Spin, Burn, Telegraph, Smash, Leap, Bolt, Enter,
}

/// <summary>Something that happened this tick, for the renderer and the sound.</summary>
public readonly record struct Fx(FxKind Kind, float X, float Y, int Owner = -1, float Value = 0, float X2 = 0, float Y2 = 0, bool Big = false);

public sealed class Hero
{
    public int Id;
    public Profile Profile = new();
    public float X, Y, Fx = 0, Fy = 1;
    public float Hp, MaxHp;
    public bool Down;
    public int Revive, Hurt, LastHurt = -999;
    public int Swing, SwingLen, SwingHitAt, Combo, ComboWindow, Charge;
    public bool SwingQueued;
    public int ShotCd, Ammo, MaxAmmo, AmmoRegen;
    public int Roll, RollCd;
    public float Rx, Ry;
    public int RelicCd, RelicMax;
    public int LeashPush;
    public float Walk;
    public bool Moving;
    public bool RedWas, GreenWas, BlueWas;
    // Stats, from the profile.
    public float MeleeDmg, Reach, Arc, Knock, RangedDmg, ShotSpeed, Speed, Regen;
    public int SwingTicks, ShotCdMax, RollCdMax;
    // This delve.
    public int Kills, XpGained, Levels, Found;

    public bool Alive => !Down;
    public bool Has(Perk p) => Profile.Melee.Has(p) || Profile.Ranged.Has(p) || Profile.Armour.Has(p);
    public bool Charged => Charge >= Field.ChargeTicks;
}

public enum FoeKind { Gnawer, Husk, Bone, Spore, Nest, Bell }

public sealed class Foe
{
    public FoeKind Kind;
    public float X, Y, Fx = 0, Fy = 1, Kx, Ky, Vx, Vy;
    public float Hp, MaxHp;
    public int Level;
    public bool Elite, Dead;
    public int Room = -1;
    public int Cd, Wind, Leap, Stun, Flash, Spawn, Burn, Anim;
    public float BurnDmg;
    public int Children;
    public Foe? Parent;
    // The bell.
    public int Phase = 1, Act, ActT, Lift;
    public float Spiral;

    public float Radius => Kind switch { FoeKind.Bell => 6.5f, FoeKind.Husk => 2.6f, FoeKind.Nest => 3f, FoeKind.Spore => 2.2f, _ => 1.7f };
    public bool Fixed => Kind is FoeKind.Nest or FoeKind.Bell;
    public bool Active => Spawn == 0 && !Dead;
}

public enum ShotKind { Arrow, Bolt, Stone, Quarrel, Wisp, Peal }

public sealed class Shot
{
    public ShotKind Kind;
    public float X, Y, Vx, Vy, Dmg;
    public int Owner = -1, Life = 90, Pierce, Bounce;
    public bool Burn, Chain;
    public readonly HashSet<Foe> Hit = new();
}

public enum DropKind { Item, Spark, Heal, Ammo }

public sealed class Drop
{
    public DropKind Kind;
    public Item? Item;
    public int Seat = -1, Value, Age;
    public float X, Y, Z, Vx, Vy, Vz;
}

public sealed class Cloud { public float X, Y, R; public int Life, Max; }
public sealed class ShockRing { public float X, Y, R, Speed, Max, Dmg; public readonly bool[] HitSeat = new bool[2]; }
public sealed class Rock { public float X, Y, Dmg; public int T, Max; }
public sealed class WispOrb { public int Owner, Life, Cd; public float A, X, Y; }

/// <summary>
/// The rules of one delve: two heroes (or one) sharing a camera, rooms that seal while they're
/// fought, foes, loot, experience and the boss. Steps 60 times a second; knows nothing of drawing.
/// </summary>
public sealed class Field
{
    public const int Tps = 60;
    public const int ChargeTicks = 36, ReviveTicks = 90, LanternTicks = 100, HurtTicks = 36;
    public const float LeashX = 54, LeashY = 44, KinRange = 38;

    public readonly FieldMode Mode;
    public readonly int Danger;
    public readonly Map Map;
    public readonly Hero[] Heroes;
    public readonly List<Foe> Foes = new();
    public readonly List<Shot> Shots = new();
    public readonly List<Drop> Drops = new();
    public readonly List<Cloud> Clouds = new();
    public readonly List<ShockRing> Rings = new();
    public readonly List<Rock> Rocks = new();
    public readonly List<WispOrb> Wisps = new();
    public readonly List<Fx> Events = new();
    private readonly Random r;

    public float CamX, CamY;
    public int Tick, HitStop, Shake, Lanterns = 3, LanternT, Score, WinT;
    public bool Won, Lost;
    public Foe? Boss;
    public Room? Current;
    public bool KinOn;
    private int kinTick;
    private readonly int[] itemsTo = new int[2];
    private int[]? flow;
    private Room? flowRoom;

    public Field(FieldMode mode, Profile[] profiles, int danger, int seed)
    {
        Mode = mode;
        Danger = Math.Max(1, danger);
        r = new Random(seed);
        Map = Map.Build(r);
        for (var i = 0; i < Map.Rooms.Count; i++)
        {
            var room = Map.Rooms[i];
            var depth = room.Kind == RoomKind.Treasure ? 3 : room.Index;
            room.Level = 1 + 3 * (Danger - 1) + (depth >= 3 ? 1 : 0) + (room.Kind == RoomKind.Boss ? 1 : 0);
        }
        var start = Map.Rooms[0];
        start.Visited = start.Cleared = true;
        Heroes = new Hero[mode == FieldMode.Coop ? 2 : 1];
        for (var i = 0; i < Heroes.Length; i++)
        {
            var h = new Hero { Id = i, Profile = profiles[i], X = start.Cx + (Heroes.Length == 1 ? 0 : i == 0 ? -5 : 5), Y = start.Cy + 4 };
            Refresh(h);
            h.Hp = h.MaxHp;
            h.Ammo = h.MaxAmmo;
            Heroes[i] = h;
        }
        CamX = Heroes.Average(h => h.X);
        CamY = Heroes.Average(h => h.Y);
    }

    public bool Coop => Mode == FieldMode.Coop;
    public bool Over => Won || Lost;
    public Hero? Partner(Hero h) => Coop ? Heroes[1 - h.Id] : null;
    public float Rand() => (float)r.NextDouble();

    private void Emit(FxKind k, float x, float y, int owner = -1, float value = 0, float x2 = 0, float y2 = 0, bool big = false) =>
        Events.Add(new Fx(k, x, y, owner, value, x2, y2, big));

    /// <summary>Works a hero's numbers out from their level and gear.</summary>
    public static void Refresh(Hero h)
    {
        var p = h.Profile;
        var m = Gear.Melee(p.Melee.Type);
        var g = Gear.Ranged(p.Ranged.Type);
        var a = Gear.Armour(p.Armour.Type);
        var lvl = 1 + 0.03f * (p.Level - 1);
        var oldMax = h.MaxHp;
        h.MaxHp = (40 + 4 * (p.Level - 1)) * a.HpMul * Gear.Scale(p.Armour.Power);
        if (oldMax > 0) h.Hp = Math.Min(h.MaxHp, h.Hp + (h.MaxHp - oldMax));
        h.MeleeDmg = m.Damage * Gear.Scale(p.Melee.Power) * lvl;
        h.SwingTicks = (int)(m.Swing * (p.Melee.Has(Perk.Swift) ? 0.75f : 1));
        h.Reach = m.Reach;
        h.Arc = m.Arc;
        h.Knock = m.Knock;
        h.RangedDmg = g.Damage * Gear.Scale(p.Ranged.Power) * lvl;
        h.ShotCdMax = g.Cooldown;
        h.ShotSpeed = g.Speed;
        h.MaxAmmo = g.Ammo + (p.Ranged.Has(Perk.Quiver) ? 12 : 0);
        h.Speed = 0.5f * a.SpeedMul * (p.Armour.Has(Perk.Fleet) ? 1.1f : 1);
        h.RollCdMax = a.RollCooldown;
        h.Regen = a.Regen + (p.Armour.Has(Perk.Regen) ? 0.025f : 0);
        h.RelicMax = Gear.RelicCooldown(p.Relic);
    }

    // ---------- The tick ----------

    public void Step(ReadOnlySpan<HeroInput> inputs)
    {
        Events.Clear();
        if (Shake > 0) Shake--;
        if (HitStop > 0)
        {
            HitStop--;
            for (var i = 0; i < Heroes.Length; i++) Latch(Heroes[i], inputs[i]);
            return;
        }
        Tick++;
        for (var i = 0; i < Heroes.Length; i++) StepHero(Heroes[i], inputs[i]);
        StepRooms();
        StepFoes();
        StepShots();
        StepHazards();
        StepDrops();
        StepWisps();
        StepKin();
        StepDowns();
        StepCamera();
        if (WinT > 0 && --WinT == 0) Won = true;
    }

    /// <summary>Remembers which buttons were held, so presses during a hit-stop aren't lost or doubled.</summary>
    private static void Latch(Hero h, HeroInput inp)
    {
        if (inp.Red && !h.RedWas && h.Swing > 0) h.SwingQueued = true;
    }

    private void StepHero(Hero h, HeroInput inp)
    {
        if (h.Hurt > 0) h.Hurt--;
        if (h.ShotCd > 0) h.ShotCd--;
        if (h.RollCd > 0) h.RollCd--;
        if (h.RelicCd > 0) h.RelicCd--;
        if (h.ComboWindow > 0) h.ComboWindow--;
        var redPress = inp.Red && !h.RedWas;
        var greenPress = inp.Green && !h.GreenWas;
        var bluePress = inp.Blue && !h.BlueWas;
        var redRelease = !inp.Red && h.RedWas;
        h.RedWas = inp.Red;
        h.GreenWas = inp.Green;
        h.BlueWas = inp.Blue;
        if (h.Down || Over) { h.Moving = false; h.Charge = 0; return; }

        if (h.Regen > 0 && Tick - h.LastHurt > 180 && h.Hp < h.MaxHp) h.Hp = Math.Min(h.MaxHp, h.Hp + h.MaxHp * h.Regen / Tps);
        if (h.Ammo < h.MaxAmmo && ++h.AmmoRegen >= 240) { h.AmmoRegen = 0; h.Ammo++; }

        float dx = inp.Dx, dy = inp.Dy;
        var len = MathF.Sqrt(dx * dx + dy * dy);
        if (len > 0) { dx /= len; dy /= len; }

        // Relic: Red and Green together.
        if (inp.Red && inp.Green && (redPress || greenPress) && h.RelicCd == 0)
        {
            UseRelic(h);
            h.Charge = 0;
            h.Swing = 0;
            return;
        }

        if (h.Roll > 0)
        {
            h.Roll--;
            MoveHero(h, h.Rx * 1.75f, h.Ry * 1.75f);
            return;
        }
        if (bluePress && h.RollCd == 0)
        {
            (h.Rx, h.Ry) = len > 0 ? (dx, dy) : (h.Fx, h.Fy);
            h.Roll = 13;
            h.RollCd = h.RollCdMax;
            h.Swing = 0;
            h.Charge = 0;
            h.SwingQueued = false;
            Emit(FxKind.Roll, h.X, h.Y, h.Id);
            return;
        }

        if (len > 0 && h.Swing == 0) { h.Fx = dx; h.Fy = dy; }

        // Melee: a press swings (and a press mid-swing queues the next hit of the combo).
        if (redPress && !inp.Green)
        {
            if (h.Swing == 0) StartSwing(h);
            else h.SwingQueued = true;
        }
        if (h.Swing > 0)
        {
            h.Swing--;
            if (h.Swing == h.SwingHitAt) ApplySwing(h);
            if (h.Swing == 0)
            {
                h.ComboWindow = 20;
                if (h.SwingQueued) StartSwing(h);
            }
        }
        else if (inp.Red && !inp.Green)
        {
            h.Charge++;
            if (h.Charge == ChargeTicks) Emit(FxKind.Charged, h.X, h.Y, h.Id);
        }
        if (redRelease)
        {
            if (h.Charged && h.Swing == 0) Spin(h);
            h.Charge = 0;
        }

        // Ranged: hold Green to keep shooting at the weapon's pace.
        if (inp.Green && !inp.Red && h.ShotCd == 0 && h.Ammo > 0 && h.Swing == 0) Fire(h);
        if (greenPress && !inp.Red && h.Ammo == 0) Emit(FxKind.Ammo, h.X, h.Y, h.Id, -1);

        var speed = h.Speed * (h.Swing > 0 ? 0.35f : 1) * (h.Charge > 6 ? 0.55f : 1) * (InCloud(h.X, h.Y) ? 0.65f : 1);
        h.Moving = len > 0;
        if (len > 0)
        {
            MoveHero(h, dx * speed, dy * speed);
            h.Walk += speed;
        }
    }

    private void StartSwing(Hero h)
    {
        h.Combo = h.ComboWindow > 0 ? (h.Combo + 1) % 3 : 0;
        h.SwingLen = (int)(h.SwingTicks * (h.Combo == 2 ? 1.25f : 1));
        h.Swing = h.SwingLen;
        h.SwingHitAt = h.SwingLen * 2 / 3;
        h.SwingQueued = false;
        h.ComboWindow = 0;
        h.Charge = 0;
        Emit(FxKind.Swing, h.X, h.Y, h.Id, h.Combo, h.Fx, h.Fy);
    }

    private void ApplySwing(Hero h)
    {
        var finisher = h.Combo == 2;
        var dmg = h.MeleeDmg * (finisher ? 1.6f : 1);
        var reach = h.Reach + (finisher ? 1 : 0);
        var arc = finisher ? h.Arc - 0.35f : h.Arc;
        var hits = 0;
        foreach (var f in Foes)
        {
            if (!f.Active) continue;
            float ex = f.X - h.X, ey = f.Y - h.Y, d = MathF.Sqrt(ex * ex + ey * ey);
            if (d > reach + f.Radius) continue;
            if (d > 3 && (ex * h.Fx + ey * h.Fy) / d < arc) continue;
            Damage(f, dmg, h, d > 0 ? ex / d * h.Knock * (finisher ? 1.6f : 1) : 0, d > 0 ? ey / d * h.Knock * (finisher ? 1.6f : 1) : 0, true, h.Profile.Melee);
            hits++;
        }
        hits += SmashProps(h.X + h.Fx * 4, h.Y + h.Fy * 4, reach * 0.8f);
        if (hits > 0)
        {
            HitStop = Math.Max(HitStop, finisher ? 4 : 2);
            if (finisher) Shake = Math.Max(Shake, 4);
        }
    }

    private void Spin(Hero h)
    {
        Emit(FxKind.Spin, h.X, h.Y, h.Id, h.Reach + 4);
        foreach (var f in Foes)
        {
            if (!f.Active) continue;
            float ex = f.X - h.X, ey = f.Y - h.Y, d = MathF.Sqrt(ex * ex + ey * ey);
            if (d > h.Reach + 4 + f.Radius) continue;
            Damage(f, h.MeleeDmg * 2.4f, h, d > 0 ? ex / d * h.Knock * 2.2f : 0, d > 0 ? ey / d * h.Knock * 2.2f : 0, true, h.Profile.Melee);
        }
        SmashProps(h.X, h.Y, h.Reach + 3);
        HitStop = Math.Max(HitStop, 5);
        Shake = Math.Max(Shake, 6);
    }

    private void Fire(Hero h)
    {
        var item = h.Profile.Ranged;
        h.ShotCd = h.ShotCdMax;
        h.Ammo--;
        // Soft aim: a foe within about 25 degrees of where you face draws the shot.
        float ux = h.Fx, uy = h.Fy;
        Foe? best = null;
        var bd = 56f;
        foreach (var f in Foes)
        {
            if (!f.Active) continue;
            float ex = f.X - h.X, ey = f.Y - h.Y, d = MathF.Sqrt(ex * ex + ey * ey);
            if (d < bd && d > 0 && (ex * ux + ey * uy) / d > 0.9f && Clear(h.X, h.Y, f.X, f.Y)) { bd = d; best = f; }
        }
        if (best != null)
        {
            var d = MathF.Max(0.01f, MathF.Sqrt((best.X - h.X) * (best.X - h.X) + (best.Y - h.Y) * (best.Y - h.Y)));
            ux = (best.X - h.X) / d;
            uy = (best.Y - h.Y) / d;
        }
        var kind = item.Type switch { ItemType.Sling => ShotKind.Stone, ItemType.Crossbow => ShotKind.Quarrel, _ => ShotKind.Arrow };
        var split = item.Has(Perk.Split);
        var angles = split ? new[] { -0.22f, 0f, 0.22f } : new[] { 0f };
        foreach (var a in angles)
        {
            float c = MathF.Cos(a), s = MathF.Sin(a);
            float vx = ux * c - uy * s, vy = ux * s + uy * c;
            Shots.Add(new Shot
            {
                Kind = kind, Owner = h.Id, X = h.X + vx * 2, Y = h.Y + vy * 2, Vx = vx * h.ShotSpeed, Vy = vy * h.ShotSpeed,
                Dmg = h.RangedDmg * (split ? 0.6f : 1), Life = 70,
                Pierce = (kind == ShotKind.Quarrel ? 2 : 0) + (item.Has(Perk.Pierce) ? 3 : 0),
                Bounce = kind == ShotKind.Stone ? 2 : 0,
                Burn = item.Has(Perk.Burn), Chain = item.Has(Perk.Chain),
            });
        }
        Emit(FxKind.Shot, h.X, h.Y, h.Id, (int)kind, ux, uy);
    }

    private void UseRelic(Hero h)
    {
        var relic = h.Profile.Relic;
        var power = Gear.Scale(relic.Power) * (1 + 0.03f * (h.Profile.Level - 1));
        h.RelicCd = h.RelicMax;
        Emit(FxKind.Relic, h.X, h.Y, h.Id, (int)relic.Type);
        switch (relic.Type)
        {
            case ItemType.Mender:
            {
                var heal = 0.4f + 0.02f * relic.Power;
                h.Hp = Math.Min(h.MaxHp, h.Hp + h.MaxHp * heal);
                Emit(FxKind.Heal, h.X, h.Y, h.Id, h.MaxHp * heal);
                if (Partner(h) is { Down: false } p && Dist(h, p) < 44)
                {
                    p.Hp = Math.Min(p.MaxHp, p.Hp + p.MaxHp * heal);
                    Emit(FxKind.Heal, p.X, p.Y, p.Id, p.MaxHp * heal);
                }
                break;
            }
            case ItemType.Wisp:
                Wisps.Add(new WispOrb { Owner = h.Id, Life = 600, X = h.X, Y = h.Y, A = Rand() * 6 });
                Wisps.Add(new WispOrb { Owner = h.Id, Life = 600, X = h.X, Y = h.Y, A = Rand() * 6 + 3 });
                break;
            case ItemType.Quake:
                foreach (var f in Foes.ToList())
                {
                    if (!f.Active) continue;
                    var d = MathF.Sqrt((f.X - h.X) * (f.X - h.X) + (f.Y - h.Y) * (f.Y - h.Y));
                    if (d < 22 + f.Radius) Damage(f, 22 * power, h, d > 0 ? (f.X - h.X) / d * 4 : 0, d > 0 ? (f.Y - h.Y) / d * 4 : 0, false, null);
                }
                SmashProps(h.X, h.Y, 20);
                Shake = 10;
                HitStop = 4;
                break;
            default:
                foreach (var f in Foes.ToList())
                {
                    if (!f.Active) continue;
                    var d = MathF.Sqrt((f.X - h.X) * (f.X - h.X) + (f.Y - h.Y) * (f.Y - h.Y));
                    if (d >= 28 + f.Radius) continue;
                    Damage(f, 10 * power, h, 0, 0, false, null);
                    f.Stun = Math.Max(f.Stun, f.Kind == FoeKind.Bell ? 60 : 160);
                    f.Wind = 0;
                }
                break;
        }
    }

    // ---------- Movement ----------

    public bool Blocked(float x, float y, float h) =>
        Map.SolidAt(x - h, y - h) || Map.SolidAt(x + h, y - h) || Map.SolidAt(x - h, y + h) || Map.SolidAt(x + h, y + h) || PropAt(x, y, h);

    private bool PropAt(float x, float y, float h)
    {
        foreach (var p in Map.Props)
            if (!p.Broken && MathF.Abs(p.X - x) < 1.6f + h && MathF.Abs(p.Y - y) < 1.6f + h)
                return true;
        return false;
    }

    private void MoveHero(Hero h, float dx, float dy)
    {
        var p = Partner(h);
        float ox = h.X, oy = h.Y;
        var pushed = false;
        if (!Blocked(h.X + dx, h.Y, 1.4f)) h.X += dx;
        else if (dy == 0) Nudge(h, dx, false);
        if (!Blocked(h.X, h.Y + dy, 1.4f)) h.Y += dy;
        else if (dx == 0) Nudge(h, dy, true);
        if (p != null)
        {
            if (MathF.Abs(h.X - p.X) > LeashX && MathF.Abs(h.X - p.X) > MathF.Abs(ox - p.X)) { h.X = ox; pushed = true; }
            if (MathF.Abs(h.Y - p.Y) > LeashY && MathF.Abs(h.Y - p.Y) > MathF.Abs(oy - p.Y)) { h.Y = oy; pushed = true; }
        }
        h.LeashPush = pushed ? h.LeashPush + 1 : 0;
        // Holding into the edge for two seconds brings a partner who's stuck or away.
        if (p != null && h.LeashPush >= 120 && !p.Down && Current == null)
        {
            h.LeashPush = 0;
            BlinkTo(p, h.X - h.Fx * 6, h.Y - h.Fy * 6);
        }
    }

    /// <summary>Corner help: a move blocked by an edge that a small side-step would clear slides round it.</summary>
    private void Nudge(Hero h, float d, bool vertical)
    {
        var step = MathF.Abs(d);
        for (var off = 0.5f; off <= 2.5f; off += 0.5f)
            foreach (var s in new[] { -1f, 1f })
            {
                float tx = vertical ? h.X + s * off : h.X + d, ty = vertical ? h.Y + d : h.Y + s * off;
                if (Blocked(tx, ty, 1.4f)) continue;
                if (vertical) { if (!Blocked(h.X + s * step, h.Y, 1.4f)) h.X += s * step; }
                else if (!Blocked(h.X, h.Y + s * step, 1.4f)) h.Y += s * step;
                return;
            }
    }

    private void BlinkTo(Hero h, float x, float y)
    {
        Emit(FxKind.Blink, h.X, h.Y, h.Id);
        var (tx, ty) = FreeNear(x, y);
        h.X = tx;
        h.Y = ty;
        Emit(FxKind.Blink, h.X, h.Y, h.Id, 1);
    }

    private (float, float) FreeNear(float x, float y)
    {
        for (var rad = 0; rad < 24; rad += 2)
        for (var k = 0; k < 12; k++)
        {
            var a = k / 12f * MathF.PI * 2;
            float px = x + MathF.Cos(a) * rad, py = y + MathF.Sin(a) * rad;
            if (!Blocked(px, py, 1.6f)) return (px, py);
        }
        return (x, y);
    }

    private void MoveFoe(Foe f, float dx, float dy)
    {
        var rad = Math.Min(f.Radius, 2.4f);
        if (!Blocked(f.X + dx, f.Y, rad)) f.X += dx;
        if (!Blocked(f.X, f.Y + dy, rad)) f.Y += dy;
    }

    /// <summary>True when nothing solid lies on the line between two points.</summary>
    public bool Clear(float x0, float y0, float x1, float y1)
    {
        float dx = x1 - x0, dy = y1 - y0;
        var n = (int)(MathF.Sqrt(dx * dx + dy * dy) / 2) + 1;
        for (var i = 1; i < n; i++)
            if (Map.SolidAt(x0 + dx * i / n, y0 + dy * i / n))
                return false;
        return true;
    }

    private static float Dist(Hero a, Hero b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private void StepCamera()
    {
        float tx = Heroes.Average(h => h.X), ty = Heroes.Average(h => h.Y);
        CamX += (tx - CamX) * 0.14f;
        CamY += (ty - CamY) * 0.14f;
        CamX = Math.Clamp(CamX, 32, Map.W * Map.T - 32);
        CamY = Math.Clamp(CamY, 30, Map.H * Map.T - 30);
    }

    // ---------- Rooms, waves and gates ----------

    private void StepRooms()
    {
        if (Current == null)
        {
            foreach (var room in Map.Rooms)
            {
                if (room.Visited) continue;
                var entering = Heroes.FirstOrDefault(h => h.Alive && room.Inside(h.X, h.Y, 3));
                if (entering == null) continue;
                Enter(room, entering);
                break;
            }
            return;
        }
        var cur = Current;
        var left = Foes.Count(f => f.Room == cur.Index && !f.Dead && f.Kind != FoeKind.Nest);
        var nests = Foes.Count(f => f.Room == cur.Index && !f.Dead && f.Kind == FoeKind.Nest);
        if (cur.Wave < cur.Waves && left <= 1 && nests == 0)
        {
            if (++cur.WaveDelay > 50)
            {
                cur.WaveDelay = 0;
                SpawnWave(cur);
            }
        }
        else if (left == 0 && nests == 0 && cur.Wave >= cur.Waves && cur.Kind != RoomKind.Boss)
        {
            ClearRoom(cur);
        }
    }

    private void Enter(Room room, Hero who)
    {
        room.Visited = true;
        if (room.Kind == RoomKind.Treasure)
        {
            room.Cleared = true;
            Emit(FxKind.Enter, room.Cx, room.Cy, who.Id, (int)room.Kind);
            return;
        }
        // Whoever is still outside is brought in, so the gates can close behind the pair.
        foreach (var h in Heroes)
            if (h != who && !room.Inside(h.X, h.Y, 2))
                BlinkTo(h, who.X, who.Y);
        foreach (var (x, y) in room.Doors) Map.Set(x, y, Tile.Gate);
        room.Sealed = true;
        Current = room;
        Emit(FxKind.Seal, room.Cx, room.Cy, who.Id, room.Index);
        Emit(FxKind.Enter, room.Cx, room.Cy, who.Id, (int)room.Kind);
        if (room.Kind == RoomKind.Boss)
        {
            Boss = AddFoe(FoeKind.Bell, room.Cx, room.Y * Map.T + 22, room);
            Boss.Spawn = 90;
            room.Waves = 0;
            return;
        }
        var budget = (8 + 3f * room.Index) * (Coop ? 1 : 0.6f);
        room.Waves = budget > 9 ? 2 : 1;
        room.Wave = 0;
        if (room.Kind == RoomKind.Nest)
            foreach (var (x, y) in room.Nests)
                AddFoe(FoeKind.Nest, x * Map.T + 2, y * Map.T + 2, room).Spawn = 40;
        foreach (var (x, y) in room.Spores) AddFoe(FoeKind.Spore, x * Map.T + 2, y * Map.T + 2, room).Spawn = 40;
        SpawnWave(room);
    }

    private void SpawnWave(Room room)
    {
        var budget = (8 + 3f * room.Index) * (Coop ? 1 : 0.6f) * (room.Kind == RoomKind.Nest ? 0.5f : 1);
        var share = room.Waves == 2 ? (room.Wave == 0 ? 0.6f : 0.4f) : 1;
        var points = budget * share;
        room.Wave++;
        var eliteChance = room.Index >= 2 ? 0.06f + 0.04f * room.Index : 0;
        while (points >= 1)
        {
            var roll = Rand();
            var kind = room.Index <= 1 ? (roll < 0.75f ? FoeKind.Gnawer : FoeKind.Bone)
                : roll < 0.45f ? FoeKind.Gnawer : roll < 0.68f ? FoeKind.Bone : roll < 0.82f ? FoeKind.Spore : FoeKind.Husk;
            var cost = kind switch { FoeKind.Husk => 3, FoeKind.Bone or FoeKind.Spore => 2, _ => 1 };
            if (cost > points) kind = FoeKind.Gnawer;
            points -= Math.Min(cost, points);
            var (x, y) = SpawnSpot(room);
            var f = AddFoe(kind, x, y, room);
            f.Spawn = 40 + r.Next(30);
            if (kind != FoeKind.Gnawer && Rand() < eliteChance) MakeElite(f);
        }
    }

    private static void MakeElite(Foe f)
    {
        f.Elite = true;
        f.MaxHp *= 3;
        f.Hp = f.MaxHp;
    }

    private (float, float) SpawnSpot(Room room)
    {
        for (var k = 0; k < 60; k++)
        {
            float x = (room.X + 1.5f + Rand() * (room.W - 3)) * Map.T, y = (room.Y + 1.5f + Rand() * (room.H - 3)) * Map.T;
            if (Blocked(x, y, 2.4f)) continue;
            if (Heroes.Any(h => MathF.Abs(h.X - x) < 20 && MathF.Abs(h.Y - y) < 20)) continue;
            return (x, y);
        }
        return (room.Cx, room.Cy);
    }

    public Foe AddFoe(FoeKind kind, float x, float y, Room? room)
    {
        var level = room?.Level ?? 1 + 3 * (Danger - 1);
        var hp = kind switch
        {
            FoeKind.Husk => 95f,
            FoeKind.Bone => 38f,
            FoeKind.Spore => 54f,
            FoeKind.Nest => 175f,
            FoeKind.Bell => Coop ? 2300f : 1100f,
            _ => 19f,
        } * Gear.Scale(level);
        var f = new Foe { Kind = kind, X = x, Y = y, Hp = hp, MaxHp = hp, Level = level, Room = room?.Index ?? -1, Cd = 30 + r.Next(60), Anim = r.Next(100) };
        Foes.Add(f);
        Emit(FxKind.Spawn, x, y, -1, (int)kind);
        return f;
    }

    private void ClearRoom(Room room)
    {
        room.Cleared = true;
        room.Sealed = false;
        Current = null;
        foreach (var (x, y) in room.Doors) Map.Set(x, y, Tile.Floor);
        Emit(FxKind.Unseal, room.Cx, room.Cy, -1, room.Index);
        Emit(FxKind.RoomClear, room.Cx, room.Cy, -1, room.Index);
        GiveXp(8 * room.Level, room.Cx, room.Cy);
        Score += 100 * Danger;
    }

    /// <summary>The next room to head for: the first on the path not yet cleared.</summary>
    public Room? NextRoom => Map.Rooms.Where(r => r.Kind != RoomKind.Treasure && !r.Cleared).OrderBy(r => r.Index).FirstOrDefault();

    /// <summary>Steps to the next room, from every tile; for the trail of motes and the bots.</summary>
    public int[]? Flow
    {
        get
        {
            var next = NextRoom;
            if (next == null) return null;
            if (flowRoom != next || flow == null)
            {
                flowRoom = next;
                flow = Map.Flow((int)(next.Cx / Map.T), (int)(next.Cy / Map.T));
            }
            return flow;
        }
    }

    // ---------- Foes ----------

    private Hero? Nearest(float x, float y, out float dist)
    {
        Hero? best = null;
        dist = float.MaxValue;
        foreach (var h in Heroes)
        {
            if (h.Down) continue;
            var d = MathF.Sqrt((h.X - x) * (h.X - x) + (h.Y - y) * (h.Y - y));
            if (d < dist) { dist = d; best = h; }
        }
        return best;
    }

    private void StepFoes()
    {
        for (var i = 0; i < Foes.Count; i++)
        {
            var f = Foes[i];
            if (f.Dead) continue;
            f.Anim++;
            if (f.Flash > 0) f.Flash--;
            if (f.Spawn > 0) { f.Spawn--; continue; }
            if (f.Burn > 0)
            {
                f.Burn--;
                if (f.Burn % 30 == 0) Hurt(f, f.BurnDmg, null, FxKind.Burn);
                if (f.Dead) continue;
            }
            if (!f.Fixed)
            {
                if (MathF.Abs(f.Kx) + MathF.Abs(f.Ky) > 0.05f) MoveFoe(f, f.Kx, f.Ky);
                f.Kx *= 0.7f;
                f.Ky *= 0.7f;
            }
            if (f.Stun > 0) { f.Stun--; continue; }
            if (f.Cd > 0) f.Cd--;
            var t = Nearest(f.X, f.Y, out var d);
            switch (f.Kind)
            {
                case FoeKind.Gnawer: Gnawer(f, t, d); break;
                case FoeKind.Husk: Husk(f, t, d); break;
                case FoeKind.Bone: Bone(f, t, d); break;
                case FoeKind.Spore: Spore(f, t, d); break;
                case FoeKind.Nest: Nest(f, t, d); break;
                case FoeKind.Bell: Bell(f, t); break;
            }
            // Foes shoulder each other apart, and nobody walks through a hero.
            if (f.Fixed) continue;
            foreach (var o in Foes)
            {
                if (o == f || o.Dead || o.Spawn > 0) continue;
                float ex = f.X - o.X, ey = f.Y - o.Y, e = ex * ex + ey * ey, min = f.Radius + o.Radius;
                if (e > 0.01f && e < min * min)
                {
                    e = MathF.Sqrt(e);
                    MoveFoe(f, ex / e * 0.25f, ey / e * 0.25f);
                }
            }
            foreach (var h in Heroes)
            {
                if (h.Down) continue;
                float ex = f.X - h.X, ey = f.Y - h.Y, e = MathF.Sqrt(ex * ex + ey * ey), min = f.Radius + 1.6f;
                if (e > 0.01f && e < min) MoveFoe(f, ex / e * (min - e) * 0.5f, ey / e * (min - e) * 0.5f);
            }
        }
        Foes.RemoveAll(f => f.Dead);
    }

    private float FoeDmg(Foe f, float baseDmg) => baseDmg * Gear.Scale(f.Level) * (f.Elite ? 1.3f : 1) * (0.9f + 0.1f * Danger);

    private readonly int[]?[] heroFlow = new int[]?[2];
    private readonly (int, int)[] heroFlowAt = new (int, int)[2];

    /// <summary>Distances over the floor to a hero, rebuilt when the hero moves to a new tile.</summary>
    public int[] HeroFlow(Hero h)
    {
        var at = ((int)(h.X / Map.T), (int)(h.Y / Map.T));
        if (heroFlow[h.Id] == null || heroFlowAt[h.Id] != at)
        {
            heroFlowAt[h.Id] = at;
            heroFlow[h.Id] = Map.Flow(at.Item1, at.Item2);
        }
        return heroFlow[h.Id]!;
    }

    private void Toward(Foe f, float x, float y, float speed)
    {
        // Out of sight of a hero: walk the floor's way to them instead of into the wall.
        if (!Clear(f.X, f.Y, x, y))
            foreach (var h in Heroes)
            {
                if (MathF.Abs(h.X - x) > 4 || MathF.Abs(h.Y - y) > 4) continue;
                var flow = HeroFlow(h);
                int tx = (int)(f.X / Map.T), ty = (int)(f.Y / Map.T), best = flow[ty * Map.W + tx], bx = 0, by = 0;
                for (var oy = -1; oy <= 1; oy++)
                for (var ox = -1; ox <= 1; ox++)
                {
                    if ((ox == 0 && oy == 0) || tx + ox < 0 || ty + oy < 0 || tx + ox >= Map.W || ty + oy >= Map.H) continue;
                    if (ox != 0 && oy != 0 && (Map.Solid(tx + ox, ty) || Map.Solid(tx, ty + oy))) continue;
                    var v = flow[(ty + oy) * Map.W + tx + ox];
                    if (v < best) { best = v; bx = ox; by = oy; }
                }
                if (bx != 0 || by != 0) { x = (tx + bx) * Map.T + 2; y = (ty + by) * Map.T + 2; }
                break;
            }
        float dx = x - f.X, dy = y - f.Y, d = MathF.Sqrt(dx * dx + dy * dy);
        if (d < 0.01f) return;
        f.Fx = dx / d;
        f.Fy = dy / d;
        // Slide round a wall that's in the way.
        if (Blocked(f.X + f.Fx * 3, f.Y + f.Fy * 3, Math.Min(2.4f, f.Radius)))
        {
            var side = (f.Anim / 90) % 2 == 0 ? 1 : -1;
            MoveFoe(f, -f.Fy * speed * side, f.Fx * speed * side);
        }
        MoveFoe(f, f.Fx * speed, f.Fy * speed);
    }

    private void Wander(Foe f)
    {
        var a = (f.Anim / 120 + f.Anim % 7) * 1.7f;
        MoveFoe(f, MathF.Cos(a) * 0.1f, MathF.Sin(a) * 0.1f);
    }

    private void Gnawer(Foe f, Hero? t, float d)
    {
        if (f.Leap > 0)
        {
            f.Leap--;
            MoveFoe(f, f.Vx, f.Vy);
            foreach (var h in Heroes)
                if (!h.Down && MathF.Abs(h.X - f.X) < 3.2f && MathF.Abs(h.Y - f.Y) < 3.2f)
                {
                    HurtHero(h, FoeDmg(f, 5), f);
                    f.Leap = 0;
                }
            return;
        }
        if (f.Wind > 0)
        {
            if (--f.Wind == 0 && t != null)
            {
                var dd = MathF.Max(0.1f, d);
                f.Vx = (t.X - f.X) / dd * 1.35f;
                f.Vy = (t.Y - f.Y) / dd * 1.35f;
                f.Leap = 9;
                f.Cd = 55 + f.Anim % 30;
                Emit(FxKind.Leap, f.X, f.Y);
            }
            return;
        }
        if (t == null) { Wander(f); return; }
        if (d < 10 && f.Cd == 0)
        {
            f.Wind = 14;
            return;
        }
        // Circle a little as they close, so a pack spreads out.
        var orbit = (f.Anim / 60 + (int)(f.MaxHp * 7)) % 2 == 0 ? 0.5f : -0.5f;
        float ox = -(t.Y - f.Y) / MathF.Max(1, d) * orbit * 6, oy = (t.X - f.X) / MathF.Max(1, d) * orbit * 6;
        Toward(f, t.X + (d > 14 ? ox : 0), t.Y + (d > 14 ? oy : 0), 0.56f);
    }

    private void Husk(Foe f, Hero? t, float d)
    {
        if (f.Wind > 0)
        {
            if (--f.Wind == 0)
            {
                Emit(FxKind.Smash, f.X + f.Fx * 5, f.Y + f.Fy * 5, -1, 11);
                Shake = Math.Max(Shake, 3);
                foreach (var h in Heroes)
                {
                    if (h.Down) continue;
                    float ex = h.X - f.X, ey = h.Y - f.Y, e = MathF.Sqrt(ex * ex + ey * ey);
                    if (e < 12 && (e < 3 || (ex * f.Fx + ey * f.Fy) / e > -0.2f)) HurtHero(h, FoeDmg(f, 14), f);
                }
                f.Cd = 80;
            }
            return;
        }
        if (t == null) { Wander(f); return; }
        if (d < 11 && f.Cd == 0)
        {
            f.Wind = 34;
            f.Fx = (t.X - f.X) / MathF.Max(0.1f, d);
            f.Fy = (t.Y - f.Y) / MathF.Max(0.1f, d);
            Emit(FxKind.Telegraph, f.X, f.Y, -1, 34);
            return;
        }
        Toward(f, t.X, t.Y, 0.25f);
    }

    private void Bone(Foe f, Hero? t, float d)
    {
        if (f.Wind > 0)
        {
            if (--f.Wind == 0 && t != null)
            {
                var dd = MathF.Max(0.1f, d);
                Shots.Add(new Shot { Kind = ShotKind.Bolt, X = f.X, Y = f.Y, Vx = (t.X - f.X) / dd * 1.15f, Vy = (t.Y - f.Y) / dd * 1.15f, Dmg = FoeDmg(f, 8), Owner = -1, Life = 120 });
                Emit(FxKind.Bolt, f.X, f.Y);
                f.Cd = 100 + f.Anim % 40;
            }
            return;
        }
        if (t == null) { Wander(f); return; }
        f.Fx = (t.X - f.X) / MathF.Max(0.1f, d);
        f.Fy = (t.Y - f.Y) / MathF.Max(0.1f, d);
        var sight = Clear(f.X, f.Y, t.X, t.Y);
        if (f.Cd == 0 && d < 54 && sight)
        {
            f.Wind = 28;
            return;
        }
        if (d < 16) MoveFoe(f, -f.Fx * 0.32f, -f.Fy * 0.32f);
        else if (d > 30 || !sight) Toward(f, t.X, t.Y, 0.32f);
        else
        {
            var side = (f.Anim / 100) % 2 == 0 ? 1 : -1;
            MoveFoe(f, -f.Fy * 0.2f * side, f.Fx * 0.2f * side);
        }
    }

    private void Spore(Foe f, Hero? t, float d)
    {
        if (t != null && d < 40 && d > 6) Toward(f, t.X, t.Y, 0.1f);
        if (f.Cd == 0 && t != null && d < 44)
        {
            Puff(f.X, f.Y, 8);
            f.Cd = 230 + f.Anim % 60;
        }
    }

    private void Puff(float x, float y, float rad)
    {
        Clouds.Add(new Cloud { X = x, Y = y, R = rad, Life = 300, Max = 300 });
        Emit(FxKind.Puff, x, y, -1, rad);
    }

    private void Nest(Foe f, Hero? t, float d)
    {
        if (f.Cd > 0 || t == null || d > 80) return;
        f.Children = Foes.Count(o => o.Parent == f && !o.Dead);
        if (f.Children >= 4) { f.Cd = 60; return; }
        var a = Rand() * MathF.PI * 2;
        var c = AddFoe(FoeKind.Gnawer, f.X + MathF.Cos(a) * 5, f.Y + MathF.Sin(a) * 5, Map.Rooms[f.Room]);
        c.Parent = f;
        c.Spawn = 25;
        f.Cd = 190;
        f.Flash = 6;
    }

    // ---------- The Hollow Bell ----------

    private enum BellAct { Idle, Toll, Summon, Peal, Rubble }

    private static readonly BellAct[] PhaseOne = { BellAct.Toll, BellAct.Summon, BellAct.Toll, BellAct.Toll };
    private static readonly BellAct[] PhaseTwo = { BellAct.Toll, BellAct.Peal, BellAct.Rubble, BellAct.Summon, BellAct.Toll, BellAct.Rubble, BellAct.Peal };
    private int bellStep;

    private void Bell(Foe f, Hero? t)
    {
        var room = Map.Rooms[f.Room];
        var act = (BellAct)f.Act;
        f.ActT++;
        if (f.Phase == 1 && f.Hp < f.MaxHp * 0.5f)
        {
            f.Phase = 2;
            f.Act = (int)BellAct.Idle;
            f.ActT = 0;
            f.Stun = 70;
            Shake = 16;
            Emit(FxKind.Crack, f.X, f.Y);
            return;
        }
        switch (act)
        {
            case BellAct.Idle:
            {
                f.Lift = Math.Max(0, f.Lift - 1);
                var alive = Heroes.Where(h => !h.Down).ToList();
                if (alive.Count > 0)
                {
                    float mx = alive.Average(h => h.X), my = alive.Average(h => h.Y);
                    var d = MathF.Sqrt((mx - f.X) * (mx - f.X) + (my - f.Y) * (my - f.Y));
                    if (d > 12) Toward(f, mx, my, f.Phase == 2 ? 0.2f : 0.15f);
                }
                if (f.ActT > (f.Phase == 2 ? 60 : 90))
                {
                    var plan = f.Phase == 2 ? PhaseTwo : PhaseOne;
                    f.Act = (int)plan[bellStep++ % plan.Length];
                    f.ActT = 0;
                    if ((BellAct)f.Act == BellAct.Toll) Emit(FxKind.Telegraph, f.X, f.Y, -1, 50, big: true);
                }
                break;
            }
            case BellAct.Toll:
                f.Lift = Math.Min(4, f.ActT / 10);
                if (f.ActT == 50 || (f.Phase == 2 && f.ActT == 74))
                {
                    Rings.Add(new ShockRing { X = f.X, Y = f.Y + 3, R = 6, Speed = f.Phase == 2 ? 0.95f : 0.8f, Max = 50, Dmg = FoeDmg(f, 16) });
                    Emit(FxKind.Toll, f.X, f.Y, -1, f.Phase);
                    Shake = Math.Max(Shake, 8);
                    f.Lift = 0;
                }
                if (f.ActT > (f.Phase == 2 ? 80 : 56)) { f.Act = 0; f.ActT = 0; }
                break;
            case BellAct.Summon:
                if (f.ActT == 1)
                {
                    Emit(FxKind.Summon, f.X, f.Y);
                    var n = Foes.Count(o => !o.Dead && o.Kind != FoeKind.Bell);
                    var want = Math.Min(Coop ? 3 : 2, 8 - n);
                    for (var k = 0; k < want; k++)
                    {
                        var (x, y) = SpawnSpot(room);
                        var kind = f.Phase == 2 && k == 0 ? FoeKind.Bone : FoeKind.Gnawer;
                        AddFoe(kind, x, y, room).Spawn = 45;
                    }
                }
                if (f.ActT > 40) { f.Act = 0; f.ActT = 0; }
                break;
            case BellAct.Peal:
                if (f.ActT % 7 == 0)
                {
                    f.Spiral += 0.23f;
                    for (var k = 0; k < 3; k++)
                    {
                        var a = f.Spiral + k * MathF.PI * 2 / 3;
                        Shots.Add(new Shot { Kind = ShotKind.Peal, X = f.X, Y = f.Y, Vx = MathF.Cos(a) * 0.8f, Vy = MathF.Sin(a) * 0.8f, Dmg = FoeDmg(f, 7), Owner = -1, Life = 110 });
                    }
                    if (f.ActT % 28 == 0) Emit(FxKind.Bolt, f.X, f.Y, -1, 1);
                }
                if (f.ActT > 150) { f.Act = 0; f.ActT = 0; }
                break;
            case BellAct.Rubble:
                if (f.ActT == 1)
                {
                    foreach (var h in Heroes.Where(h => !h.Down))
                        for (var k = 0; k < 2; k++)
                            Rocks.Add(new Rock { X = h.X + (Rand() - 0.5f) * 16, Y = h.Y + (Rand() - 0.5f) * 16, T = 70 + k * 18, Max = 70 + k * 18, Dmg = FoeDmg(f, 14) });
                    for (var k = 0; k < 3; k++)
                    {
                        var (x, y) = SpawnSpot(room);
                        Rocks.Add(new Rock { X = x, Y = y, T = 80, Max = 80, Dmg = FoeDmg(f, 14) });
                    }
                    Shake = Math.Max(Shake, 6);
                    Emit(FxKind.Rubble, f.X, f.Y);
                }
                if (f.ActT > 70) { f.Act = 0; f.ActT = 0; }
                break;
        }
        // Touching the bell hurts.
        foreach (var h in Heroes)
            if (!h.Down && MathF.Abs(h.X - f.X) < 7 && MathF.Abs(h.Y - f.Y) < 7)
                HurtHero(h, FoeDmg(f, 6), f);
    }

    // ---------- Damage ----------

    /// <summary>A hero's blow lands: crits, perks, knockback, numbers and the kill.</summary>
    public void Damage(Foe f, float dmg, Hero? h, float kx, float ky, bool melee, Item? item)
    {
        if (!f.Active) return;
        var crit = false;
        if (h != null)
        {
            var critChance = item?.Has(Perk.Crit) == true ? 0.25f : 0.06f;
            if (Rand() < critChance) { dmg *= 2; crit = true; }
            if (item?.Has(Perk.Leech) == true) h.Hp = Math.Min(h.MaxHp, h.Hp + h.MaxHp * 0.015f + dmg * 0.04f);
            if (item?.Has(Perk.Burn) == true) { f.Burn = 180; f.BurnDmg = dmg * 0.2f; }
        }
        if (!f.Fixed) { f.Kx += kx; f.Ky += ky; }
        if (f.Kind == FoeKind.Husk && f.Wind > 0 && crit) f.Wind = 0;
        Hurt(f, dmg, h, crit ? FxKind.Hit : FxKind.Hit, crit);
        if (h != null && item?.Has(Perk.Chain) == true) ChainFrom(f, dmg * 0.45f, h);
    }

    private void ChainFrom(Foe from, float dmg, Hero h)
    {
        var jumps = 0;
        foreach (var o in Foes.OrderBy(o => (o.X - from.X) * (o.X - from.X) + (o.Y - from.Y) * (o.Y - from.Y)).ToList())
        {
            if (o == from || !o.Active) continue;
            if (MathF.Abs(o.X - from.X) > 22 || MathF.Abs(o.Y - from.Y) > 22) break;
            Emit(FxKind.Chain, from.X, from.Y, h.Id, 0, o.X, o.Y);
            Hurt(o, dmg, h, FxKind.Hit);
            if (++jumps == 2) break;
        }
    }

    private void Hurt(Foe f, float dmg, Hero? h, FxKind kind, bool crit = false)
    {
        if (f.Dead) return;
        f.Hp -= dmg;
        f.Flash = 6;
        Emit(kind, f.X, f.Y, h?.Id ?? -1, dmg, f.Fx, f.Fy, crit);
        if (f.Hp > 0) return;
        f.Dead = true;
        var xp = f.Kind switch { FoeKind.Husk => 9, FoeKind.Bone => 6, FoeKind.Spore => 5, FoeKind.Nest => 15, FoeKind.Bell => 150, _ => 3 } * f.Level * (f.Elite ? 3 : 1);
        Score += xp * 10;
        if (h != null) h.Kills++;
        Emit(FxKind.Kill, f.X, f.Y, h?.Id ?? -1, (int)f.Kind, big: f.Elite);
        if (f.Kind == FoeKind.Spore) Puff(f.X, f.Y, 10);
        if (f.Kind == FoeKind.Bell) BellDown(f);
        else Loot(f);
        GiveXp(xp, f.X, f.Y);
    }

    private void BellDown(Foe f)
    {
        Shake = 24;
        HitStop = 12;
        Emit(FxKind.BossDown, f.X, f.Y);
        foreach (var o in Foes)
            if (o != f && !o.Dead)
            {
                o.Dead = true;
                Emit(FxKind.Kill, o.X, o.Y, -1, (int)o.Kind);
            }
        foreach (var s in Shots) if (s.Owner < 0) s.Life = 0;
        Rocks.Clear();
        Rings.Clear();
        Clouds.Clear();
        foreach (var h in Heroes)
        {
            DropItem(f.X, f.Y, h.Id, Gear.Roll(r, f.Level + 1, Danger, Rarity.Epic));
            DropItem(f.X, f.Y, h.Id, Gear.Roll(r, f.Level, Danger, Rarity.Rare));
        }
        for (var k = 0; k < 10; k++) DropSpark(f.X, f.Y, 2 * f.Level);
        Score += 1000 * Danger;
        WinT = 300;
        foreach (var h in Heroes) h.Profile.Cleared = Math.Max(h.Profile.Cleared, Danger);
    }

    private void GiveXp(int xp, float x, float y)
    {
        foreach (var h in Heroes)
        {
            h.XpGained += xp;
            var up = h.Profile.AddXp(xp);
            if (up <= 0) continue;
            h.Levels += up;
            Refresh(h);
            if (!h.Down) h.Hp = h.MaxHp;
            Emit(FxKind.LevelUp, h.X, h.Y, h.Id, h.Profile.Level);
        }
        Emit(FxKind.Spark, x, y, -1, xp);
    }

    private void Loot(Foe f)
    {
        var item = f.Elite ? 1.0f : f.Kind switch { FoeKind.Husk => 0.16f, FoeKind.Bone => 0.1f, FoeKind.Spore => 0.1f, FoeKind.Nest => 0.5f, _ => 0.035f };
        if (Rand() < item) DropItem(f.X, f.Y, NextOwner(), Gear.Roll(r, f.Level, Danger, f.Elite ? Rarity.Rare : Rarity.Common));
        if (Rand() < (f.Kind == FoeKind.Gnawer ? 0.3f : 0.7f)) DropSpark(f.X, f.Y, f.Level * (f.Kind == FoeKind.Gnawer ? 1 : 3));
        if (Rand() < 0.07f) Spill(f.X, f.Y, DropKind.Heal);
        if (Rand() < 0.07f) Spill(f.X, f.Y, DropKind.Ammo);
    }

    private int NextOwner()
    {
        if (!Coop) return 0;
        var seat = itemsTo[0] == itemsTo[1] ? r.Next(2) : itemsTo[0] < itemsTo[1] ? 0 : 1;
        return seat;
    }

    private void DropItem(float x, float y, int seat, Item item)
    {
        itemsTo[seat]++;
        var a = Rand() * MathF.PI * 2;
        Drops.Add(new Drop { Kind = DropKind.Item, Item = item, Seat = seat, X = x, Y = y, Vx = MathF.Cos(a) * 0.4f, Vy = MathF.Sin(a) * 0.4f, Vz = 1.2f });
        Emit(FxKind.Loot, x, y, seat, (int)item.Rarity);
    }

    private void DropSpark(float x, float y, int value)
    {
        var a = Rand() * MathF.PI * 2;
        var v = 0.3f + Rand() * 0.4f;
        Drops.Add(new Drop { Kind = DropKind.Spark, Value = Math.Max(1, value), X = x, Y = y, Vx = MathF.Cos(a) * v, Vy = MathF.Sin(a) * v, Vz = 0.8f + Rand() * 0.5f });
    }

    private void Spill(float x, float y, DropKind kind)
    {
        var a = Rand() * MathF.PI * 2;
        Drops.Add(new Drop { Kind = kind, X = x, Y = y, Vx = MathF.Cos(a) * 0.35f, Vy = MathF.Sin(a) * 0.35f, Vz = 1f });
    }

    private void HurtHero(Hero h, float dmg, Foe? src)
    {
        if (h.Down || h.Roll > 0 || h.Hurt > 0 || Over) return;
        if (h.Profile.Armour.Has(Perk.Guard)) dmg *= 0.82f;
        if (!Coop) dmg *= 0.8f;
        h.Hp -= dmg;
        h.Hurt = HurtTicks;
        h.LastHurt = Tick;
        h.Charge = 0;
        Shake = Math.Max(Shake, 3);
        Emit(FxKind.Hurt, h.X, h.Y, h.Id, dmg);
        if (src != null && h.Profile.Armour.Has(Perk.Thorns) && !src.Dead && MathF.Abs(src.X - h.X) < 16 && MathF.Abs(src.Y - h.Y) < 16)
            Hurt(src, h.MeleeDmg * 0.6f, h, FxKind.Hit);
        if (h.Hp > 0) return;
        h.Hp = 0;
        h.Down = true;
        h.Revive = 0;
        h.Roll = h.Swing = h.Charge = 0;
        Emit(FxKind.Down, h.X, h.Y, h.Id);
    }

    private int SmashProps(float x, float y, float rad)
    {
        var n = 0;
        foreach (var p in Map.Props)
        {
            if (p.Broken || p.Kind == PropKind.Chest) continue;
            if (MathF.Abs(p.X - x) > rad + 1.5f || MathF.Abs(p.Y - y) > rad + 1.5f) continue;
            BreakProp(p);
            n++;
        }
        return n;
    }

    private void BreakProp(Prop p)
    {
        p.Broken = true;
        Emit(FxKind.Break, p.X, p.Y, -1, (int)p.Kind);
        var lvl = 1 + 3 * (Danger - 1);
        var roll = Rand();
        if (roll < 0.4f) DropSpark(p.X, p.Y, 2 * lvl);
        else if (roll < 0.55f) Spill(p.X, p.Y, DropKind.Heal);
        else if (roll < 0.7f) Spill(p.X, p.Y, DropKind.Ammo);
    }

    // ---------- Shots, hazards, drops ----------

    private void StepShots()
    {
        foreach (var s in Shots)
        {
            if (s.Kind == ShotKind.Wisp)
            {
                var target = Foes.Where(f => f.Active).OrderBy(f => (f.X - s.X) * (f.X - s.X) + (f.Y - s.Y) * (f.Y - s.Y)).FirstOrDefault();
                if (target != null)
                {
                    float ex = target.X - s.X, ey = target.Y - s.Y, e = MathF.Max(0.1f, MathF.Sqrt(ex * ex + ey * ey));
                    s.Vx += ex / e * 0.15f;
                    s.Vy += ey / e * 0.15f;
                    var v = MathF.Sqrt(s.Vx * s.Vx + s.Vy * s.Vy);
                    s.Vx = s.Vx / v * 1.8f;
                    s.Vy = s.Vy / v * 1.8f;
                }
            }
            var nx = s.X + s.Vx;
            var ny = s.Y + s.Vy;
            if (Map.SolidAt(nx, ny))
            {
                if (s.Bounce > 0)
                {
                    s.Bounce--;
                    if (Map.SolidAt(nx, s.Y)) s.Vx = -s.Vx;
                    if (Map.SolidAt(s.X, ny)) s.Vy = -s.Vy;
                    Emit(FxKind.ShotHit, s.X, s.Y, s.Owner, 1);
                    continue;
                }
                s.Life = 0;
                Emit(FxKind.ShotHit, s.X, s.Y, s.Owner);
                continue;
            }
            s.X = nx;
            s.Y = ny;
            if (--s.Life <= 0) continue;
            if (s.Owner >= 0)
            {
                foreach (var f in Foes)
                {
                    if (!f.Active || s.Hit.Contains(f)) continue;
                    if (MathF.Abs(f.X - s.X) > f.Radius + 1 || MathF.Abs(f.Y - s.Y) > f.Radius + 1) continue;
                    var h = Heroes[s.Owner];
                    var item = s.Kind == ShotKind.Wisp ? null : h.Profile.Ranged;
                    var sp = MathF.Max(0.1f, MathF.Sqrt(s.Vx * s.Vx + s.Vy * s.Vy));
                    Damage(f, s.Dmg, h, s.Vx / sp * 0.8f, s.Vy / sp * 0.8f, false, item);
                    s.Hit.Add(f);
                    if (s.Pierce > 0) s.Pierce--;
                    else { s.Life = 0; break; }
                }
                if (s.Life > 0)
                    foreach (var p in Map.Props)
                        if (!p.Broken && p.Kind != PropKind.Chest && MathF.Abs(p.X - s.X) < 2 && MathF.Abs(p.Y - s.Y) < 2)
                        {
                            BreakProp(p);
                            s.Life = 0;
                            break;
                        }
            }
            else
            {
                foreach (var h in Heroes)
                {
                    if (h.Down || MathF.Abs(h.X - s.X) > 2 || MathF.Abs(h.Y - s.Y) > 2.4f) continue;
                    if (h.Roll > 0) continue;
                    HurtHero(h, s.Dmg, null);
                    s.Life = 0;
                    Emit(FxKind.ShotHit, s.X, s.Y, -1);
                    break;
                }
            }
        }
        Shots.RemoveAll(s => s.Life <= 0);
    }

    public bool InCloud(float x, float y)
    {
        foreach (var c in Clouds)
            if ((c.X - x) * (c.X - x) + (c.Y - y) * (c.Y - y) < c.R * c.R)
                return true;
        return false;
    }

    private void StepHazards()
    {
        foreach (var c in Clouds) c.Life--;
        Clouds.RemoveAll(c => c.Life <= 0);
        if (Tick % 30 == 0)
            foreach (var h in Heroes)
                if (!h.Down && InCloud(h.X, h.Y))
                {
                    var lvl = 1 + 3 * (Danger - 1);
                    h.Hp -= 2.5f * Gear.Scale(lvl);
                    h.LastHurt = Tick;
                    Emit(FxKind.Hurt, h.X, h.Y, h.Id, 2.5f * Gear.Scale(lvl), big: true);
                    if (h.Hp <= 0) { h.Hp = 1; HurtHero(h, 99999, null); }
                }
        foreach (var g in Rings)
        {
            g.R += g.Speed;
            foreach (var h in Heroes)
            {
                if (h.Down || g.HitSeat[h.Id] || h.Roll > 0) continue;
                var d = MathF.Sqrt((h.X - g.X) * (h.X - g.X) + (h.Y - g.Y) * (h.Y - g.Y));
                if (MathF.Abs(d - g.R) < 2.2f)
                {
                    g.HitSeat[h.Id] = true;
                    HurtHero(h, g.Dmg, null);
                }
            }
        }
        Rings.RemoveAll(g => g.R > g.Max);
        foreach (var k in Rocks)
        {
            if (--k.T > 0) continue;
            Emit(FxKind.Rubble, k.X, k.Y, -1, 1);
            foreach (var h in Heroes)
                if (!h.Down && MathF.Abs(h.X - k.X) < 5 && MathF.Abs(h.Y - k.Y) < 5)
                    HurtHero(h, k.Dmg, null);
        }
        Rocks.RemoveAll(k => k.T <= 0);
    }

    private void StepDrops()
    {
        foreach (var d in Drops)
        {
            d.Age++;
            if (d.Z > 0 || d.Vz > 0)
            {
                d.Vz -= 0.08f;
                d.Z += d.Vz;
                if (d.Z <= 0)
                {
                    d.Z = 0;
                    d.Vz = MathF.Abs(d.Vz) > 0.4f ? -d.Vz * 0.4f : 0;
                }
            }
            if (!Map.SolidAt(d.X + d.Vx, d.Y)) d.X += d.Vx;
            if (!Map.SolidAt(d.X, d.Y + d.Vy)) d.Y += d.Vy;
            d.Vx *= 0.9f;
            d.Vy *= 0.9f;
            if (d.Age < 25) continue;
            foreach (var h in Heroes)
            {
                if (h.Down) continue;
                if (d.Kind == DropKind.Item && h.Id != d.Seat) continue;
                if (d.Kind == DropKind.Heal && h.Hp >= h.MaxHp) continue;
                if (d.Kind == DropKind.Ammo && h.Ammo >= h.MaxAmmo) continue;
                float ex = h.X - d.X, ey = h.Y - d.Y, e = MathF.Sqrt(ex * ex + ey * ey);
                var pull = d.Kind == DropKind.Item ? 0 : 16;
                if (e < pull && e > 0.1f)
                {
                    d.X += ex / e * 0.9f;
                    d.Y += ey / e * 0.9f;
                }
                if (e > 3.5f) continue;
                Collect(h, d);
                d.Age = -1;
                break;
            }
        }
        Drops.RemoveAll(d => d.Age < 0);
        // Chests open when a hero walks up to them.
        foreach (var p in Map.Props)
        {
            if (p.Kind != PropKind.Chest || p.Broken) continue;
            if (!Heroes.Any(h => !h.Down && MathF.Abs(h.X - p.X) < 6 && MathF.Abs(h.Y - p.Y) < 6)) continue;
            p.Broken = true;
            Emit(FxKind.Chest, p.X, p.Y);
            var lvl = 2 + 3 * (Danger - 1);
            foreach (var h in Heroes) DropItem(p.X, p.Y, h.Id, Gear.Roll(r, lvl, Danger, Rarity.Rare));
            for (var k = 0; k < 6; k++) DropSpark(p.X, p.Y, 3 * lvl);
        }
    }

    private void Collect(Hero h, Drop d)
    {
        switch (d.Kind)
        {
            case DropKind.Item:
            {
                h.Found++;
                var (melted, sparks) = h.Profile.Stow(d.Item!);
                Emit(FxKind.Pickup, h.X, h.Y, h.Id, (int)d.Item!.Rarity);
                if (melted != null) Emit(FxKind.Melt, h.X, h.Y, h.Id, sparks);
                break;
            }
            case DropKind.Spark:
                // Sparks are shared: everyone's purse fills.
                foreach (var o in Heroes) o.Profile.Sparks += d.Value;
                Emit(FxKind.Spark, d.X, d.Y, h.Id, d.Value, big: true);
                break;
            case DropKind.Heal:
                h.Hp = Math.Min(h.MaxHp, h.Hp + h.MaxHp * 0.25f);
                Emit(FxKind.Heal, h.X, h.Y, h.Id, h.MaxHp * 0.25f);
                break;
            case DropKind.Ammo:
                h.Ammo = Math.Min(h.MaxAmmo, h.Ammo + 8);
                Emit(FxKind.Ammo, h.X, h.Y, h.Id, 8);
                break;
        }
    }

    private void StepWisps()
    {
        foreach (var w in Wisps)
        {
            var h = Heroes[w.Owner];
            w.Life--;
            w.A += 0.06f;
            w.X = h.X + MathF.Cos(w.A) * 7;
            w.Y = h.Y + MathF.Sin(w.A) * 5;
            if (--w.Cd > 0) continue;
            var target = Foes.Where(f => f.Active && MathF.Abs(f.X - w.X) < 40 && MathF.Abs(f.Y - w.Y) < 40).OrderBy(f => MathF.Abs(f.X - w.X) + MathF.Abs(f.Y - w.Y)).FirstOrDefault();
            if (target == null) continue;
            w.Cd = 34;
            var power = Gear.Scale(h.Profile.Relic.Power);
            float ex = target.X - w.X, ey = target.Y - w.Y, e = MathF.Max(0.1f, MathF.Sqrt(ex * ex + ey * ey));
            Shots.Add(new Shot { Kind = ShotKind.Wisp, Owner = h.Id, X = w.X, Y = w.Y, Vx = ex / e * 1.8f, Vy = ey / e * 1.8f, Dmg = 7 * power, Life = 60 });
        }
        Wisps.RemoveAll(w => w.Life <= 0);
    }

    /// <summary>Kinlight: partners close together share a beam that burns foes crossing it.</summary>
    private void StepKin()
    {
        KinOn = Coop && Heroes.All(h => !h.Down) && Dist(Heroes[0], Heroes[1]) < KinRange && !Over;
        if (!KinOn || ++kinTick % 15 != 0) return;
        Hero a = Heroes[0], b = Heroes[1];
        var boost = a.Profile.Armour.Has(Perk.Kin) || b.Profile.Armour.Has(Perk.Kin) ? 1.5f : 1;
        var dmg = (a.MeleeDmg + b.MeleeDmg) * 0.5f * 0.3f * boost;
        float vx = b.X - a.X, vy = b.Y - a.Y, l2 = MathF.Max(0.01f, vx * vx + vy * vy);
        foreach (var f in Foes.ToList())
        {
            if (!f.Active) continue;
            var t = Math.Clamp(((f.X - a.X) * vx + (f.Y - a.Y) * vy) / l2, 0, 1);
            float px = a.X + vx * t, py = a.Y + vy * t;
            if ((px - f.X) * (px - f.X) + (py - f.Y) * (py - f.Y) > (f.Radius + 1.5f) * (f.Radius + 1.5f)) continue;
            Emit(FxKind.Zap, px, py, -1, 0, f.X, f.Y);
            Hurt(f, f.Kind == FoeKind.Bell ? dmg * 0.4f : dmg, null, FxKind.Hit);
        }
    }

    private void StepDowns()
    {
        if (Over) return;
        foreach (var h in Heroes)
        {
            if (!h.Down) continue;
            var p = Partner(h);
            if (p != null && !p.Down && Dist(h, p) < 9)
            {
                if (++h.Revive >= ReviveTicks)
                {
                    h.Down = false;
                    h.Hp = h.MaxHp * 0.5f;
                    h.Hurt = 60;
                    Emit(FxKind.Revived, h.X, h.Y, h.Id);
                }
            }
            else if (h.Revive > 0) h.Revive--;
        }
        if (Heroes.All(h => h.Down))
        {
            if (++LanternT < LanternTicks) return;
            LanternT = 0;
            if (Lanterns <= 0)
            {
                Lost = true;
                return;
            }
            Lanterns--;
            foreach (var h in Heroes)
            {
                h.Down = false;
                h.Hp = h.MaxHp * 0.6f;
                h.Hurt = 90;
                Emit(FxKind.Lantern, h.X, h.Y, h.Id, Lanterns);
            }
            foreach (var f in Foes)
            {
                if (f.Fixed) continue;
                var hh = Heroes[0];
                float ex = f.X - hh.X, ey = f.Y - hh.Y, e = MathF.Max(1, MathF.Sqrt(ex * ex + ey * ey));
                if (e < 26) { f.Kx += ex / e * 4; f.Ky += ey / e * 4; f.Stun = 60; }
            }
            Shots.RemoveAll(s => s.Owner < 0);
        }
        else LanternT = 0;
    }
}
