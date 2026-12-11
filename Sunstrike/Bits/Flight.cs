namespace Sunstrike.Bits;

public enum Kind { Fighter, Chaser, Crosser, Boat, Bomber, Tanker, Rock, Cloud }

/// <summary>The parts of the stage, in order. Lost means the last jet went down.</summary>
public enum Stage { Intro, WavesA, Tanker, WavesB, Boss, Approach, Deck, Done, Lost }

public enum Ev
{
    Kill, BoatKill, Damage, ShotDown, BossBlast, BossDown, BossEscaped, PlayerHit, Respawn, EnemyMissile, Flak,
    PlayerMissile, Locked, Refuel, Roll, Touchdown, WaveOff, HookSpark, Cloud, Gun,
}

public readonly record struct FlightEvent(Ev Kind, float X, float Y, float Z, int Value = 0);

public struct FlightInput
{
    /// <summary>Stick: right is +1; up is +1 (climb).</summary>
    public int Dx, Dy;
    /// <summary>Gun is held; Missile and Roll are taps.</summary>
    public bool Gun, Missile, Roll;
}

/// <summary>Anything in the world: enemies, the tanker, scenery.</summary>
public sealed class Thing
{
    public Kind Kind;
    public float X, Y, Z, Vx, Vy, Vz, BaseX, Amp, Freq, Phase, Width, FireAt = -1, Bank;
    public int Hp = 1, Age, Lock, FlakIn, Dying = -1, Variant;
    public bool Dead, Locked, Hostile, Fired, Escaping;
}

public sealed class Shot
{
    public float X, Y, Z, Vx, Vy, Vz;
    public int Life;
    /// <summary>Enemy: a homing missile (true) or flak. Player: a missile (true) or a gun round.</summary>
    public bool Missile;
    public Thing? Target;
}

/// <summary>
/// Sunstrike's world, one tick at a time (60 a second), with no drawing and no randomness that isn't
/// seeded, so the sim can fly it. The jet flies forward along +z at <see cref="Speed"/>; the camera sits
/// at (X, Alt) just behind it. Ground is y = 0 (the sea). The stage runs: intro, a first set of waves,
/// mid-air refuelling from a tanker, a harder set of waves, a boss bomber, then the carrier landing.
/// </summary>
public sealed class Flight
{
    public const int TicksPerSecond = 60;
    public const float F = 64f, Cruise = 2f, MinAlt = 6, MaxAlt = 34, DeckHalf = 6f, DeckLen = 70, ApproachSpeed = 1.6f;
    public const int MaxMissiles = 60, StartMissiles = 40, StartLives = 3, RollTicks = 40, RollCooldown = 150, DownTicks = 140;
    public const int IntroTicks = 210, TankerTicks = 480, BossTicks = 50 * 60;

    // The wave scripts: seconds into the part, what comes, how many, and from where.
    private static readonly (float At, string What, int N, float Off)[] WavesA =
    {
        (1.5f, "vee", 3, 0), (6, "vee", 3, -12), (10, "pass", 3, 0), (14, "boats", 3, 0), (18.5f, "vee", 5, 0),
        (23, "cross", 4, 1), (28, "pass", 4, 0), (32, "vee", 5, 8), (37, "boats", 4, 0), (41, "cross", 4, -1),
        (45, "vee", 3, -14), (45.5f, "vee", 3, 14), (51, "pass", 5, 0), (55, "salvo", 3, 0),
    };

    private static readonly (float At, string What, int N, float Off)[] WavesB =
    {
        (1.5f, "vee", 5, 0), (5.5f, "boats", 4, 0), (9, "pass", 4, 0), (12.5f, "cross", 5, 1), (16, "vee", 5, -10),
        (16.5f, "vee", 3, 12), (21, "boats", 5, 0), (25, "pass", 5, 0), (28.5f, "salvo", 4, 0), (31, "vee", 5, -12),
        (34, "vee", 5, 12), (38, "cross", 5, -1), (42, "pass", 6, 0), (46, "boats", 4, 0), (49, "vee", 5, 0),
    };

    private readonly Random rng;
    private int scriptIndex, sceneryIn = 30, cloudIn = 90;

    public Flight(int seed)
    {
        rng = new Random(seed);
        for (var i = 0; i < 10; i++) SpawnRock(T + 40 + i * 24);
    }

    // The jet.
    public float T, Speed = Cruise, X, Alt = 18, Vx, Va, Bank;
    public int SpinTicks, RollCool, Invuln, Down, Lives = StartLives, Missiles = StartMissiles;
    public int Score, Kills, Spawned, Tick, StageTick;
    public Stage Stage = Stage.Intro;
    public float DownAngle;

    // The carrier, and how the landing went.
    public bool CarrierOn;
    public float CarrierX, CarrierZ;
    public string Grade = "";
    public int LandingBonus, LivesBonus, KillBonus, BossBonus;
    public bool BossKilled, BossEscaped;

    public readonly List<Thing> Things = new();
    public readonly List<Shot> Bullets = new(), PlayerMissiles = new(), EnemyShots = new();

    public bool Flying => Down == 0 && Stage is not (Stage.Deck or Stage.Done or Stage.Lost);
    public bool Over => Stage is Stage.Done or Stage.Lost;
    public float SpinAngle => SpinTicks > 0 ? MathF.PI * 2 * (1 - SpinTicks / (float)RollTicks) : 0;
    public float CameraRoll => Bank * 0.8f + SpinAngle + DownAngle;
    public float HorizonY => 30 + Math.Clamp(Va * 12, -7, 7);
    public int LockCount => Things.Count(t => t.Locked);
    public int KillRate => Spawned == 0 ? 0 : Kills * 100 / Spawned;
    public Thing? Bomber => Things.FirstOrDefault(t => t.Kind == Kind.Bomber);

    /// <summary>Where the jet's guns point: straight ahead, a little below the camera.</summary>
    public (float X, float Y) Aim
    {
        get
        {
            Project(X, Alt - 1.2f, T + 60, out var x, out var y, out _);
            return (x, y);
        }
    }

    /// <summary>The glide slope's height for the carrier approach, by distance to the deck.</summary>
    public float Glide => Math.Clamp(2.4f + (CarrierZ - T) * 0.05f, 2.4f, 22);

    /// <summary>World to screen, with the camera's roll. False when it's behind or right on the camera.</summary>
    public bool Project(float x, float y, float z, out float sx, out float sy, out float dz)
    {
        dz = z - T;
        sx = sy = 0;
        if (dz < 0.8f) return false;
        var px = (x - X) * F / dz;
        var py = (Alt - y) * F / dz;
        var r = CameraRoll;
        float c = MathF.Cos(r), s = MathF.Sin(r);
        sx = 32 + px * c + py * s;
        sy = HorizonY - px * s + py * c;
        return true;
    }

    private float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

    // ---------- One tick ----------

    public void Step(FlightInput input, List<FlightEvent> ev)
    {
        Tick++;
        StageTick++;
        StepJet(input, ev);
        RunStage(ev);
        StepThings(ev);
        StepShots(ev);
        if (Flying) StepLocks(ev);
        Things.RemoveAll(t => t.Dead);
    }

    private void StepJet(FlightInput input, List<FlightEvent> ev)
    {
        var control = Flying;
        if (control)
        {
            Vx = input.Dx != 0 ? Math.Clamp(Vx + input.Dx * 0.07f, -1, 1) : Vx * 0.86f;
            var maxVa = Stage == Stage.Approach ? 0.25f : 0.6f;
            Va = input.Dy != 0 ? Math.Clamp(Va + input.Dy * 0.05f, -maxVa, maxVa) : Va * 0.84f;
        }
        else
        {
            Vx *= 0.95f;
            Va *= 0.9f;
        }

        X += Vx;
        var floor = Stage is Stage.Approach or Stage.Deck ? 2.2f : MinAlt;
        Alt += Va;
        if (Stage == Stage.Approach && control) Alt += Math.Clamp(Glide - Alt, -0.1f, 0.1f);
        if (Alt < floor) { Alt = floor; Va = Math.Max(Va, 0); }
        if (Alt > MaxAlt) { Alt = MaxAlt; Va = Math.Min(Va, 0); }
        Bank += (Vx * 0.55f - Bank) * 0.2f;

        if (SpinTicks > 0) SpinTicks--;
        if (RollCool > 0) RollCool--;
        if (Invuln > 0) Invuln--;
        if (control && input.Roll && RollCool == 0)
        {
            SpinTicks = RollTicks;
            RollCool = RollCooldown;
            ev.Add(new FlightEvent(Ev.Roll, X, Alt, T));
        }

        if (Down > 0)
        {
            Down--;
            DownAngle += 0.06f;
            if (Down == 0)
            {
                DownAngle = 0;
                if (Lives > 0)
                {
                    Invuln = 150;
                    EnemyShots.Clear();
                    Vx = Va = 0;
                    ev.Add(new FlightEvent(Ev.Respawn, X, Alt, T));
                }
                else Stage = Stage.Lost;
            }
        }

        T += Speed;

        // Guns: a pair of rounds every five ticks while held.
        if (control && input.Gun && Tick % 5 == 0 && Stage != Stage.Approach)
        {
            var side = Tick % 10 == 0 ? 0.7f : -0.7f;
            Bullets.Add(new Shot { X = X + side, Y = Alt - 1.2f, Z = T + 4, Vz = Speed + 5, Life = 30 });
            ev.Add(new FlightEvent(Ev.Gun, X + side, Alt - 1.2f, T + 4));
        }

        if (control && input.Missile && Missiles > 0) FireMissiles(ev);
    }

    private void FireMissiles(List<FlightEvent> ev)
    {
        var targets = Things.Where(t => t.Locked && !t.Dead && t.Dying < 0 && PlayerMissiles.All(m => m.Target != t))
            .OrderBy(t => t.Z).Take(4).ToList();
        if (targets.Count == 0)
        {
            Missiles--;
            PlayerMissiles.Add(new Shot { X = X, Y = Alt - 1.5f, Z = T + 3, Vz = Speed + 3.5f, Life = 90, Missile = true });
            ev.Add(new FlightEvent(Ev.PlayerMissile, X, Alt - 1.5f, T + 3));
            return;
        }
        var i = 0;
        foreach (var t in targets)
        {
            if (Missiles == 0) break;
            Missiles--;
            var side = (i++ % 2 == 0 ? 1 : -1) * 1.2f;
            PlayerMissiles.Add(new Shot { X = X + side, Y = Alt - 1.5f, Z = T + 3, Vx = side * 0.3f, Vy = -0.2f, Vz = Speed + 2, Life = 110, Missile = true, Target = t });
            ev.Add(new FlightEvent(Ev.PlayerMissile, X + side, Alt - 1.5f, T + 3));
        }
    }

    // ---------- The stage ----------

    private void NextStage(Stage next)
    {
        Stage = next;
        StageTick = 0;
        scriptIndex = 0;
    }

    private void RunStage(List<FlightEvent> ev)
    {
        // Scenery: sea stacks off to the sides, and clouds while there's fighting.
        if (Stage is not (Stage.Deck or Stage.Done) && --sceneryIn <= 0)
        {
            SpawnRock(T + 260);
            sceneryIn = 22 + rng.Next(40);
        }
        if (Stage is Stage.WavesA or Stage.WavesB or Stage.Boss or Stage.Tanker && --cloudIn <= 0)
        {
            Things.Add(new Thing { Kind = Kind.Cloud, X = X + R(-46, 46), Y = Math.Clamp(Alt + R(-10, 16), 9, 40), Z = T + 240, Width = R(10, 22), Variant = rng.Next(3) });
            cloudIn = 100 + rng.Next(100);
        }

        switch (Stage)
        {
            case Stage.Intro:
                if (StageTick >= IntroTicks) NextStage(Stage.WavesA);
                break;
            case Stage.WavesA:
            case Stage.WavesB:
                var script = Stage == Stage.WavesA ? WavesA : WavesB;
                while (scriptIndex < script.Length && StageTick >= script[scriptIndex].At * TicksPerSecond)
                {
                    var (_, what, n, off) = script[scriptIndex++];
                    Spawn(what, n, off, Stage == Stage.WavesB);
                }
                var last = script[^1].At * TicksPerSecond;
                var clear = !Things.Any(t => t.Hostile) && EnemyShots.Count == 0;
                if (scriptIndex >= script.Length && (StageTick > last + 600 || (clear && StageTick > last + 180)))
                    NextStage(Stage == Stage.WavesA ? Stage.Tanker : Stage.Boss);
                break;
            case Stage.Tanker:
                if (StageTick == 1) Things.Add(new Thing { Kind = Kind.Tanker, X = X, Y = Alt + 8, Z = T + 150, Width = 26 });
                if (StageTick >= TankerTicks) NextStage(Stage.WavesB);
                break;
            case Stage.Boss:
                if (StageTick == 1)
                {
                    Things.Add(new Thing { Kind = Kind.Bomber, X = X, BaseX = X, Y = Math.Clamp(Alt + 6, 12, 30), Z = T + 280, Width = 30, Hp = 44, Hostile = true });
                    Spawned++;
                }
                var boss = Bomber;
                if (boss != null && boss.Dying < 0 && !boss.Escaping && StageTick > 300 && StageTick % 420 == 0) Spawn("vee", 3, R(-12, 12), true);
                if ((BossKilled || BossEscaped) && Things.All(t => !t.Hostile || t.Kind == Kind.Bomber && t.Escaping)) NextStage(Stage.Approach);
                break;
            case Stage.Approach:
                if (StageTick == 1)
                {
                    CarrierOn = true;
                    CarrierX = X + R(-16, 16);
                    CarrierZ = T + 520;
                    Things.Add(new Thing { Kind = Kind.Rock, Variant = 9, X = CarrierX + DeckHalf + 0.6f, Y = 0, Z = CarrierZ + 40, Width = 5 });
                    EnemyShots.Clear();
                }
                Speed += (ApproachSpeed - Speed) * 0.02f;
                if (T >= CarrierZ + 4) Touchdown(ev);
                break;
            case Stage.Deck:
                if (Grade == "WAVE OFF")
                {
                    Alt += Math.Clamp(14 - Alt, -0.15f, 0.15f);
                    Speed += (Cruise - Speed) * 0.03f;
                    if (StageTick > 330) Stage = Stage.Done;
                }
                else
                {
                    Speed *= 0.93f;
                    if (Speed < 0.02f) Speed = 0;
                    Alt += (2.2f - Alt) * 0.2f;
                    X += (CarrierX - X) * 0.03f;
                    if (StageTick < 70 && StageTick % 3 == 0) ev.Add(new FlightEvent(Ev.HookSpark, X, 0.3f, T + 2));
                    if (StageTick > 420) Stage = Stage.Done;
                }
                break;
        }
    }

    private void Touchdown(List<FlightEvent> ev)
    {
        var dx = MathF.Abs(X - CarrierX);
        Grade = dx < 1.5f ? "PERFECT" : dx < 3.2f ? "GOOD" : dx < DeckHalf - 0.3f ? "ROUGH" : "WAVE OFF";
        LandingBonus = Grade switch { "PERFECT" => 10000, "GOOD" => 5000, "ROUGH" => 2000, _ => 0 };
        LivesBonus = Lives * 2000;
        KillBonus = KillRate * 100;
        Score += LandingBonus + LivesBonus + KillBonus;
        ev.Add(new FlightEvent(Grade == "WAVE OFF" ? Ev.WaveOff : Ev.Touchdown, X, 0, T + 1, LandingBonus));
        NextStage(Stage.Deck);
    }

    private void Spawn(string what, int n, float off, bool hard)
    {
        var fireChance = hard ? 0.5f : 0.3f;
        switch (what)
        {
            case "vee":
            {
                var bx = X + off;
                var by = Math.Clamp(Alt + R(-3, 4), MinAlt + 2, MaxAlt - 2);
                for (var k = 0; k < n; k++)
                {
                    var side = k == 0 ? 0 : (k % 2 == 1 ? 1 : -1) * ((k + 1) / 2);
                    AddFighter(Kind.Fighter, bx + side * 4.5f, by + Math.Abs(side) * 0.8f, T + 170 + Math.Abs(side) * 7, -1, fireChance, R(60, 100));
                }
                break;
            }
            case "pass":
                for (var k = 0; k < n; k++)
                    AddFighter(Kind.Chaser, X + R(-12, 12), Math.Clamp(Alt + R(3, 7), MinAlt, MaxAlt + 4), T - 6 - k * 9, Cruise + 1.25f, fireChance, R(70, 110));
                break;
            case "cross":
            {
                var dir = off >= 0 ? 1 : -1;
                var z = T + R(55, 80);
                for (var k = 0; k < n; k++)
                {
                    var t = AddFighter(Kind.Crosser, X - dir * (46 + k * 9), Math.Clamp(Alt + R(-3, 3), MinAlt + 1, MaxAlt - 1), z + k * 6, Cruise, fireChance, 999);
                    t.Vx = dir * 0.85f;
                    t.Amp = 1;
                }
                break;
            }
            case "boats":
                for (var k = 0; k < n; k++)
                {
                    Things.Add(new Thing
                    {
                        Kind = Kind.Boat, BaseX = X + R(-22, 22), Y = 0.8f, Z = T + 175 + k * 22, Vz = 0.3f, Hp = 4, Width = 8, Hostile = true,
                        FlakIn = 30 + rng.Next(40),
                    });
                    Spawned++;
                }
                break;
            case "salvo":
                for (var k = 0; k < n; k++)
                    EnemyShots.Add(new Shot { X = X + R(-9, 9), Y = Alt + R(-2, 3), Z = T + 140 + k * 14, Vz = 0.6f, Missile = true, Life = 600 });
                break;
        }
    }

    private Thing AddFighter(Kind kind, float x, float y, float z, float vz, float fireChance, float fireAt)
    {
        var t = new Thing
        {
            Kind = kind, BaseX = x, X = x, Y = y, Z = z, Vz = vz, Amp = R(1.5f, 4), Freq = R(0.02f, 0.04f), Phase = R(0, 6),
            Width = 9, Hostile = true, FireAt = rng.NextDouble() < fireChance ? fireAt : -1,
        };
        Things.Add(t);
        Spawned++;
        return t;
    }

    private void SpawnRock(float z) =>
        Things.Add(new Thing { Kind = Kind.Rock, X = X + (rng.Next(2) == 0 ? -1 : 1) * R(12, 70), Y = 0, Z = z, Width = R(7, 20), Variant = rng.Next(2) });

    // ---------- Things ----------

    private void StepThings(List<FlightEvent> ev)
    {
        foreach (var t in Things.ToList())
        {
            t.Age++;
            var dzBefore = t.Z - T + Speed;
            switch (t.Kind)
            {
                case Kind.Fighter:
                case Kind.Chaser:
                case Kind.Crosser:
                    t.BaseX += t.Vx;
                    var wave = MathF.Sin(t.Age * t.Freq + t.Phase);
                    t.X = t.BaseX + wave * t.Amp;
                    t.Bank = MathF.Cos(t.Age * t.Freq + t.Phase) * t.Amp * t.Freq * 9 + t.Vx * 0.5f;
                    t.Z += t.Vz;
                    var dz = t.Z - T;
                    var fire = t.Kind == Kind.Chaser ? dz > t.FireAt : dz < t.FireAt;
                    if (Flying && t.FireAt > 0 && !t.Fired && fire && Stage != Stage.Intro)
                    {
                        t.Fired = true;
                        EnemyShots.Add(new Shot { X = t.X, Y = t.Y - 0.5f, Z = t.Z - 2, Vz = 0.6f, Missile = true, Life = 400 });
                        ev.Add(new FlightEvent(Ev.EnemyMissile, t.X, t.Y, t.Z));
                    }
                    // A crosser that wanders far out of the way, a chaser far ahead, or anything behind, is gone.
                    if (dz < -8 && t.Kind != Kind.Chaser || dz > 260 || t.Kind == Kind.Crosser && MathF.Abs(t.X - X) > 70 && t.Age > 120) t.Dead = true;
                    // A fighter coming head-on that meets the jet rams it.
                    if (t.Kind != Kind.Chaser && dzBefore > 0 && dz <= 0 && MathF.Abs(t.X - X) < 3 && MathF.Abs(t.Y - Alt) < 2.2f && Vulnerable)
                    {
                        Explode(t, ev);
                        PlayerHit(ev);
                    }
                    break;
                case Kind.Boat:
                    t.X = t.BaseX;
                    t.Z += t.Vz;
                    var bdz = t.Z - T;
                    if (bdz < -4) t.Dead = true;
                    if (Flying && bdz is > 35 and < 130 && --t.FlakIn <= 0)
                    {
                        t.FlakIn = 45 + rng.Next(45);
                        var ticks = bdz / (Speed + 0.4f);
                        EnemyShots.Add(new Shot
                        {
                            X = t.X, Y = 2, Z = t.Z, Vz = -0.4f, Vx = (X + Vx * ticks * 0.5f - t.X) / ticks, Vy = (Alt - 1.2f - 2) / ticks, Life = (int)ticks + 20,
                        });
                        ev.Add(new FlightEvent(Ev.Flak, t.X, 2, t.Z));
                    }
                    break;
                case Kind.Bomber:
                    StepBomber(t, ev);
                    break;
                case Kind.Tanker:
                    var tdz = t.Z - T;
                    if (StageTick < TankerTicks - 80 && Stage == Stage.Tanker)
                    {
                        t.Vz = tdz > 22 ? Speed - 1.6f : Speed;
                        t.X += Math.Clamp(X - t.X, -0.4f, 0.4f);
                        t.Y += Math.Clamp(Alt + 8 - t.Y, -0.3f, 0.3f);
                        if (tdz <= 24 && Tick % 5 == 0 && Missiles < MaxMissiles)
                        {
                            Missiles++;
                            ev.Add(new FlightEvent(Ev.Refuel, t.X, t.Y - 3, t.Z));
                        }
                    }
                    else
                    {
                        t.Vz = Speed + 1.6f;
                        t.Vy = 0.3f;
                    }
                    t.Z += t.Vz;
                    t.Y += t.Vy;
                    if (tdz > 300) t.Dead = true;
                    break;
                case Kind.Rock:
                case Kind.Cloud:
                    var sdz = t.Z - T;
                    if (t.Kind == Kind.Cloud && dzBefore > 0 && sdz <= 0 && MathF.Abs(t.X - X) < t.Width * 0.45f && MathF.Abs(t.Y - Alt) < 3)
                        ev.Add(new FlightEvent(Ev.Cloud, X, Alt, T));
                    if (sdz < 1) t.Dead = true;
                    break;
            }
        }
    }

    private void StepBomber(Thing b, List<FlightEvent> ev)
    {
        var dz = b.Z - T;
        if (b.Dying >= 0)
        {
            b.Vz = Speed - 0.3f;
            b.Vy = -0.08f;
            b.Z += b.Vz;
            b.Y += b.Vy;
            if (b.Dying % 7 == 0) ev.Add(new FlightEvent(Ev.BossBlast, b.X + R(-12, 12), b.Y + R(-2, 2), b.Z));
            if (--b.Dying <= 0)
            {
                b.Dead = true;
                BossKilled = true;
                Kills++;
                BossBonus = 5000;
                Score += BossBonus;
                ev.Add(new FlightEvent(Ev.BossDown, b.X, b.Y, b.Z));
            }
            return;
        }
        if (!b.Escaping && b.Age > BossTicks)
        {
            b.Escaping = true;
            BossEscaped = true;
            b.Locked = false;
            ev.Add(new FlightEvent(Ev.BossEscaped, b.X, b.Y, b.Z));
        }
        if (b.Escaping)
        {
            b.Vz = Speed + 2.5f;
            b.Y += 0.25f;
            b.Z += b.Vz;
            if (dz > 400) b.Dead = true;
            return;
        }
        b.Vz = dz > 58 ? Speed - 1.6f : Speed;
        b.Z += b.Vz;
        b.BaseX += Math.Clamp(X - b.BaseX, -0.05f, 0.05f);
        var oldX = b.X;
        b.X = b.BaseX + MathF.Sin(b.Age * 0.011f) * 14;
        b.Bank = (b.X - oldX) * 1.5f;
        b.Y += Math.Clamp(Math.Clamp(Alt + 5 + MathF.Sin(b.Age * 0.02f) * 3, 12, 32) - b.Y, -0.06f, 0.06f);
        if (Flying && dz < 90 && b.Age % 140 == 0)
            foreach (var ox in new[] { -8f, 0, 8f })
            {
                EnemyShots.Add(new Shot { X = b.X + ox, Y = b.Y - 1, Z = b.Z - 2, Vz = 0.6f, Missile = true, Life = 400 });
                ev.Add(new FlightEvent(Ev.EnemyMissile, b.X + ox, b.Y - 1, b.Z - 2));
            }
    }

    // ---------- Shots ----------

    private bool Vulnerable => Down == 0 && Invuln == 0 && Stage is Stage.WavesA or Stage.WavesB or Stage.Boss or Stage.Tanker;

    private static (float W, float H) Box(Thing t) => t.Kind switch
    {
        Kind.Boat => (3.8f, 2.2f),
        Kind.Bomber => (13, 3.5f),
        _ => (3.8f, 2.6f),
    };

    private void StepShots(List<FlightEvent> ev)
    {
        foreach (var b in Bullets)
        {
            b.Z += b.Vz;
            b.Life--;
            foreach (var t in Things)
            {
                if (!t.Hostile || t.Dead || t.Dying >= 0 || t.Escaping) continue;
                var rel = b.Z - t.Z;
                var relBefore = rel - (b.Vz - t.Vz);
                var (w, h) = Box(t);
                if (relBefore <= 1.5f && rel >= -1.5f && MathF.Abs(b.X - t.X) < w && MathF.Abs(b.Y - t.Y) < h)
                {
                    b.Life = 0;
                    Damage(t, 1, ev);
                    break;
                }
            }
            if (b.Life <= 0) continue;
            foreach (var m in EnemyShots)
            {
                if (!m.Missile || m.Life <= 0) continue;
                var rel = b.Z - m.Z;
                var relBefore = rel - (b.Vz - m.Vz);
                if (relBefore <= 1.5f && rel >= -1.5f && MathF.Abs(b.X - m.X) < 1.6f && MathF.Abs(b.Y - m.Y) < 1.6f)
                {
                    b.Life = 0;
                    m.Life = 0;
                    Score += 50;
                    ev.Add(new FlightEvent(Ev.ShotDown, m.X, m.Y, m.Z));
                    break;
                }
            }
        }
        Bullets.RemoveAll(b => b.Life <= 0);

        foreach (var m in PlayerMissiles)
        {
            m.Life--;
            var t = m.Target;
            if (t != null && (t.Dead || t.Dying >= 0 || t.Escaping)) m.Target = t = null;
            if (t != null)
            {
                float dx = t.X - m.X, dy = t.Y - m.Y, dz = t.Z - m.Z;
                var d = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                var reach = t.Kind == Kind.Bomber ? 6 : 3;
                if (d < reach)
                {
                    m.Life = 0;
                    Damage(t, 4, ev);
                    continue;
                }
                var speed = Math.Min(5.5f, 3 + (110 - m.Life) * 0.12f);
                m.Vx += (dx / d * speed - m.Vx) * 0.35f;
                m.Vy += (dy / d * speed - m.Vy) * 0.35f;
                m.Vz += (dz / d * speed - m.Vz) * 0.35f;
            }
            m.X += m.Vx;
            m.Y += m.Vy;
            m.Z += m.Vz;
            if (t == null)
                foreach (var o in Things)
                {
                    if (!o.Hostile || o.Dead || o.Dying >= 0 || o.Escaping) continue;
                    var (w, h) = Box(o);
                    if (MathF.Abs(m.Z - o.Z) < 3 && MathF.Abs(m.X - o.X) < w && MathF.Abs(m.Y - o.Y) < h + 1)
                    {
                        m.Life = 0;
                        Damage(o, 4, ev);
                        break;
                    }
                }
            if (m.Y < 0) m.Life = 0;
        }
        PlayerMissiles.RemoveAll(m => m.Life <= 0);

        var aimY = Alt - 1.2f;
        foreach (var s in EnemyShots)
        {
            if (s.Life <= 0) continue;
            s.Life--;
            var dz = s.Z - T;
            if (s.Missile)
            {
                // Homes hard from far off, then can't turn tight: a late swerve or a roll beats it.
                var turn = dz > 30 ? 0.3f : 0.08f;
                if (Down == 0)
                {
                    s.X += Math.Clamp(X - s.X, -turn, turn);
                    s.Y += Math.Clamp(aimY - s.Y, -turn * 0.8f, turn * 0.8f);
                }
            }
            s.X += s.Vx;
            s.Y += s.Vy;
            s.Z += s.Vz;
            dz = s.Z - T;
            if (dz <= 0.5f)
            {
                var near = MathF.Abs(s.X - X) < (s.Missile ? 2.2f : 1.6f) && MathF.Abs(s.Y - aimY) < (s.Missile ? 2 : 1.6f);
                if (near && Vulnerable && !(s.Missile && SpinTicks > 0)) PlayerHit(ev);
                s.Life = 0;
            }
        }
        EnemyShots.RemoveAll(s => s.Life <= 0);
    }

    private void Damage(Thing t, int amount, List<FlightEvent> ev)
    {
        t.Hp -= amount;
        if (t.Hp > 0)
        {
            ev.Add(new FlightEvent(Ev.Damage, t.X, t.Y, t.Z, (int)t.Kind));
            return;
        }
        if (t.Kind == Kind.Bomber)
        {
            t.Dying = 100;
            t.Locked = false;
            ev.Add(new FlightEvent(Ev.BossBlast, t.X, t.Y, t.Z));
            return;
        }
        Explode(t, ev);
    }

    private void Explode(Thing t, List<FlightEvent> ev)
    {
        t.Dead = true;
        Kills++;
        Score += t.Kind == Kind.Boat ? 200 : 100;
        ev.Add(new FlightEvent(t.Kind == Kind.Boat ? Ev.BoatKill : Ev.Kill, t.X, t.Y, t.Z, (int)t.Kind));
    }

    private void PlayerHit(List<FlightEvent> ev)
    {
        if (!Vulnerable) return;
        Lives--;
        Down = DownTicks;
        SpinTicks = 0;
        foreach (var t in Things) { t.Locked = false; t.Lock = 0; }
        ev.Add(new FlightEvent(Ev.PlayerHit, X, Alt, T));
    }

    // ---------- Lock-on ----------

    private void StepLocks(List<FlightEvent> ev)
    {
        var (ax, ay) = Aim;
        var locked = LockCount;
        foreach (var t in Things.Where(t => t.Hostile).OrderBy(t => t.Z))
        {
            if (t.Dead || t.Dying >= 0 || t.Escaping || !Project(t.X, t.Y, t.Z, out var sx, out var sy, out var dz) || dz < 12 || dz > 140)
            {
                t.Lock = 0;
                t.Locked = false;
                continue;
            }
            var inside = MathF.Abs(sx - ax) < 12 && MathF.Abs(sy - ay) < 15;
            var near = MathF.Abs(sx - ax) < 18 && MathF.Abs(sy - ay) < 22;
            if (t.Locked)
            {
                if (!near)
                {
                    t.Locked = false;
                    t.Lock = 0;
                    locked--;
                }
                continue;
            }
            t.Lock = inside ? t.Lock + 1 : Math.Max(0, t.Lock - 2);
            if (t.Lock >= 8 && locked < 4)
            {
                t.Locked = true;
                locked++;
                ev.Add(new FlightEvent(Ev.Locked, t.X, t.Y, t.Z));
            }
        }
    }
}
