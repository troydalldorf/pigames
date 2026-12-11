using Core.Sounds;

namespace Kartwheel.Bits;

public enum RaceKind { Race, TimeTrial, Battle }

/// <summary>
/// One race (or one battle round), simulated in fixed 60-per-second ticks: kart physics, drifting,
/// items, laps and places. It knows nothing about the panel or the controllers, so the sim can run
/// whole races headless. Units are floor texels; speeds are texels per tick (1.0 is about 60/s).
/// </summary>
public sealed class Race
{
    public const int Laps = 3;
    public const int CountTicks = 200;
    public const float Boost = 1.45f;
    private const int TideCycle = 1500, TideWet = 600, TideWarn = 150;
    private const int BattleTicks = 60 * 90, TowTicks = 150;

    public readonly Track Track;
    public readonly RaceKind Kind;
    public readonly float SpeedScale;
    public readonly List<Kart> Karts = new();
    public readonly List<Shot> Shots = new();
    public readonly List<Wasp> Wasps = new();
    public readonly List<Slick> Slicks = new();
    public readonly List<Crate> Crates = new();
    public readonly List<Rock> Rocks = new();
    private readonly Random rng;
    private readonly KartBot bot;

    public int Tick { get; private set; }
    public int CountLeft { get; private set; } = CountTicks;
    public int GoTick { get; private set; } = -1;
    public bool Over { get; private set; }
    public int DoneTick { get; private set; } = -1;
    public int Flash { get; private set; }
    private int nextFlash = 300, nextRock = 400, finishers;
    private bool anyHuman;
    private static bool Heard(Kart? k) => k is { IsHuman: true };

    /// <summary>Time trial: the best lap so far, sampled every tick, and the lap being driven now.</summary>
    public List<int>? Ghost;
    private readonly List<int> recording = new();

    public Race(TrackDef def, RaceKind kind, int humans, int bots, float speedScale = 1, int seed = 0, float botSkill = .975f)
    {
        Track = Track.Get(def);
        Kind = kind;
        SpeedScale = speedScale;
        rng = new Random(seed);
        bot = new KartBot(this, new Random(seed + 1));
        var total = humans + bots;
        anyHuman = humans > 0;
        // People start at the back of the grid, the way the genre always has it.
        var order = Enumerable.Range(0, 8).Where(d => d != 3 && (humans < 2 || d != 1)).ToList();
        for (var slot = 0; slot < total; slot++)
        {
            var human = kind == RaceKind.Battle ? (slot < humans ? slot : -1) : slot >= bots ? slot - bots : -1;
            var driver = human == 0 ? Kart.Drivers[3] : human == 1 ? Kart.Drivers[1] : Kart.Drivers[order[slot % order.Count]];
            var k = new Kart(slot, driver, human);
            var (x, y, a, idx) = Track.Grid(slot);
            k.Place0(x, y, a, idx);
            k.Base = human >= 0 ? 1 : botSkill - slot * .008f;
            k.Lane = ((float)rng.NextDouble() - .5f) * Track.HalfWidth;
            if (kind == RaceKind.TimeTrial) k.Turbos = 3;
            Karts.Add(k);
        }
        if (kind != RaceKind.TimeTrial)
            foreach (var (x, y) in Track.CrateSpots) Crates.Add(new Crate { X = x, Y = y });
    }

    public bool Started => CountLeft == 0;
    public bool TideIn => Track.Def.Key == "tide" && Tick % TideCycle >= TideCycle - TideWet;
    public bool TideComing => Track.Def.Key == "tide" && Tick % TideCycle >= TideCycle - TideWet - TideWarn && !TideIn;
    public IEnumerable<Kart> Humans => Karts.Where(k => k.IsHuman);
    public Kart? Winner => Kind == RaceKind.Battle ? Karts.Where(k => !k.Out).OrderByDescending(k => k.Lanterns).ThenByDescending(k => k.Hits).FirstOrDefault() : Karts.FirstOrDefault(k => k.Place == 1);

    public float Score(Kart k) => Kind == RaceKind.Battle
        ? (k.Out ? -1000 + k.Hits : k.Lanterns * 100 + k.Hits)
        : k.Finished ? 1e9f - k.Place * 1e6f : k.Lap * Track.N + k.Idx;

    // ---------- Ticks ----------

    /// <param name="inputs">One per person (index = <see cref="Kart.Human"/>); computer karts drive themselves.</param>
    public void Step(KartInput[] inputs)
    {
        Tick++;
        foreach (var k in Karts)
        {
            k.CamAng += Track.Wrap(k.Ang - k.CamAng) * .18f;
            if (k.MessageTicks > 0) k.MessageTicks--;
        }
        if (CountLeft > 0)
        {
            CountLeft--;
            // The starting lights: a beat as each of the three comes on, and the go.
            if (anyHuman && CountLeft is 199 or 139 or 79) Sfx.Play(Sfx.Beat);
            foreach (var k in Karts.Where(k => k.IsHuman))
                if (inputs[k.Human].Gas && k.GasAt < 0 && CountLeft <= 140) k.GasAt = CountLeft;
            if (CountLeft == 0) Go();
            return;
        }

        UpdateRanks();
        foreach (var k in Karts)
        {
            if (k.Out) continue;
            if (!k.IsHuman) CatchUp(k);
            var drivenByPerson = k.IsHuman && !k.Finished;
            var input = drivenByPerson ? inputs[k.Human] : bot.Decide(k);
            Drive(k, input);
        }
        Bump();
        Projectiles();
        Hazards();
        foreach (var k in Karts) Progress(k);
        UpdateRanks();
        Finish();
    }

    private void Go()
    {
        GoTick = Tick;
        if (anyHuman) Sfx.Play(Sfx.Go);
        foreach (var k in Karts)
        {
            if (k.IsHuman)
            {
                if (k.GasAt is > 0 and <= 28)
                {
                    k.Boost = 60;
                    k.Say("ROCKET!", 60, Pal.Gold);
                    Sfx.Play(Sfx.PowerUp, 0.8f);
                }
                else if (k.GasAt > 70)
                {
                    k.Stall = 30;
                    k.Say("BOGGED", 50, Pal.Grey);
                    Sfx.Play(Sfx.Error);
                }
            }
            else if (rng.NextDouble() < .4) k.Boost = 20 + rng.Next(30);
            k.LapStart = Tick;
        }
    }

    /// <summary>Gentle help for computer karts: a little quicker when far behind the people, a little slower when far ahead.</summary>
    private void CatchUp(Kart k)
    {
        k.Top = k.Base;
        if (Kind != RaceKind.Race || k.Finished) return;
        var lead = Karts.Where(h => h.IsHuman).OrderByDescending(Score).FirstOrDefault();
        if (lead == null) return;
        var gap = Score(lead) - Score(k);
        if (gap > 40) k.Top *= 1.06f;
        else if (gap < -60) k.Top *= .95f;
    }

    private float MaxFor(Surface s) => s switch
    {
        Surface.Dirt => .75f,
        Surface.Grass => Track.Def.Key == "frost" ? .6f : .5f,
        Surface.Water => .3f,
        Surface.Lava => .4f,
        Surface.Shortcut => TideIn ? .3f : .9f,
        _ => 1f,
    };

    private void Drive(Kart k, KartInput input)
    {
        if (k.Hop > 0) k.Hop--;
        if (k.Invuln > 0) k.Invuln--;
        if (k.SfxCool > 0) k.SfxCool--;
        if (k.Shield > 0) k.Shield--;
        if (k.Dark > 0) k.Dark--;
        if (k.Magnet > 0) k.Magnet--;
        if (k.Roll > 0 && --k.Roll == 0) k.Item = Deal(k);
        if (input.Item && !k.PrevItem && k.Spin == 0) UseItem(k);
        k.PrevItem = input.Item;

        if (k.Spin > 0)
        {
            k.Spin--;
            k.SpinVis += .34f;
            k.Speed *= .95f;
            Move(k);
            return;
        }
        k.SpinVis = 0;
        if (k.Stall > 0)
        {
            k.Stall--;
            k.Speed = 0;
            return;
        }

        var s = Track.SurfaceAt(k.X, k.Y);
        var max = k.Top * MaxFor(s) * SpeedScale;
        if (s == Surface.Pad && k.Boost < 45)
        {
            k.Boost = 45;
            if (Heard(k)) Sfx.Play(Sfx.Dash, 0.8f);
        }
        if (k.Magnet > 0) max *= 1.15f;
        if (k.Dark > 0 && !k.IsHuman) max *= .9f;
        if (k.Boost > 0)
        {
            k.Boost--;
            max = Boost * SpeedScale;
            k.Speed = Math.Min(max, k.Speed + .08f);
        }
        var accel = (k.Speed < .5f ? .024f : .013f) * SpeedScale;
        if (input.Gas)
        {
            if (k.Speed < max) k.Speed = Math.Min(max, k.Speed + accel);
        }
        else k.Speed *= .985f;
        if (input.Brake) k.Speed = Math.Max(-.35f, k.Speed - .035f);
        if (k.Speed > max) k.Speed = Math.Max(max, k.Speed - .025f);

        // A digital stick: steering eases in over about 0.2 s.
        var want = Math.Clamp(input.Steer, -1, 1);
        k.Steer += Math.Sign(want - k.Steer) * Math.Min(Math.Abs(want - k.Steer), .18f);
        var grip = Math.Min(1, Math.Abs(k.Speed) / .35f) * Math.Sign(k.Speed);

        if (input.Drift && !k.PrevDrift && k.Hop == 0)
        {
            k.Hop = 9;
            if (Heard(k)) Sfx.Play(Sfx.Jump, 0.5f, 1.2f);
        }
        if (input.Drift && k.Drift == 0 && k.Hop > 0 && k.Speed > .55f * SpeedScale && Math.Abs(want) > .3f)
        {
            k.Drift = Math.Sign(want);
            k.Charge = 0;
            if (Heard(k)) Sfx.Play(Sfx.Skid, 0.7f);
        }
        k.PrevDrift = input.Drift;
        var turn = .038f * k.Steer * grip;
        if (k.Drift != 0)
        {
            if (!input.Drift || k.Speed < .4f || s is Surface.Grass or Surface.Water)
            {
                var level = k.DriftLevel;
                if (level > 0)
                {
                    k.Boost = Math.Max(k.Boost, new[] { 0, 42, 72, 105 }[level]);
                    if (Heard(k)) Sfx.Play(Sfx.Rev, 0.9f, 0.9f + level * 0.15f);
                }
                k.Drift = 0;
                k.Charge = 0;
            }
            else
            {
                var into = k.Steer * k.Drift;
                turn = k.Drift * (.024f + .016f * into);
                var rate = into > .3f ? 2 : 1;
                var before = k.DriftLevel;
                k.Charge += Track.Def.Ice ? rate + (Tick & 1) : rate;
                if (k.DriftLevel > before && Heard(k)) Sfx.Play(Sfx.Tick, 0.9f, 1 + k.DriftLevel * 0.25f);
            }
        }
        k.Slip += ((k.Drift != 0 ? k.Drift * .45f : 0) - k.Slip) * .15f;
        if (k.Magnet > 0) turn += MagnetPull(k);
        k.Ang = Track.Wrap(k.Ang + turn);

        // On ice the kart keeps sliding the way it was going; elsewhere it goes where it points.
        var hold = Track.Def.Ice && s is Surface.Road or Surface.Kerb or Surface.Pad ? Track.Theme.Grip + (k.Boost > 0 ? .05f : 0) : 1f;
        k.MoveAng = Track.Wrap(k.MoveAng + Track.Wrap(k.Ang - k.MoveAng) * hold);
        Move(k);

        if (!Track.Arena)
        {
            var back = MathF.Cos(k.Ang - Track.CA[k.Idx]) < -.3f && k.Speed > .2f;
            k.WrongWay = back ? k.WrongWay + 1 : 0;
        }

        // Pinned against something with the gas down for a couple of seconds: towed back onto the road.
        k.Stuck = input.Gas && Math.Abs(k.Speed) < .08f ? k.Stuck + 1 : 0;
        if (k.Stuck > TowTicks) Tow(k);
    }

    private void Tow(Kart k)
    {
        k.Stuck = 0;
        k.Tows++;
        if (Track.Arena) k.Place0(256, 256 + (k.Id - 1.5f) * 4, k.Ang, 0);
        else
        {
            var (x, y) = Track.Side(k.Idx, 0);
            k.Place0(x, y, Track.CA[k.Idx], k.Idx);
        }
        k.Speed = 0;
        k.Drift = 0;
        k.Invuln = Math.Max(k.Invuln, 60);
        if (k.IsHuman) k.Say("TOWED", 50, Pal.Grey);
        if (Heard(k)) Sfx.Play(Sfx.Teleport, 0.7f);
    }

    private float MagnetPull(Kart k)
    {
        var target = Ahead(k);
        if (target == null) return 0;
        var want = MathF.Atan2(target.Y - k.Y, target.X - k.X);
        return Math.Clamp(Track.Wrap(want - k.Ang), -.02f, .02f);
    }

    private void Move(Kart k)
    {
        float nx = k.X + MathF.Cos(k.MoveAng) * k.Speed, ny = k.Y + MathF.Sin(k.MoveAng) * k.Speed;
        nx = Math.Clamp(nx, 3, Track.Size - 3);
        ny = Math.Clamp(ny, 3, Track.Size - 3);
        if (Track.SurfaceAt(nx, ny) != Surface.Wall)
        {
            k.X = nx;
            k.Y = ny;
            return;
        }
        // Into a wall: slide along whichever way is free, and lose most of the speed.
        if (Track.SurfaceAt(nx, k.Y) != Surface.Wall) k.X = nx;
        else if (Track.SurfaceAt(k.X, ny) != Surface.Wall) k.Y = ny;
        else k.Speed = -.15f;
        if (Heard(k) && Math.Abs(k.Speed) > .3f && k.SfxCool == 0)
        {
            k.SfxCool = 12;
            Sfx.PlayVaried(Sfx.Thud, 0.7f);
        }
        k.Speed *= .55f;
        // Nudged off the wall, back toward the road (or the middle of the bowl), and turned along it.
        var (tx, ty) = Track.Arena ? (256f, 256f) : (Track.CX[k.Idx], Track.CY[k.Idx]);
        var len = MathF.Max(1, MathF.Sqrt((tx - k.X) * (tx - k.X) + (ty - k.Y) * (ty - k.Y)));
        float px = k.X + (tx - k.X) / len * .6f, py = k.Y + (ty - k.Y) / len * .6f;
        if (Track.SurfaceAt(px, py) != Surface.Wall) (k.X, k.Y) = (px, py);
        if (Track.Arena) return;
        k.Ang = Track.Wrap(k.Ang + Math.Clamp(Track.Wrap(Track.CA[k.Idx] - k.Ang), -.15f, .15f));
        k.MoveAng = k.Ang;
    }

    private void Bump()
    {
        for (var i = 0; i < Karts.Count; i++)
        for (var j = i + 1; j < Karts.Count; j++)
        {
            Kart a = Karts[i], b = Karts[j];
            if (a.Out || b.Out) continue;
            float dx = b.X - a.X, dy = b.Y - a.Y, d2 = dx * dx + dy * dy;
            if (d2 >= 7.84f || d2 < 1e-4f) continue;
            float d = MathF.Sqrt(d2), p = (2.8f - d) / 2, nx = dx / d, ny = dy / d;
            if (Track.SurfaceAt(a.X - nx * p, a.Y - ny * p) != Surface.Wall)
            {
                a.X -= nx * p;
                a.Y -= ny * p;
            }
            if (Track.SurfaceAt(b.X + nx * p, b.Y + ny * p) != Surface.Wall)
            {
                b.X += nx * p;
                b.Y += ny * p;
            }
            if ((Heard(a) && a.SfxCool == 0) || (Heard(b) && b.SfxCool == 0))
            {
                if (Heard(a)) a.SfxCool = 15;
                if (Heard(b)) b.SfxCool = 15;
                Sfx.PlayVaried(Sfx.Clang, 0.4f);
            }
            a.Speed *= .985f;
            b.Speed *= .985f;
        }

        // Slipstream: sit just behind someone for a second and a half and get towed past.
        foreach (var k in Karts)
        {
            if (k.Out || k.Speed < .8f * SpeedScale || k.Boost > 0) { k.Draft = Math.Max(0, k.Draft - 2); continue; }
            float c = MathF.Cos(k.Ang), s = MathF.Sin(k.Ang);
            var tucked = Karts.Any(o =>
            {
                if (o == k || o.Out) return false;
                float dx = o.X - k.X, dy = o.Y - k.Y, fw = dx * c + dy * s, lt = -dx * s + dy * c;
                return fw is > 2 and < 11 && Math.Abs(lt) < 2;
            });
            k.Draft = tucked ? k.Draft + 1 : Math.Max(0, k.Draft - 2);
            if (k.Draft < 90) continue;
            k.Draft = 0;
            k.Boost = Math.Max(k.Boost, 40);
            if (k.IsHuman) k.Say("TOW!", 40, Pal.Cyan);
            if (Heard(k)) Sfx.Play(Sfx.Whoosh, 0.8f);
        }
    }

    // ---------- Items ----------

    private ItemKind Deal(Kart k)
    {
        if (Kind == RaceKind.Battle)
            return new[] { ItemKind.Fizz, ItemKind.Fizz, ItemKind.Wasp, ItemKind.Slick, ItemKind.Shield, ItemKind.Turbo }[rng.Next(6)];
        var n = Math.Max(1, Karts.Count - 1);
        var r = (k.Rank - 1) / (float)n;
        var mid = 1 - Math.Abs(r - .5f) * 2;
        (ItemKind Kind, float W)[] w =
        {
            (ItemKind.Turbo, .05f + .45f * r), (ItemKind.Fizz, .35f), (ItemKind.Slick, .4f - .35f * r),
            (ItemKind.Wasp, .05f + .25f * mid), (ItemKind.Blackout, .25f * r * r), (ItemKind.Shield, .3f * (1 - r)),
            (ItemKind.Magnet, .22f * r),
        };
        var x = rng.NextDouble() * w.Sum(q => q.W);
        foreach (var q in w)
        {
            x -= q.W;
            if (x <= 0) return q.Kind;
        }
        return ItemKind.Fizz;
    }

    private void UseItem(Kart k)
    {
        if (Kind == RaceKind.TimeTrial)
        {
            if (k.Turbos <= 0) return;
            k.Turbos--;
            k.Boost = Math.Max(k.Boost, 72);
            if (Heard(k)) Sfx.Play(Sfx.Dash);
            return;
        }
        if (k.Item == ItemKind.None || k.Roll > 0) return;
        float c = MathF.Cos(k.Ang), s = MathF.Sin(k.Ang);
        if (Heard(k)) Sfx.Play(k.Item switch
        {
            ItemKind.Turbo => Sfx.Dash,
            ItemKind.Fizz => Sfx.Shoot,
            ItemKind.Slick => Sfx.Place,
            ItemKind.Wasp => Sfx.Launch,
            ItemKind.Blackout => Sfx.Zap,
            ItemKind.Shield => Sfx.PowerUp,
            _ => Sfx.Pickup,
        });
        switch (k.Item)
        {
            case ItemKind.Turbo:
                k.Boost = Math.Max(k.Boost, 72);
                break;
            case ItemKind.Fizz:
                Shots.Add(new Shot { X = k.X + c * 2.6f, Y = k.Y + s * 2.6f, VX = c * 2.3f, VY = s * 2.3f, Owner = k, Life = Kind == RaceKind.Battle ? 200 : 110 });
                break;
            case ItemKind.Slick:
                Slicks.Add(new Slick { X = k.X - c * 3.4f, Y = k.Y - s * 3.4f });
                break;
            case ItemKind.Wasp:
                Wasps.Add(new Wasp { X = k.X + c * 2, Y = k.Y + s * 2, Ang = k.Ang, Owner = k, Target = WaspTarget(k) });
                break;
            case ItemKind.Blackout:
                foreach (var o in Karts.Where(o => o != k && o.Rank < k.Rank))
                {
                    o.Dark = 180;
                    if (o.IsHuman) o.Say("BLACKOUT", 60, Pal.Grey);
                }
                break;
            case ItemKind.Shield:
                k.Shield = 480;
                break;
            case ItemKind.Magnet:
                k.Magnet = 120;
                break;
        }
        k.Item = ItemKind.None;
        k.AiTicks = 0;
    }

    /// <summary>The kart one place ahead, or nearest rival in a battle.</summary>
    public Kart? Ahead(Kart k)
    {
        if (Kind == RaceKind.Battle)
            return Karts.Where(o => o != k && !o.Out).OrderBy(o => (o.X - k.X) * (o.X - k.X) + (o.Y - k.Y) * (o.Y - k.Y)).FirstOrDefault();
        return Karts.FirstOrDefault(o => o.Rank == k.Rank - 1 && !o.Finished);
    }

    private Kart? WaspTarget(Kart k) => Ahead(k) ?? Karts.FirstOrDefault(o => o.Rank == k.Rank + 1 && !o.Finished);

    public void Hit(Kart k, Kart? by)
    {
        if (k.Invuln > 0 || k.Out || k.Finished) return;
        if (k.Shield > 0)
        {
            k.Shield = 0;
            k.Invuln = 30;
            if (k.IsHuman) k.Say("SAVED", 40, Pal.Cyan);
            if (anyHuman) Sfx.Play(Sfx.Clang, Heard(k) ? 1 : 0.5f);
            return;
        }
        k.Spin = 50;
        k.Spins++;
        k.Speed *= .4f;
        k.Drift = 0;
        k.Charge = 0;
        k.Boost = 0;
        k.Invuln = 70;
        if (Heard(k)) Sfx.Play(Sfx.Hurt);
        else if (Heard(by)) Sfx.Play(Sfx.Hit);
        if (by != null && by != k)
        {
            by.Hits++;
            if (by.IsHuman) by.Say("HIT!", 40, Pal.Gold);
        }
        if (Kind != RaceKind.Battle) return;
        k.Lanterns--;
        if (k.Lanterns > 0) return;
        k.Out = true;
        k.Speed = 0;
        if (anyHuman) Sfx.Play(Sfx.SmallExplosion);
        if (k.IsHuman) k.Say("OUT", 200, Pal.Red);
    }

    private static float D2(float x1, float y1, float x2, float y2) => (x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2);

    private void Projectiles()
    {
        Shots.RemoveAll(s =>
        {
            s.Age++;
            if (--s.Life <= 0) return true;
            if (Track.SurfaceAt(s.X + s.VX, s.Y + s.VY) == Surface.Wall)
            {
                // In the bowl, shots ricochet off the walls a few times; on a course they burst.
                if (Kind != RaceKind.Battle || ++s.Bounces > 3) return true;
                if (anyHuman) Sfx.PlayVaried(Sfx.Bounce, 0.4f);
                if (Track.SurfaceAt(s.X + s.VX, s.Y) == Surface.Wall) s.VX = -s.VX;
                if (Track.SurfaceAt(s.X, s.Y + s.VY) == Surface.Wall) s.VY = -s.VY;
            }
            s.X += s.VX;
            s.Y += s.VY;
            foreach (var k in Karts)
                if (!k.Out && (k != s.Owner || s.Age > 20) && D2(k.X, k.Y, s.X, s.Y) < 4)
                {
                    Hit(k, s.Owner);
                    return true;
                }
            return false;
        });

        Wasps.RemoveAll(w =>
        {
            w.Age++;
            if (--w.Life <= 0) return true;
            if (w.Target == null || w.Target.Out || w.Target.Finished) w.Target = Karts.Where(o => o != w.Owner && !o.Out && !o.Finished).OrderBy(o => D2(o.X, o.Y, w.X, w.Y)).FirstOrDefault();
            if (w.Target != null)
            {
                var want = MathF.Atan2(w.Target.Y - w.Y, w.Target.X - w.X);
                w.Ang = Track.Wrap(w.Ang + Math.Clamp(Track.Wrap(want - w.Ang), -.13f, .13f));
            }
            var speed = 1.9f * SpeedScale;
            w.X += MathF.Cos(w.Ang) * speed;
            w.Y += MathF.Sin(w.Ang) * speed;
            if (w.Target == null || D2(w.X, w.Y, w.Target.X, w.Target.Y) > 4.5f) return false;
            if (w.Target.Hop > 2)
            {
                if (w.Target.IsHuman) w.Target.Say("DODGED!", 50, Pal.Mint);
                return true;
            }
            Hit(w.Target, w.Owner);
            return true;
        });

        Slicks.RemoveAll(s =>
        {
            if (--s.Life <= 0) return true;
            foreach (var k in Karts)
                if (!k.Out && k.Hop < 3 && D2(k.X, k.Y, s.X, s.Y) < 3.2f)
                {
                    Hit(k, null);
                    return true;
                }
            return false;
        });

        foreach (var c in Crates)
        {
            if (c.Off > 0)
            {
                c.Off--;
                continue;
            }
            foreach (var k in Karts)
            {
                if (k.Out || D2(k.X, k.Y, c.X, c.Y) >= 5.8f) continue;
                c.Off = Kind == RaceKind.Battle ? 150 : 180;
                if (k.Item == ItemKind.None && k.Roll == 0)
                {
                    k.Roll = 36;
                    if (Heard(k)) Sfx.Play(Sfx.Pickup, 0.8f);
                }
                break;
            }
        }
    }

    private void Hazards()
    {
        if (Flash > 0) Flash--;
        if (Track.Def.Key == "storm" && Tick >= nextFlash)
        {
            Flash = 10;
            if (anyHuman) Sfx.Play(Sfx.Zap, 0.4f, 0.8f);
            nextFlash = Tick + 240 + rng.Next(300);
        }
        if (Track.Def.Key == "cinder" && Tick >= nextRock)
        {
            nextRock = Tick + 300 + rng.Next(180);
            // Somewhere in the next stretch of road ahead of the leader, so people see it fall.
            var lead = Karts.OrderByDescending(Score).First();
            var k = (lead.Idx + 25 + rng.Next(40)) % Track.N;
            var (x, y) = Track.Side(k, ((float)rng.NextDouble() - .5f) * Track.HalfWidth * 1.2f);
            Rocks.Add(new Rock { X = x, Y = y });
        }
        Rocks.RemoveAll(r =>
        {
            if (r.Warn > 0)
            {
                if (--r.Warn == 0 && anyHuman) Sfx.Play(Sfx.Thud, 0.8f);
                return false;
            }
            if (--r.Life <= 0) return true;
            foreach (var k in Karts)
                if (!k.Out && D2(k.X, k.Y, r.X, r.Y) < 3.6f)
                {
                    Hit(k, null);
                    k.Speed = Math.Min(k.Speed, .1f);
                }
            return false;
        });
    }

    // ---------- Laps and places ----------

    private void Progress(Kart k)
    {
        if (Track.Arena || k.Out) return;
        var bi = Track.Nearest(k.Idx, k.X, k.Y);
        var n = Track.N;
        if (bi < n / 4 && k.Idx > 3 * n / 4)
        {
            k.Lap++;
            CrossLine(k);
        }
        else if (bi > 3 * n / 4 && k.Idx < n / 4) k.Lap--;
        k.Idx = bi;
        if (Kind == RaceKind.TimeTrial && k.Lap >= 1 && !k.Finished)
            recording.Add((int)(k.X * 16) << 18 | (int)(k.Y * 16) << 4 | (int)((Track.Wrap(k.Ang) + MathF.PI) * 2.5f));
    }

    private void CrossLine(Kart k)
    {
        if (k.Lap >= 2 && k.Lap - 1 > k.LapTimes.Count)
        {
            var t = Tick - k.LapStart;
            k.LastLap = t;
            k.LapTimes.Add(t);
            if (k.BestLap == 0 || t < k.BestLap) k.BestLap = t;
            if (Kind == RaceKind.TimeTrial && (Ghost == null || t < Ghost.Count)) Ghost = new List<int>(recording);
        }
        recording.Clear();
        k.LapStart = Tick;
        if (k.Lap == Laps && k.IsHuman) k.Say("FINAL LAP", 90, Pal.Gold);
        if (Heard(k) && k.Lap >= 2 && k.Lap <= Laps) Sfx.Play(k.Lap == Laps ? Sfx.Alarm : Sfx.Coin);
        if (k.Lap > Laps && !k.Finished)
        {
            k.Place = ++finishers;
            k.FinishTick = Tick;
            if (Heard(k)) Sfx.Play(k.Place <= 3 ? Sfx.LevelUp : Sfx.Clear);
        }
    }

    /// <summary>The ghost's position <paramref name="t"/> ticks into a lap, if there is one.</summary>
    public (float X, float Y, float Ang)? GhostAt(int t)
    {
        if (Ghost == null || Ghost.Count == 0) return null;
        var v = Ghost[Math.Clamp(t, 0, Ghost.Count - 1)];
        return ((v >> 18 & 0x3fff) / 16f, (v >> 4 & 0x3fff) / 16f, (v & 15) / 2.5f - MathF.PI);
    }

    public void UpdateRanks()
    {
        var order = Karts.OrderByDescending(Score).ToList();
        for (var i = 0; i < order.Count; i++)
        {
            var k = order[i];
            // Gaining a place on the road is an overtake.
            if (Heard(k) && Started && k.Rank > i + 1 && !k.Finished && Kind == RaceKind.Race && Tick - GoTick > 60) Sfx.Play(Sfx.Combo, 0.7f);
            k.Rank = i + 1;
        }
    }

    private void Finish()
    {
        if (Over) return;
        if (Kind == RaceKind.Battle)
        {
            if (Karts.Count(k => !k.Out) <= 1 || Tick - GoTick > BattleTicks) EndNow();
            return;
        }
        var people = Karts.Where(k => k.IsHuman).ToList();
        var done = people.Count > 0 ? people.All(k => k.Finished) : finishers >= 3;
        if (done && DoneTick < 0) DoneTick = Tick;
        if (DoneTick >= 0 && (Karts.All(k => k.Finished) || Tick - DoneTick > 420)) EndNow();
    }

    private void EndNow()
    {
        Over = true;
        if (Kind == RaceKind.Battle) return;
        foreach (var k in Karts.Where(k => !k.Finished).OrderByDescending(Score))
        {
            k.Place = ++finishers;
            k.FinishTick = Tick;
        }
    }
}
