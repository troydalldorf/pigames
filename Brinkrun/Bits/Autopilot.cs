namespace Brinkrun.Bits;

/// <summary>
/// Plays a run the way a steady player would: turns inside the perfect zone, jumps just before
/// gaps, slides under pipes, steps out of lanes with boxes, vents or lightning, centres before beams,
/// and drifts towards sparks. The sim uses it to show every course can be run.
/// </summary>
public static class Autopilot
{
    public static RunInput Decide(Run r, int tick)
    {
        var input = new RunInput();
        if (r.Dying || r.Out) return input;
        var g = r.Seg;
        var v = r.V;
        if (g.Opts.Length > 0 && r.S > g.Len - 2.6f && r.TurnQueued == 0)
        {
            // At a fork, the gem branch (right) when the flare meter wants filling, else the spark river.
            Press(ref input, g.Opts.Length > 1 && r.Meter < Run.MeterFull / 2 ? 1 : g.Opts[0]);
            return input;
        }
        foreach (var (a, _) in g.Gaps)
        {
            var d = a - r.S;
            if (d > 0 && d < v * 0.09f + 0.5f && r.OnGround) input.Jump = true;
        }
        Span<bool> danger = stackalloc bool[3];
        Item? spark = null;
        foreach (var it in g.Items)
        {
            var d = it.S - r.S;
            if (it.Kind == ItemKind.Pipe && !it.Smashed && d > 0 && d < v * 0.2f + 0.4f && r.SlideLeft == 0) input.Slide = true;
            if (d < -1.5f || d > v * 0.75f + 2.5f) continue;
            if (it.Kind == ItemKind.Block && !it.Smashed) danger[it.Lane + 1] = true;
            if (it.Kind is ItemKind.Vent or ItemKind.Bolt) danger[it.Lane + 1] = true;
            if (it.Kind is ItemKind.Spark or ItemKind.Gem && !it.Got && d > 2 && spark == null) spark = it;
        }
        foreach (var (a, b) in g.Beams)
            if (a - r.S < v * 0.8f + 3 && b > r.S)
            {
                if (r.Lane != 0) Press(ref input, -Math.Sign(r.Lane));
                return input;
            }
        if (r.FlareReady && danger[r.Lane + 1]) input.Flare = true;
        if (danger[r.Lane + 1])
        {
            foreach (var lane in new[] { r.Lane - 1, r.Lane + 1 })
                if (lane is >= -1 and <= 1 && !danger[lane + 1])
                {
                    Press(ref input, lane - r.Lane);
                    return input;
                }
            if (r.Lane != 0 && !danger[1]) Press(ref input, -Math.Sign(r.Lane));
        }
        else if (spark != null && spark.Lane != r.Lane && tick % 6 == 0)
        {
            var step = Math.Sign(spark.Lane - r.Lane);
            if (!danger[r.Lane + step + 1]) Press(ref input, step);
        }
        return input;
    }

    private static void Press(ref RunInput input, int sign)
    {
        if (sign < 0) input.Left = true;
        else input.Right = true;
    }
}
