namespace LunarLander.Bits;

/// <summary>
/// A computer pilot: picks a pad, cruises over the highest ground on the way there, then lets down
/// over it. It only uses the same controls a player has (rotate, thrust, abort), pulsing the engine
/// to get the push it wants. The tests use it to show every moon can be landed on its fuel.
/// <paramref name="sloppiness"/> adds a human wobble: late reactions and a less careful touchdown.
/// </summary>
public sealed class Autopilot
{
    private readonly Random random;
    private readonly float sloppiness;
    private float duty;
    private int lazy;
    private bool committed;

    public Autopilot(Random random, float sloppiness = 0)
    {
        this.random = random;
        this.sloppiness = sloppiness;
    }

    public Pad? Target { get; private set; }

    public void Reset()
    {
        Target = null;
        committed = false;
    }

    public Controls Decide(Craft c, Moon moon, float wind)
    {
        if (!c.Flying) return default;
        Target ??= PickPad(c, moon);
        var pad = Target;
        if (lazy > 0)
        {
            lazy--;
            return default;
        }
        if (sloppiness > 0 && random.NextDouble() < sloppiness * 0.01) lazy = random.Next(4, 14);

        var dx = Moon.Delta(c.X, pad.Center);
        var footY = c.Y + Craft.FootY;
        var below = moon.GroundAt(c.X);
        float vxd, vyd;
        var slack = MathF.Max(0.8f, (pad.W - 2 * Craft.FootX) / 2f - 0.4f);
        // Once lined up it commits to the descent, and only climbs out again if blown well off the pad.
        var window = committed ? slack + 4 : slack + sloppiness * 1.5f;
        committed = MathF.Abs(dx) <= window && MathF.Abs(c.Vx) <= (committed ? 3.5f : 1.8f);
        if (!committed)
        {
            vxd = Math.Clamp(dx * 0.32f, -13, 13);
            // Stay clear of everything between here and the pad, coming down as it gets near.
            var clear = MathF.Min(moon.HighestBetween(c.X, pad.Center), moon.HighestBetween(c.X - 6, c.X + 6 + c.Vx));
            var targetFoot = MathF.Min(clear - 10 - MathF.Abs(dx) * 0.35f, pad.Y - 6);
            vyd = Math.Clamp((targetFoot - footY) * 0.55f, -9, 7);
        }
        else
        {
            vxd = dx * 0.8f;
            var height = pad.Y - footY;
            vyd = Math.Clamp(height * 0.32f, 1.1f + sloppiness * 2.5f, 8);
        }
        if (!committed && footY > below - 5 && MathF.Abs(below - pad.Y) > 0.5f) vyd = MathF.Min(vyd, -3); // about to clip a rock: climb

        var ax = (vxd - c.Vx) * 1.5f - wind;
        var ay = (vyd - c.Vy) * 1.8f;
        var tx = ax;
        var ty = ay - moon.Gravity;
        var height2 = pad.Y - footY;
        var input = new Controls();
        float want;
        if (ty >= 0)
        {
            want = 0;
            duty = 0;
        }
        else
        {
            want = MathF.Atan2(tx, -ty);
            var limit = MathF.Abs(dx) < 4 && height2 < 16 ? (height2 < 2 ? 0.1f : 0.19f) : 1.0f;
            want = Math.Clamp(want, -limit, limit);
            var need = MathF.Sqrt(tx * tx + ty * ty) / Craft.ThrustAcc;
            if (MathF.Abs(c.Angle - want) < 0.4f)
            {
                duty += Math.Min(1, need);
                if (duty >= 1)
                {
                    duty -= 1;
                    input.Thrust = true;
                }
            }
        }
        if (c.Angle < want - 0.03f) input.Right = true;
        else if (c.Angle > want + 0.03f) input.Left = true;
        if (height2 < 9 && c.Vy > Craft.SafeVy - 0.5f && c.Fuel > 0) input.Abort = true;
        return input;
    }

    private Pad PickPad(Craft c, Moon moon)
    {
        Pad best = moon.Pads[0];
        var bestScore = float.MinValue;
        foreach (var p in moon.Pads)
        {
            var d = MathF.Abs(Moon.Delta(c.X, p.Center));
            // In wind, a careful pilot takes a pad with room to drift.
            var windy = moon.Kind == MoonKind.Frost && p.W < 14 ? 8 : 0;
            var score = p.Mult * 2 - d / 40 - windy + (float)random.NextDouble() * sloppiness * 3;
            if (score > bestScore)
            {
                bestScore = score;
                best = p;
            }
        }
        return best;
    }
}
