using static Fingerboard.Table;

namespace Fingerboard;

/// <summary>
/// The computer: lists ghost-ball shots (straight and off a cushion) at each coin it wants, plays
/// each through the real physics a few a step, keeps the best, then works the real controls to get
/// there. Once in place it tries the exact angles and powers the controls can reach around the
/// plan, and only then adds its level's aim and power error. It sees only what a player sees.
/// </summary>
public partial class FingerboardGame
{
    private static readonly double[] AimErr = { 0, 3.0, 1.2, 0.3, 0 }, PowErr = { 0, 0.09, 0.04, 0.012, 0 };
    private static readonly int[] React = { 0, 60, 25, 6, 0 };
    private const double Tap = 0.4 * Math.PI / 180;

    private sealed class Candidate
    {
        public double X, Ang, Pow, Cut, Rank;
        public int Tid = -1;
        public bool Bank;
    }

    private sealed class Plan
    {
        public double X, Ang, Pow, Score, Ox, Oy, Ea, Ep, Tk;
        public int Tid = -1, N;
        public bool Bank;
        // Refinement, done a few simulations a step.
        public bool Refined;
        public int RefIndex, RefK, RefD, RefN0, BestK, BestN;
        public double RefBest = double.MinValue, RefAng;
    }

    private sealed class AiState
    {
        public List<Candidate> C = new();
        public int I, Wait;
        public Candidate? Best;
        public double BestScore = -1e9;
        public Plan? Plan;
    }

    internal sealed class HintState
    {
        public bool Want;
        public double X, Ang;
        public bool Ok;
    }

    private readonly AiState?[] ai = new AiState?[2];
    private HintState? hint;

    private int Budget => Tricks ? 30 : 5;

    private List<Disc> CloneDiscs()
    {
        var list = new List<Disc>(discs.Count);
        foreach (var b in discs) list.Add(b.Clone());
        return list;
    }

    /// <summary>Plays a flick from (x, baseline) through to rest and returns what went down.</summary>
    public List<(Kind Kind, int Pocket, int By)> Simulate(int s, double x, double ang, double pow)
    {
        var B = CloneDiscs();
        var S = B[s];
        S.X = x;
        S.Y = Baseline[s];
        S.In = true;
        S.Fixed = false;
        S.Seat = s;
        S.Flick = int.MaxValue;
        var v = MinSpeed + pow * (MaxSpeed - MinSpeed);
        S.Vx = Math.Cos(ang) * v;
        S.Vy = Math.Sin(ang) * v;
        var pots = new List<Pot>();
        for (var n = 0; n < 900 && AnyMoving(B); n++) Table.Step(B, null, pots);
        return pots.Select(p => (B[p.Id].Kind, p.Pocket, B[p.Id].By)).ToList();
    }

    private double Value(int s, List<(Kind Kind, int Pocket, int By)> pots)
    {
        var v = 0.0;
        foreach (var e in pots)
        {
            var h = e.Pocket == hot ? 2 : 1;
            if (e.Kind == Kind.Striker) v -= Tricks ? 100 : 12;
            else if (Tricks) v += e.Kind == Kind.Orange ? -100 : 10;
            else if (e.Kind == Kind.Queen) v += 25 * h;
            else if (e.Kind == Kind.Cyan == (s == 0)) v += 10 * h;
            else v -= 8 * h;
        }
        return v;
    }

    private static double PowerFor(double d1, double d2, double cut, bool bank)
    {
        double vc = Math.Sqrt(2 * (Decel + 10) * (d2 + 3)) * 1.25, tr = Math.Cos(cut) * (1 + CoinBounce) * StrikerM / (StrikerM + CoinM);
        double v1 = vc / Math.Max(0.25, tr), v0 = Math.Sqrt(v1 * v1 / (bank ? CushionBounce * CushionBounce : 1) + 2 * (Decel + 12) * d1);
        return Math.Clamp((v0 - MinSpeed) / (MaxSpeed - MinSpeed), 0.05, 0.97);
    }

    private List<Candidate> Candidates(int s)
    {
        var output = new List<Candidate>();
        var mine = s == 0 ? Kind.Cyan : Kind.Orange;
        var targets = discs.Where(b => b.In && b.Kind != Kind.Striker && (Tricks ? b.Kind != Kind.Orange : b.Kind == mine || b.Kind == Kind.Queen)).ToList();
        var xs = Tricks ? 19 : 7;
        var banks = new List<(int Axis, double At)?> { null };
        if (Tricks || levels[s] >= 2)
        {
            banks.Add((0, Lo + StrikerR));
            banks.Add((0, Hi - StrikerR));
        }
        if (Tricks || levels[s] >= 3) banks.Add((1, s == 0 ? Lo + StrikerR : Hi - StrikerR));
        for (var i = 0; i < xs; i++)
        {
            double x = SlideMin + (SlideMax - SlideMin) * i / (xs - 1), y = Baseline[s];
            if (!ClearAt(s, x - 0.3) || !ClearAt(s, x + 0.3)) continue;
            foreach (var c in targets)
            foreach (var (px, py) in Pockets)
            {
                double ux = px - c.X, uy = py - c.Y, gd = Math.Sqrt(ux * ux + uy * uy);
                ux /= gd;
                uy /= gd;
                double gx = c.X - ux * (CoinR + StrikerR), gy = c.Y - uy * (CoinR + StrikerR);
                foreach (var bk in banks)
                {
                    double mx = gx, my = gy;
                    if (bk is { } k1)
                    {
                        if (k1.Axis == 0) mx = 2 * k1.At - gx;
                        else my = 2 * k1.At - gy;
                    }
                    double ax = mx - x, ay = my - y, d1 = Math.Sqrt(ax * ax + ay * ay), ang = Math.Atan2(ay, ax);
                    if (Math.Abs(Wrap(ang - Forward(s))) > Arc) continue;
                    if (bk is { } k2)
                    {
                        var tt = k2.Axis == 0 ? (k2.At - x) / ax : (k2.At - y) / ay;
                        if (!(tt > 0 && tt < 1)) continue;
                    }
                    double rx = bk is { Axis: 0 } ? -ax : ax, ry = bk is { Axis: 1 } ? -ay : ay;
                    var cut = Math.Acos(Math.Clamp((rx * ux + ry * uy) / d1, -1, 1));
                    if (cut > 1.1) continue;
                    output.Add(new Candidate
                    {
                        X = x, Ang = ang, Pow = PowerFor(d1, gd, cut, bk != null), Tid = c.Id, Cut = cut, Bank = bk != null,
                        Rank = cut + d1 / 120 + (bk != null ? 0.3 : 0),
                    });
                }
            }
        }
        output.Sort((a, b) => a.Rank.CompareTo(b.Rank));
        var keep = output.Take(Tricks ? 400 : 26).ToList();
        if (Tricks)
        {
            var n = keep.Count;
            for (var i = 0; i < n; i++)
            foreach (var da in new[] { -0.012, 0.012 })
            foreach (var dp in new[] { -0.12, 0.15 })
            {
                var k = keep[i];
                keep.Add(new Candidate { X = k.X, Ang = k.Ang + da, Pow = Math.Clamp(k.Pow + dp, 0.05, 0.97), Tid = k.Tid, Cut = k.Cut, Bank = k.Bank, Rank = k.Rank });
            }
        }
        return keep;
    }

    private double Gauss() => (random.NextDouble() + random.NextDouble() + random.NextDouble() - 1.5) / 0.5;

    private AiState Think(int s, int budget)
    {
        var A = ai[s];
        if (A == null) A = ai[s] = new AiState { C = Candidates(s), Wait = React[levels[s]] + random.Next(10) };
        if (A.Plan != null) return A;
        for (var n = 0; n < budget && A.I < A.C.Count; n++, A.I++)
        {
            var c = A.C[A.I];
            var v = Value(s, Simulate(s, c.X, c.Ang, c.Pow)) - c.Cut * 0.5 + random.NextDouble() * 0.3;
            if (v <= A.BestScore) continue;
            A.BestScore = v;
            A.Best = c;
        }
        if (A.I < A.C.Count) return A;
        var best = A.Best ?? new Candidate { X = players[s].X, Ang = Forward(s), Pow = 0.6 };
        A.Plan = new Plan
        {
            X = best.X, Ang = best.Ang, Pow = best.Pow, Tid = best.Tid, Bank = best.Bank, Score = A.BestScore,
            Ox = best.Tid >= 0 ? discs[best.Tid].X : 0, Oy = best.Tid >= 0 ? discs[best.Tid].Y : 0,
            Ea = Gauss() * AimErr[levels[s]] * Math.PI / 180, Ep = Gauss() * PowErr[levels[s]],
        };
        return A;
    }

    private Pad Bot(int s)
    {
        var o = new Pad();
        var P = players[s];
        if (Phase != Phase.Play && Phase != Phase.Count) return o;
        if (Turns && turn != s) return o;
        if (Tricks && left <= 0) return o;
        var A = Think(s, Budget);
        if (A.Plan == null) return o;
        var L = A.Plan;
        // In Rush the board moves: if the target drifted, think again.
        if (L.Tid >= 0 && P.Charge < 0)
        {
            var c = discs[L.Tid];
            if (!c.In || Math.Sqrt((c.X - L.Ox) * (c.X - L.Ox) + (c.Y - L.Oy) * (c.Y - L.Oy)) > 1.5)
            {
                ai[s] = null;
                return o;
            }
        }
        if (A.Wait > 0)
        {
            A.Wait--;
            return o;
        }
        var side = s == 0 ? 1 : -1;
        var dx = (L.X - P.X) * side;
        if (Math.Abs(dx) > 0.3)
        {
            if (dx > 0) o.Right = true;
            else o.Left = true;
            return o;
        }
        if (P.St != StrikerState.Home || Phase != Phase.Play) return o;
        if (P.Charge < 0)
        {
            if (!L.Refined)
            {
                var da0 = Wrap(L.Ang - P.Ang);
                if (Math.Abs(da0) > 3 * Math.PI / 180)
                {
                    if (da0 > 0) o.TurnRight = true;
                    else o.TurnLeft = true;
                    return o;
                }
                if (!Refine(s, P, L)) return o;
            }
            var da = Wrap(L.Tk - P.Ang);
            if (Math.Abs(da) > Tap / 2)
            {
                if (tick % 2 == 0)
                {
                    if (da > 0) o.TurnRight = true;
                    else o.TurnLeft = true;
                }
                return o;
            }
            if (!prev[s].Green) o.Green = true;
            return o;
        }
        var ph = (P.Charge + 1) % (2 * Meter);
        if (ph < Meter && ph >= L.N) return o;
        o.Green = true;
        return o;
    }

    /// <summary>
    /// Tries angles a few taps either side and meter steps either side of the plan, from where the
    /// striker actually stands. A few simulations a step; true once done.
    /// </summary>
    private bool Refine(int s, Player P, Plan L)
    {
        if (L.RefIndex == 0)
        {
            L.RefK = Tricks ? 8 : 4;
            L.RefD = Tricks ? 3 : 2;
            L.RefN0 = (int)Math.Round(L.Pow * Meter);
            L.RefAng = P.Ang;
            L.BestN = L.RefN0;
        }
        int K = L.RefK, D = L.RefD, n0 = L.RefN0, width = 2 * D + 1, total = (2 * K + 1) * width;
        for (var done = 0; done < Budget * 2 && L.RefIndex < total; done++, L.RefIndex++)
        {
            int k = L.RefIndex / width - K, n = n0 - D + L.RefIndex % width;
            if (n < 1 || n > Meter - 1) continue;
            var a = L.RefAng + k * Tap;
            if (Math.Abs(Wrap(a - Forward(s))) > Arc) continue;
            var v = Value(s, Simulate(s, P.X, a, n / (double)Meter)) - Math.Abs(k) * 0.01 - Math.Abs(n - n0) * 0.01;
            if (v <= L.RefBest) continue;
            L.RefBest = v;
            L.BestK = k;
            L.BestN = n;
        }
        if (L.RefIndex < total) return false;
        var bk = L.BestK + (int)Math.Round(L.Ea / Tap);
        L.N = Math.Clamp(L.BestN + (int)Math.Round(L.Ep * Meter), 1, Meter - 1);
        L.Tk = L.RefAng + bk * Tap;
        L.Score = Math.Max(L.Score, L.RefBest);
        L.Refined = true;
        return true;
    }

    private void Hint()
    {
        if (hint is not { Want: true }) return;
        var A = Think(0, 40);
        if (A.Plan != null) hint = new HintState { X = A.Plan.X, Ang = A.Plan.Ang, Ok = A.Plan.Score > 0 };
    }
}
