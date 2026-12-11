namespace Lifeline.Bits;

public enum PrisonerState { Wait, Run, Home }

public sealed class Prisoner
{
    public float X;
    public PrisonerState State;
    public int Age;
    public bool Gone;
}

public sealed class Hut
{
    public float X;
    public int Hp = 3, Burn;
    public bool Open;
}

public sealed class Tank
{
    public float X;
    public float Min, Max;
    public int Dir = 1, Hp = 2, Cooldown;
    public bool Alive => Hp > 0;
}

public sealed class Jet
{
    public float X, Y, Vx;
    public bool Alive = true, Fired;
}

public sealed class Bullet
{
    public float X, Y, Vx, Vy;
    public int Life;
}

/// <summary>A tank shell (falls in an arc) or a jet's missile (flies straight).</summary>
public sealed class Shell
{
    public float X, Y, Vx, Vy;
    public bool Missile, Done;
}

public enum Ev { Boom, BigBoom, Spark, Muzzle, TankFire, HutOpen, Rescued, Lost, Boarded, Hit, Crash, Respawn, Repaired, JetIn, MissileFired, GameOver, AllHome }

public readonly record struct NightEvent(Ev Kind, float X, float Y);

public struct NightInput
{
    /// <summary>Stick: right is +1, down is +1 (screen direction).</summary>
    public int Dx, Dy;
    /// <summary>Fire and Ladder are held; Turn is a tap.</summary>
    public bool Fire, Turn, Ladder;
}

/// <summary>
/// One night of Lifeline, a tick at a time (60 a second), with no drawing. The world is a strip
/// <see cref="World"/> pixels wide; screen y grows downward and the ground is at <see cref="Ground"/>.
/// The base and its pad are at the left, the prison camps to the right. Shoot a hut open, land near
/// the prisoners (or hover low with the ladder down) to take them aboard, and land on the pad to bring
/// them home. Tanks lob shells; once the alarm is up, jets sweep through at the helicopter's height.
/// </summary>
public sealed class Night
{
    public const int TicksPerSecond = 60;
    public const int World = 960, PadLeft = 6, PadRight = 34, HangarX = 9, Seats = 8, StartLives = 3, MaxHp = 3;
    public const int IntroTicks = 260, DeadTicks = 110;
    public const float MaxVx = 1.3f, StartX = 20, StartY = 47;
    public static readonly int[] HutXs = { 300, 560, 840 };
    public const int PrisonersPerHut = 8;
    public static int Total => HutXs.Length * PrisonersPerHut;

    private readonly Random rng;

    public Night(int seed)
    {
        rng = new Random(seed);
        foreach (var x in HutXs) Huts.Add(new Hut { X = x });
        Tanks.Add(new Tank { X = 380, Min = 330, Max = 520, Dir = 1, Cooldown = 90 });
        Tanks.Add(new Tank { X = 720, Min = 600, Max = 800, Dir = -1, Cooldown = 150 });
        Tanks.Add(new Tank { X = 900, Min = 870, Max = 940, Dir = 1, Cooldown = 60 });
    }

    // The helicopter.
    public float X = StartX, Y = StartY, Vx, Vy;
    public int Face = 1, Hp = MaxHp, Lives = StartLives, Carry, Dead;
    public bool Landed = true, Ladder;

    // The night.
    public int Tick, Rescued, Lost, Score, JetIn = 360, TanksDowned, JetsDowned, TankShots, NoLossBonus, LivesBonus;
    public bool Alarm, Won, Over;
    /// <summary>How the lost prisoners were lost, for tuning.</summary>
    public readonly Dictionary<string, int> LostTo = new(), HitBy = new();
    public readonly List<Hut> Huts = new();
    public readonly List<Prisoner> Prisoners = new();
    public readonly List<Tank> Tanks = new();
    public readonly List<Jet> Jets = new();
    public readonly List<Bullet> Bullets = new();
    public readonly List<Shell> Shells = new();

    public bool Flying => Dead == 0 && !Over;
    public bool OnPad => Landed && X > PadLeft && X < PadRight;

    /// <summary>Low and slow enough for the ladder (shown on the Blue button).</summary>
    public bool CanLadder => Flying && !Landed && Y > Ground(X) - 17 && MathF.Abs(Vx) < 0.6f;

    /// <summary>A jet is on its way in (all the buttons strobe).</summary>
    public bool JetInbound => Flying && Jets.Any(j => j.Alive && MathF.Abs(j.X - X) < 70 && MathF.Sign(X - j.X) == MathF.Sign(j.Vx));

    /// <summary>Prisoners are waiting behind the way the helicopter faces (Green flashes: turn round).</summary>
    public bool WaitingBehind => Flying && Prisoners.Any(p => p.State == PrisonerState.Wait && MathF.Sign(p.X - X) == -Face && MathF.Abs(p.X - X) < 40);

    public static int Ground(float x)
    {
        if (x < 40) return 50;
        return Math.Clamp((int)MathF.Round(50 + 2 * MathF.Sin(x / 23) + 1.5f * MathF.Sin(x / 9 + 1)), 46, 53);
    }

    // ---------- One tick ----------

    public void Step(NightInput input, List<NightEvent> ev)
    {
        Tick++;
        if (Over) return;
        if (Dead > 0) StepDead(ev);
        else StepHelicopter(input, ev);
        StepPrisoners(ev);
        foreach (var h in Huts) if (h.Burn > 0) h.Burn--;
        StepBullets(ev);
        StepTanks(ev);
        StepJets(ev);
        StepShells(ev);
        if (!Over && Rescued + Lost >= Total && Carry == 0 && Prisoners.Count == 0 && Dead == 0) Win(ev);
    }

    private void StepDead(List<NightEvent> ev)
    {
        if (--Dead > 0) return;
        if (Lives > 0)
        {
            X = StartX;
            Y = StartY;
            Vx = Vy = 0;
            Hp = MaxHp;
            Landed = true;
            Face = 1;
            ev.Add(new NightEvent(Ev.Respawn, X, Y));
        }
        else
        {
            Over = true;
            ev.Add(new NightEvent(Ev.GameOver, X, Y));
        }
    }

    private void StepHelicopter(NightInput input, List<NightEvent> ev)
    {
        // While the guns fire, stick down aims low instead of descending.
        var aimLow = input.Fire && input.Dy > 0;
        var climb = aimLow ? 0 : input.Dy;
        Vx = Math.Clamp((Vx + input.Dx * 0.07f) * 0.965f, -MaxVx, MaxVx);
        Vy = Math.Clamp((Vy + climb * 0.07f) * 0.9f, -1, 1);
        if (climb == 0 && !Landed && !aimLow) Vy += 0.006f;
        X = Math.Clamp(X + Vx, 4, World - 4);
        Y = MathF.Max(9, Y + Vy);
        var g = Ground(X);
        if (Y >= g - 3)
        {
            Y = g - 3;
            if (!Landed)
            {
                if (MathF.Abs(Vx) > 1) Damage(1, ev, "landing");
                foreach (var p in Prisoners)
                    if (p.State != PrisonerState.Home && !p.Gone && MathF.Abs(p.X - X) < 4) LosePrisoner(p, ev, "landed on");
                Landed = true;
            }
            Vx *= 0.8f;
            Vy = 0;
        }
        else Landed = false;

        if (input.Turn) Face = -Face;
        Ladder = input.Ladder && CanLadder;

        if (input.Fire && Tick % 8 == 0)
        {
            Bullets.Add(new Bullet { X = X + Face * 5, Y = Y + 1, Vx = Face * 2.4f + Vx, Vy = aimLow ? 0.8f : 0.08f, Life = 45 });
            ev.Add(new NightEvent(Ev.Muzzle, X + Face * 6, Y + 1));
        }

        if (OnPad && Hp < MaxHp && Tick % 90 == 0)
        {
            Hp++;
            ev.Add(new NightEvent(Ev.Repaired, X, Y));
        }
        if (OnPad && Carry > 0 && Tick % 10 == 0)
        {
            Carry--;
            Prisoners.Add(new Prisoner { X = X, State = PrisonerState.Home });
        }
    }

    private void StepPrisoners(List<NightEvent> ev)
    {
        foreach (var p in Prisoners)
        {
            if (p.Gone) continue;
            p.Age++;
            var near = Dead == 0 && (Landed && MathF.Abs(p.X - X) < 22 || Ladder && MathF.Abs(p.X - X) < 9);
            switch (p.State)
            {
                case PrisonerState.Wait:
                    if (near && Carry < Seats) p.State = PrisonerState.Run;
                    // A helicopter coming down right overhead: step out from under it.
                    else if (Dead == 0 && !Landed && !Ladder && MathF.Abs(p.X - X) < 6 && Y > Ground(p.X) - 14)
                        p.X += (p.X < X ? -1 : 1) * 0.35f;
                    break;
                case PrisonerState.Run:
                    if (!near || Carry >= Seats)
                    {
                        p.State = PrisonerState.Wait;
                        break;
                    }
                    p.X += MathF.Sign(X - p.X) * 0.4f;
                    if (MathF.Abs(p.X - X) < 1.5f)
                    {
                        p.Gone = true;
                        Carry++;
                        ev.Add(new NightEvent(Ev.Boarded, p.X, Ground(p.X) - 2));
                    }
                    break;
                case PrisonerState.Home:
                    p.X -= 0.5f;
                    if (p.X <= HangarX)
                    {
                        p.Gone = true;
                        Rescued++;
                        Score += 100;
                        ev.Add(new NightEvent(Ev.Rescued, HangarX, Ground(HangarX) - 4));
                    }
                    break;
            }
            if (p.State != PrisonerState.Home && !p.Gone)
                foreach (var t in Tanks)
                    if (t.Alive && MathF.Abs(t.X - p.X) < 3) LosePrisoner(p, ev, "tank");
        }
        Prisoners.RemoveAll(p => p.Gone);
    }

    private void LosePrisoner(Prisoner p, List<NightEvent> ev, string cause)
    {
        if (p.Gone) return;
        p.Gone = true;
        Lost++;
        LostTo[cause] = LostTo.GetValueOrDefault(cause) + 1;
        ev.Add(new NightEvent(Ev.Lost, p.X, Ground(p.X) - 1));
    }

    private void StepBullets(List<NightEvent> ev)
    {
        foreach (var b in Bullets)
        {
            b.X += b.Vx;
            b.Y += b.Vy;
            b.Life--;
            var gb = Ground(b.X);
            if (b.Y >= gb)
            {
                b.Life = 0;
                ev.Add(new NightEvent(Ev.Spark, b.X, gb - 1));
                foreach (var p in Prisoners)
                    if (p.State != PrisonerState.Home && MathF.Abs(p.X - b.X) < 1.2f) LosePrisoner(p, ev, "guns");
            }
            foreach (var h in Huts)
            {
                if (h.Open || b.Life <= 0 || MathF.Abs(b.X - h.X) >= 4 || b.Y <= Ground(h.X) - 7) continue;
                b.Life = 0;
                h.Hp--;
                ev.Add(new NightEvent(Ev.Boom, b.X, b.Y));
                if (h.Hp > 0) continue;
                h.Open = true;
                h.Burn = 900;
                Alarm = true;
                ev.Add(new NightEvent(Ev.HutOpen, h.X, Ground(h.X) - 3));
                for (var i = 0; i < PrisonersPerHut; i++)
                    Prisoners.Add(new Prisoner { X = h.X + (i - 3.5f) * 2.2f, State = PrisonerState.Wait, Age = i * 7 });
            }
            foreach (var t in Tanks)
            {
                if (!t.Alive || b.Life <= 0 || MathF.Abs(b.X - t.X) >= 4 || b.Y <= Ground(t.X) - 5) continue;
                b.Life = 0;
                t.Hp--;
                ev.Add(new NightEvent(Ev.Boom, b.X, b.Y));
                if (t.Alive) continue;
                TanksDowned++;
                Score += 200;
                ev.Add(new NightEvent(Ev.BigBoom, t.X, Ground(t.X) - 2));
            }
            foreach (var j in Jets)
            {
                if (!j.Alive || b.Life <= 0 || MathF.Abs(b.X - j.X) >= 4 || MathF.Abs(b.Y - j.Y) >= 2) continue;
                b.Life = 0;
                j.Alive = false;
                JetsDowned++;
                Score += 300;
                ev.Add(new NightEvent(Ev.BigBoom, j.X, j.Y));
            }
        }
        Bullets.RemoveAll(b => b.Life <= 0 || MathF.Abs(b.X - X) > 80);
    }

    private void StepTanks(List<NightEvent> ev)
    {
        foreach (var t in Tanks)
        {
            if (!t.Alive) continue;
            t.X += t.Dir * 0.15f;
            if (t.X < t.Min && t.Dir < 0 || t.X > t.Max && t.Dir > 0) t.Dir = -t.Dir;
            if (!Alarm || --t.Cooldown > 0 || Dead > 0 || MathF.Abs(X - t.X) >= 52) continue;
            // A mortar: lobbed high, to come down where the helicopter is now (give or take) about a second later.
            // It only hits on the way down, so a helicopter that keeps moving is safe.
            var flight = 50 + (int)(MathF.Abs(X - t.X) * 0.4f);
            const float gravity = 0.04f;
            var y0 = Ground(t.X) - 4;
            var aimX = X + (float)(rng.NextDouble() * 20 - 10);
            Shells.Add(new Shell { X = t.X, Y = y0, Vx = (aimX - t.X) / flight, Vy = (Y - y0 - 0.5f * gravity * flight * flight) / flight });
            t.Cooldown = 110 + rng.Next(80);
            TankShots++;
            ev.Add(new NightEvent(Ev.TankFire, t.X, y0));
        }
    }

    private void StepJets(List<NightEvent> ev)
    {
        if (Alarm && Dead == 0 && --JetIn <= 0)
        {
            var side = rng.Next(2) == 0 ? -1 : 1;
            Jets.Add(new Jet { X = X + side * 60, Y = Math.Clamp(Y - 3, 12, 40), Vx = -side * 2.2f });
            JetIn = 720 + rng.Next(420);
            ev.Add(new NightEvent(Ev.JetIn, X + side * 40, Math.Clamp(Y - 3, 12, 40)));
        }
        foreach (var j in Jets)
        {
            j.X += j.Vx;
            if (j.Alive && !j.Fired && Dead == 0 && MathF.Abs(j.X - X) < 34 && MathF.Sign(X - j.X) == MathF.Sign(j.Vx))
            {
                j.Fired = true;
                Shells.Add(new Shell { X = j.X, Y = j.Y + 1, Vx = j.Vx * 1.3f, Vy = (Y - j.Y) / 22, Missile = true });
                ev.Add(new NightEvent(Ev.MissileFired, j.X, j.Y));
            }
        }
        Jets.RemoveAll(j => !j.Alive || MathF.Abs(j.X - X) > 100);
    }

    private void StepShells(List<NightEvent> ev)
    {
        foreach (var s in Shells)
        {
            if (!s.Missile) s.Vy += 0.04f;
            s.X += s.Vx;
            s.Y += s.Vy;
            if (Dead == 0 && (s.Missile || s.Vy > 0) && MathF.Abs(s.X - X) < 4 && MathF.Abs(s.Y - Y) < (s.Missile ? 2 : 2.5f))
            {
                s.Done = true;
                Damage(1, ev, s.Missile ? "missile" : "shell");
                continue;
            }
            var g = Ground(s.X);
            if (s.Y < g) continue;
            s.Done = true;
            ev.Add(new NightEvent(Ev.Boom, s.X, g - 1));
            if (!s.Missile)
                foreach (var p in Prisoners)
                    if (p.State != PrisonerState.Home && MathF.Abs(p.X - s.X) < 3) LosePrisoner(p, ev, "shell");
        }
        Shells.RemoveAll(s => s.Done || MathF.Abs(s.X - X) > 90);
        Prisoners.RemoveAll(p => p.Gone);
    }

    private void Damage(int amount, List<NightEvent> ev, string cause)
    {
        if (Dead > 0) return;
        HitBy[cause] = HitBy.GetValueOrDefault(cause) + 1;
        Hp -= amount;
        ev.Add(new NightEvent(Ev.Hit, X, Y));
        if (Hp > 0) return;
        Lost += Carry;
        if (Carry > 0) LostTo["crash"] = LostTo.GetValueOrDefault("crash") + Carry;
        for (var i = 0; i < Carry; i++) ev.Add(new NightEvent(Ev.Lost, X, Y));
        Carry = 0;
        Dead = DeadTicks;
        Lives--;
        Landed = false;
        Ladder = false;
        ev.Add(new NightEvent(Ev.Crash, X, Y));
    }

    private void Win(List<NightEvent> ev)
    {
        Won = true;
        Over = true;
        NoLossBonus = Lost == 0 ? 2000 : 0;
        LivesBonus = Lives * 1000;
        Score += NoLossBonus + LivesBonus;
        ev.Add(new NightEvent(Ev.AllHome, X, Y));
    }
}
