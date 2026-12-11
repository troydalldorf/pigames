namespace Counterfire.Bits;

public enum Mode { Waves, Cpu, Versus }

public enum Phase { Intro, Play, Between, Tally, Over }

public enum Power { None, Split, Flak, Rebuild }

public enum EvKind
{
    Launch, Dry, Burst, CityHit, SiloHit, Ground, Chain, Kill, DroneDown, PowerUp, FlakFired, SplitFired,
    RoundStart, RoundWon, RoundDraw, MatchWon, SuddenDeath, WaveStart, WaveClear, BonusCity, GameOver, BomberDown,
}

/// <summary>Something that happened this tick, for the view and the button lights. N carries a count or a power.</summary>
public readonly record struct Ev(EvKind Kind, float X, float Y, int Side, int N = 0);

/// <summary>One player's controls for a tick. Fire is by screen silo (0 left, 1 centre, 2 right as seen from the bottom).</summary>
public sealed class PlayerInput
{
    public int Dx, Dy;
    public readonly bool[] Fire = new bool[3];

    public void ClearTaps() => Array.Clear(Fire);
}

public sealed class Silo
{
    public int Ammo, Down, Reload;
}

public sealed class Side
{
    public int S;
    public readonly bool[] City = new bool[4];
    public readonly int[] LostAt = new int[4];
    public readonly Silo[] Silos = { new(), new(), new() };
    public float Cx, Cy;
    public int Held;
    public bool SplitArmed, FlakArmed, RebuildUsed;
    public int Wins;
    public int CitiesAtSudden;

    public int Cities => City.Count(c => c);
    public int Ammo => Silos.Sum(s => s.Down > 0 ? 0 : s.Ammo);
    public Power Armed => SplitArmed ? Power.Split : FlakArmed ? Power.Flak : Power.None;
}

public sealed class Missile
{
    public int Side;
    public bool Strike;
    public float X0, Y0, X, Y, Tx, Ty, Vx, Vy;
    /// <summary>The structure it's aimed at (0-6, silos and cities left to right), or -1.</summary>
    public int Target = -1;
    /// <summary>Splits into three when it reaches this row (NaN: never).</summary>
    public float SplitY = float.NaN;
    public bool Dead;
    /// <summary>Where the view last left a trail point.</summary>
    public float Lx, Ly;
}

/// <summary>Everything one interceptor set off, so chains can be counted.</summary>
public sealed class Chain
{
    public int N;
    public float X, Y;
    public int Side;
}

public sealed class Blast
{
    public float X, Y, Max;
    public int Side, Age;
    public Chain Root = new();
    public bool Ground;

    public const int Life = 69, HotFor = 51;

    public bool Started => Age >= 0;
    public bool Hot => Age is >= 0 and <= HotFor;

    public float Radius
    {
        get
        {
            if (Age < 0) return 0;
            var t = Age / 60f;
            return t < 0.3f ? 1 + t / 0.3f * (Max - 1) : Max * (1 - Math.Max(0, t - 0.7f) * 0.6f);
        }
    }
}

public sealed class Drone
{
    public float X, Vx;
}

public sealed class Bomber
{
    public float X, Y, Vx;
    public int DropIn;
    public bool Dead;
}

/// <summary>
/// The rules of Counterfire. Each player guards four cities and three silos along their own edge:
/// side 0 at the bottom, side 1 at the top. A crosshair fired on your own side of the midline sends a
/// fast interceptor that bursts there; fired past the midline it sends a slow strike at the enemy
/// structure nearest the crosshair's column. Any burst blows up any strike inside it, so bursts chain.
///
/// Waves mode is pure defence from the bottom: strikes, splitters and bombers come in from the top.
/// Fixed ticks, 60 a second, all randomness from one seeded Random, so a seed replays exactly.
/// </summary>
public sealed class Duel
{
    public const int TicksPerSecond = 60;
    public const float StrikePxPerSec = 10, InterceptorPxPerSec = 48;
    public const int AmmoDuel = 8, AmmoWaves = 10, ReloadTicks = 120, SiloDownTicks = 480;
    public const int RoundTicks = 120 * TicksPerSecond, DroneEvery = 20 * TicksPerSecond, IntroTicks = 108, BetweenTicks = 220, TallyTicks = 180;
    public const float CursorSlow = 24, CursorFast = 72;
    public const int CursorRampTicks = 24;
    public const float MidY = 31.5f, DroneSpeed = 13;

    public static readonly int[] SiloX = { 5, 32, 58 };
    public static readonly int[] CityX = { 14, 22, 41, 49 };

    /// <summary>Structures left to right: silo, city, city, silo, city, city, silo.</summary>
    public static readonly float[] StructX = { 5, 16.5f, 24.5f, 32, 43.5f, 51.5f, 58 };

    public static bool IsCity(int i) => i is 1 or 2 or 4 or 5;
    public static int CityOf(int i) => i switch { 1 => 0, 2 => 1, 4 => 2, 5 => 3, _ => -1 };
    public static int SiloOf(int i) => i switch { 0 => 0, 3 => 1, 6 => 2, _ => -1 };
    public static int StructOfCity(int c) => c switch { 0 => 1, 1 => 2, 2 => 4, _ => 5 };

    /// <summary>The ground row a side's buildings stand on, and which way is up for them.</summary>
    public static int Base(int s) => s == 1 ? 3 : 60;
    public static int Up(int s) => s == 1 ? 1 : -1;
    public static float Yk(int s, float k) => Base(s) + Up(s) * k;
    public static bool Mine(int s, float y) => s == 1 ? y < MidY : y > MidY;

    public readonly Mode Mode;
    public readonly Random R;
    public readonly Side[] Sides = { new() { S = 0 }, new() { S = 1 } };
    public readonly List<Missile> Missiles = new();
    public readonly List<Blast> Blasts = new();
    public readonly List<Bomber> Bombers = new();
    public Drone? Drone;

    public int Tick, PhaseTick, Round = 1, Wave, Score;
    public Phase Phase = Phase.Intro;
    public int RoundLeft = RoundTicks;
    public bool Sudden;
    public int SuddenTicks;
    public int Winner = -1, RoundWinner = -1;
    public int Chains, BestChain, Intercepts, CitiesLost;

    private int droneIn = DroneEvery, toSpawn, spawnIn, nextBonusCity = 10000;

    public Duel(Mode mode, int seed)
    {
        Mode = mode;
        R = new Random(seed);
        if (mode == Mode.Waves) StartWave(null);
        else StartRound(null);
    }

    public bool Duelling => Mode != Mode.Waves;
    public bool Over => Phase == Phase.Over;

    /// <summary>Whether a side has buildings on the board (the top side doesn't in Waves).</summary>
    public bool Present(int s) => s == 0 || Duelling;

    /// <summary>Whether a burst fired by this side may go off at this row.</summary>
    public bool CanBurst(int s, float y) => Mode == Mode.Waves || Mine(s, y);

    /// <summary>Strikes speed up through sudden death (1.5 px/s every 10 s), so it can't last for ever.</summary>
    public float StrikeSpeed => (Mode == Mode.Waves ? Math.Min(14f, 5f + Wave * 0.6f) : Math.Min(24f, StrikePxPerSec + SuddenTicks / 600f * 1.5f)) / TicksPerSecond;
    public const float InterceptorSpeed = InterceptorPxPerSec / TicksPerSecond;

    public bool Firing => Phase == Phase.Play;

    // ---------- Rounds and waves ----------

    private void ResetSide(Side sd, int ammo)
    {
        Array.Fill(sd.City, Present(sd.S));
        Array.Clear(sd.LostAt);
        foreach (var q in sd.Silos) { q.Ammo = Present(sd.S) ? ammo : 0; q.Down = 0; q.Reload = 0; }
        sd.Cx = 32;
        sd.Cy = sd.S == 1 ? 20 : 44;
        sd.Held = 0;
        sd.SplitArmed = sd.FlakArmed = sd.RebuildUsed = false;
    }

    private void StartRound(List<Ev>? ev)
    {
        foreach (var sd in Sides) ResetSide(sd, AmmoDuel);
        Missiles.Clear();
        Bombers.Clear();
        Drone = null;
        droneIn = DroneEvery;
        RoundLeft = RoundTicks;
        Sudden = false;
        SuddenTicks = 0;
        RoundWinner = -1;
        Phase = Phase.Intro;
        PhaseTick = 0;
        ev?.Add(new Ev(EvKind.RoundStart, 32, MidY, -1, Round));
    }

    private void StartWave(List<Ev>? ev)
    {
        Wave++;
        var sd = Sides[0];
        if (Wave == 1) ResetSide(sd, AmmoWaves);
        foreach (var q in sd.Silos) { q.Ammo = AmmoWaves; q.Down = 0; }
        ResetSide(Sides[1], 0);
        Missiles.Clear();
        toSpawn = Math.Min(34, 6 + Wave * 2);
        spawnIn = 50;
        Phase = Phase.Intro;
        PhaseTick = 0;
        ev?.Add(new Ev(EvKind.WaveStart, 32, MidY, 0, Wave));
    }

    // ---------- The tick ----------

    public void Step(PlayerInput[] inputs, List<Ev> ev)
    {
        Tick++;
        PhaseTick++;

        if (Phase is Phase.Intro or Phase.Play)
            for (var s = 0; s < 2; s++)
                if (Present(s)) MoveCursor(Sides[s], inputs[s]);

        if (Phase == Phase.Intro && PhaseTick >= IntroTicks) { Phase = Phase.Play; PhaseTick = 0; }

        if (Phase == Phase.Play)
        {
            for (var s = 0; s < 2; s++)
            {
                if (!Present(s)) continue;
                for (var i = 0; i < 3; i++) if (inputs[s].Fire[i]) Fire(s, i, ev);
                if (Duelling) Reload(Sides[s]);
            }
            if (Duelling) DroneStep(ev);
            else SpawnStep(ev);
            FlakStep(ev);
        }

        MoveMissiles(ev);
        BombersStep(ev);
        BlastStep(ev);

        switch (Phase)
        {
            case Phase.Play when Duelling: RoundRules(ev); break;
            case Phase.Play: WaveRules(ev); break;
            case Phase.Between when PhaseTick >= BetweenTicks:
                Round++;
                StartRound(ev);
                break;
            case Phase.Tally when PhaseTick >= TallyTicks:
                StartWave(ev);
                break;
        }
    }

    private void MoveCursor(Side sd, PlayerInput inp)
    {
        if (inp.Dx == 0 && inp.Dy == 0) { sd.Held = 0; return; }
        sd.Held++;
        var k = Math.Min(1f, sd.Held / (float)CursorRampTicks);
        var v = (CursorSlow + (CursorFast - CursorSlow) * k) / TicksPerSecond;
        if (inp.Dx != 0 && inp.Dy != 0) v *= 0.8f;
        sd.Cx = Math.Clamp(sd.Cx + inp.Dx * v, 0, 63);
        sd.Cy = Math.Clamp(sd.Cy + inp.Dy * v, Duelling ? 2 : 4, Duelling ? 61 : 55);
    }

    /// <summary>The enemy structure a strike fired now would go for: the one nearest the crosshair's column.</summary>
    public static int StrikeTarget(float cx)
    {
        var best = 0;
        for (var i = 1; i < 7; i++) if (Math.Abs(StructX[i] - cx) < Math.Abs(StructX[best] - cx)) best = i;
        return best;
    }

    public bool Fire(int s, int silo, List<Ev> ev)
    {
        var sd = Sides[s];
        var q = sd.Silos[silo];
        if (q.Ammo <= 0 || q.Down > 0)
        {
            ev.Add(new Ev(EvKind.Dry, SiloX[silo], Yk(s, 3), s, silo));
            return false;
        }
        q.Ammo--;
        float x0 = SiloX[silo], y0 = Yk(s, 3);
        Missile m;
        if (CanBurst(s, sd.Cy))
            m = Launch(s, false, x0, y0, sd.Cx, sd.Cy, InterceptorSpeed);
        else
        {
            var t = StrikeTarget(sd.Cx);
            m = Launch(s, true, x0, y0, StructX[t], Yk(1 - s, 1), StrikeSpeed);
            m.Target = t;
            if (sd.SplitArmed)
            {
                sd.SplitArmed = false;
                m.SplitY = MidY + Up(s) * 1.5f;
            }
        }
        ev.Add(new Ev(EvKind.Launch, x0, y0, s, m.Strike ? 1 : 0));
        return true;
    }

    public Missile Launch(int s, bool strike, float x0, float y0, float tx, float ty, float speed)
    {
        float dx = tx - x0, dy = ty - y0, len = MathF.Max(0.01f, MathF.Sqrt(dx * dx + dy * dy));
        var m = new Missile { Side = s, Strike = strike, X0 = x0, Y0 = y0, X = x0, Y = y0, Lx = x0, Ly = y0, Tx = tx, Ty = ty, Vx = dx / len * speed, Vy = dy / len * speed };
        Missiles.Add(m);
        return m;
    }

    private void Reload(Side sd)
    {
        foreach (var q in sd.Silos)
        {
            if (q.Down > 0) { q.Down--; continue; }
            if (q.Ammo >= AmmoDuel) { q.Reload = 0; continue; }
            if (++q.Reload >= (Sudden ? ReloadTicks / 2 : ReloadTicks)) { q.Ammo++; q.Reload = 0; }
        }
    }

    // ---------- Missiles, blasts and chains ----------

    private void MoveMissiles(List<Ev> ev)
    {
        for (var i = 0; i < Missiles.Count; i++)
        {
            var m = Missiles[i];
            if (m.Dead) continue;
            var py = m.Y;
            m.X += m.Vx;
            m.Y += m.Vy;
            if (!float.IsNaN(m.SplitY) && (py - m.SplitY) * (m.Y - m.SplitY) <= 0)
            {
                Split(m, ev);
                continue;
            }
            if ((m.Tx - m.X) * m.Vx + (m.Ty - m.Y) * m.Vy > 0) continue;
            m.Dead = true;
            if (!m.Strike)
            {
                AddBlast(m.Tx, m.Ty, m.Side, 3.6f, new Chain { X = m.Tx, Y = m.Ty, Side = m.Side });
                ev.Add(new Ev(EvKind.Burst, m.Tx, m.Ty, m.Side));
                continue;
            }
            Land(m, ev);
        }
        Missiles.RemoveAll(m => m.Dead);
    }

    private void Split(Missile m, List<Ev> ev)
    {
        m.Dead = true;
        var o = 1 - m.Side;
        var centre = m.Target < 0 ? StrikeTarget(m.X) : m.Target;
        foreach (var t in new[] { centre - 2, centre, centre + 2 })
        {
            var tt = Math.Clamp(t, 0, 6);
            var c = Launch(m.Side, true, m.X, m.Y, StructX[tt] + (t != tt ? (t < tt ? -3 : 3) : 0), Yk(o, 1), MathF.Sqrt(m.Vx * m.Vx + m.Vy * m.Vy));
            c.Target = t == tt ? tt : -1;
        }
        ev.Add(new Ev(EvKind.SplitFired, m.X, m.Y, m.Side));
    }

    private void Land(Missile m, List<Ev> ev)
    {
        var o = Sides[1 - m.Side];
        AddBlast(m.Tx, m.Ty, m.Side, 4.6f, new Chain { X = m.Tx, Y = m.Ty, Side = m.Side }).Ground = true;
        if (m.Target >= 0 && IsCity(m.Target) && o.City[CityOf(m.Target)])
        {
            var c = CityOf(m.Target);
            o.City[c] = false;
            o.LostAt[c] = Tick;
            CitiesLost++;
            ev.Add(new Ev(EvKind.CityHit, StructX[m.Target], Yk(o.S, 2), o.S, c));
        }
        else if (m.Target >= 0 && SiloOf(m.Target) >= 0 && Present(o.S))
        {
            var q = o.Silos[SiloOf(m.Target)];
            q.Down = SiloDownTicks;
            q.Ammo = 0;
            q.Reload = 0;
            ev.Add(new Ev(EvKind.SiloHit, StructX[m.Target], Yk(o.S, 2), o.S, SiloOf(m.Target)));
        }
        else ev.Add(new Ev(EvKind.Ground, m.Tx, m.Ty, o.S));
    }

    public Blast AddBlast(float x, float y, int side, float max, Chain root, int delay = 0)
    {
        var b = new Blast { X = x, Y = y, Side = side, Max = max, Root = root, Age = -delay };
        Blasts.Add(b);
        return b;
    }

    private void BlastStep(List<Ev> ev)
    {
        for (var i = 0; i < Blasts.Count; i++)
        {
            var b = Blasts[i];
            b.Age++;
            if (!b.Hot) continue;
            var r = b.Radius + 0.5f;
            foreach (var m in Missiles)
            {
                if (m.Dead || !m.Strike) continue;
                float dx = m.X - b.X, dy = m.Y - b.Y;
                if (dx * dx + dy * dy > r * r) continue;
                m.Dead = true;
                var root = b.Root;
                root.N++;
                AddBlast(m.X, m.Y, b.Side, 4.2f, root);
                ev.Add(new Ev(EvKind.Kill, m.X, m.Y, b.Side, m.Side));
                if (b.Side != m.Side) Intercepts++;
                if (Mode == Mode.Waves && b.Side == 0 && m.Side == 1)
                    Score += 25 * (1 + (Wave - 1) / 2) + (root.N >= 2 ? 10 * root.N : 0);
                if (root.N >= 2)
                {
                    if (root.N == 2) Chains++;
                    BestChain = Math.Max(BestChain, root.N);
                    ev.Add(new Ev(EvKind.Chain, root.X, root.Y, root.Side, root.N));
                }
            }
            if (Drone != null && b.Side >= 0)
            {
                float dx = Drone.X - b.X, dy = MidY - b.Y;
                if (dx * dx + dy * dy <= (r + 1) * (r + 1)) DroneHit(b.Side, ev);
            }
            foreach (var bm in Bombers)
            {
                if (bm.Dead) continue;
                float dx = bm.X - b.X, dy = bm.Y - b.Y;
                if (dx * dx + dy * dy > (r + 1.5f) * (r + 1.5f)) continue;
                bm.Dead = true;
                if (b.Side == 0) Score += 150;
                ev.Add(new Ev(EvKind.BomberDown, bm.X, bm.Y, b.Side));
            }
        }
        Missiles.RemoveAll(m => m.Dead);
        Bombers.RemoveAll(bm => bm.Dead);
        Blasts.RemoveAll(b => b.Age > Blast.Life);
    }

    // ---------- The drone and its powers (duel) ----------

    private void DroneStep(List<Ev> ev)
    {
        if (Drone == null)
        {
            if (--droneIn > 0) return;
            var left = R.Next(2) == 0;
            Drone = new Drone { X = left ? -5 : 68, Vx = (left ? 1 : -1) * DroneSpeed / TicksPerSecond };
            return;
        }
        Drone.X += Drone.Vx;
        if (Drone.X is < -8 or > 71) { Drone = null; droneIn = DroneEvery; }
    }

    private void DroneHit(int s, List<Ev> ev)
    {
        var x = Drone!.X;
        Drone = null;
        droneIn = DroneEvery;
        ev.Add(new Ev(EvKind.DroneDown, x, MidY, s));
        var sd = Sides[s];
        Power p;
        if (sd.Cities <= 2 && !sd.RebuildUsed && R.NextDouble() < 0.6) p = Power.Rebuild;
        else p = R.Next(2) == 0 ? Power.Split : Power.Flak;
        switch (p)
        {
            case Power.Rebuild:
                sd.RebuildUsed = true;
                var lost = Enumerable.Range(0, 4).Where(c => !sd.City[c]).OrderBy(c => Math.Abs(CityX[c] + 2.5f - 32)).First();
                sd.City[lost] = true;
                break;
            case Power.Split: sd.SplitArmed = true; sd.FlakArmed = false; break;
            default: sd.FlakArmed = true; sd.SplitArmed = false; break;
        }
        ev.Add(new Ev(EvKind.PowerUp, x, MidY, s, (int)p));
    }

    private void FlakStep(List<Ev> ev)
    {
        foreach (var sd in Sides)
        {
            if (!sd.FlakArmed) continue;
            var danger = Missiles.Any(m => m.Strike && m.Side != sd.S && Mine(sd.S, m.Y) && Math.Abs(m.Y - Base(sd.S)) < 17);
            if (!danger) continue;
            sd.FlakArmed = false;
            // Six wide bursts that overlap, so nothing slips between them, going off left to right.
            var root = new Chain { X = 32, Y = Yk(sd.S, 10), Side = sd.S };
            for (var k = 0; k < 6; k++) AddBlast(5 + k * 10.6f, Yk(sd.S, 10), sd.S, 5.6f, root, k * 3);
            ev.Add(new Ev(EvKind.FlakFired, 32, Yk(sd.S, 10), sd.S));
        }
    }

    // ---------- Winning ----------

    private void RoundRules(List<Ev> ev)
    {
        RoundLeft = Math.Max(0, RoundLeft - 1);
        int c0 = Sides[0].Cities, c1 = Sides[1].Cities;
        if (c0 == 0 || c1 == 0)
        {
            EndRound(c0 == 0 && c1 == 0 ? -1 : c0 == 0 ? 1 : 0, ev);
            return;
        }
        if (!Sudden && RoundLeft == 0)
        {
            if (c0 != c1) { EndRound(c0 > c1 ? 0 : 1, ev); return; }
            Sudden = true;
            foreach (var sd in Sides) sd.CitiesAtSudden = sd.Cities;
            ev.Add(new Ev(EvKind.SuddenDeath, 32, MidY, -1));
            return;
        }
        if (Sudden)
        {
            SuddenTicks++;
            bool l0 = c0 < Sides[0].CitiesAtSudden, l1 = c1 < Sides[1].CitiesAtSudden;
            if (l0 && l1) { foreach (var sd in Sides) sd.CitiesAtSudden = sd.Cities; }
            else if (l0 || l1) EndRound(l0 ? 1 : 0, ev);
        }
    }

    private void EndRound(int winner, List<Ev> ev)
    {
        RoundWinner = winner;
        PhaseTick = 0;
        Drone = null;
        foreach (var m in Missiles) if (m.Strike) AddBlast(m.X, m.Y, m.Side, 3, new Chain());
        Missiles.Clear();
        if (winner < 0)
        {
            ev.Add(new Ev(EvKind.RoundDraw, 32, MidY, -1, Round));
            Phase = Phase.Between;
            return;
        }
        Sides[winner].Wins++;
        ev.Add(new Ev(EvKind.RoundWon, 32, MidY, winner, Round));
        if (Sides[winner].Wins >= 2)
        {
            Winner = winner;
            Phase = Phase.Over;
            ev.Add(new Ev(EvKind.MatchWon, 32, MidY, winner));
        }
        else Phase = Phase.Between;
    }

    // ---------- Waves ----------

    private void SpawnStep(List<Ev> ev)
    {
        if (toSpawn <= 0 || --spawnIn > 0) return;
        var salvo = Math.Min(toSpawn, 1 + R.Next(Math.Min(4, 1 + Wave / 2)));
        for (var k = 0; k < salvo; k++)
        {
            toSpawn--;
            if (Wave >= 4 && R.NextDouble() < 0.12 && Bombers.Count < 2)
            {
                var left = R.Next(2) == 0;
                Bombers.Add(new Bomber { X = left ? -6 : 69, Y = 9 + R.Next(8), Vx = (left ? 1 : -1) * (7 + Wave * 0.3f) / TicksPerSecond, DropIn = 50 });
                continue;
            }
            var m = EnemyStrike((float)(2 + R.NextDouble() * 59), -1);
            if (Wave >= 3 && R.NextDouble() < Math.Min(0.4, 0.06 + Wave * 0.03))
                m.SplitY = 18 + (float)R.NextDouble() * 12;
        }
        spawnIn = Math.Max(36, 190 - Wave * 12) + R.Next(60);
    }

    private Missile EnemyStrike(float x, float y)
    {
        var sd = Sides[0];
        int t;
        var cities = Enumerable.Range(0, 4).Where(c => sd.City[c]).ToList();
        if (cities.Count > 0 && R.NextDouble() < 0.72) t = StructOfCity(cities[R.Next(cities.Count)]);
        else t = R.Next(7);
        var m = Launch(1, true, x, y, StructX[t], Yk(0, 1), StrikeSpeed * (0.85f + (float)R.NextDouble() * 0.3f));
        m.Target = t;
        return m;
    }

    private void BombersStep(List<Ev> ev)
    {
        foreach (var b in Bombers)
        {
            b.X += b.Vx;
            if (b.X is < -10 or > 73) { b.Dead = true; continue; }
            if (Phase == Phase.Play && --b.DropIn <= 0 && b.X is > 4 and < 59)
            {
                EnemyStrike(b.X, b.Y + 1);
                b.DropIn = 75 + R.Next(50);
            }
        }
        Bombers.RemoveAll(b => b.Dead);
    }

    private void WaveRules(List<Ev> ev)
    {
        var sd = Sides[0];
        if (sd.Cities == 0)
        {
            Phase = Phase.Over;
            PhaseTick = 0;
            ev.Add(new Ev(EvKind.GameOver, 32, MidY, 0));
            return;
        }
        if (toSpawn > 0 || Bombers.Count > 0 || Missiles.Any(m => m.Side == 1)) return;
        var bonus = 100 * sd.Cities + 5 * sd.Ammo;
        Score += bonus;
        ev.Add(new Ev(EvKind.WaveClear, 32, MidY, 0, bonus));
        while (Score >= nextBonusCity)
        {
            nextBonusCity += 10000;
            var lost = Enumerable.Range(0, 4).Where(c => !sd.City[c]).ToList();
            if (lost.Count == 0) continue;
            sd.City[lost[0]] = true;
            ev.Add(new Ev(EvKind.BonusCity, CityX[lost[0]] + 2.5f, Yk(0, 2), 0, lost[0]));
        }
        Phase = Phase.Tally;
        PhaseTick = 0;
    }
}
