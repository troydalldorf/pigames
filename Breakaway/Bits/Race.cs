using static Breakaway.Bits.K;

namespace Breakaway.Bits;

public enum RacePhase { Pick, Count, Race, Done }

/// <summary>Things that happened this tick, for the game to play as sounds.</summary>
public enum Ev
{
    Beat, Go, PickMove, PickChoose, Nitro, PadBoost, DriftTier, DriftBoost, Land, Wreck, Explode, Takedown, Collapse, TowerHit,
    Build, BuildSlab, Power, Blocked, Scrape, Crane, Maglev, Finish, Splash, Thunder, Fall, Jet,
}

public readonly record struct RaceEvent(Ev Kind, Car? Car, double D, int Value = 0, string Key = "");

public sealed class Spark
{
    public double X, Y, Vx, Vy, Life;
    public double[] C = Array.Empty<double>();
}

public sealed class Debris
{
    public double D, X, Y, Vx, Vy, Vd, Life, Max = 1, Size, E;
    public double[] C = Array.Empty<double>();
    public bool Shrink, Splash;
}

public sealed class Light
{
    public double D, X, Y, P, Life, Max, R = 14;
    public double[]? C;
}

public sealed class Rocket
{
    public double D, X, Y, T, V;
    public required Car Owner;
    public Car? Tgt;
    public bool Dead;
}

public sealed class Jet
{
    public double D, X, Y, T;
    public bool Passed;
}

public sealed class SkyObj
{
    public string Kind = "";
    public double D, X, Y, Base, Bx;
    public string Msg = "";
    public Car? Spot;
}

public sealed class Bolt
{
    public double T, X, Seed;
}

public sealed class TakedownCam
{
    public required Car V;
    public double T;
    public int Side;
}

public sealed class PickState
{
    public int Stage, Ki, Pi, Ps;
    public bool Pd = true;
}

/// <summary>One seat's camera and screen-space effects. Player 2's is 64×32, a single player's 64×64.</summary>
public sealed class RaceView
{
    public int H;
    public double Hy, F, CamH, Back;
    public double? CamY;
    public double CamD, CamX, Bg, Shake, Rumble, Flash, Roll, Cw, SunX;
    public bool InTun;
    public List<Spark> Sparks = new();
    public double OwnX = 32, OwnY = 50, OwnW = 12;

    public RaceView(int h, double hy, double f, double camH, double back)
    {
        H = h;
        Hy = hy;
        F = f;
        CamH = camH;
        Back = back;
    }
}

/// <summary>
/// A Breakaway race: the prototype's createRace/update ported straight across. Six cars, three laps;
/// seats 0 (and 1 in 2P) are the players' cars, the rest computer cars. Steps at a fixed 1/60 s.
/// </summary>
public sealed partial class Race
{
    public const double CR_HALF = 1.7, CR_Y0 = 0.35, CR_Y1 = 1.35;
    public readonly TrackData T;
    public readonly string TrackKey;
    public readonly Theme Theme;
    public readonly List<Car> Cars = new();
    public readonly int Players;
    public readonly PickState?[] Pick;
    public readonly List<Rocket> Rockets = new();
    public readonly List<Debris> Debris = new();
    public readonly List<Light> Lights = new();
    public readonly RaceView[] Views;
    public readonly List<RaceEvent> Events = new();
    public RacePhase Phase;
    public double Tm, RaceT, DoneT, Slow, JetT = 6, BoltT = 2;
    public int Frame, FinishedCount;
    public TakedownCam? TCam;
    public Jet? Jet;
    public Bolt? Bolt;
    public List<SkyObj>? SkyObjs;
    private readonly Random rng;
    private int lastCount = 99;

    public bool Island => Theme.Island;

    public Race(string track, int players, bool[]? humans, int seed, (int Ki, int Pi)[]? picks = null)
    {
        rng = new Random(seed);
        TrackKey = track is "storm" or "island" ? track : "neon";
        Theme = Theme.Of(TrackKey);
        T = Track.Build(TrackKey);
        Players = players;
        var grid = new List<(double D, double X)>();
        for (var i = 0; i < 6; i++) grid.Add((-6 - Math.Floor(i / 2.0) * 9, i % 2 == 1 ? 0.45 : -0.45));
        var back = grid.GetRange(grid.Count - players, players);
        grid.RemoveRange(grid.Count - players, players);
        for (var p = 0; p < players; p++)
        {
            var c = new Car(p, p == 1 ? "P2" : "P1", p == 1 ? Kinds.P2 : Kinds.P1, back[p].D, back[p].X, 1) { Player = p, Human = humans != null && p < humans.Length && humans[p] };
            Cars.Add(c);
        }
        for (var i = 0; i < grid.Count; i++) Cars.Add(new Car(Cars.Count, "CPU", Kinds.Bots[i % 5], grid[i].D, grid[i].X, 0.94 + i * 0.012));
        foreach (var c in Cars)
        {
            c.Y = T.GroundY(c.D, c.X) ?? 0;
            var r = rng.NextDouble();
            c.SetKind((int)Math.Floor(r * 4), (int)Math.Floor(Hash(r * 97 + c.Id) * 4));
        }
        // each human seat picks a car and a power-up before the countdown
        Pick = new PickState?[players];
        for (var p = 0; p < players; p++)
        {
            if (!Cars[p].Human) continue;
            var pr = picks != null && p < picks.Length ? picks[p] : (Ki: 0, Pi: 0);
            Cars[p].SetKind(pr.Ki, pr.Pi);
            Pick[p] = new PickState { Stage = 0, Ki = pr.Ki, Pi = pr.Pi };
        }
        Views = players == 2
            ? new[] { new RaceView(32, 7, 34, 3.6, 6.5), new RaceView(32, 7, 34, 3.6, 6.5) }
            : new[] { new RaceView(64, 18, 54, 4, 7) };
        Phase = Pick.Any(p => p != null) ? RacePhase.Pick : RacePhase.Count;
        foreach (var (v, i) in Views.Select((v, i) => (v, i))) UpdateCamera(v, Cars[i]);
    }

    public double LapOf(Car c) => Math.Floor(c.D / T.Len) * 100000;

    private static void Say(Car c, string text)
    {
        c.Msg = text;
        c.MsgT = 1.1;
    }

    private void Emit(Ev kind, Car? car, int value = 0, string key = "") => Events.Add(new RaceEvent(kind, car, car?.D ?? 0, value, key));
    private void EmitAt(Ev kind, double d, int value = 0) => Events.Add(new RaceEvent(kind, null, d, value));

    private double Rnd() => rng.NextDouble();

    // ---------------------------------------------------------------- the step

    /// <summary>One 1/60 s step. inputs[p] is seat p's input; null (or a computer seat) drives itself.</summary>
    public void Update(CarInput?[]? inputs)
    {
        Events.Clear();
        Frame++;
        Tm += DT;
        if (Phase == RacePhase.Pick)
        {
            PickStep(inputs);
            for (var i = 0; i < Views.Length; i++)
            {
                Views[i].CamD = Cars[i].D - Views[i].Back;
                UpdateCamera(Views[i], Cars[i]);
            }
            return;
        }
        if (Phase == RacePhase.Count)
        {
            var n = (int)Math.Ceiling(3.2 - Tm - 0.2);
            if (n != lastCount)
            {
                if (n > 0) EmitAt(Ev.Beat, 0, n);
                else EmitAt(Ev.Go, 0);
                lastCount = n;
            }
            if (Tm >= 3.2) Phase = RacePhase.Race;
        }
        if (Phase != RacePhase.Count) RaceT += DT;
        if (Phase == RacePhase.Done) DoneT += DT;
        // catch-up
        var humans = Cars.Where(c => c.Player >= 0).ToList();
        var lead = humans.Max(c => c.D);
        foreach (var c in Cars)
        {
            if (c.Player >= 0) c.Band = 1 + Clamp((lead - c.D) / 2500, 0, 0.06);
            else
            {
                var gap = c.D - lead;
                c.Band = gap < -40 ? 1.05 : gap > 60 ? 0.93 : 1;
            }
        }
        foreach (var c in Cars)
        {
            var inp = c.Human && !c.Finished && TCam == null && inputs != null && c.Player < inputs.Length && inputs[c.Player] is { } hi
                ? hi : BotInput(c);
            StepCar(c, inp);
            if (!c.Finished && c.D >= LAPS * T.Len)
            {
                c.Finished = true;
                c.FinishT = RaceT;
                c.FinishPlace = ++FinishedCount;
                if (c.Player >= 0)
                {
                    Say(c, "FINISH");
                    Emit(Ev.Finish, c, c.FinishPlace);
                }
            }
        }
        Collide();
        UpdateRockets();
        UpdateHazards();
        foreach (var c in Cars)
            if (c.Hovering) Lights.Add(new Light { D = c.D + 2, X = CX(c), Y = c.Y, P = 1.4, Life = DT * 1.5, Max = DT * 1.5, C = new[] { 0.3, 1, 0.6 } });
        UpdateGroups();
        UpdateJet(humans);
        foreach (var b in Debris)
        {
            b.Vy -= G * 0.6 * DT;
            b.Y += b.Vy * DT;
            b.X += b.Vx * DT;
            b.D += b.Vd * DT;
            b.Life -= DT;
        }
        if (Island) SeaDebris();
        Debris.RemoveAll(b => b.Life <= 0);
        foreach (var l in Lights) l.Life -= DT;
        Lights.RemoveAll(l => l.Life <= 0);
        if (Slow > 0) Slow -= DT;
        if (TCam != null)
        {
            TCam.T -= DT;
            if (TCam.T <= 0)
            {
                TCam = null;
                var p = Cars[0];
                p.Inv = Math.Max(p.Inv, 0.4);
            }
        }
        UpdateSky();
        if (Theme.Storm)
        {
            BoltT -= DT;
            if (Bolt != null)
            {
                Bolt.T -= DT;
                if (Bolt.T <= 0) Bolt = null;
            }
            if (BoltT <= 0)
            {
                Bolt = new Bolt { T = 0.3, X = 0.15 + Rnd() * 0.7, Seed = Rnd() * 1000 };
                BoltT = 2.5 + Rnd() * 4;
                EmitAt(Ev.Thunder, 0);
            }
        }
        var order = Cars.OrderBy(c => c.Finished ? 0 : 1).ThenBy(c => c.Finished ? c.FinishPlace : -c.D).ToList();
        for (var i = 0; i < order.Count; i++)
        {
            var c = order[i];
            if (c.Player >= 0 && c.Place != 0 && i + 1 < c.Place && Phase == RacePhase.Race) c.Nitro = Math.Min(1, c.Nitro + 0.08);
            c.Place = i + 1;
        }
        if (Phase == RacePhase.Race && humans.All(c => c.Finished))
        {
            Phase = RacePhase.Done;
            DoneT = 0;
        }
        for (var i = 0; i < Views.Length; i++)
        {
            UpdateView(Views[i], Cars[i]);
            UpdateCamera(Views[i], Cars[i]);
        }
    }

    private void PickStep(CarInput?[]? inputs)
    {
        var all = true;
        for (var p = 0; p < Pick.Length; p++)
        {
            var pk = Pick[p];
            if (pk == null) continue;
            var inp = inputs != null && p < inputs.Length && inputs[p] is { } i ? i : default;
            var c = Cars[p];
            var st = Math.Sign(inp.Steer);
            var ok = inp.Drift || inp.Boost || inp.Power;
            if (pk.Stage < 2 && st != 0 && st != pk.Ps)
            {
                if (pk.Stage == 0) pk.Ki = (pk.Ki + st + 4) % 4;
                else pk.Pi = (pk.Pi + st + 4) % 4;
                c.SetKind(pk.Ki, pk.Pi);
                Emit(Ev.PickMove, c);
            }
            if (ok && !pk.Pd && pk.Stage < 2)
            {
                pk.Stage++;
                Emit(Ev.PickChoose, c, pk.Stage);
            }
            pk.Ps = st;
            pk.Pd = ok;
            if (pk.Stage < 2) all = false;
        }
        if (all || Tm > 30)
        {
            Phase = RacePhase.Count;
            Tm = 0;
            foreach (var pk in Pick)
                if (pk != null) pk.Stage = 2;
        }
    }

    // ---------------------------------------------------------------- cars

    private void Respawn(Car c)
    {
        var d = Math.Floor(c.D / SEG) * SEG + SEG * 0.5;
        for (var k = 0; k < 120; k++, d += SEG)
        {
            bool okL = true, okR = true;
            for (var j = 0; j < 5; j++)
            {
                var s = T.SegAt(d + j * SEG);
                if (s.Ramp || s.Edge || s.Split != 0 || s.IsCork) { okL = okR = false; break; }
                if (s.FallL > 0.05 || T.Doomed(s, 'L')) okL = false;
                if (s.FallR > 0.05 || T.Doomed(s, 'R')) okR = false;
            }
            if (!okL && !okR) continue;
            c.D = d;
            c.X = okL && okR ? 0 : okL ? -0.5 : 0.5;
            c.Side = 0;
            c.Gx = 0;
            c.Y = T.GroundY(d, c.X) ?? 0;
            c.Vy = 0;
            c.Gvy = 0;
            c.Air = false;
            c.Falling = 0;
            c.Speed = VMAX * 0.55;
            c.Inv = 1.5;
            c.Drift = false;
            c.BoostT = 0;
            c.Charge = 0;
            c.Splashed = false;
            return;
        }
    }

    private void StepCar(Car c, CarInput inp)
    {
        c.Brake = inp.Brake;
        if (c.Inv > 0) c.Inv -= DT;
        if (c.MsgT > 0) c.MsgT -= DT;
        if (c.Scrape > 0) c.Scrape -= DT;
        if (c.Land > 0) c.Land -= DT;
        if (c.Falling > 0)
        {
            c.Falling += DT;
            c.Vy -= G * DT;
            c.Y += c.Vy * DT;
            c.D += c.Speed * 0.5 * DT;
            c.Spin += 7 * DT;
            if (Island && !c.Splashed && c.Y < T.SeaY)
            {
                c.Splashed = true;
                Splash(c.D + 2, CX(c), 2);
            }
            if (c.Falling > 0.8 && !c.Boom)
            {
                c.Boom = true;
                Explode(c, 0.7);
            }
            if (c.Falling > 1.0)
            {
                c.Boom = false;
                c.Spin = 0;
                Respawn(c);
            }
            return;
        }
        if (c.Crash > 0)
        {
            c.Crash -= DT;
            c.Vy -= G * DT;
            c.Y += c.Vy * DT;
            c.Spin += c.SpinV * DT;
            c.SpinV *= 1 - 0.6 * DT;
            c.Speed *= 1 - 1.1 * DT;
            c.D += c.Speed * DT;
            c.X = Clamp(c.X + c.Vx * DT, -0.95, 0.95);
            var gy0 = T.GroundY(c.D, c.X);
            if (gy0 == null)
            {
                if (c.Y < T.BaseY(c.D) - 3)
                {
                    c.Crash = 0;
                    c.Falling = 0.001;
                    c.WreckFalls++;
                }
            }
            else if (c.Y < gy0.Value)
            {
                c.Y = gy0.Value;
                if (c.Vy < -4)
                {
                    c.Vy = -c.Vy * 0.4;
                    Burst(c.D + 2, CX(c), gy0.Value, new double[] { 255, 200, 120 }, 6, 5, 0.35, 1.6);
                }
                else c.Vy = 0;
            }
            // (as in the prototype, a wreck that drops off the deck blows up and respawns at once)
            if (c.Crash < 0.45 && !c.Boom)
            {
                c.Boom = true;
                Explode(c, 1);
            }
            if (c.Crash <= 0)
            {
                c.Boom = false;
                c.Spin = 0;
                c.Crash = 0;
                c.Air = false;
                if (gy0 != null) c.Y = gy0.Value;
                c.Gvy = 0;
                c.Speed = VMAX * 0.5;
                c.Inv = 1.5;
                c.X = Clamp(c.X, -0.7, 0.7);
                if (gy0 == null) Respawn(c);
            }
            return;
        }
        var s = T.SegAt(c.D);
        var sp = c.Speed / VMAX;
        if (inp.Drift && inp.Steer != 0 && sp > 0.55 && !c.Air && !c.Drift)
        {
            c.Drift = true;
            c.DDir = Math.Sign(inp.Steer);
            c.Charge = 0;
        }
        if (c.Drift && (!inp.Drift || sp < 0.45))
        {
            var tier = c.DriftTier;
            if (tier > 0)
            {
                c.BoostT = Math.Max(c.BoostT, 0.35 + tier * 0.35);
                c.Nitro = Math.Min(1, c.Nitro + 0.08 * tier);
                Say(c, new[] { "", "BOOST", "BOOST!", "MEGA!" }[tier]);
                Emit(Ev.DriftBoost, c, tier);
            }
            c.Drift = false;
        }
        if (c.Drift && !c.Air)
        {
            var was = c.DriftTier;
            c.Charge += DT * c.Kind.Drift;
            if (c.DriftTier > was) Emit(Ev.DriftTier, c, c.DriftTier);
        }
        if (inp.Boost && c.Nitro >= 0.25 && c.BoostT <= 0.2 && Phase != RacePhase.Count)
        {
            c.BoostT = 0.6 + c.Nitro * 1.4;
            c.Nitro = 0;
            Say(c, "NITRO");
            Emit(Ev.Nitro, c);
        }
        if (Phase == RacePhase.Race) c.Pc = Math.Min(1, c.Pc + c.Pw.Rate * DT * (c.Player >= 0 ? 1 : 0.6));
        if (c.Pa > 0) c.Pa -= DT;
        if (inp.Power && c.Pc >= 1 && Phase == RacePhase.Race) UsePower(c);
        var hover = c.Hovering;
        var target = VMAX * c.Skill * c.Band * c.Kind.Top + (hover ? 4 : 0);
        if (c.BoostT > 0)
        {
            target = c.Kind.Boost;
            c.BoostT -= DT;
        }
        if (c.SpinT > 0)
        {
            c.SpinT -= DT;
            target *= 0.6;
            inp = new CarInput { Steer = Math.Sin(c.SpinT * 25) };
        }
        if (inp.Brake) target = Math.Min(target, 22);
        if (Phase == RacePhase.Count) target = 0;
        c.Speed += (target - c.Speed) * DT * (c.Speed < target ? (c.Speed < 20 ? 1.6 : 0.8) : 2.0);
        if (Phase != RacePhase.Count)
        {
            var steer = (inp.Steer * (c.Drift ? 1.25 : 1) + (c.Drift ? c.DDir * 0.45 : 0)) * c.Kind.Steer;
            c.X += steer * 1.5 * DT * Math.Min(1, sp * 1.4 + 0.1);
            c.X -= s.Curve * sp * sp * DT * 0.24 * (c.Drift ? 0.5 : 1) * (c.Human ? 0.8 : 1) * (1 - Math.Min(0.5, Math.Abs(s.Bank) * 1.6)) * c.Kind.Grip;
        }
        c.Lean += ((inp.Steer + (c.Drift ? c.DDir : 0)) * 0.7 - c.Lean) * Math.Min(1, DT * 10);
        if (!c.Air && (s.Boost || (s.BoostL && c.X < -0.2)) && c.BoostT < 1.1)
        {
            if (c.BoostT <= 0)
            {
                Say(c, "BOOST");
                Emit(Ev.PadBoost, c);
            }
            c.BoostT = 1.1;
        }
        if (!c.Air && s.Ramp) c.Speed = Math.Max(c.Speed, 50);
        c.D += c.Speed * DT;

        var s2 = T.SegAt(c.D);
        var by = T.BaseY(c.D);
        var gp = T.GapAt(c.D);
        if (gp > 0.25 && c.Falling <= 0)
        {
            if (c.Side == 0) c.Side = c.X < 0 ? -1 : 1;
            if (c.X * c.Side < 0.03)
            {
                c.X = 0.03 * c.Side;
                ScrapeOn(c, 0.12);
                c.Speed *= 0.996;
            }
        }
        else if (gp <= 0.25) c.Side = 0;
        c.Gx = (c.Side != 0 ? c.Side : c.X < 0 ? -1 : 1) * gp;
        if (Math.Abs(c.X) > 1 && !(c.X < 0 && s2.NoRailL))
        {
            var outer = c.X < 0 ? s2.FallL : s2.FallR;
            if (outer < 0.3)
            {
                c.X = Math.Sign(c.X);
                c.Speed *= 0.992;
                ScrapeOn(c, 0.12);
            }
        }
        var offEdge = Math.Abs(c.X) > 1.04 && !c.Hovering;
        var f = TrackData.FallUnder(s2, c.X);
        double? gy = offEdge ? null : hover ? (f > 1.2 ? by : by - f) : f > 1.2 ? null : by - f;
        c.ShadowY = gy;
        if (c.Air)
        {
            c.Vy -= G * DT;
            c.Y += c.Vy * DT;
            c.AirT += DT;
            c.Nitro = Math.Min(1, c.Nitro + 0.22 * DT * c.Kind.Nitro);
            if (gy != null && c.Y <= gy.Value && c.Y > gy.Value - 2.5)
            {
                c.Air = false;
                c.Y = gy.Value;
                c.Gvy = 0;
                if (c.AirT > 0.35)
                {
                    c.Land = 0.25;
                    Emit(Ev.Land, c, c.AirT > 0.7 ? 1 : 0);
                    if (c.AirT > 0.7) Say(c, "BIG AIR");
                }
            }
            else if (c.Y < by - 3)
            {
                c.Falling = 0.001;
                c.Drift = false;
                c.Falls++;
                Say(c, "OOPS");
                Emit(Ev.Fall, c);
            }
        }
        else if (gy == null || gy.Value < c.Y - 0.5)
        {
            c.Air = true;
            c.Vy = c.Gvy;
            c.AirT = 0;
        }
        else
        {
            c.Gvy = Clamp((gy.Value - c.Y) / DT, -30, 20);
            c.Y = gy.Value;
        }
    }

    private void ScrapeOn(Car c, double t)
    {
        if (c.Scrape <= 0) Emit(Ev.Scrape, c);
        c.Scrape = t;
    }

    private static bool Apart(Car a, Car b) => a.Side != 0 && b.Side != 0 && a.Side != b.Side;

    private void Collide()
    {
        var cs = Cars;
        for (var i = 0; i < cs.Count; i++)
        for (var j = i + 1; j < cs.Count; j++)
        {
            Car a = cs[i], b = cs[j];
            if (a.Falling > 0 || b.Falling > 0 || a.Inv > 0 || b.Inv > 0 || a.Crash > 0 || b.Crash > 0) continue;
            var dz = b.D - a.D;
            if (Math.Abs(dz) > 3 || Math.Abs(a.Y - b.Y) > 1.5) continue;
            if (Apart(a, b)) continue;
            var dx = (b.X - a.X) * ROADW;
            if (Math.Abs(dx) > 1.9) continue;
            double push = (1.9 - Math.Abs(dx)) / ROADW * (dx >= 0 ? 1 : -1), mt = a.Kind.Mass + b.Kind.Mass;
            a.X -= push * b.Kind.Mass / mt;
            b.X += push * a.Kind.Mass / mt;
            var behind = dz > 0 ? a : b;
            var front = behind == a ? b : a;
            var rs = behind.Speed - front.Speed;
            if (Phase == RacePhase.Race)
            {
                // a shielded car wrecks whatever it touches and can't be wrecked itself
                if (a.Shielded != b.Shielded)
                {
                    Wreck(a.Shielded ? b : a, a.Shielded ? a : b);
                    continue;
                }
                var arm = front.Kind.Armor / behind.Kind.Mass;
                if (!front.Shielded && (rs > arm || (rs > arm * 0.45 && behind.BoostT > 0)))
                {
                    Wreck(front, behind);
                    continue;
                }
            }
            behind.Speed *= 0.97;
            if (a.Scrape <= 0 && a.Player >= 0) Emit(Ev.Scrape, a);
            if (b.Scrape <= 0 && b.Player >= 0) Emit(Ev.Scrape, b);
            a.Scrape = b.Scrape = 0.1;
        }
    }

    // ---------------------------------------------------------------- views

    private void UpdateView(RaceView v, Car c)
    {
        if (v.Shake > 0) v.Shake -= DT;
        if (v.Rumble > 0) v.Rumble -= DT;
        if (v.Flash > 0) v.Flash -= DT;
        if (c.Land > 0.2) v.Shake = 0.25;
        foreach (var p in v.Sparks)
        {
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vy += 0.05;
            p.Life -= DT;
        }
        v.Sparks.RemoveAll(p => !(p.Life > 0 && p.Y < v.H + 2));
        double k = v.OwnW / 12, bx = v.OwnX, by = v.OwnY;
        void EmitSpark(double x, double y, double[] col, int n, double spread)
        {
            for (var i = 0; i < n && v.Sparks.Count < 90; i++)
            {
                var r = Rnd();
                v.Sparks.Add(new Spark { X = x, Y = y, Vx = (Rnd() - 0.5) * spread, Vy = -Rnd() * spread * 0.8, Life = 0.15 + r * 0.25, C = col });
            }
        }
        if (c.Falling > 0 || c.Crash > 0) return;
        if (c.Drift && !c.Air)
        {
            var tier = c.DriftTier;
            var col = DriftCols[tier];
            EmitSpark(bx - 5 * k, by - 0.5, col, 1 + tier, 1.2);
            EmitSpark(bx + 5 * k, by - 0.5, col, 1 + tier, 1.2);
        }
        if (c.Scrape > 0) EmitSpark(c.X < 0 ? bx - 6 * k : bx + 6 * k, by - 2, new double[] { 255, 220, 120 }, 2, 1.6);
        if (c.Land > 0.2)
        {
            EmitSpark(bx - 5 * k, by, new double[] { 255, 200, 120 }, 6, 2.4);
            EmitSpark(bx + 5 * k, by, new double[] { 255, 200, 120 }, 6, 2.4);
        }
        v.Bg += T.SegAt(c.D).Curve * (c.Speed / VMAX) * DT * 3;
    }

    private static readonly double[][] DriftCols = { new double[] { 255, 235, 180 }, new double[] { 80, 160, 255 }, new double[] { 255, 140, 30 }, new double[] { 220, 80, 255 } };

    /// <summary>The prototype did this at the top of renderView; here it runs once a step so it doesn't depend on the frame rate.</summary>
    private void UpdateCamera(RaceView v, Car car)
    {
        var tc = TCam != null && v == Views[0] ? TCam : null;
        if (tc != null)
        {
            var w = tc.V;
            v.CamD = w.D - 5.5;
            v.CamX = CX(w) + tc.Side * 5.5;
            var ty = T.BaseY(w.D) + 2.2;
            v.CamY = v.CamY == null ? ty : v.CamY + (ty - v.CamY) * 0.3;
            v.Roll += (tc.Side * 0.12 - v.Roll) * 0.2;
            v.Cw = 0;
        }
        else if (car.Falling <= 0)
        {
            v.CamD = car.D - v.Back;
            v.CamX = car.X * ROADW * 0.75 + car.Gx;
            var ty = car.Y + v.CamH;
            v.CamY ??= ty;
            v.CamY += (ty - v.CamY.Value) * (car.Air ? 0.12 : 0.35);
            v.CamY = Clamp(v.CamY.Value, ty - 1.2, ty + 0.3); // keep the car in its view through jumps and drops
            var cs = T.SegAt(car.D + 2);
            var tb = cs.Bank + car.Lean * 0.02 + cs.Cork;
            var r0 = v.Roll;
            while (tb - r0 > Math.PI) r0 += Math.PI * 2;
            while (tb - r0 < -Math.PI) r0 -= Math.PI * 2;
            v.Roll = r0 + (tb - r0) * (cs.IsCork ? 0.3 : 0.08);
            v.Cw += ((cs.IsCork ? 1 : 0) - v.Cw) * 0.1;
            v.InTun = T.SegAt(car.D - v.Back + 1).Tun != 0;
        }
    }
}
