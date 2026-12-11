namespace Slingwake.Bits;

public enum ArenaMode
{
    /// <summary>The twelve-sector run, three lives.</summary>
    Solo,
    /// <summary>Two ships, five shared lives, escape pods.</summary>
    Coop,
    /// <summary>First to five kills.</summary>
    Duel,
    /// <summary>Drag the core into your rival's wall, first to three.</summary>
    Tug,
    /// <summary>Pass the fused mine by throwing it at your rival; whoever holds it when it blows loses the round.</summary>
    HotMine,
    /// <summary>One Shred Trial room: one life, against the clock.</summary>
    Trial,
}

public enum FxKind
{
    Fire, HookOut, Latch, Hot, Fling, Lash, Cut, Kill, Shred, Blast, Overload, ShipDown, ShipUp, ShieldPop, ShieldBack,
    ScrapPick, MeterFull, Heat, WallHit, Spawn, VentHit, CoreHit, BossDown, Orb, BeamCut, Fed, Saved, ExtraLife, Goal,
    Tagged, Fuse, Clothesline, Swing, Miss, Deflect, Eaten, Relink, Wave,
}

public struct Fx
{
    public FxKind Kind;
    public float X, Y, X2, Y2;
    public int Value, Owner;
    public Kind Thing;
}

/// <summary>How a foe died, for scoring (sling kills count double) and for the sim's tally.</summary>
public enum How { Gun, Sling, Ram, World }

/// <summary>
/// Every rule of Slingwake in a closed 64×64 arena with charged walls, stepped 60 times a second.
/// The game around it reads the controllers, times the ticks and draws; this moves things and
/// reports what happened in <see cref="Events"/>, so the sim can play it headless.
/// </summary>
public sealed partial class Arena
{
    public const float Min = 1.5f, Max = 62.5f;
    public const int ScrapFull = 10, ExtraLifeEvery = 15000, CoopLives = 5, SoloLives = 3;
    public const int DuelTarget = 5, TugTarget = 3, HotTarget = 3;
    public const int MaxShots = 3, FireCool = 16, ShotLife = 42, TurnRepeat = 4;
    public const float Thrust = 0.015f, Drag = 0.995f, GasDrag = 0.982f, MaxSpeed = 0.7f, TetherMax = 1.15f, ShotSpeed = 1.1f;
    public const float HookSpeed = 1.4f, HookRange = 24, HookCone = 0.61f, RopeMin = 5, RopeMax = 15, ReelRate = 0.08f;
    public const float FlingSpeed = 0.42f, SteerAngle = 0.18f, SteerRange = 44, WallShred = 0.45f, ShipSlam = 0.5f;
    public const int FlungTicks = 70, CutTicks = 40, ShieldRegen = 360, RespawnTicks = 90, SpawnInv = 150, PodTicks = 360;
    public const int HeatWindow = 60, SpawnTicks = 50, MineFuse = 48, LashTicks = 480, CreditTicks = 180;
    public const int StormCycle = 420, StormWarn = 300, StormOn = 360;

    public readonly ArenaMode Mode;
    public readonly Ship[] Ships;
    public readonly List<Thing> Things = new();
    public readonly List<Rope> Ropes = new();
    public readonly List<Hook> Hooks = new();
    public readonly List<Shot> Shots = new();
    public readonly List<Scrap> Scraps = new();
    public readonly List<Blast> Blasts = new();
    public readonly List<Orb> Orbs = new();
    public readonly List<Cloud> Clouds = new();
    public readonly List<Fx> Events = new();
    private readonly Random random;
    private Wave[] waves = Array.Empty<Wave>();
    private int waveIndex, nextTeamLife = ExtraLifeEvery;

    public Sector Sector { get; private set; } = Sector.Get(1);
    public Trial? Trial { get; private set; }
    public int Tick { get; private set; }
    public int TeamLives { get; private set; } = CoopLives;
    public Anchor? Anchor { get; private set; }
    public Twins? Twins { get; private set; }
    public Maw? Maw { get; private set; }
    public bool BossBeaten { get; private set; }
    /// <summary>Ion clouds cut ropes; gas clouds hide things. Which these are depends on the sector.</summary>
    public bool IonClouds { get; private set; }
    public bool Gas { get; private set; }
    public bool Storm { get; private set; }
    public bool GunOn { get; private set; } = true;
    public int StormT { get; private set; }
    /// <summary>A pause between Tug goals and Hot Mine rounds.</summary>
    public int Pause { get; private set; }

    // Tallies, for the sim and the end screen.
    public int GunKills, SlingKills, RamKills, WorldKills, Flings, Lashes, Clotheslines;

    public Arena(ArenaMode mode, Random random)
    {
        Mode = mode;
        this.random = random;
        Ships = mode is ArenaMode.Solo or ArenaMode.Trial ? new[] { new Ship { Id = 0 } } : new[] { new Ship { Id = 0 }, new Ship { Id = 1 } };
        foreach (var s in Ships)
        {
            s.Lives = mode == ArenaMode.Solo ? SoloLives : mode == ArenaMode.Trial ? 1 : 0;
            s.Shield = s.ShieldMax;
            s.R = 1.8f;
        }
        if (Versus)
        {
            (Ships[0].HomeX, Ships[0].HomeY, Ships[0].HomeHeading) = (32, 54, 12);
            (Ships[1].HomeX, Ships[1].HomeY, Ships[1].HomeHeading) = (32, 10, 4);
        }
        else if (mode == ArenaMode.Coop)
        {
            (Ships[0].HomeX, Ships[0].HomeY, Ships[0].HomeHeading) = (24, 52, 12);
            (Ships[1].HomeX, Ships[1].HomeY, Ships[1].HomeHeading) = (40, 52, 12);
        }
        else (Ships[0].HomeX, Ships[0].HomeY, Ships[0].HomeHeading) = (32, 52, 12);
        foreach (var s in Ships) PlaceHome(s);
    }

    public bool Versus => Mode is ArenaMode.Duel or ArenaMode.Tug or ArenaMode.HotMine;
    public bool TwoShips => Ships.Length == 2;
    private float R01 => (float)random.NextDouble();

    /// <summary>Two ships on the same side: their blasts and throws spare each other.</summary>
    public bool Friendly(int a, int b) => a == b || Mode == ArenaMode.Coop;

    public int LiveFoes => Things.Count(t => !t.Dead && t.IsFoe);
    public int TeamScore => Ships.Sum(s => s.Score);
    public bool BossFight => Anchor != null || Twins != null || Maw != null;
    public int WaveNumber => waveIndex + 1;

    /// <summary>For tests: no more waves come in once the room is empty.</summary>
    public void SkipWaves() => waveIndex = Math.Max(0, waves.Length - 1);
    public int WaveCount => waves.Length;

    /// <summary>The room is done: every wave beaten, and the boss if there was one.</summary>
    public bool Cleared => !Versus && LiveFoes == 0 && waveIndex >= waves.Length - 1 && !BossFight;

    /// <summary>The game is over: every ship out, or someone has reached the target.</summary>
    public bool Over => Mode switch
    {
        ArenaMode.Duel => Ships.Any(s => s.Kills >= DuelTarget),
        ArenaMode.Tug => Ships.Any(s => s.Kills >= TugTarget) || TugLeft == 0 && Ships[0].Kills != Ships[1].Kills,
        ArenaMode.HotMine => Ships.Any(s => s.Kills >= HotTarget),
        _ => Ships.All(s => s.Out),
    };

    public int Target => Mode switch { ArenaMode.Tug => TugTarget, ArenaMode.HotMine => HotTarget, _ => DuelTarget };

    /// <summary>The walls are lit: touching them is death for anything.</summary>
    public bool WallsLive => Storm && StormT % StormCycle >= StormOn;
    public bool WallsWarn => Storm && StormT % StormCycle is >= StormWarn and < StormOn;

    // ---------- Rooms ----------

    private void ClearRoom()
    {
        Things.Clear();
        Ropes.Clear();
        Hooks.Clear();
        Shots.Clear();
        Scraps.Clear();
        Blasts.Clear();
        Orbs.Clear();
        Clouds.Clear();
        Anchor = null;
        Twins = null;
        Maw = null;
        BossBeaten = false;
        Gas = IonClouds = Storm = false;
        GunOn = true;
        StormT = 0;
        Pause = 0;
        foreach (var s in Ships)
        {
            s.Flung = 0;
            s.Cut = 0;
            s.Overspeed = 0;
            s.HookHeld = false;
            if (s.Out) continue;
            if (s.Pod > 0)
            {
                // A pod still drifting when the room ends is picked up for free.
                s.Pod = 0;
                s.Shield = s.ShieldMax;
            }
            if (s.Dead == 0) PlaceHome(s);
            s.Inv = Math.Max(s.Inv, SpawnInv);
        }
    }

    /// <summary>Lays out a sector of the run. Ships keep their score, scrap, lives and upgrades.</summary>
    public void Load(Sector sector)
    {
        Sector = sector;
        Trial = null;
        ClearRoom();
        waves = sector.Waves;
        waveIndex = 0;
        Gas = sector.Gas;
        Storm = sector.Storm;
        IonClouds = sector.Storm;
        AddPosts(sector.Posts);
        if (Gas) AddClouds(4, 9, 14);
        if (IonClouds) AddClouds(2, 5, 7);
        switch (sector.Boss)
        {
            case Boss.Anchor: StartAnchor(Mode == ArenaMode.Coop ? 2 : 1, 8 + 4 * sector.Cycle); break;
            case Boss.Twins: StartTwins(); break;
            case Boss.Maw: StartMaw(); break;
            default: SpawnWave(waves[0], false); break;
        }
    }

    /// <summary>Lays out one Shred Trial.</summary>
    public void Load(Trial trial)
    {
        Trial = trial;
        ClearRoom();
        GunOn = trial.Gun;
        Storm = trial.Storm;
        waves = new[] { trial.Wave };
        waveIndex = 0;
        AddPosts(trial.Posts);
        if (trial.Anchor)
        {
            StartAnchor(1, 6);
            AddMines(trial.Wave.Mines);
        }
        else SpawnWave(trial.Wave, false);
        // Every trial starts fresh from home.
        foreach (var s in Ships)
        {
            if (s.Out || s.Dead > 0) continue;
            PlaceHome(s);
            s.Inv = SpawnInv;
            s.Shield = s.ShieldMax;
        }
    }

    private void AddPosts(int n)
    {
        var spots = new List<(float, float)> { (16, 24), (48, 24), (32, 38), (14, 44), (50, 44) };
        for (var i = 0; i < n && spots.Count > 0; i++)
        {
            var (x, y) = spots[random.Next(spots.Count)];
            spots.Remove((x, y));
            Things.Add(Make(Kind.Post, x, y));
        }
    }

    private void AddClouds(int n, float rMin, float rMax)
    {
        for (var i = 0; i < n; i++)
            Clouds.Add(new Cloud
            {
                X = 10 + R01 * 44, Y = 8 + R01 * 40, R = rMin + R01 * (rMax - rMin),
                Vx = (R01 - 0.5f) * 0.03f, Vy = (R01 - 0.5f) * 0.03f,
            });
    }

    private void SpawnWave(Wave w, bool telegraph)
    {
        void Add(int n, Kind k)
        {
            for (var i = 0; i < n; i++)
            {
                var (x, y) = FreeSpot(18);
                var t = Make(k, x, y);
                if (telegraph) t.Spawn = SpawnTicks;
                Things.Add(t);
            }
        }
        Add(w.Drones, Kind.Drone);
        Add(w.Lancers, Kind.Lancer);
        Add(w.Bulwarks, Kind.Bulwark);
        Add(w.Reelers, Kind.Reeler);
        Add(w.Mines, Kind.Mine);
        Add(w.Junk, Kind.Junk);
    }

    private void AddMines(int n)
    {
        for (var i = 0; i < n; i++)
        {
            var (x, y) = FreeSpot(16);
            Things.Add(Make(Kind.Mine, x, y));
        }
    }

    public Thing Make(Kind kind, float x, float y)
    {
        var t = new Thing { Kind = kind, X = x, Y = y, Born = Tick, Angle = R01 * 7, T = random.Next(200) };
        (t.R, t.InvMass, t.Hp) = kind switch
        {
            Kind.Drone => (1.3f, 2f, 1),
            Kind.Lancer => (1.8f, 1f, 2),
            Kind.Bulwark => (3f, 1 / 3f, 3),
            Kind.Mine => (1.6f, 1.25f, 1),
            Kind.Junk => (2.2f, 0.67f, 999),
            Kind.Reeler => (1.8f, 0.67f, 2),
            Kind.Post => (1.5f, 0f, 999),
            Kind.Core => (2.6f, 0.45f, 999),
            _ => (2.6f, 0.3f, 10),
        };
        if (kind is not (Kind.Post or Kind.Core))
        {
            var a = R01 * MathF.PI * 2;
            var v = 0.06f * Sector.Speed * (0.5f + R01);
            (t.Vx, t.Vy) = (MathF.Cos(a) * v, MathF.Sin(a) * v);
        }
        if (kind == Kind.Junk) t.Spin = (R01 - 0.5f) * 0.03f;
        t.Reload = 120 + random.Next(120);
        return t;
    }

    /// <summary>A place clear of ships, their homes, bosses and other things.</summary>
    private (float, float) FreeSpot(float clear)
    {
        for (var tries = 0; ; tries++)
        {
            float x = 6 + R01 * 52, y = 6 + R01 * 52;
            var c = tries > 300 ? clear / 2 : clear;
            if (tries > 600) return (x, y);
            if (Ships.Any(s => !s.Out && (Dist(x, y, s.X, s.Y) < c || Dist(x, y, s.HomeX, s.HomeY) < c))) continue;
            if (Things.Any(t => !t.Dead && Dist(x, y, t.X, t.Y) < t.R + 4)) continue;
            if (Anchor != null && y < Anchor.Y + 12) continue;
            if (Maw != null && Dist(x, y, Maw.X, Maw.Y) < 16) continue;
            return (x, y);
        }
    }

    /// <summary>A spot just inside a random wall, away from ships: where boss sectors bring in mines.</summary>
    private (float, float) EdgeSpot()
    {
        for (var tries = 0; ; tries++)
        {
            var along = 8 + R01 * 48;
            var (x, y) = random.Next(4) switch { 0 => (along, 5f), 1 => (along, 59f), 2 => (5f, along), _ => (59f, along) };
            if (Anchor != null && y < 20) continue;
            if (tries < 50 && Ships.Any(s => s.Alive && Dist(x, y, s.X, s.Y) < 14)) continue;
            return (x, y);
        }
    }

    // ---------- The tick ----------

    public void Step(ShipInput[] inputs)
    {
        Events.Clear();
        Tick++;
        if (Pause > 0)
        {
            Pause--;
            if (Pause == 0) EndPause();
            return;
        }
        if (Storm) StormT++;
        for (var i = 0; i < Clouds.Count; i++)
        {
            var c = Clouds[i];
            c.X += c.Vx;
            c.Y += c.Vy;
            if (c.X < 8 || c.X > 56) c.Vx = -c.Vx;
            if (c.Y < 8 || c.Y > 54) c.Vy = -c.Vy;
            Clouds[i] = c;
        }
        for (var i = 0; i < Ships.Length; i++) StepShip(Ships[i], i < inputs.Length ? inputs[i] : default);
        StepHooks();
        StepThings();
        StepRopes();
        foreach (var s in Ships) ShipWalls(s);
        StepShots();
        StepBosses();
        StepOrbs();
        StepScrap();
        StepBlasts();
        StepVersus();
        StepWaves();
        Things.RemoveAll(t => t.Dead);
        Ropes.RemoveAll(r => r.Gone);
        Hooks.RemoveAll(h => h.Gone);
    }

    private void StepWaves()
    {
        if (Versus || BossFight) return;
        if (LiveFoes > 0 || waveIndex >= waves.Length - 1) return;
        waveIndex++;
        SpawnWave(waves[waveIndex], true);
        Events.Add(new Fx { Kind = FxKind.Wave, X = 32, Y = 32, Value = waveIndex + 1 });
    }

    // ---------- Ships ----------

    private void StepShip(Ship s, ShipInput input)
    {
        if (s.Out) return;
        if (s.Pod > 0)
        {
            Move(s, 0.99f);
            if (Maw != null) Pull(s, 1.6f);
            if (--s.Pod == 0) PodLost(s);
            return;
        }
        if (s.Dead > 0)
        {
            if (s.Dead > 1) { s.Dead--; return; }
            if (!HomeClear(s) && s.Inv > -240) { s.Inv--; return; }
            Respawn(s);
            return;
        }
        if (s.Inv > 0) s.Inv--;
        if (s.Cool > 0) s.Cool--;
        if (s.Overspeed > 0) s.Overspeed--;
        if (s.Flung > 0 && --s.Flung == 0) s.FlungBy = -1;
        if (Tick - s.HeatAt > HeatWindow) s.Heat = 1;
        if (s.Shield < s.ShieldMax && Tick - s.HurtAt > ShieldRegen)
        {
            s.Shield++;
            s.HurtAt = Tick;
            Events.Add(new Fx { Kind = FxKind.ShieldBack, X = s.X, Y = s.Y, Owner = s.Id });
        }
        if (s.Cut > 0 && --s.Cut == 0) CutRopesOn(s);

        if (input.Turn != 0)
        {
            if (s.TurnHold % TurnRepeat == 0) s.Heading = (s.Heading + input.Turn + 16) % 16;
            s.TurnHold++;
        }
        else s.TurnHold = 0;

        s.Thrusting = input.Thrust;
        s.Reeling = input.Reel;
        if (s.Thrusting)
        {
            s.Vx += MathF.Cos(s.Angle) * Thrust;
            s.Vy += MathF.Sin(s.Angle) * Thrust;
        }
        if (Maw != null) Pull(s, 1.6f);
        var drag = Gas && InGas(s.X, s.Y) > 0.5f ? GasDrag : Drag;
        var cap = TetherOf(s) != null || HeldByOther(s) || s.Flung > 0 ? TetherMax
            : s.Overspeed > 0 ? MaxSpeed + (TetherMax - MaxSpeed) * s.Overspeed / 90f : MaxSpeed;
        s.Vx *= drag;
        s.Vy *= drag;
        var v = s.Speed;
        if (v > cap)
        {
            s.Vx *= cap / v;
            s.Vy *= cap / v;
        }
        s.X += s.Vx;
        s.Y += s.Vy;

        // Green: a fresh press while holding something lashes it; otherwise the gun.
        var holding = TetherOf(s);
        if (input.FirePressed && holding?.B is Thing && Mode != ArenaMode.HotMine) TryLash(s, holding);
        else if (GunOn)
        {
            if (input.FirePressed && s.Cool <= 4) s.Cool = 0;
            if (input.Fire && s.Cool == 0) TryFire(s);
        }

        // Blue: press grabs (or starts cutting a rope that holds you), letting go flings.
        var pressed = input.Hook && !s.HookHeld;
        var released = !input.Hook && s.HookHeld;
        s.HookHeld = input.Hook;
        if (Mode == ArenaMode.HotMine)
        {
            if (pressed && holding != null) ReleaseTether(s);
        }
        else
        {
            if (pressed && HeldByOther(s) && s.Cut == 0 && holding == null) s.Cut = CutTicks;
            else if (pressed) LaunchHook(s);
            if (released) ReleaseTether(s);
        }
        if (input.Overload && s.OverloadReady) Overload(s);
    }

    private bool HomeClear(Ship s) =>
        Things.All(t => t.Dead || !t.IsFoe || Dist(t.X, t.Y, s.HomeX, s.HomeY) > t.R + 8);

    private void PlaceHome(Ship s)
    {
        (s.X, s.Y, s.Heading) = (s.HomeX, s.HomeY, s.HomeHeading);
        s.Vx = s.Vy = 0;
    }

    private void Respawn(Ship s)
    {
        s.Dead = 0;
        PlaceHome(s);
        s.Inv = SpawnInv;
        s.Heat = 1;
        s.Cool = 20;
        s.Shield = s.ShieldMax;
        s.Flung = 0;
        s.HookHeld = false;
        Events.Add(new Fx { Kind = FxKind.ShipUp, X = s.X, Y = s.Y, Owner = s.Id });
    }

    public int ShotsInFlight(int owner) => Shots.Count(b => b.Owner == owner);

    private void TryFire(Ship s)
    {
        if (ShotsInFlight(s.Id) >= s.MaxShots) return;
        var a = s.Angle;
        Shots.Add(new Shot
        {
            X = s.X + MathF.Cos(a) * 2.5f, Y = s.Y + MathF.Sin(a) * 2.5f, Px = s.X, Py = s.Y,
            Vx = MathF.Cos(a) * ShotSpeed + s.Vx * 0.5f, Vy = MathF.Sin(a) * ShotSpeed + s.Vy * 0.5f,
            Life = ShotLife, Owner = s.Id,
        });
        s.Cool = s.FireCool;
        Events.Add(new Fx { Kind = FxKind.Fire, X = s.X + MathF.Cos(a) * 2.5f, Y = s.Y + MathF.Sin(a) * 2.5f, Owner = s.Id });
    }

    /// <summary>A ship is hit. A shield soaks a soft hit; a hard one (a throw, a blast, the wall) goes through.</summary>
    public void Hurt(Ship s, bool hard, int by = -1, string why = "")
    {
        if (!s.Alive || s.Inv > 0 || s.Flung > 0) return;
        if (Mode == ArenaMode.HotMine) return;
        s.HurtAt = Tick;
        if (!hard && s.Shield > 0)
        {
            s.Shield--;
            s.Inv = 60;
            Events.Add(new Fx { Kind = FxKind.ShieldPop, X = s.X, Y = s.Y, Owner = s.Id });
            return;
        }
        Kill(s, by, why);
    }

    /// <summary>What has killed ships, for the sim's report.</summary>
    public readonly Dictionary<string, int> Deaths = new();

    private void Kill(Ship s, int by, string why)
    {
        if (!s.Alive) return;
        Deaths[why] = Deaths.GetValueOrDefault(why) + 1;
        Events.Add(new Fx { Kind = FxKind.ShipDown, X = s.X, Y = s.Y, Owner = s.Id, Value = by });
        DropRopes(s);
        s.Inv = 0;
        s.Heat = 1;
        s.Thrusting = false;
        s.Cut = 0;
        s.Flung = 0;
        s.HookHeld = false;
        switch (Mode)
        {
            case ArenaMode.Solo:
            case ArenaMode.Trial:
                s.Lives--;
                s.Scrap = 0;
                s.Dead = RespawnTicks;
                if (s.Lives <= 0) s.Out = true;
                break;
            case ArenaMode.Coop:
                s.Pod = PodTicks;
                s.Vx *= 0.3f;
                s.Vy *= 0.3f;
                s.Scrap = 0;
                break;
            case ArenaMode.Duel:
                Ships[1 - s.Id].Kills++;
                s.Scrap /= 2;
                s.Dead = RespawnTicks;
                break;
            default:
                s.Dead = RespawnTicks;
                break;
        }
    }

    /// <summary>Co-op: nobody reeled the pod in in time. It costs a shared life, or the ship is out.</summary>
    private void PodLost(Ship s)
    {
        DropRopes(s);
        if (TeamLives > 0)
        {
            TeamLives--;
            s.Dead = RespawnTicks;
        }
        else s.Out = true;
    }

    private void Award(int id, int points, float x, float y)
    {
        if (id < 0 || id >= Ships.Length) return;
        var s = Ships[id];
        s.Score += points;
        if (Mode == ArenaMode.Solo)
            while (s.Score >= s.NextLifeAt)
            {
                s.Lives++;
                s.NextLifeAt += ExtraLifeEvery;
                Events.Add(new Fx { Kind = FxKind.ExtraLife, X = x, Y = y, Owner = id });
            }
        if (Mode == ArenaMode.Coop)
            while (TeamScore >= nextTeamLife)
            {
                TeamLives++;
                nextTeamLife += ExtraLifeEvery;
                Events.Add(new Fx { Kind = FxKind.ExtraLife, X = x, Y = y, Owner = id });
            }
    }

    // ---------- Shots ----------

    private void StepShots()
    {
        foreach (var b in Shots)
        {
            b.Px = b.X;
            b.Py = b.Y;
            b.X += b.Vx;
            b.Y += b.Vy;
            b.Life--;
            if (b.X < Min || b.X > Max || b.Y < Min || b.Y > Max)
            {
                b.Life = 0;
                Events.Add(new Fx { Kind = FxKind.Deflect, X = Math.Clamp(b.X, Min, Max), Y = Math.Clamp(b.Y, Min, Max) });
                continue;
            }
            foreach (var t in Things)
            {
                if (!t.Active || Dist(t.X, t.Y, b.X, b.Y) > t.R + 0.6f) continue;
                b.Life = 0;
                ShotHits(t, b);
                break;
            }
            if (b.Life <= 0) continue;
            foreach (var r in Ropes)
            {
                if (r.Gone || r.Kind != RopeKind.Reeler || SegDist(b.X, b.Y, r.A.X, r.A.Y, r.B.X, r.B.Y) > 1.1f) continue;
                b.Life = 0;
                if (--r.Hp <= 0)
                {
                    r.Gone = true;
                    Events.Add(new Fx { Kind = FxKind.Cut, X = b.X, Y = b.Y, Owner = b.Owner });
                }
                else Events.Add(new Fx { Kind = FxKind.Deflect, X = b.X, Y = b.Y });
                break;
            }
            if (b.Life <= 0) continue;
            if (ShotHitsBoss(b)) continue;
            if (!Versus) continue;
            var rival = Ships[1 - b.Owner];
            if (!rival.Alive || Dist(rival.X, rival.Y, b.X, b.Y) > rival.R + 0.5f) continue;
            b.Life = 0;
            if (Mode == ArenaMode.HotMine)
            {
                rival.Vx += b.Vx * 0.25f;
                rival.Vy += b.Vy * 0.25f;
                Events.Add(new Fx { Kind = FxKind.Deflect, X = b.X, Y = b.Y });
            }
            else Hurt(rival, false, b.Owner, "bolt");
        }
        Shots.RemoveAll(b => b.Life <= 0);
    }

    private void ShotHits(Thing t, Shot b)
    {
        switch (t.Kind)
        {
            case Kind.Post or Kind.Junk or Kind.Core:
                Events.Add(new Fx { Kind = FxKind.Deflect, X = b.X, Y = b.Y });
                t.Vx += b.Vx * 0.02f * t.InvMass;
                t.Vy += b.Vy * 0.02f * t.InvMass;
                return;
            case Kind.Mine:
                if (t.Hot) return;
                Detonate(t, b.Owner);
                return;
            case Kind.Bulwark:
                // The shield faces where it's heading; a bolt from in front of it glances off.
                var from = MathF.Atan2(-b.Vy, -b.Vx);
                if (MathF.Abs(AngleDiff(from, t.Angle)) < 1.2f)
                {
                    Events.Add(new Fx { Kind = FxKind.Deflect, X = b.X, Y = b.Y, Thing = Kind.Bulwark });
                    t.Vx += b.Vx * 0.01f;
                    t.Vy += b.Vy * 0.01f;
                    return;
                }
                break;
            case Kind.Hunter:
                if (Twins is { Linked: true })
                {
                    Events.Add(new Fx { Kind = FxKind.Deflect, X = b.X, Y = b.Y, Thing = Kind.Hunter });
                    return;
                }
                break;
        }
        Damage(t, 1, b.Owner, How.Gun);
        if (!t.Dead)
        {
            t.Vx += b.Vx * 0.04f * t.InvMass;
            t.Vy += b.Vy * 0.04f * t.InvMass;
        }
    }

    // ---------- Scrap ----------

    private void DropScrap(float x, float y, int n)
    {
        if (Mode is ArenaMode.Tug or ArenaMode.HotMine) return;
        for (var i = 0; i < n; i++)
        {
            var a = R01 * MathF.PI * 2;
            Scraps.Add(new Scrap { X = x, Y = y, Vx = MathF.Cos(a) * 0.2f, Vy = MathF.Sin(a) * 0.2f, Life = 660 });
        }
    }

    private void StepScrap()
    {
        foreach (var o in Scraps)
        {
            Ship? near = null;
            var nd = float.MaxValue;
            foreach (var s in Ships)
            {
                if (!s.Alive) continue;
                var d = Dist(s.X, s.Y, o.X, o.Y);
                if (d < nd) (nd, near) = (d, s);
            }
            if (near != null && nd < near.MagnetR)
            {
                o.Vx += (near.X - o.X) / nd * 0.02f;
                o.Vy += (near.Y - o.Y) / nd * 0.02f;
            }
            if (near != null && nd < 2.4f)
            {
                o.Life = 0;
                if (near.Scrap < ScrapFull)
                {
                    near.Scrap++;
                    Events.Add(new Fx { Kind = FxKind.ScrapPick, X = o.X, Y = o.Y, Owner = near.Id, Value = near.Scrap });
                    if (near.Scrap == ScrapFull) Events.Add(new Fx { Kind = FxKind.MeterFull, X = near.X, Y = near.Y, Owner = near.Id });
                }
                near.Score += 5;
                continue;
            }
            o.Vx *= 0.98f;
            o.Vy *= 0.98f;
            o.X = Math.Clamp(o.X + o.Vx, Min, Max);
            o.Y = Math.Clamp(o.Y + o.Vy, Min, Max);
            o.Life--;
        }
        Scraps.RemoveAll(o => o.Life <= 0);
    }

    // ---------- Blasts ----------

    private void AddBlast(float x, float y, float max, int owner)
    {
        Blasts.Add(new Blast { X = x, Y = y, R = 1, Max = max, Owner = owner });
        Events.Add(new Fx { Kind = FxKind.Blast, X = x, Y = y, Owner = owner, Value = (int)max });
    }

    private void StepBlasts()
    {
        for (var bi = 0; bi < Blasts.Count; bi++)
        {
            var b = Blasts[bi];
            b.R += b.Grow;
            foreach (var t in Things)
            {
                if (!t.Active || b.Hit.Contains(t) || Dist(t.X, t.Y, b.X, b.Y) > b.R + t.R) continue;
                b.Hit.Add(t);
                switch (t.Kind)
                {
                    case Kind.Mine:
                        if (!t.Hot) t.Arm = Math.Max(t.Arm, MineFuse - 4);
                        if (b.Owner >= 0) Touch(t, b.Owner);
                        break;
                    case Kind.Post:
                        break;
                    case Kind.Junk or Kind.Core:
                        Push(t, b.X, b.Y, 0.3f);
                        break;
                    case Kind.Hunter:
                        Damage(t, 2, b.Owner, How.Sling);
                        break;
                    default:
                        Damage(t, 99, b.Owner, b.Owner >= 0 ? How.Sling : How.World);
                        break;
                }
            }
            foreach (var s in Ships)
            {
                if (!s.Alive || b.Hit.Contains(s) || b.R > b.Max * 0.7f || Dist(s.X, s.Y, b.X, b.Y) > b.R) continue;
                b.Hit.Add(s);
                if (b.Owner >= 0 && Friendly(b.Owner, s.Id)) continue;
                // A stray mine going off takes your shield; one a rival set off takes the ship.
                Hurt(s, b.Owner >= 0, b.Owner, b.Owner >= 0 ? "blast" : "mine");
            }
            BlastHitsBoss(b);
        }
        Blasts.RemoveAll(b => b.R >= b.Max);
    }

    private static void Push(Body t, float x, float y, float k)
    {
        var d = Dist(t.X, t.Y, x, y) + 0.01f;
        t.Vx += (t.X - x) / d * k * t.InvMass;
        t.Vy += (t.Y - y) / d * k * t.InvMass;
    }

    // ---------- Walls ----------

    /// <summary>Keeps a body inside the arena, bouncing it off the walls. Returns the speed it hit at, or -1.</summary>
    private float Bounce(Body b)
    {
        var hit = -1f;
        if (b.X < Min + b.R) { b.X = Min + b.R; hit = Math.Max(hit, -b.Vx); b.Vx = MathF.Abs(b.Vx) * 0.6f; }
        if (b.X > Max - b.R) { b.X = Max - b.R; hit = Math.Max(hit, b.Vx); b.Vx = -MathF.Abs(b.Vx) * 0.6f; }
        if (b.Y < Min + b.R) { b.Y = Min + b.R; hit = Math.Max(hit, -b.Vy); b.Vy = MathF.Abs(b.Vy) * 0.6f; }
        if (b.Y > Max - b.R) { b.Y = Max - b.R; hit = Math.Max(hit, b.Vy); b.Vy = -MathF.Abs(b.Vy) * 0.6f; }
        if (hit > 0.2f) Events.Add(new Fx { Kind = FxKind.WallHit, X = b.X, Y = b.Y, Value = (int)(hit * 100) });
        return hit;
    }

    private void ShipWalls(Ship s)
    {
        if (s.Out || s.Dead > 0) return;
        var hit = Bounce(s);
        if (s.Pod > 0 || hit < 0) return;
        if (WallsLive)
        {
            Hurt(s, true, -1, "storm");
            return;
        }
        if (hit < ShipSlam) return;
        // Thrown or dragged into the wall by someone else: the wall shreds you.
        var holder = Ropes.FirstOrDefault(r => !r.Gone && r.B == s && r.Owner != s.Id);
        if (s.Flung > 0 && s.FlungBy >= 0 && !Friendly(s.FlungBy, s.Id)) Hurt(s, true, s.FlungBy, "wall");
        else if (holder is { Kind: RopeKind.Tether } && !Friendly(holder.Owner, s.Id)) Hurt(s, true, holder.Owner, "wall");
        else if (holder is { Kind: RopeKind.Reeler }) Hurt(s, false, -1, "reeled");
    }

    private void Move(Body b, float drag)
    {
        b.Vx *= drag;
        b.Vy *= drag;
        b.X += b.Vx;
        b.Y += b.Vy;
    }

    /// <summary>The Maw's pull: the same law for everything, scaled by <paramref name="k"/>.</summary>
    private void Pull(Body b, float k)
    {
        if (Maw == null) return;
        var dx = Maw.X - b.X;
        var dy = Maw.Y - b.Y;
        var d2 = dx * dx + dy * dy + 30;
        var d = MathF.Sqrt(d2);
        // About half full thrust at 10 px, so you can always fly out, but only just near the mouth.
        b.Vx += dx / d * k * 0.6f / d2;
        b.Vy += dy / d * k * 0.6f / d2;
    }

    /// <summary>How deep in gas a point is: 0 outside, about 1 in the thick of a cloud.</summary>
    public float InGas(float x, float y)
    {
        if (!Gas) return 0;
        var g = 0f;
        foreach (var c in Clouds)
        {
            var d = Dist(x, y, c.X, c.Y);
            if (d < c.R) g += 1 - d / c.R * 0.8f;
        }
        return g;
    }

    // ---------- Geometry ----------

    public static float Dist(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    public static float AngleDiff(float a, float b)
    {
        var d = (a - b) % (MathF.PI * 2);
        if (d > MathF.PI) d -= MathF.PI * 2;
        if (d < -MathF.PI) d += MathF.PI * 2;
        return d;
    }

    /// <summary>The distance from a point to the segment a–b.</summary>
    public static float SegDist(float px, float py, float ax, float ay, float bx, float by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var l2 = dx * dx + dy * dy;
        var t = l2 < 0.0001f ? 0 : Math.Clamp(((px - ax) * dx + (py - ay) * dy) / l2, 0, 1);
        return Dist(px, py, ax + dx * t, ay + dy * t);
    }
}
