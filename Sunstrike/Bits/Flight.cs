namespace Sunstrike.Bits;

public enum Kind { Fighter, Chaser, Crosser, Boat, Bomber, Tanker, Rock, Cloud, Drone, Sam, Arch, Light, Berg }

/// <summary>
/// The parts of a stage, in order. Finale replaces the landing on the last stage. Done means the whole
/// sortie is flown; Lost means the last jet went down.
/// </summary>
public enum Stage { Intro, WavesA, Tanker, WavesB, Boss, Approach, Deck, Finale, Done, Lost }

public enum Ev
{
    Kill, BoatKill, Damage, ShotDown, BossBlast, BossDown, BossEscaped, PlayerHit, Respawn, EnemyMissile, Flak,
    PlayerMissile, Locked, Refuel, Roll, Touchdown, WaveOff, HookSpark, Cloud, Gun,
    Scrape, ArchWarn, ArchPass, Spotted, Volley, Chain, Medal, ExtraJet, StageStart, Launch, Victory,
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
    public BossType Boss;
    public float X, Y, Z, Vx, Vy, Vz, BaseX, Amp, Freq, Phase, Width, FireAt = -1, Bank, Lane;
    public int Hp = 1, Age, Lock, FlakIn, Dying = -1, Variant;
    public bool Dead, Locked, Hostile, Fired, Escaping, Hidden, Passed;
}

public sealed class Shot
{
    public float X, Y, Z, Vx, Vy, Vz;
    public int Life;
    /// <summary>Enemy: a homing missile (true) or flak. Player: a missile (true) or a gun round.</summary>
    public bool Missile;
    public Thing? Target;
    /// <summary>What fired it, for the sim's tuning.</summary>
    public string From = "";
}

/// <summary>
/// Sunstrike's world, one tick at a time (60 a second), with no drawing and no randomness that isn't
/// seeded, so the sim can fly it. The jet flies forward along +z at <see cref="Speed"/>; the camera sits
/// at (X, Alt) just behind it. Ground is y = 0. A sortie is six stages (<see cref="Stages"/>); each runs:
/// intro, a first set of waves, mid-air refuelling, a harder set of waves, a boss, then the carrier
/// landing, and the last ends in a finale instead.
/// </summary>
public sealed class Flight
{
    public const int TicksPerSecond = 60;
    public const float F = 64f, Cruise = 2f, MinAlt = 6, MaxAlt = 34, DeckHalf = 6f, DeckLen = 70, ApproachSpeed = 1.6f;
    public const int MaxMissiles = 60, StartMissiles = 40, StartLives = 3, MaxLives = 5, RollTicks = 40, RollCooldown = 150, DownTicks = 140;
    public const int IntroTicks = 210, TankerTicks = 480, BossTicks = 50 * 60, ChainTicks = 90, FinaleTicks = 420;
    /// <summary>The canyon's walls and the arches across it.</summary>
    public const float WallH = 46, ArchLow = 14, LedgeY = 22;

    private readonly Random rng;
    private int scriptIndex, sceneryIn = 30, cloudIn = 90, lastKillTick = -1000;

    public Flight(int seed, int startStage = 0)
    {
        rng = new Random(seed);
        BeginStage(Math.Clamp(startStage, 0, Stages.Last));
    }

    // The jet.
    public float T, Speed = Cruise, X, Alt = 18, Vx, Va, Bank;
    public int SpinTicks, RollCool, Invuln, Down, Lives = StartLives, Missiles = StartMissiles;
    public int Score, Kills, Spawned, Tick, StageTick, Chain, SpottedTicks, JetsLostHere;
    public Stage Stage = Stage.Intro;
    public float DownAngle;

    // Where in the sortie.
    public int StageIndex;
    public int StageScoreStart;
    public StageDef Def => Stages.All[StageIndex];
    public bool LastStage => StageIndex == Stages.Last;
    /// <summary>Past this z the land (canyon, city) gives way to open sea, for the carrier.</summary>
    public float SeaFromZ = float.MaxValue;

    // The carrier, and how the landing went.
    public bool CarrierOn;
    public float CarrierX, CarrierZ;
    public string Grade = "";
    public int LandingBonus, LivesBonus, KillBonus, BossBonus, MedalBonus;
    public bool BossKilled, BossEscaped;
    public readonly List<string> Medals = new();

    public readonly List<Thing> Things = new();
    public readonly List<Shot> Bullets = new(), PlayerMissiles = new(), EnemyShots = new();

    public bool Flying => Down == 0 && Stage is not (Stage.Deck or Stage.Finale or Stage.Done or Stage.Lost);
    public bool Over => Stage is Stage.Done or Stage.Lost;
    public float SpinAngle => SpinTicks > 0 ? MathF.PI * 2 * (1 - SpinTicks / (float)RollTicks) : 0;
    public float CameraRoll => Bank * 0.8f + SpinAngle + DownAngle;
    public float HorizonY => 30 + Math.Clamp(Va * 12, -7, 7);
    public int LockCount => Things.Count(t => t.Locked);
    public int KillRate => Spawned == 0 ? 0 : Math.Min(100, Kills * 100 / Spawned);
    public Thing? Bomber => Things.FirstOrDefault(t => t.Kind == Kind.Bomber);
    public int ChainMultiplier => Math.Clamp(Chain, 1, 8);

    /// <summary>The canyon's centre line and half width at a z: it winds, and narrows and widens.</summary>
    public static float CanyonX(float z) => 30 * MathF.Sin(z * 0.004f) + 10 * MathF.Sin(z * 0.011f + 1);
    public static float CanyonHalf(float z) => 17 + 5 * MathF.Sin(z * 0.009f + 2);
    public bool CanyonAt(float z) => Def.Ground == Ground.Canyon && z < SeaFromZ;

    /// <summary>The river through the harbour city.</summary>
    public static float RiverX(float z) => 10 * MathF.Sin(z * 0.006f);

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

    /// <summary>A searchlight's beam: a unit direction from its foot, swinging side to side and leaning toward the jet.</summary>
    public static (float X, float Y, float Z) Beam(Thing t)
    {
        var a = 0.75f * MathF.Sin(t.Age * 0.022f + t.Phase);
        float x = MathF.Sin(a), y = MathF.Cos(a), z = -0.45f;
        var n = MathF.Sqrt(x * x + y * y + z * z);
        return (x / n, y / n, z / n);
    }

    /// <summary>How high an arch's underside is at this x: highest in the middle of the canyon.</summary>
    public static float ArchUnder(Thing a, float x)
    {
        var u = Math.Clamp((x - a.X) / CanyonHalf(a.Z), -1, 1);
        return ArchLow + 5 * (1 - u * u);
    }

    private float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

    // ---------- The sortie ----------

    /// <summary>Sets up stage <paramref name="i"/> from its intro, keeping the score, jets and missiles.</summary>
    public void BeginStage(int i)
    {
        StageIndex = i;
        Stage = Stage.Intro;
        StageTick = scriptIndex = 0;
        Things.Clear();
        Bullets.Clear();
        PlayerMissiles.Clear();
        EnemyShots.Clear();
        CarrierOn = false;
        Grade = "";
        LandingBonus = LivesBonus = KillBonus = BossBonus = MedalBonus = 0;
        Medals.Clear();
        Kills = Spawned = JetsLostHere = Chain = SpottedTicks = 0;
        BossKilled = BossEscaped = false;
        Speed = Cruise;
        Alt = 18;
        Vx = Va = Bank = 0;
        Down = SpinTicks = Invuln = 0;
        DownAngle = 0;
        SeaFromZ = float.MaxValue;
        Missiles = Math.Max(Missiles, StartMissiles);
        StageScoreStart = Score;
        if (Def.Ground == Ground.Canyon) X = CanyonX(T + 4);
        sceneryIn = 30;
        cloudIn = 90;
        if (Def.Rocks || Def.Bergs)
            for (var k = 0; k < 10; k++) SpawnRock(T + 40 + k * 24);
    }

    /// <summary>After the last jet goes down: fly the stage again from its start, with the score it started with.</summary>
    public void Continue()
    {
        Score = StageScoreStart;
        Lives = StartLives;
        Missiles = StartMissiles;
        BeginStage(StageIndex);
    }

    // ---------- One tick ----------

    public void Step(FlightInput input, List<FlightEvent> ev)
    {
        Tick++;
        StageTick++;
        if (StageTick == 1 && Stage == Stage.Intro) ev.Add(new FlightEvent(Ev.StageStart, X, Alt, T, StageIndex));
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

        // The canyon's walls: grazing one throws the jet back off it, with sparks.
        if (CanyonAt(T + 3))
        {
            float c = CanyonX(T + 3), w = CanyonHalf(T + 3) - 2.5f, off = X - c;
            if (MathF.Abs(off) > w)
            {
                X = c + MathF.Sign(off) * w;
                Vx = -MathF.Sign(off) * 0.35f;
                if (Tick % 4 == 0) ev.Add(new FlightEvent(Ev.Scrape, X + MathF.Sign(off) * 1.5f, Alt - 1, T + 4, MathF.Sign(off) > 0 ? 1 : -1));
            }
        }
        Bank += (Vx * 0.55f - Bank) * 0.2f;

        if (SpinTicks > 0) SpinTicks--;
        if (RollCool > 0) RollCool--;
        if (Invuln > 0) Invuln--;
        if (SpottedTicks > 0) SpottedTicks--;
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
        // Four at once: a full volley.
        if (i >= 4)
        {
            Score += 500;
            ev.Add(new FlightEvent(Ev.Volley, X, Alt, T + 10, 500));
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
        // Scenery: sea stacks or icebergs off to the sides, and clouds while there's fighting.
        if ((Def.Rocks || Def.Bergs) && Stage is not (Stage.Deck or Stage.Done or Stage.Finale) && --sceneryIn <= 0)
        {
            SpawnRock(T + 260);
            sceneryIn = 22 + rng.Next(40);
        }
        if (Def.CloudRate > 0 && Stage is Stage.WavesA or Stage.WavesB or Stage.Boss or Stage.Tanker && --cloudIn <= 0)
        {
            Things.Add(new Thing { Kind = Kind.Cloud, X = X + R(-46, 46), Y = Math.Clamp(Alt + R(-10, 16), 9, 40), Z = T + 240, Width = R(10, 22), Variant = rng.Next(3) });
            cloudIn = (int)((100 + rng.Next(100)) / Def.CloudRate);
        }

        // Caught in a searchlight: the guns below find the range.
        if (SpottedTicks > 0 && Flying && SpottedTicks % 30 == 0)
        {
            var z = T + R(70, 100);
            var x = X + R(-12, 12);
            var ticks = (z - T) / (Speed + 0.4f);
            // Aimed by eye from the ground: close, not exact.
            EnemyShots.Add(new Shot { X = x, Y = 1, Z = z, Vz = -0.4f, Vx = (X + Vx * ticks * 0.5f + R(-2.5f, 2.5f) - x) / ticks, Vy = (Alt - 1.2f + R(-1.5f, 1.5f) - 1) / ticks, Life = (int)ticks + 20, From = "spotted" });
            ev.Add(new FlightEvent(Ev.Flak, x, 1, z));
        }

        switch (Stage)
        {
            case Stage.Intro:
                if (StageTick >= IntroTicks) NextStage(Stage.WavesA);
                break;
            case Stage.WavesA:
            case Stage.WavesB:
                var script = Stage == Stage.WavesA ? Def.WavesA : Def.WavesB;
                while (scriptIndex < script.Length && StageTick >= script[scriptIndex].At * TicksPerSecond)
                {
                    var (_, what, n, off) = script[scriptIndex++];
                    Spawn(what, n, off, Stage == Stage.WavesB, ev);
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
                if (StageTick == 1) SpawnBoss();
                var boss = Bomber;
                if (boss != null && boss.Dying < 0 && !boss.Escaping && StageTick > 300 && StageTick % 420 == 0)
                    Spawn(Def.Ground == Ground.Canyon ? "vee" : StageIndex >= 4 ? "drones" : "vee", StageIndex >= 4 ? 5 : 3, R(-12, 12), true, ev);
                if ((BossKilled || BossEscaped) && Things.All(t => !t.Hostile || t.Kind == Kind.Bomber && t.Escaping))
                {
                    if (LastStage)
                    {
                        NextStage(Stage.Finale);
                        EnemyShots.Clear();
                        Score += Award(ev);
                        ev.Add(new FlightEvent(Ev.Victory, X, Alt, T + 40));
                    }
                    else NextStage(Stage.Approach);
                }
                break;
            case Stage.Approach:
                if (StageTick == 1)
                {
                    CarrierOn = true;
                    if (Def.Ground is Ground.Canyon or Ground.City) SeaFromZ = T + 170;
                    CarrierX = X + R(-16, 16);
                    CarrierZ = T + 520;
                    Things.Add(new Thing { Kind = Kind.Rock, Variant = 9, X = CarrierX + DeckHalf + 0.6f, Y = 0, Z = CarrierZ + 40, Width = 5 });
                    EnemyShots.Clear();
                }
                Speed += (ApproachSpeed - Speed) * 0.02f;
                if (T >= CarrierZ + 4) Touchdown(ev);
                break;
            case Stage.Deck:
                var done = false;
                if (Grade == "WAVE OFF")
                {
                    Alt += Math.Clamp(14 - Alt, -0.15f, 0.15f);
                    Speed += (Cruise - Speed) * 0.03f;
                    done = StageTick > 360;
                }
                else
                {
                    Speed *= 0.93f;
                    if (Speed < 0.02f) Speed = 0;
                    Alt += (2.2f - Alt) * 0.2f;
                    X += (CarrierX - X) * 0.03f;
                    if (StageTick < 70 && StageTick % 3 == 0) ev.Add(new FlightEvent(Ev.HookSpark, X, 0.3f, T + 2));
                    done = StageTick > 480;
                }
                if (done)
                {
                    if (LastStage) Stage = Stage.Done;
                    else BeginStage(StageIndex + 1);
                }
                break;
            case Stage.Finale:
                Speed += (2.6f - Speed) * 0.01f;
                Alt += Math.Clamp(28 - Alt, -0.08f, 0.08f);
                if (StageTick > FinaleTicks) Stage = Stage.Done;
                break;
        }
    }

    /// <summary>The stage's bonuses and medals, added up once it's over.</summary>
    private int Award(List<FlightEvent> ev)
    {
        LivesBonus = Lives * 2000;
        KillBonus = KillRate * 100;
        Medals.Clear();
        if (KillRate >= 90) Medals.Add("ACE");
        if (JetsLostHere == 0) Medals.Add("UNHIT");
        if (Grade == "PERFECT") Medals.Add("LANDING");
        if (LastStage && BossKilled) Medals.Add("VICTORY");
        MedalBonus = Medals.Count * 2000;
        foreach (var m in Medals) ev.Add(new FlightEvent(Ev.Medal, X, Alt, T, Medals.IndexOf(m)));
        return LivesBonus + KillBonus + MedalBonus;
    }

    private void Touchdown(List<FlightEvent> ev)
    {
        var dx = MathF.Abs(X - CarrierX);
        Grade = dx < 1.5f ? "PERFECT" : dx < 3.2f ? "GOOD" : dx < DeckHalf - 0.3f ? "ROUGH" : "WAVE OFF";
        LandingBonus = Grade switch { "PERFECT" => 10000, "GOOD" => 5000, "ROUGH" => 2000, _ => 0 };
        Score += LandingBonus + Award(ev);
        ev.Add(new FlightEvent(Grade == "WAVE OFF" ? Ev.WaveOff : Ev.Touchdown, X, 0, T + 1, LandingBonus));
        if (Grade == "PERFECT" && Lives < MaxLives)
        {
            Lives++;
            ev.Add(new FlightEvent(Ev.ExtraJet, X, 0, T + 1));
        }
        NextStage(Stage.Deck);
    }

    private void SpawnBoss()
    {
        var bt = Def.Boss;
        var b = new Thing { Kind = Kind.Bomber, Boss = bt, X = X, BaseX = X, Z = T + 280, Hp = Def.BossHp, Hostile = true };
        (b.Width, b.Y) = bt switch
        {
            BossType.Gunship => (26f, Math.Clamp(Alt + 5, 12, 30)),
            BossType.Train => (16f, 2.2f),
            BossType.Battleship => (34f, 1.6f),
            BossType.Icebreaker => (28f, 1.6f),
            BossType.Fortress => (56f, Math.Clamp(Alt + 8, 16, 34)),
            _ => (30f, Math.Clamp(Alt + 6, 12, 30)),
        };
        if (bt == BossType.Train) b.X = b.BaseX = CanyonX(b.Z);
        Things.Add(b);
        Spawned++;
    }

    private float LaneX(float z, float off) =>
        Def.Ground == Ground.Canyon ? CanyonX(z) + Math.Clamp(off * 0.35f, -(CanyonHalf(z) - 5), CanyonHalf(z) - 5) : X + off;

    private void Spawn(string what, int n, float off, bool hard, List<FlightEvent> ev)
    {
        var fireChance = hard ? Def.FireB : Def.FireA;
        var canyon = Def.Ground == Ground.Canyon;
        switch (what)
        {
            case "vee":
            {
                var by = Math.Clamp(Alt + R(-3, 4), MinAlt + 2, MaxAlt - 2);
                for (var k = 0; k < n; k++)
                {
                    var side = k == 0 ? 0 : (k % 2 == 1 ? 1 : -1) * ((k + 1) / 2);
                    var z = T + 170 + Math.Abs(side) * 7;
                    var t = AddFighter(Kind.Fighter, X + off + side * 4.5f, by + Math.Abs(side) * 0.8f, z, -1, fireChance, R(60, 100));
                    if (canyon) Canyonise(t, off * 0.3f + side * 4);
                }
                break;
            }
            case "pass":
                for (var k = 0; k < n; k++)
                {
                    var t = AddFighter(Kind.Chaser, X + R(-12, 12), Math.Clamp(Alt + R(3, 7), MinAlt, MaxAlt + 4), T - 6 - k * 9, Cruise + 1.25f, fireChance, R(70, 110));
                    if (canyon) Canyonise(t, R(-8, 8));
                }
                break;
            case "drones":
            {
                var by = Math.Clamp(Alt + R(-2, 4), MinAlt + 2, MaxAlt - 2);
                var bx = off + R(-10, 10);
                for (var k = 0; k < n; k++)
                {
                    var t = AddFighter(Kind.Drone, X + bx, by, T + 175 + k * 11, -1.3f, fireChance * 0.4f, R(50, 80));
                    t.Width = 6;
                    t.Amp = 7;
                    t.Freq = 0.05f;
                    t.Phase = k * 0.6f;
                    if (canyon) Canyonise(t, bx * 0.3f);
                }
                break;
            }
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
                    var z = T + 175 + k * 22;
                    var x = Def.Ground == Ground.City ? RiverX(z) + R(-6, 6) : X + R(-22, 22);
                    Things.Add(new Thing { Kind = Kind.Boat, BaseX = x, X = x, Y = 0.8f, Z = z, Vz = 0.3f, Hp = 4, Width = 8, Hostile = true, FlakIn = 30 + rng.Next(40) });
                    Spawned++;
                }
                break;
            case "salvo":
                for (var k = 0; k < n; k++)
                    EnemyShots.Add(new Shot { X = X + R(-9, 9), Y = Alt + R(-2, 3), Z = T + 140 + k * 14, Vz = 0.6f, Missile = true, Life = 600 });
                break;
            case "sams":
                for (var k = 0; k < n; k++)
                {
                    var z = T + 190 + k * 32;
                    var side = k % 2 == 0 ? -1 : 1;
                    Things.Add(new Thing
                    {
                        Kind = Kind.Sam, X = CanyonX(z) + side * (CanyonHalf(z) - 1.2f), Y = LedgeY, Z = z, Hp = 2, Width = 5, Hostile = true,
                        FireAt = R(110, 150), Variant = side,
                    });
                    Spawned++;
                }
                break;
            case "arch":
            {
                var z = T + 230;
                Things.Add(new Thing { Kind = Kind.Arch, X = CanyonX(z), Z = z, Width = CanyonHalf(z) * 2 });
                ev.Add(new FlightEvent(Ev.ArchWarn, X, Alt, z));
                break;
            }
            case "lights":
                for (var k = 0; k < n; k++)
                {
                    var z = T + 150 + k * 38;
                    Things.Add(new Thing { Kind = Kind.Light, X = X + R(-26, 26), Y = 0.5f, Z = z, Hp = 1, Width = 4, Hostile = true, Phase = R(0, 6) });
                    Spawned++;
                }
                break;
            case "bergs":
                for (var k = 0; k < n; k++)
                {
                    var w = R(9, 15);
                    Things.Add(new Thing { Kind = Kind.Berg, X = X + R(-16, 16), Y = 0, Z = T + 200 + k * 28, Width = w, Variant = rng.Next(3) });
                }
                break;
        }
    }

    /// <summary>In the canyon a fighter keeps to a lane between the walls instead of a fixed x.</summary>
    private static void Canyonise(Thing t, float lane)
    {
        t.Lane = Math.Clamp(lane, -9, 9);
        t.Amp = Math.Min(t.Amp, 3);
        t.BaseX = CanyonX(t.Z) + t.Lane;
        t.X = t.BaseX;
    }

    private Thing AddFighter(Kind kind, float x, float y, float z, float vz, float fireChance, float fireAt)
    {
        var t = new Thing
        {
            Kind = kind, BaseX = x, X = x, Y = y, Z = z, Vz = vz, Amp = R(1.5f, 4), Freq = R(0.02f, 0.04f), Phase = R(0, 6),
            Width = 9, Hostile = true, FireAt = rng.NextDouble() < fireChance ? fireAt : -1, Lane = float.NaN,
        };
        Things.Add(t);
        Spawned++;
        return t;
    }

    private void SpawnRock(float z) =>
        Things.Add(new Thing
        {
            Kind = Kind.Rock, X = X + (rng.Next(2) == 0 ? -1 : 1) * R(12, 70), Y = 0, Z = z, Width = R(7, 20),
            Variant = Def.Bergs ? 5 + rng.Next(2) : rng.Next(2),
        });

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
                case Kind.Drone:
                    if (!float.IsNaN(t.Lane) && CanyonAt(t.Z)) t.BaseX = CanyonX(t.Z) + t.Lane;
                    else t.BaseX += t.Vx;
                    var wave = MathF.Sin(t.Age * t.Freq + t.Phase);
                    t.X = t.BaseX + wave * t.Amp;
                    t.Bank = MathF.Cos(t.Age * t.Freq + t.Phase) * t.Amp * t.Freq * 9 + t.Vx * 0.5f;
                    if (t.Vy != 0)
                    {
                        // Launched off a ship: climbing to the jet's height.
                        t.Y += t.Vy;
                        if (t.Y >= Alt - 1) t.Vy = 0;
                    }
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
                    var small = t.Kind == Kind.Drone;
                    if (t.Kind != Kind.Chaser && dzBefore > 0 && dz <= 0 && MathF.Abs(t.X - X) < (small ? 1.8f : 3) && MathF.Abs(t.Y - Alt) < (small ? 1.5f : 2.2f) && Vulnerable)
                    {
                        Explode(t, ev);
                        PlayerHit(ev, "ram");
                    }
                    break;
                case Kind.Boat:
                    if (Def.Ground == Ground.City) t.BaseX += (RiverX(t.Z) - t.BaseX) * 0.05f;
                    t.X = t.BaseX;
                    t.Z += t.Vz;
                    var bdz = t.Z - T;
                    if (bdz < -4) t.Dead = true;
                    if (Flying && bdz is > 35 and < 130 && --t.FlakIn <= 0)
                    {
                        t.FlakIn = 45 + rng.Next(45);
                        GroundFlak(t.X, 2, t.Z, ev, 0, "boat");
                    }
                    break;
                case Kind.Sam:
                {
                    var sdz2 = t.Z - T;
                    if (Flying && !t.Fired && sdz2 < t.FireAt && sdz2 > 40 && Stage != Stage.Intro)
                    {
                        t.Fired = true;
                        EnemyShots.Add(new Shot { X = t.X, Y = t.Y + 1, Z = t.Z - 1, Vz = 0.4f, Vx = -t.Variant * 0.15f, Missile = true, Life = 400 });
                        ev.Add(new FlightEvent(Ev.Launch, t.X, t.Y + 1, t.Z));
                    }
                    if (sdz2 < -4) t.Dead = true;
                    break;
                }
                case Kind.Light:
                {
                    var ldz = t.Z - T;
                    if (ldz < -10) { t.Dead = true; break; }
                    if (!Vulnerable || t.Dying >= 0) break;
                    var (bx, by, bz) = Beam(t);
                    float px = X - t.X, py = Alt - t.Y, pz = T + 1 - t.Z;
                    var along = px * bx + py * by + pz * bz;
                    if (along <= 0) break;
                    float qx = px - bx * along, qy = py - by * along, qz = pz - bz * along;
                    if (MathF.Sqrt(qx * qx + qy * qy + qz * qz) < 2.2f + along * 0.06f)
                    {
                        if (SpottedTicks == 0) ev.Add(new FlightEvent(Ev.Spotted, X, Alt, T));
                        SpottedTicks = Math.Max(SpottedTicks, 120);
                    }
                    break;
                }
                case Kind.Arch:
                {
                    var adz = t.Z - T;
                    if (!t.Passed && dzBefore > 0 && adz <= 0)
                    {
                        t.Passed = true;
                        if (Alt + 0.6f > ArchUnder(t, X))
                        {
                            if (Vulnerable) PlayerHit(ev, "arch");
                        }
                        else if (Flying)
                        {
                            Score += 300;
                            ev.Add(new FlightEvent(Ev.ArchPass, X, Alt + 3, T + 6, 300));
                        }
                    }
                    if (adz < -10) t.Dead = true;
                    break;
                }
                case Kind.Berg:
                {
                    var gdz = t.Z - T;
                    if (!t.Passed && dzBefore > 0 && gdz <= 0)
                    {
                        t.Passed = true;
                        if (MathF.Abs(X - t.X) < t.Width * 0.42f && Alt - 1.2f < t.Width * 0.55f && Vulnerable) PlayerHit(ev, "berg");
                    }
                    if (gdz < -6) t.Dead = true;
                    break;
                }
                case Kind.Bomber:
                    StepBoss(t, ev);
                    break;
                case Kind.Tanker:
                    var tdz = t.Z - T;
                    if (StageTick < TankerTicks - 80 && Stage == Stage.Tanker)
                    {
                        t.Vz = tdz > 22 ? Speed - 1.6f : Speed;
                        t.X += Math.Clamp(X - t.X, -0.4f, 0.4f);
                        // In the storm the tanker bucks in the turbulence.
                        var bob = StageIndex == 1 ? MathF.Sin(t.Age * 0.09f) * 1.6f : 0;
                        t.Y += Math.Clamp(Alt + 8 + bob - t.Y, -0.3f, 0.3f);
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

    /// <summary>Flak from the ground or a ship, led onto where the jet is going.</summary>
    private void GroundFlak(float x, float y, float z, List<FlightEvent> ev, float spread = 0, string from = "", float vz = -0.4f)
    {
        var ticks = Math.Max(10, (z - T) / (Speed - vz));
        float ox = spread > 0 ? R(-spread, spread) : 0, oy = spread > 0 ? R(-spread, spread) * 0.6f : 0;
        EnemyShots.Add(new Shot { X = x, Y = y, Z = z, Vz = vz, Vx = (X + Vx * ticks * 0.5f + ox - x) / ticks, Vy = (Alt - 1.2f + oy - y) / ticks, Life = (int)ticks + 20, From = from });
        ev.Add(new FlightEvent(Ev.Flak, x, y, z));
    }

    private void FireMissile(float x, float y, float z, List<FlightEvent> ev)
    {
        EnemyShots.Add(new Shot { X = x, Y = y, Z = z, Vz = 0.6f, Missile = true, Life = 400 });
        ev.Add(new FlightEvent(Ev.EnemyMissile, x, y, z));
    }

    private bool Surface(Thing b) => b.Boss is BossType.Train or BossType.Battleship or BossType.Icebreaker;

    private void StepBoss(Thing b, List<FlightEvent> ev)
    {
        var dz = b.Z - T;
        if (b.Dying >= 0)
        {
            b.Vz = Speed - 0.3f;
            b.Vy = Surface(b) ? -0.02f : -0.08f;
            b.Z += b.Vz;
            b.Y += b.Vy;
            b.Hidden = false;
            if (b.Dying % 7 == 0) ev.Add(new FlightEvent(Ev.BossBlast, b.X + R(-b.Width * 0.4f, b.Width * 0.4f), b.Y + R(-2, 2), b.Z));
            if (--b.Dying <= 0)
            {
                b.Dead = true;
                BossKilled = true;
                Kills++;
                BossBonus = 5000 + StageIndex * 1000;
                Score += BossBonus;
                ev.Add(new FlightEvent(Ev.BossDown, b.X, b.Y, b.Z, (int)b.Boss));
            }
            return;
        }
        if (!b.Escaping && b.Age > BossTicks)
        {
            b.Escaping = true;
            BossEscaped = true;
            b.Locked = false;
            b.Hidden = false;
            ev.Add(new FlightEvent(Ev.BossEscaped, b.X, b.Y, b.Z));
        }
        if (b.Escaping)
        {
            b.Vz = Speed + 2.5f;
            if (!Surface(b)) b.Y += 0.25f;
            b.Z += b.Vz;
            if (dz > 400) b.Dead = true;
            return;
        }

        var hold = b.Boss == BossType.Fortress ? 75 : Surface(b) ? 64 : 58;
        b.Vz = dz > hold ? Speed - 1.6f : Speed;
        b.Z += b.Vz;
        var oldX = b.X;
        switch (b.Boss)
        {
            case BossType.Train:
                // Runs the canyon floor, swaying from rail to rail.
                b.X = CanyonX(b.Z) + MathF.Sin(b.Age * 0.02f) * 5;
                break;
            case BossType.Battleship:
            case BossType.Icebreaker:
                b.BaseX += Math.Clamp(X - b.BaseX, -0.04f, 0.04f);
                b.X = b.BaseX + MathF.Sin(b.Age * 0.008f) * 10;
                break;
            default:
                b.BaseX += Math.Clamp(X - b.BaseX, -0.05f, 0.05f);
                b.X = b.BaseX + MathF.Sin(b.Age * 0.011f) * (b.Boss == BossType.Fortress ? 8 : 14);
                var target = b.Boss == BossType.Fortress ? Math.Clamp(Alt + 8 + MathF.Sin(b.Age * 0.015f) * 2, 16, 36) : Math.Clamp(Alt + 5 + MathF.Sin(b.Age * 0.02f) * 3, 12, 32);
                b.Y += Math.Clamp(target - b.Y, -0.06f, 0.06f);
                break;
        }
        b.Bank = (b.X - oldX) * 1.5f;

        // The gunship ducks into the cloud wall now and then: no locks, no hits, until it comes out.
        if (b.Boss == BossType.Gunship)
        {
            var was = b.Hidden;
            b.Hidden = b.Age % 420 > 280;
            if (b.Hidden && !was) { b.Locked = false; b.Lock = 0; }
        }

        if (!Flying || dz > 110 || b.Hidden) return;
        var age = b.Age;
        var hard = b.Hp < Def.BossHp / 2;
        switch (b.Boss)
        {
            case BossType.Bomber:
                if (dz < 90 && age % 140 == 0)
                    foreach (var ox in new[] { -8f, 0, 8f }) FireMissile(b.X + ox, b.Y - 1, b.Z - 2, ev);
                break;
            case BossType.Gunship:
                if (age % 70 == 0)
                    for (var k = 0; k < 3; k++) GroundFlak(b.X + (k - 1) * 6, b.Y - 1, b.Z - 2, ev, 0, "boss", 0.6f);
                if (age % 210 == 100)
                    foreach (var ox in new[] { -6f, 6f }) FireMissile(b.X + ox, b.Y - 1, b.Z - 2, ev);
                break;
            case BossType.Train:
                if (age % 60 == 0) GroundFlak(b.X, b.Y + 2, b.Z - 4, ev, 0, "boss", 0.6f);
                if (age % 200 == 120) FireMissile(b.X, b.Y + 3, b.Z - 4, ev);
                break;
            case BossType.Battleship:
                if (age % (hard ? 40 : 55) == 0)
                    foreach (var ox in new[] { -11f, 11f }) GroundFlak(b.X + ox, b.Y + 2, b.Z, ev, 2f, "boss", 0.6f);
                if (age % 220 == 110)
                    foreach (var ox in new[] { -4f, 4f }) FireMissile(b.X + ox, b.Y + 3, b.Z - 2, ev);
                break;
            case BossType.Icebreaker:
                if (age % 60 == 0) GroundFlak(b.X, b.Y + 2, b.Z, ev, 0, "boss", 0.6f);
                if (age % 240 == 60)
                    for (var k = 0; k < 2; k++)
                    {
                        // Drones off the deck: they climb to the jet's height as they come.
                        var d = AddFighter(Kind.Drone, b.X + (k == 0 ? -6 : 6), b.Y + 2, b.Z - 3, -1.2f, 0.4f, R(40, 70));
                        d.Width = 6;
                        d.Amp = 5;
                        d.Freq = 0.05f;
                        d.Vy = 0.35f;
                        ev.Add(new FlightEvent(Ev.Launch, d.X, d.Y, d.Z));
                    }
                break;
            case BossType.Fortress:
                if (age % (hard ? 150 : 190) == 0)
                    foreach (var ox in new[] { -18f, 0, 18f }) FireMissile(b.X + ox, b.Y - 2, b.Z - 2, ev);
                if (age % 90 == 25)
                    foreach (var ox in new[] { -14f, 14f }) GroundFlak(b.X + ox, b.Y - 2, b.Z - 2, ev, 3f, "boss", 0.6f);
                break;
        }
    }

    // ---------- Shots ----------

    private bool Vulnerable => Down == 0 && Invuln == 0 && Stage is Stage.WavesA or Stage.WavesB or Stage.Boss or Stage.Tanker;

    private static (float W, float H) Box(Thing t) => t.Kind switch
    {
        Kind.Boat => (3.8f, 2.2f),
        Kind.Sam => (3f, 2.5f),
        Kind.Light => (2.5f, 2f),
        Kind.Drone => (3f, 2.2f),
        Kind.Bomber => t.Boss switch
        {
            BossType.Gunship => (11, 3.5f),
            BossType.Train => (7, 3),
            BossType.Battleship => (15, 3.5f),
            BossType.Icebreaker => (12, 3.5f),
            BossType.Fortress => (25, 5),
            _ => (13, 3.5f),
        },
        _ => (3.8f, 2.6f),
    };

    private static bool Shootable(Thing t) => t.Hostile && !t.Dead && t.Dying < 0 && !t.Escaping && !t.Hidden;

    private void StepShots(List<FlightEvent> ev)
    {
        foreach (var b in Bullets)
        {
            b.Z += b.Vz;
            b.Life--;
            foreach (var t in Things)
            {
                if (!Shootable(t)) continue;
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
            // Rounds that hit the canyon's walls just spark.
            if (b.Life > 0 && CanyonAt(b.Z) && MathF.Abs(b.X - CanyonX(b.Z)) > CanyonHalf(b.Z)) b.Life = 0;
        }
        Bullets.RemoveAll(b => b.Life <= 0);

        foreach (var m in PlayerMissiles)
        {
            m.Life--;
            var t = m.Target;
            if (t != null && !Shootable(t)) m.Target = t = null;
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
                    if (!Shootable(o)) continue;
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
        var homing = Def.Homing;
        foreach (var s in EnemyShots)
        {
            if (s.Life <= 0) continue;
            s.Life--;
            var dz = s.Z - T;
            if (s.Missile)
            {
                // Homes hard from far off, then can't turn tight: a late swerve or a roll beats it.
                var turn = (dz > 30 ? 0.3f : 0.08f) * homing;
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
                if (near && Vulnerable && !(s.Missile && SpinTicks > 0)) PlayerHit(ev, (s.Missile ? "missile" : "flak") + (s.From != "" ? "-" + s.From : ""));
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
        Chain = Tick - lastKillTick <= ChainTicks ? Chain + 1 : 1;
        lastKillTick = Tick;
        var ground = t.Kind is Kind.Boat or Kind.Sam or Kind.Light;
        var points = (t.Kind switch { Kind.Boat => 200, Kind.Sam => 250, Kind.Light => 150, Kind.Drone => 80, _ => 100 }) * ChainMultiplier;
        Score += points;
        ev.Add(new FlightEvent(ground ? Ev.BoatKill : Ev.Kill, t.X, t.Y, t.Z, points));
        if (Chain >= 2) ev.Add(new FlightEvent(Ev.Chain, t.X, t.Y, t.Z, ChainMultiplier));
    }

    /// <summary>What downed the last jet, for the sim's tuning.</summary>
    public string LastHitBy = "";

    private void PlayerHit(List<FlightEvent> ev, string by = "")
    {
        if (!Vulnerable) return;
        LastHitBy = by;
        Lives--;
        JetsLostHere++;
        Chain = 0;
        Down = DownTicks;
        SpinTicks = 0;
        SpottedTicks = 0;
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
            if (!Shootable(t) || !Project(t.X, t.Y, t.Z, out var sx, out var sy, out var dz) || dz < 12 || dz > 140)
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
