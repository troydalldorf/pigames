using Core.Sounds;
using Emberhold.Bits;

namespace Emberhold;

// Heroes, foes, mounts, bosses, magic, gusts and items. All in world units: x along the road, z into
// the road (0 at the back), y up from the ground. Tuned in the browser prototype at 60 ticks a second.
public partial class EmberholdGame
{
    public const float Gravity = .15f;

    public static readonly HeroSpec Hild = new("HILD", 10, .55f, .42f, Art.Weapon.Hammer, true, true,
        new[] { (2, 10, 6, 3, 8, false), (2, 10, 6, 3, 8, false), (4, 11, 9, 4, 16, true) }, Art.C(70, 200, 110));
    public static readonly HeroSpec Corwen = new("CORWEN", 9, .75f, .5f, Art.Weapon.Blades, false, false,
        new[] { (1, 8, 3, 2, 5, false), (1, 8, 3, 2, 5, false), (1, 8, 3, 2, 5, false), (3, 9, 5, 3, 12, true) }, Art.C(90, 150, 255));
    public static HeroSpec Spec(HeroKind k) => k == HeroKind.Hild ? Hild : Corwen;

    /// <summary>Spell reach and damage by power level 1 to 3.</summary>
    public static readonly int[] RingRadius = { 22, 40, 90 }, RingDamage = { 4, 7, 12 }, ChainTargets = { 2, 4, 8 }, ChainDamage = { 6, 9, 14 };
    public static int SpellLevel(int embers) => embers >= 6 ? 3 : embers >= 3 ? 2 : 1;

    private sealed record FoeSpec(float Speed, int Range, int Wind, int Dmg, bool Kd, int CdMin, int CdMax, Art.Weapon Weapon, float Drop, int Points);
    private static FoeSpec Of(FoeKind k) => k switch
    {
        FoeKind.Spear => new(.3f, 15, 28, 2, true, 70, 120, Art.Weapon.Spear, 1, 150),
        FoeKind.Rider => new(.4f, 9, 20, 1, false, 50, 90, Art.Weapon.Club, 1, 150),
        FoeKind.Slinger => new(.34f, 0, 24, 1, false, 80, 130, Art.Weapon.Sling, 1, 120),
        FoeKind.Imp => new(.85f, 0, 0, 0, false, 0, 0, Art.Weapon.None, 0, 300),
        FoeKind.Leech => new(.55f, 3, 0, 1, false, 50, 50, Art.Weapon.None, .3f, 50),
        FoeKind.Kilnwarden or FoeKind.GaleSister or FoeKind.MireMother => new(.33f, 0, 0, 0, false, 0, 0, Art.Weapon.None, 0, 2000),
        _ => new(.36f, 9, 22, 1, false, 50, 100, Art.Weapon.Club, .6f, 100)
    };
    public static int FoeHp(FoeKind k) => k switch
    {
        FoeKind.Spear => 8, FoeKind.Rider => 4, FoeKind.Slinger => 5, FoeKind.Imp => 1, FoeKind.Leech => 3,
        FoeKind.Kilnwarden => 48, FoeKind.GaleSister => 44, FoeKind.MireMother => 56, _ => 6
    };
    private static (float Speed, float ZSpeed) MountSpeed(MountKind k) => k == MountKind.Tusker ? (.6f, .4f) : (.45f, .35f);

    // ---------- shared helpers

    private static void Fall(Body e)
    {
        e.Y += e.Vy;
        e.Vy -= Gravity;
        if (e.Y <= 0) { e.Y = 0; e.Vy = 0; }
    }

    public bool OnScreen(Body e) => e.X > Cam - 1 && e.X < Cam + 65;

    /// <summary>Whether a foe can be struck right now.</summary>
    public static bool Hitable(Foe f) => !f.Gone && f.St is not (FoeAct.Die or FoeAct.Flee or FoeAct.Under or FoeAct.Emerge)
        && (f.St != FoeAct.Down || f.Boss) && f.Y <= 12;

    private bool Wading(float x, float z) => Stage.Pools.Any(p => p.Holds(x, z));
    private float Wade(Body e) => Wading(e.X, e.Z) ? .5f : 1f;

    private void Bound(Hero h)
    {
        h.Z = Math.Clamp(h.Z, 0, Zmax);
        h.X = Math.Clamp(h.X, Cam + 3, Cam + 61);
    }

    private void Keep(Foe f)
    {
        f.Z = Math.Clamp(f.Z, 0, Zmax);
        if (f.X > Cam + 4 && f.X < Cam + 60) f.In = true;
        f.X = f.In ? Math.Clamp(f.X, Cam + 2, Cam + 62) : Math.Clamp(f.X, Cam - 12, Cam + 76);
    }

    private Hero? Nearest(Body f)
    {
        Hero? best = null;
        var bd = float.MaxValue;
        foreach (var h in Heroes)
        {
            if (!h.Targetable) continue;
            var d = Math.Abs(h.X - f.X) + 2 * Math.Abs(h.Z - f.Z);
            if (d < bd) { bd = d; best = h; }
        }
        return best;
    }

    // ---------- heroes

    private void HeroStep(Hero h, Pad p)
    {
        var s = Spec(h.Kind);
        var n = h.In;
        if (h.Inv > 0) h.Inv--;
        if (h.Flash > 0) h.Flash--;
        if (h.Cw > 0) h.Cw--;
        if (h.DashCd > 0) h.DashCd--;
        switch (h.St)
        {
            case Act.Dead:
            case Act.Cast:
                return;
            case Act.Down:
                h.X += h.Vx;
                Fall(h);
                if (h.Y == 0) h.Vx *= .8f;
                if (--h.T <= 0)
                {
                    if (h.Hp > 0) { h.St = Act.Idle; h.Inv = 60; }
                    else if (h.Lives > 0)
                    {
                        h.Lives--;
                        h.Hp = s.Hp;
                        h.St = Act.Idle;
                        h.Inv = 150;
                        Burst(h.X, h.Z, 6, Art.C(255, 150, 40), 14);
                    }
                    else h.St = Act.Dead;
                }
                Bound(h);
                return;
            case Act.Hurt:
                h.X += h.Vx;
                h.Vx *= .85f;
                if (--h.T <= 0) h.St = Act.Idle;
                Bound(h);
                return;
        }
        if (h.Ride != null)
        {
            RideStep(h, h.Ride, n, p);
            Bound(h);
            return;
        }
        if (p.M && h.Embers > 0 && h.St is Act.Idle or Act.Walk or Act.Atk)
        {
            Cast(h);
            return;
        }
        if (p.L || p.R)
        {
            var d = p.R ? 1 : -1;
            if (h.TapDir == d && tick - h.TapT < 14 && h.DashCd == 0 && h.St is Act.Idle or Act.Walk)
            {
                h.St = Act.Dash;
                h.T = 16;
                h.Face = d;
                h.Hit.Clear();
                h.DashCd = 40;
                Note("DASH");
            }
            h.TapDir = d;
            h.TapT = tick;
        }
        int mx = (n.R ? 1 : 0) - (n.L ? 1 : 0), mz = (n.D ? 1 : 0) - (n.U ? 1 : 0);
        var wade = Wade(h);
        switch (h.St)
        {
            case Act.Idle:
            case Act.Walk:
                if (p.J)
                {
                    h.St = Act.Jump;
                    h.Vy = 2.3f;
                    h.Vx = mx * s.Speed * 1.15f * wade;
                    h.Vz = mz * s.ZSpeed * wade;
                    h.Air = false;
                    h.Hit.Clear();
                    Sfx.Play(Sfx.Jump, 0.8f);
                    break;
                }
                if (p.A || h.Queued)
                {
                    h.Queued = false;
                    if (mx != 0) h.Face = mx;
                    h.Ci = h.Cw > 0 && h.Ci < s.Combo.Length - 1 ? h.Ci + 1 : 0;
                    h.Cw = 0;
                    h.St = Act.Atk;
                    h.T = 0;
                    h.Hit.Clear();
                    Sfx.Play(EmberholdSounds.Swing, pitch: 1 + 0.08f * h.Ci);
                    break;
                }
                h.X += mx * s.Speed * wade;
                h.Z += mz * s.ZSpeed * wade;
                if (mx != 0) h.Face = mx;
                h.St = mx != 0 || mz != 0 ? Act.Walk : Act.Idle;
                if (h.St == Act.Walk) h.T++;
                break;
            case Act.Atk:
            {
                var c = s.Combo[h.Ci];
                h.T++;
                if (p.A && h.T > c.Wind) h.Queued = true;
                if (h.T > c.Wind && h.T <= c.Wind + c.Active) Melee(h, c.Dmg, c.Range, c.Kd);
                if (h.T >= c.Wind + c.Active + c.Rec)
                {
                    h.St = Act.Idle;
                    h.T = 0;
                    if (c.Kd) { h.Ci = 0; h.Cw = 0; }
                    else h.Cw = 18;
                }
                break;
            }
            case Act.Jump:
                h.X += h.Vx;
                h.Z += h.Vz;
                Fall(h);
                if (p.A && !h.Air) h.Air = true;
                if (h.Air) Melee(h, 2, 8, true);
                if (h.Y <= 0)
                {
                    var m = Mounts.FirstOrDefault(q => q.Rider == null && Math.Abs(q.X - h.X) < 7 && Math.Abs(q.Z - h.Z) < 3);
                    if (m != null)
                    {
                        m.Rider = h;
                        h.Ride = m;
                        m.Face = h.Face;
                        m.St = MountAct.Idle;
                        h.X = m.X;
                        h.Z = m.Z;
                        Note("RIDE");
                    }
                    h.St = Act.Idle;
                }
                break;
            case Act.Dash:
                h.X += h.Face * 1.7f;
                h.T--;
                foreach (var f in Foes)
                {
                    if (!Hitable(f) || h.Hit.Contains(f.Id) || Math.Abs(f.X - h.X) >= 6 || Math.Abs(f.Z - h.Z) >= 3) continue;
                    h.Hit.Add(f.Id);
                    HitFoe(f, 2, h.Face, 1, h);
                }
                if (h.T <= 0) h.St = Act.Idle;
                break;
        }
        Bound(h);
    }

    private void Melee(Hero h, int dmg, int range, bool kd)
    {
        foreach (var f in Foes)
        {
            if (!Hitable(f) || h.Hit.Contains(f.Id)) continue;
            var big = f.Boss ? 4 : 0;
            var dx = (f.X - h.X) * h.Face;
            if (dx < -2 || dx > range + big || Math.Abs(f.Z - h.Z) > 3 + (big > 0 ? 1 : 0) || Math.Abs(f.Y - h.Y) >= 10) continue;
            h.Hit.Add(f.Id);
            HitFoe(f, dmg, h.Face, kd ? 1 : 0, h);
        }
    }

    private void RideStep(Hero h, Mount m, Pad n, Pad p)
    {
        var (spd, zs) = MountSpeed(m.Kind);
        if (p.J && m.St != MountAct.Atk)
        {
            Unmount(h, m);
            h.St = Act.Jump;
            h.Vy = 2f;
            h.Vx = h.Vz = 0;
            h.Air = false;
            h.Hit.Clear();
            return;
        }
        if (m.St == MountAct.Atk) MountAttack(m, h);
        else
        {
            int mx = (n.R ? 1 : 0) - (n.L ? 1 : 0), mz = (n.D ? 1 : 0) - (n.U ? 1 : 0);
            m.X += mx * spd;
            m.Z += mz * zs;
            if (mx != 0) m.Face = mx;
            m.Moving = mx != 0 || mz != 0;
            if (p.A)
            {
                m.St = MountAct.Atk;
                m.T = m.Kind == MountKind.Tusker ? 22 : 30;
                m.Hit.Clear();
            }
        }
        m.Z = Math.Clamp(m.Z, 0, Zmax);
        m.X = Math.Clamp(m.X, Cam + 6, Cam + 58);
        h.X = m.X;
        h.Z = m.Z;
        h.Y = 0;
        h.Face = m.Face;
        h.St = Act.Idle;
    }

    private static void Unmount(Body rider, Mount m)
    {
        m.Rider = null;
        m.St = MountAct.Idle;
        m.T = 0;
        if (rider is Hero h) h.Ride = null;
        if (rider is Foe f) f.Ride = null;
    }

    /// <summary>A charge or a breath of fire. Hurts foes when a hero rides, heroes when a foe does.</summary>
    private void MountAttack(Mount m, Body rider)
    {
        m.T--;
        var byHero = rider as Hero;
        if (m.Kind == MountKind.Tusker)
        {
            m.X += m.Face * 2f;
            m.Moving = true;
            if (tick % 3 == 0) sparks.Add(new Spark { X = m.X - m.Face * 6, Z = m.Z, Y = 1, Vx = -m.Face * .3f, Vy = .4f, Gr = .05f, T = 12, C = Art.C(90, 70, 50) });
            if (byHero != null)
            {
                foreach (var f in Foes)
                    if (Hitable(f) && !m.Hit.Contains(f.Id) && Math.Abs(f.X - m.X) < 7 && Math.Abs(f.Z - m.Z) < 3 && f.Y < 8) { m.Hit.Add(f.Id); HitFoe(f, 3, m.Face, 1, byHero); }
            }
            else
            {
                foreach (var h in Heroes)
                    if (h.Targetable && !m.Hit.Contains(h.Id) && Math.Abs(h.X - m.X) < 7 && Math.Abs(h.Z - m.Z) < 3 && h.Y < 8) { m.Hit.Add(h.Id); HurtHero(h, 3, m.Face, true); }
            }
        }
        else
        {
            if (m.T % 2 == 0)
                sparks.Add(new Spark { X = m.X + m.Face * 8, Z = m.Z, Y = 4, Vx = m.Face * Rand(1.1f, 1.8f), Vy = Rand(-.12f, .18f), T = (int)Rand(12, 18), C = Art.C(255, (int)Rand(110, 190), 20), Glow = true });
            if (m.T % 8 == 0)
            {
                var kd = m.T < 8;
                if (byHero != null)
                {
                    foreach (var f in Foes.ToList())
                        if (Hitable(f) && InBreath(m, f)) HitFoe(f, 1, m.Face, kd ? 1 : 0, byHero);
                }
                else
                {
                    foreach (var h in Heroes)
                        if (h.Targetable && InBreath(m, h)) HurtHero(h, 1, m.Face, kd);
                }
            }
        }
        if (m.T <= 0) m.St = MountAct.Idle;
    }

    private static bool InBreath(Mount m, Body v)
    {
        var dx = (v.X - m.X) * m.Face;
        return dx >= 3 && dx <= 20 && Math.Abs(v.Z - m.Z) <= 2 + dx / 8 && v.Y < 8;
    }

    private void HurtHero(Hero h, int d, int dir, bool kd)
    {
        if (!h.Targetable || h.Inv > 0 || h.St is Act.Down or Act.Cast) return;
        if (h.Ride != null)
        {
            Unmount(h, h.Ride);
            kd = true;
            d = Math.Max(1, d / 2);
        }
        h.Hp -= d;
        h.Flash = 6;
        h.Queued = false;
        h.Ci = 0;
        h.Air = false;
        shake = Math.Max(shake, 2);
        Note("HIT");
        if (h.Hp <= 0)
        {
            h.Hp = 0;
            h.St = Act.Down;
            h.T = 100;
            h.Vx = dir * 1.1f;
            h.Vy = 1.8f;
            Note("DEATH");
            return;
        }
        if (kd) { h.St = Act.Down; h.T = 45; h.Vx = dir * 1.1f; h.Vy = 1.6f; }
        else { h.St = Act.Hurt; h.T = 16; h.Vx = dir * .6f; }
    }

    // ---------- magic

    private sealed class SpellCast
    {
        public Hero H = null!;
        public int Lvl, T;
        public bool Ring;
        public float X, Z;
        public List<Foe> Targets = new();
    }
    private SpellCast? spell;
    private int lastHitSfx = -99;
    private int freeze;
    /// <summary>The spell being cast: (power level, ticks in, ring or chain), or null.</summary>
    public (int Level, int T, bool Ring)? Casting => spell == null ? null : (spell.Lvl, spell.T, spell.Ring);

    private void Cast(Hero h)
    {
        var lvl = SpellLevel(h.Embers);
        var sp = new SpellCast { H = h, Lvl = lvl, Ring = Spec(h.Kind).Ring, X = h.X, Z = h.Z };
        if (!sp.Ring)
            sp.Targets = Foes.Where(f => Hitable(f) && OnScreen(f)).OrderBy(f => Math.Abs(f.X - h.X)).Take(ChainTargets[lvl - 1]).ToList();
        h.Embers = 0;
        h.St = Act.Cast;
        h.Queued = false;
        freeze = 56;
        spell = sp;
        Note("CAST" + lvl);
    }

    private void SpellStep()
    {
        var sp = spell;
        if (sp == null) return;
        sp.T++;
        var h = sp.H;
        if (sp.T < 30 && sp.T % 2 == 0)
            sparks.Add(new Spark { X = h.X + Rand(-5, 5), Z = h.Z, Y = Rand(0, 4), Vy = Rand(.5f, 1), T = 14, C = sp.Ring ? Art.C(255, 120, 30) : Art.C(140, 170, 255), Glow = true });
        if (sp.T == 30)
        {
            var l = sp.Lvl - 1;
            if (sp.Ring)
            {
                foreach (var f in Foes.ToList())
                    if (Hitable(f) && OnScreen(f) && MathF.Sqrt((f.X - sp.X) * (f.X - sp.X) + 4 * (f.Z - sp.Z) * (f.Z - sp.Z)) <= RingRadius[l])
                        HitFoe(f, RingDamage[l], f.X >= sp.X ? 1 : -1, 2, h);
            }
            else
            {
                foreach (var f in sp.Targets)
                    if (Hitable(f)) HitFoe(f, ChainDamage[l], f.X >= sp.X ? 1 : -1, 2, h);
            }
            shake = 4 + sp.Lvl * 2;
            Sfx.Play(EmberholdSounds.Blast, 0.8f + 0.1f * sp.Lvl);
        }
        if (freeze == 0)
        {
            h.St = Act.Idle;
            h.Inv = 30;
            spell = null;
        }
    }

    // ---------- foes

    private void HitFoe(Foe f, int d, int dir, int kd, Hero? by)
    {
        f.Hp -= d;
        f.Flash = 5;
        if (tick - lastHitSfx >= 4)
        {
            lastHitSfx = tick;
            Sfx.PlayVaried(EmberholdSounds.Slash);
        }
        Burst(f.X - dir, f.Z, f.Y + 6, Art.C(255, 230, 150), 4);
        if (kd > 0) shake = Math.Max(shake, 2);
        if (f.Kind == FoeKind.Imp)
        {
            f.St = FoeAct.Flee;
            f.Face = dir;
            Drop(f.X, f.Z, ItemKind.Ember);
            Drop(f.X, f.Z, ItemKind.Ember);
            Drop(f.X, f.Z, ItemKind.Meat);
            if (by != null) by.Score += Of(f.Kind).Points;
            Note("IMP");
            return;
        }
        if (f.Ride != null)
        {
            var m = f.Ride;
            Unmount(f, m);
            m.Flash = 5;
            kd = Math.Max(kd, 1);
        }
        if (f.Hp <= 0)
        {
            f.Hp = 0;
            f.St = FoeAct.Die;
            f.T = 50;
            f.Vx = dir * .9f;
            f.Vy = f.Y > 0 ? 0 : 1.6f;
            Kills++;
            Note("KILL");
            if (by != null) by.Score += Of(f.Kind).Points;
            if (f.Boss) { Burst(f.X, f.Z, 10, Art.C(255, 140, 30), 40); shake = 12; Sfx.Play(Sfx.BigExplosion); }
            else if (rng.NextDouble() < Of(f.Kind).Drop) Drop(f.X, f.Z, ItemKind.Ember);
            return;
        }
        if (f.Boss)
        {
            if (kd == 2 && f.St is not (FoeAct.Rise or FoeAct.Hover or FoeAct.Dive or FoeAct.Sink))
            {
                f.St = FoeAct.Down;
                f.T = 40;
            }
            else if (kd > 0) f.Stag = 8;
            return;
        }
        if (kd > 0) { f.St = FoeAct.Down; f.T = f.Kind == FoeKind.Leech ? 30 : 55; f.Vx = dir; f.Vy = 1.5f; }
        else { f.St = FoeAct.Hurt; f.T = 14; f.Vx = dir * .5f; }
    }

    private void Drop(float x, float z, ItemKind k) =>
        Items.Add(new Item { Kind = k, X = x + Rand(-4, 4), Z = Math.Clamp(z + Rand(-2, 2), 0, Zmax), Y = 2, Vy = 1.4f });

    private void FoeStep(Foe f)
    {
        var s = Of(f.Kind);
        if (f.Flash > 0) f.Flash--;
        if (f.St == FoeAct.Die)
        {
            f.X += f.Vx;
            Fall(f);
            if (f.Y == 0) f.Vx *= .8f;
            if (--f.T <= 0) f.Gone = true;
            return;
        }
        if (f.Kind == FoeKind.Imp)
        {
            f.X += f.Face * (f.St == FoeAct.Flee ? 1.4f : s.Speed);
            f.T++;
            if (f.X < Cam - 12 || f.X > Cam + 76) f.Gone = true;
            return;
        }
        switch (f.Kind)
        {
            case FoeKind.Kilnwarden: KilnStep(f); return;
            case FoeKind.GaleSister: GaleStep(f); return;
            case FoeKind.MireMother: MireStep(f); return;
        }
        if (f.St == FoeAct.Down)
        {
            f.X += f.Vx;
            Fall(f);
            if (f.Y == 0) f.Vx *= .8f;
            if (--f.T <= 0) { f.St = FoeAct.Idle; f.Cd = 30 + Rand(0, 30); }
            Keep(f);
            return;
        }
        if (f.St == FoeAct.Hurt)
        {
            f.X += f.Vx;
            f.Vx *= .8f;
            if (--f.T <= 0) { f.St = FoeAct.Idle; f.Cd = Math.Max(f.Cd, 20); }
            Keep(f);
            return;
        }
        var tg = Nearest(f);
        if (f.Ride != null) { RiderStep(f, f.Ride, tg); return; }
        if (f.Kind == FoeKind.Leech) { LeechStep(f, tg); return; }
        if (f.St == FoeAct.Wind)
        {
            if (--f.T > 0) return;
            if (f.Kind == FoeKind.Slinger)
            {
                Hazards.Add(new Haz { Kind = HazKind.Stone, X = f.X + f.Face * 4, Z = f.Z, Y = 7, Vx = f.Face * 1.5f, T = 60, Dmg = 1 });
                f.St = FoeAct.Strike;
                f.T = 12;
                return;
            }
            f.St = FoeAct.Strike;
            f.T = 10;
            foreach (var h in Heroes)
            {
                var dx = (h.X - f.X) * f.Face;
                if (dx >= -2 && dx <= s.Range && Math.Abs(h.Z - f.Z) <= 3 && h.Y < 8) HurtHero(h, s.Dmg, f.Face, s.Kd);
            }
            return;
        }
        if (f.St == FoeAct.Strike)
        {
            if (--f.T <= 0) { f.St = FoeAct.Idle; f.Cd = Rand(s.CdMin, s.CdMax); }
            return;
        }
        if (tg == null) { f.St = FoeAct.Idle; return; }
        f.Cd--;
        float tx, tz;
        Mount? want = null;
        if (f.Kind == FoeKind.Rider && f.Cd > 0) want = Mounts.FirstOrDefault(q => q.Rider == null && Math.Abs(q.X - f.X) < 40);
        if (want != null)
        {
            tx = want.X;
            tz = want.Z;
            if (Math.Abs(want.X - f.X) < 3 && Math.Abs(want.Z - f.Z) < 2)
            {
                want.Rider = f;
                f.Ride = want;
                want.St = MountAct.Idle;
                want.Face = f.Face;
                f.Cd = 40;
                return;
            }
        }
        else if (f.Kind == FoeKind.Slinger)
        {
            var side = f.X < tg.X ? -1 : 1;
            tx = Math.Clamp(tg.X + side * (30 + f.Hang), Cam + 4, Cam + 60);
            tz = tg.Z;
            var adx = Math.Abs(tg.X - f.X);
            if (f.Cd <= 0 && f.In && Math.Abs(tg.Z - f.Z) <= 2 && adx >= 14 && adx <= 50)
            {
                f.Face = tg.X > f.X ? 1 : -1;
                f.St = FoeAct.Wind;
                f.T = s.Wind;
                return;
            }
        }
        else
        {
            var busy = Foes.Count(o => o.St is FoeAct.Wind or FoeAct.Strike && o.Kind is FoeKind.Grunt or FoeKind.Spear or FoeKind.Rider);
            var ready = f.Cd <= 0 && busy < 2;
            if (f.Cd <= 0 && !ready) f.Cd = 12;
            var side = f.X < tg.X ? -1 : 1;
            tx = Math.Clamp(tg.X + side * (ready ? s.Range - 3 : s.Range + 10 + f.Hang), Cam + 4, Cam + 60);
            tz = ready ? tg.Z : Math.Clamp(tg.Z + f.Zo, 0, Zmax);
            if (ready && Math.Abs(tg.X - f.X) <= s.Range && Math.Abs(tg.Z - f.Z) <= 2)
            {
                f.Face = tg.X > f.X ? 1 : -1;
                f.St = FoeAct.Wind;
                f.T = s.Wind;
                return;
            }
        }
        MoveFoe(f, tx, tz, s.Speed);
        f.Face = (want?.X ?? tg.X) > f.X ? 1 : -1;
    }

    private void MoveFoe(Foe f, float tx, float tz, float speed)
    {
        float dx = tx - f.X, dz = tz - f.Z;
        var moving = Math.Abs(dx) > 1 || Math.Abs(dz) > 1;
        var k = f.Kind == FoeKind.Leech ? 1 : Wade(f);
        if (Math.Abs(dx) > 1) f.X += Math.Sign(dx) * Math.Min(speed * k, Math.Abs(dx));
        if (Math.Abs(dz) > 1) f.Z += Math.Sign(dz) * Math.Min(speed * .7f * k, Math.Abs(dz));
        f.St = moving ? FoeAct.Walk : FoeAct.Idle;
        if (moving) f.T++;
        Keep(f);
    }

    private void LeechStep(Foe f, Hero? tg)
    {
        if (tg == null) { f.St = FoeAct.Idle; return; }
        f.Cd--;
        MoveFoe(f, tg.X - Math.Sign(tg.X - f.X) * 2, tg.Z, Of(FoeKind.Leech).Speed);
        f.Face = tg.X > f.X ? 1 : -1;
        if (f.Cd <= 0 && Math.Abs(tg.X - f.X) < 4 && Math.Abs(tg.Z - f.Z) < 2 && tg.Y < 4)
        {
            HurtHero(tg, 1, f.Face, false);
            f.Cd = 50;
        }
    }

    private void RiderStep(Foe f, Mount m, Hero? tg)
    {
        var (spd, zs) = MountSpeed(m.Kind);
        var tusk = m.Kind == MountKind.Tusker;
        if (m.Flash > 0) m.Flash--;
        m.Moving = false;
        if (m.St == MountAct.Atk)
        {
            MountAttack(m, f);
            if (m.In && (m.X < Cam + 2 || m.X > Cam + 62)) { m.St = MountAct.Idle; m.T = 0; }
        }
        else if (m.St == MountAct.Wind)
        {
            if (--m.T <= 0)
            {
                m.St = MountAct.Atk;
                m.T = tusk ? 45 : 32;
                m.Hit.Clear();
            }
        }
        else if (tg != null)
        {
            f.Cd--;
            var side = m.X < tg.X ? -1 : 1;
            float tx = Math.Clamp(tg.X + side * (tusk ? 28 : 12), Cam + 6, Cam + 58), tz = tg.Z;
            float dx = tx - m.X, dz = tz - m.Z;
            if (Math.Abs(dx) > 1) { m.X += Math.Sign(dx) * Math.Min(spd, Math.Abs(dx)); m.Moving = true; }
            if (Math.Abs(dz) > 1) { m.Z += Math.Sign(dz) * Math.Min(zs, Math.Abs(dz)); m.Moving = true; }
            m.Face = tg.X > m.X ? 1 : -1;
            var adx = Math.Abs(tg.X - m.X);
            if (f.Cd <= 0 && m.In && Math.Abs(m.Z - tg.Z) <= 2 && (tusk ? adx >= 14 : adx is >= 6 and <= 18))
            {
                m.St = MountAct.Wind;
                m.T = tusk ? 24 : 16;
                f.Cd = 90 + Rand(0, 40);
            }
        }
        m.Z = Math.Clamp(m.Z, 0, Zmax);
        if (m.X > Cam + 4 && m.X < Cam + 60) m.In = true;
        m.X = m.In ? Math.Clamp(m.X, Cam + 2, Cam + 62) : Math.Clamp(m.X, Cam - 12, Cam + 76);
        f.X = m.X;
        f.Z = m.Z;
        f.Face = m.Face;
        f.St = FoeAct.Idle;
    }

    // ---------- bosses

    /// <summary>Stage 1: an iron brute with a maul. Slams a shockwave along the road and charges.</summary>
    private void KilnStep(Foe f)
    {
        if (f.Stag > 0) { f.Stag--; return; }
        if (f.St == FoeAct.Down) { if (--f.T <= 0) { f.St = FoeAct.Idle; f.Cd = 30; } return; }
        if (!f.Half && f.Hp <= f.MaxHp / 2) { f.Half = true; Queue(FoeKind.Grunt, 1, 0); Queue(FoeKind.Grunt, -1, 30); }
        var tg = Nearest(f);
        switch (f.St)
        {
            case FoeAct.Wind:
                if (--f.T > 0) return;
                f.St = FoeAct.Slam;
                f.T = 18;
                shake = 6;
                foreach (var h in Heroes)
                {
                    var dx = (h.X - f.X) * f.Face;
                    if (dx >= -4 && dx <= 17 && Math.Abs(h.Z - f.Z) <= 5 && h.Y < 6) HurtHero(h, 3, f.Face, true);
                }
                Hazards.Add(new Haz { Kind = HazKind.Shock, X = f.X + f.Face * 16, Z = f.Z, Vx = f.Face * 1.6f, T = 30, Dmg = 2, Kd = true });
                Burst(f.X + f.Face * 12, f.Z, 1, Art.C(120, 90, 60), 8);
                return;
            case FoeAct.Slam:
                if (--f.T <= 0) { f.St = FoeAct.Idle; f.Cd = Rand(60, 100); }
                return;
            case FoeAct.CWind:
                if (--f.T <= 0) { f.St = FoeAct.Charge; f.T = 70; f.Hit.Clear(); }
                return;
            case FoeAct.Charge:
                f.X += f.Face * 1.5f;
                f.T--;
                if (tick % 3 == 0) sparks.Add(new Spark { X = f.X - f.Face * 6, Z = f.Z, Y = 1, Vx = -f.Face * .3f, Vy = .4f, Gr = .05f, T = 12, C = Art.C(90, 70, 50) });
                foreach (var h in Heroes)
                    if (!f.Hit.Contains(h.Id) && Math.Abs(h.X - f.X) < 8 && Math.Abs(h.Z - f.Z) < 4 && h.Y < 8) { f.Hit.Add(h.Id); HurtHero(h, 3, f.Face, true); }
                if (f.T <= 0 || f.X < Cam + 8 || f.X > Cam + 56)
                {
                    f.St = FoeAct.Idle;
                    f.Cd = 50;
                    f.X = Math.Clamp(f.X, Cam + 8, Cam + 56);
                }
                return;
        }
        if (tg == null) return;
        f.Cd--;
        float dxx = tg.X - f.X, dz = tg.Z - f.Z;
        f.Face = dxx > 0 ? 1 : -1;
        if (f.Cd <= 0 && f.In)
        {
            if (Math.Abs(dxx) <= 15 && Math.Abs(dz) <= 4) { f.St = FoeAct.Wind; f.T = 36; return; }
            if (Math.Abs(dxx) > 22 && Math.Abs(dz) <= 3) { f.St = FoeAct.CWind; f.T = 30; return; }
        }
        BossWalk(f, tg, 11, .33f, .25f);
    }

    private void BossWalk(Foe f, Hero tg, float gap, float speed, float zSpeed)
    {
        var tx = Math.Clamp(tg.X - f.Face * gap, Cam + 8, Cam + 56);
        if (Math.Abs(tx - f.X) > 1) f.X += Math.Sign(tx - f.X) * speed;
        if (Math.Abs(tg.Z - f.Z) > 1) f.Z += Math.Sign(tg.Z - f.Z) * zSpeed;
        f.St = FoeAct.Walk;
        f.T++;
        Keep(f);
    }

    /// <summary>Stage 2: a winged duelist. Slashes with a glaive, throws a fan of feathers, and flies up to
    /// dive on whoever is under her shadow. At half health she calls up a gust.</summary>
    private void GaleStep(Foe f)
    {
        if (f.Stag > 0) { f.Stag--; return; }
        if (f.St == FoeAct.Down) { if (--f.T <= 0) { f.St = FoeAct.Idle; f.Cd = 30; } return; }
        if (!f.Half && f.Hp <= f.MaxHp / 2)
        {
            f.Half = true;
            gustPhase = 1;
            gustT = 60;
            gustDir = Cam + 32 > f.X ? -1 : 1;
        }
        var tg = Nearest(f);
        switch (f.St)
        {
            case FoeAct.Wind:
                if (--f.T > 0) return;
                f.St = FoeAct.Strike;
                f.T = 12;
                foreach (var h in Heroes)
                {
                    var dx = (h.X - f.X) * f.Face;
                    if (dx >= -2 && dx <= 14 && Math.Abs(h.Z - f.Z) <= 3 && h.Y < 8) HurtHero(h, 2, f.Face, true);
                }
                return;
            case FoeAct.Strike:
            case FoeAct.Land:
                if (--f.T <= 0) { f.St = FoeAct.Idle; f.Cd = Rand(40, 70) * (f.Half ? .7f : 1); }
                return;
            case FoeAct.Fan:
                if (--f.T > 0) return;
                for (var k = -1; k <= 1; k++)
                    Hazards.Add(new Haz { Kind = HazKind.Feather, X = f.X + f.Face * 5, Z = f.Z, Y = 6, Vx = f.Face * 1.3f, Vz = k * .22f, T = 70, Dmg = 1 });
                f.St = FoeAct.Strike;
                f.T = 14;
                return;
            case FoeAct.Rise:
                f.Y += 1.6f;
                if (f.Y >= 40) { f.St = FoeAct.Hover; f.T = 70; if (tg != null) { f.Tx = tg.X; f.Tz = tg.Z; } }
                return;
            case FoeAct.Hover:
                if (tg != null)
                {
                    f.Tx += Math.Clamp(tg.X - f.Tx, -.8f, .8f);
                    f.Tz += Math.Clamp(tg.Z - f.Tz, -.5f, .5f);
                }
                f.Tx = Math.Clamp(f.Tx, Cam + 6, Cam + 58);
                f.X = f.Tx;
                f.Z = f.Tz;
                if (--f.T <= 0) f.St = FoeAct.Dive;
                return;
            case FoeAct.Dive:
                f.Y -= 3.2f;
                if (f.Y > 0) return;
                f.Y = 0;
                f.St = FoeAct.Land;
                f.T = 45;
                shake = 5;
                foreach (var h in Heroes)
                    if (Math.Abs(h.X - f.X) < 8 && Math.Abs(h.Z - f.Z) < 3 && h.Y < 6) HurtHero(h, 3, h.X >= f.X ? 1 : -1, true);
                Burst(f.X, f.Z, 1, Art.C(200, 210, 230), 10);
                return;
        }
        if (tg == null) return;
        f.Cd--;
        float dxx = tg.X - f.X, dz = tg.Z - f.Z;
        f.Face = dxx > 0 ? 1 : -1;
        if (f.Cd <= 0 && f.In)
        {
            if (Math.Abs(dxx) <= 13 && Math.Abs(dz) <= 3) { f.St = FoeAct.Wind; f.T = 18; return; }
            if (rng.NextDouble() < .45) { f.St = FoeAct.Rise; f.Vy = 0; return; }
            if (Math.Abs(dz) <= 6) { f.St = FoeAct.Fan; f.T = 20; return; }
            f.Cd = 20;
        }
        BossWalk(f, tg, 10, .45f, .3f);
    }

    /// <summary>Stage 3: a bog mound. Lashes with her tongue, spits leeches, and sinks to come up under you.</summary>
    private void MireStep(Foe f)
    {
        if (f.Stag > 0) { f.Stag--; return; }
        if (f.St == FoeAct.Down) { if (--f.T <= 0) { f.St = FoeAct.Idle; f.Cd = 30; } return; }
        if (!f.Half && f.Hp <= f.MaxHp / 2) { f.Half = true; Queue(FoeKind.Leech, 1, 0); Queue(FoeKind.Leech, -1, 20); Queue(FoeKind.Leech, 1, 40); }
        var tg = Nearest(f);
        switch (f.St)
        {
            case FoeAct.Wind:
                if (--f.T > 0) return;
                f.St = FoeAct.Strike;
                f.T = 14;
                foreach (var h in Heroes)
                {
                    var dx = (h.X - f.X) * f.Face;
                    if (dx >= 0 && dx <= 22 && Math.Abs(h.Z - f.Z) <= 2.5f && h.Y < 6) HurtHero(h, 2, f.Face, true);
                }
                return;
            case FoeAct.Strike:
                if (--f.T <= 0) { f.St = FoeAct.Idle; f.Cd = Rand(50, 80); }
                return;
            case FoeAct.Spawn:
                if (--f.T > 0) return;
                for (var k = 0; k < 2; k++)
                {
                    var l = NewFoe(FoeKind.Leech, f.X + f.Face * 8, Math.Clamp(f.Z + (k == 0 ? -2 : 2), 0, Zmax), f.Face);
                    l.In = true;
                    l.Cd = 30;
                    Foes.Add(l);
                }
                f.St = FoeAct.Idle;
                f.Cd = 60;
                return;
            case FoeAct.Sink:
                if (--f.T <= 0) { f.St = FoeAct.Under; f.T = 90; }
                return;
            case FoeAct.Under:
                if (tg != null)
                {
                    f.X += Math.Clamp(tg.X - f.X, -.8f, .8f);
                    f.Z += Math.Clamp(tg.Z - f.Z, -.5f, .5f);
                }
                f.X = Math.Clamp(f.X, Cam + 8, Cam + 56);
                if (--f.T <= 0 || tg != null && Math.Abs(tg.X - f.X) < 3 && Math.Abs(tg.Z - f.Z) < 2) { f.St = FoeAct.Emerge; f.T = 36; }
                return;
            case FoeAct.Emerge:
                if (--f.T > 0) return;
                shake = 6;
                foreach (var h in Heroes)
                    if (Math.Abs(h.X - f.X) < 10 && Math.Abs(h.Z - f.Z) < 3 && h.Y < 6) HurtHero(h, 3, h.X >= f.X ? 1 : -1, true);
                Burst(f.X, f.Z, 1, Art.C(90, 120, 70), 14);
                f.St = FoeAct.Land;
                f.T = 40;
                return;
            case FoeAct.Land:
                if (--f.T <= 0) { f.St = FoeAct.Idle; f.Cd = 40; }
                return;
        }
        if (tg == null) return;
        f.Cd--;
        float dxx = tg.X - f.X, dz = tg.Z - f.Z;
        f.Face = dxx > 0 ? 1 : -1;
        if (f.Cd <= 0 && f.In)
        {
            var leeches = Foes.Count(o => o.Kind == FoeKind.Leech && o.St != FoeAct.Die);
            if (Math.Abs(dxx) <= 22 && Math.Abs(dz) <= 2) { f.St = FoeAct.Wind; f.T = 30; return; }
            if (leeches < 3 && rng.NextDouble() < .4) { f.St = FoeAct.Spawn; f.T = 24; return; }
            f.St = FoeAct.Sink;
            f.T = 30;
            return;
        }
        BossWalk(f, tg, 14, .22f, .2f);
    }

    // ---------- gusts, missiles and pickups

    private int gustPhase, gustT, gustDir;
    /// <summary>0 calm, 1 warning, 2 blowing; and which way (-1 left, 1 right).</summary>
    public (int Phase, int Dir) Gust => (gustPhase, gustDir);

    private void GustStep()
    {
        if (!Stage.Gusts) return;
        if (--gustT <= 0)
        {
            switch (gustPhase)
            {
                case 0:
                    gustPhase = 1;
                    gustT = 60;
                    gustDir = rng.NextDouble() < .5 ? -1 : 1;
                    break;
                case 1:
                    gustPhase = 2;
                    gustT = 150;
                    Note("GUST");
                    break;
                default:
                    gustPhase = 0;
                    gustT = (int)Rand(360, 540);
                    break;
            }
        }
        if (gustPhase != 2) return;
        foreach (var h in Heroes)
        {
            if (!h.Alive || h.St == Act.Cast) continue;
            if (h.Ride != null) h.Ride.X = Math.Clamp(h.Ride.X + gustDir * .2f, Cam + 6, Cam + 58);
            else h.X += gustDir * (h.St == Act.Down ? .5f : .35f);
            Bound(h);
        }
        foreach (var f in Foes)
        {
            if (f.Boss || f.Ride != null || f.Kind == FoeKind.Imp || f.Gone) continue;
            f.X += gustDir * (f.St is FoeAct.Down or FoeAct.Die ? .5f : .3f);
            if (f.St != FoeAct.Die) Keep(f);
        }
        foreach (var it in Items) it.X = Math.Clamp(it.X + gustDir * .2f, Cam + 1, Cam + 63);
    }

    private void HazStep()
    {
        foreach (var z in Hazards)
        {
            z.X += z.Vx;
            z.Z = Math.Clamp(z.Z + z.Vz, 0, Zmax);
            z.T--;
            foreach (var h in Heroes)
            {
                if (z.Hit.Contains(h.Id) || Math.Abs(h.X - z.X) >= 3) continue;
                var reach = z.Kind == HazKind.Shock ? 3f : 1.5f;
                var high = z.Kind == HazKind.Shock ? 3 : 6;
                if (Math.Abs(h.Z - z.Z) > reach || h.Y >= high) continue;
                z.Hit.Add(h.Id);
                HurtHero(h, z.Dmg, Math.Sign(z.Vx), z.Kd);
                if (z.Kind != HazKind.Shock) z.T = 0;
            }
        }
        Hazards.RemoveAll(z => z.T <= 0 || z.X < Cam - 8 || z.X > Cam + 72);
    }

    private void ItemStep()
    {
        foreach (var it in Items)
        {
            if (it.Y > 0 || it.Vy > 0)
            {
                it.Y += it.Vy;
                it.Vy -= Gravity;
                if (it.Y <= 0) { it.Y = 0; it.Vy = 0; }
            }
            it.T--;
            foreach (var h in Heroes)
            {
                if (it.T <= 0 || !h.Targetable || h.St is Act.Down or Act.Cast) continue;
                if (Math.Abs(h.X - it.X) >= 4 || Math.Abs(h.Z - it.Z) >= 3 || h.Y >= 4) continue;
                it.T = 0;
                Sfx.PlayVaried(it.Kind == ItemKind.Ember ? Sfx.Pickup : Sfx.Coin);
                if (it.Kind == ItemKind.Ember) h.Embers = Math.Min(MaxEmbers, h.Embers + 1);
                else h.Hp = Math.Min(Spec(h.Kind).Hp, h.Hp + 4);
                Burst(it.X, it.Z, 2, it.Kind == ItemKind.Ember ? Art.C(255, 160, 40) : Art.C(120, 255, 140), 5);
            }
        }
        Items.RemoveAll(it => it.T <= 0);
    }
}
