namespace MetroRush.Bits;

/// <summary>
/// Plays a run for the sim: keeps to the lane that stays clear of trains longest, moving only through
/// lanes it can pass right now, jumps hurdles and slides gates at the last moment, and drifts towards
/// coin lines when nothing threatens. With a fumble chance above zero it sometimes ignores a hazard,
/// to show what crashes look like.
/// </summary>
public static class Autopilot
{
    private const float StepTime = 0.16f, Danger = 0.6f;

    public static RunInput Decide(Run r, Random dice, double fumble = 0)
    {
        var input = new RunInput();
        var sp = MathF.Max(1, r.Speed);
        Span<float> clear = stackalloc float[3];
        for (var l = -1; l <= 1; l++) clear[l + 1] = TimeClear(r, l);

        var here = clear[r.Lane + 1];
        var target = r.Lane;
        var threat = here < Danger ? Nearest(r, r.Lane) : null;
        if (threat != null && threat.AiMiss < 0) threat.AiMiss = dice.NextDouble() < fumble ? 1 : 0;
        if (threat is { AiMiss: 0 })
        {
            var best = here;
            for (var l = -1; l <= 1; l++)
            {
                if (l == r.Lane || !Reachable(r, clear, l)) continue;
                if (clear[l + 1] > best + 0.05f || clear[l + 1] >= best && Math.Abs(l - r.Lane) < Math.Abs(target - r.Lane))
                {
                    best = clear[l + 1];
                    target = l;
                }
            }
        }
        else if (threat == null && r.Time - r.LastMoveTime > 1.0f)
        {
            var mine = r.Things.Any(o => o.K == Kind.Coin && !o.Got && o.Lane == r.Lane && o.S0 > r.Dist && o.S0 < r.Dist + 22);
            if (!mine)
                foreach (var l in new[] { r.Lane - 1, r.Lane + 1 })
                {
                    if (l < -1 || l > 1 || clear[l + 1] < 1.6f) continue;
                    if (!r.Things.Any(o => o.K == Kind.Coin && !o.Got && o.Lane == l && o.S0 > r.Dist + 6 && o.S0 < r.Dist + 22)) continue;
                    target = l;
                    break;
                }
        }
        // Between threats, drift back to the middle: from there every lane is one step away.
        if (threat == null && target == r.Lane && r.Lane != 0 && clear[1] > 0.9f && clear[r.Lane + 1] < 3 && Reachable(r, clear, 0)) target = 0;
        input.Left = target < r.Lane;
        input.Right = target > r.Lane;

        foreach (var o in r.Things)
        {
            if (o.Lane != r.Lane || o.Hit || o.K is not (Kind.Hurdle or Kind.Gate)) continue;
            var tt = (o.S0 - r.Dist) / sp;
            if (tt <= 0 || tt > 0.3f) continue;
            if (o.AiMiss < 0) o.AiMiss = dice.NextDouble() < fumble ? 1 : 0;
            if (o.AiMiss == 1) continue;
            if (o.K == Kind.Hurdle && !r.Jumping && tt < 0.3f) input.Jump = true;
            if (o.K == Kind.Gate && !r.Sliding && tt < 0.26f) input.Slide = true;
        }
        return input;
    }

    /// <summary>Seconds until a train fills this lane where the runner is (0 if one is alongside now).</summary>
    private static float TimeClear(Run r, int lane)
    {
        var t = 9f;
        foreach (var o in r.Things)
        {
            if (o.K != Kind.Train || o.Hit || o.Lane != lane || o.S0 + o.Len < r.Dist - 0.8f) continue;
            if (o.S0 <= r.Dist + 0.6f) return 0;
            t = MathF.Min(t, (o.S0 - r.Dist) / (r.Speed + o.V));
        }
        return t;
    }

    private static Thing? Nearest(Run r, int lane) =>
        r.Things.Where(o => o.K == Kind.Train && !o.Hit && o.Lane == lane && o.S0 + o.Len > r.Dist - 0.8f).MinBy(o => o.S0);

    /// <summary>Every lane on the way (and the lane itself) must stay clear while the runner crosses it.</summary>
    private static bool Reachable(Run r, Span<float> clear, int lane)
    {
        var step = Math.Sign(lane - r.Lane);
        var n = 1;
        for (var l = r.Lane + step; ; l += step, n++)
        {
            if (clear[l + 1] < StepTime * (n + 1)) return false;
            if (l == lane) return true;
        }
    }
}
