namespace Fingerboard;

public enum Kind
{
    Striker,
    /// <summary>Player 1's coins.</summary>
    Cyan,
    /// <summary>Player 2's coins (blockers in Trick Shots).</summary>
    Orange,
    Queen,
}

/// <summary>A coin, the queen or a striker: a disc on the board. Positions are in LED pixels.</summary>
public sealed class Disc
{
    public int Id;
    public Kind Kind;
    public double X, Y, Vx, Vy, R, M;
    public bool In = true;
    /// <summary>A striker waiting at home: it doesn't move, and coins bounce off it like a post.</summary>
    public bool Fixed;
    /// <summary>The seat whose flick last touched this coin, passed on coin to coin (-1: none).</summary>
    public int By = -1;
    /// <summary>Which flick that was, so the newest flick wins when two marks meet.</summary>
    public int Flick;
    public int Seat = -1;
    // Drawing only.
    public int Fall;
    public double FallX, FallY;
    public int Rest;
    public readonly List<(double X, double Y)> Trail = new();

    public bool Moving => In && !Fixed && (Vx != 0 || Vy != 0);

    public Disc Clone() => new()
    {
        Id = Id, Kind = Kind, X = X, Y = Y, Vx = Vx, Vy = Vy, R = R, M = M, In = In, Fixed = Fixed, By = By, Flick = Flick, Seat = Seat,
    };
}

/// <summary>
/// The board and its physics: discs slide with friction, bounce off the cushions and each other, and
/// drop into the four corner pockets. 240 steps a second, so a full-power flick moves under a pixel
/// per step and can't pass through a coin.
/// </summary>
public static class Table
{
    public const double Lo = 2, Hi = 62, Mid = 32;
    public const double CoinR = 2.0, StrikerR = 2.4, CoinM = 1, StrikerM = 2.5, PocketR = 3.0;
    public const double Decel = 60, Damp = 0.4, Stop = 1.5, CoinBounce = 0.9, CushionBounce = 0.75;
    public const int SubSteps = 4;
    public const double Dt = 1.0 / 240;
    public const double MinSpeed = 20, MaxSpeed = 175;
    public static readonly double[] Baseline = { 53, 11 };
    public const double SlideMin = 14, SlideMax = 50;
    public static readonly (double X, double Y)[] Pockets =
    {
        (Lo + 2.6, Lo + 2.6), (Hi - 2.6, Lo + 2.6), (Lo + 2.6, Hi - 2.6), (Hi - 2.6, Hi - 2.6),
    };

    public readonly record struct Hit(double X, double Y, double Speed, Kind A, Kind B, int SeatA, int SeatB);
    public readonly record struct Pot(int Id, int Pocket);

    /// <summary>Advances every disc by one physics step. Hits and pots go into the lists when given.</summary>
    public static void Step(List<Disc> discs, List<Hit>? hits, List<Pot>? pots)
    {
        foreach (var b in discs)
        {
            if (!b.In || b.Fixed) continue;
            var sp = Math.Sqrt(b.Vx * b.Vx + b.Vy * b.Vy);
            if (sp > 0)
            {
                var ns = Math.Max(0, sp - Decel * Dt - sp * Damp * Dt);
                if (ns < Stop && sp < Stop * 2) b.Vx = b.Vy = 0;
                else { b.Vx *= ns / sp; b.Vy *= ns / sp; }
            }
            b.X += b.Vx * Dt;
            b.Y += b.Vy * Dt;
            double lo = Lo + b.R, hi = Hi - b.R;
            if (b.X < lo) { b.X = lo; if (b.Vx < 0) b.Vx = -b.Vx * CushionBounce; }
            if (b.X > hi) { b.X = hi; if (b.Vx > 0) b.Vx = -b.Vx * CushionBounce; }
            if (b.Y < lo) { b.Y = lo; if (b.Vy < 0) b.Vy = -b.Vy * CushionBounce; }
            if (b.Y > hi) { b.Y = hi; if (b.Vy > 0) b.Vy = -b.Vy * CushionBounce; }
        }
        for (var i = 0; i < discs.Count; i++)
        {
            var a = discs[i];
            if (!a.In) continue;
            var am = a.Vx != 0 || a.Vy != 0;
            for (var j = i + 1; j < discs.Count; j++)
            {
                var b = discs[j];
                if (!b.In || a.Fixed && b.Fixed) continue;
                if (!am && b.Vx == 0 && b.Vy == 0) continue;
                double dx = b.X - a.X, dy = b.Y - a.Y, rr = a.R + b.R, d2 = dx * dx + dy * dy;
                if (d2 >= rr * rr || d2 == 0) continue;
                double d = Math.Sqrt(d2), nx = dx / d, ny = dy / d;
                double ia = a.Fixed ? 0 : 1 / a.M, ib = b.Fixed ? 0 : 1 / b.M, over = rr - d;
                a.X -= nx * over * ia / (ia + ib); a.Y -= ny * over * ia / (ia + ib);
                b.X += nx * over * ib / (ia + ib); b.Y += ny * over * ib / (ia + ib);
                var vn = (b.Vx - a.Vx) * nx + (b.Vy - a.Vy) * ny;
                if (vn >= 0) continue;
                var jj = -(1 + CoinBounce) * vn / (ia + ib);
                a.Vx -= jj * nx * ia; a.Vy -= jj * ny * ia;
                b.Vx += jj * nx * ib; b.Vy += jj * ny * ib;
                // Credit: a flicked striker marks what it hits, and marked coins pass the mark on.
                if (a.Kind == Kind.Striker && !a.Fixed) { b.By = a.Seat; b.Flick = a.Flick; }
                else if (b.Kind == Kind.Striker && !b.Fixed) { a.By = b.Seat; a.Flick = b.Flick; }
                else if (a.Kind != Kind.Striker && b.Kind != Kind.Striker)
                {
                    if (a.By >= 0 && !(b.By >= 0 && b.Flick > a.Flick)) { b.By = a.By; b.Flick = a.Flick; }
                    else if (b.By >= 0) { a.By = b.By; a.Flick = b.Flick; }
                }
                if (hits != null && -vn > 45) hits.Add(new Hit((a.X + b.X) / 2, (a.Y + b.Y) / 2, -vn, a.Kind, b.Kind, a.Seat, b.Seat));
            }
        }
        foreach (var b in discs)
        {
            if (!b.In || b.Fixed) continue;
            // A collision can nudge a disc into the cushion; keep it on the board (its bounce comes next step).
            b.X = Math.Clamp(b.X, Lo + b.R, Hi - b.R);
            b.Y = Math.Clamp(b.Y, Lo + b.R, Hi - b.R);
            for (var p = 0; p < 4; p++)
            {
                var (qx, qy) = Pockets[p];
                if ((b.X - qx) * (b.X - qx) + (b.Y - qy) * (b.Y - qy) >= PocketR * PocketR) continue;
                b.In = false;
                b.Vx = b.Vy = 0;
                b.Fall = 12;
                b.FallX = qx;
                b.FallY = qy;
                pots?.Add(new Pot(b.Id, p));
                break;
            }
        }
    }

    public static bool AnyMoving(List<Disc> discs)
    {
        foreach (var b in discs) if (b.Moving) return true;
        return false;
    }

    public static double Wrap(double a)
    {
        while (a > Math.PI) a -= 2 * Math.PI;
        while (a < -Math.PI) a += 2 * Math.PI;
        return a;
    }

    /// <summary>Straight ahead for a seat: up the board for player 1, down it for player 2.</summary>
    public static double Forward(int seat) => seat == 0 ? -Math.PI / 2 : Math.PI / 2;
}
