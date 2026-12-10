namespace Jaywalker.Bits;

/// <summary>
/// A computer walker, for the simulator: looks a few ticks ahead at where the traffic will be and hops
/// forward when the landing is clear, otherwise waits, sidesteps or backs off. With a blunder rate it
/// sometimes just goes, like a person in a hurry.
/// </summary>
public class JayBot
{
    public const int HopTicks = 4, Horizon = 6;
    private readonly Random random;
    private readonly float blunderRate;

    public JayBot(Random random, float blunderRate = 0)
    {
        this.random = random;
        this.blunderRate = blunderRate;
    }

    /// <param name="wall">The Paver's edge in rows, or NaN when there is none (Crossfire).</param>
    public Move Decide(Street street, Jay jay, float wall)
    {
        var f = jay.Forward;
        var ahead = f > 0 ? Move.Up : Move.Down;
        var back = f > 0 ? Move.Down : Move.Up;
        if (blunderRate > 0 && random.NextDouble() < blunderRate) return ahead;
        var hurry = !float.IsNaN(wall) && wall > jay.R - 2.5f;

        if (HopClear(street, jay, f, 0)) return ahead;
        var stay = Clear(street, street[jay.R], jay.C, 1, Horizon);
        if (stay && !hurry) return Move.None;
        var toCentre = jay.C < Street.Columns / 2f ? 1 : -1;
        foreach (var dc in new[] { toCentre, -toCentre })
            if (HopClear(street, jay, 0, dc)) return dc > 0 ? Move.Right : Move.Left;
        if (stay) return Move.None;
        var backRow = jay.R - f;
        if ((float.IsNaN(wall) || backRow > wall + 1) && HopClear(street, jay, -f, 0)) return back;
        return ahead;
    }

    public bool WantsStomp(Jay jay, float wall) => jay.Stomps > 0 && !float.IsNaN(wall) && wall > jay.R - 1.2f;

    private static bool HopClear(Street street, Jay jay, int dr, int dc)
    {
        var tr = jay.R + dr;
        if (tr < 0 || tr >= street.Count) return false;
        var row = street[tr];
        var tc = jay.C + dc;
        if (row.Kind != RowKind.River) tc = MathF.Round(tc);
        if (tc < 0 || tc > Street.Columns - 1) return false;
        return Clear(street, row, tc, HopTicks / 2, HopTicks + Horizon);   // Traffic hits mid-hop too.
    }

    /// <summary>Whether standing at column c of this row stays safe from tick t0 to t1.</summary>
    private static bool Clear(Street street, Row row, float c, int t0, int t1)
    {
        if (row.Safe) return true;
        if (row.Kind == RowKind.River)
        {
            var pc = c + 0.5f;
            foreach (var v in row.Vehicles)
            {
                var x = street.PredictX(row, v, t0);
                if (pc <= x + 0.3f || pc >= x + v.Length - 0.3f) continue;
                var drift = street.Velocity(row, v) * (t1 - t0);
                return c + drift > -0.2f && c + drift < Street.Columns - 0.8f;
            }
            return false;
        }
        if (row.Kind == RowKind.Rail && !Street.HasTrain(row) && row.TrainTimer - t1 * street.Rush < 2) return false;
        for (var t = t0; t <= t1; t++)
        {
            foreach (var v in row.Vehicles)
            {
                var x = street.PredictX(row, v, t);
                if (c + 0.5f > x - 0.35f && c + 0.5f < x + v.Length + 0.35f) return false;
            }
        }
        return true;
    }
}
