using Core.Sounds;

namespace DragonEgg;

public sealed partial class DragonEggGame
{
    // Table geometry is written for the bottom seat. The top seat (co-op) is the same table turned 180 degrees.
    private const float HingeX = 12, HingeY = 50, BladeLength = 16.8f;
    private const float Gravity = 0.055f, MaxSpeed = 3.1f, BallRadius = 1.1f;
    private const int Substeps = 6;
    // The inlane guide starts at this post. Between it and the wall is the outlane, which drains.
    private const int GuideTopX = 7, GuideTopY = 44;
    // A real flipper is steep and the ball is heavy. On this small, gently tilted table the ball
    // would creep along a blade, so a resting ball gets extra downhill pull and a flip extra punch.
    private const float RollPull = 0.05f, FlipPower = 1.3f;
    private static readonly float RestAngle = MathF.Atan2(5, 16), RaisedAngle = MathF.Atan2(-6, 16);

    private static float BladeAngle(float lift) => RestAngle + (RaisedAngle - RestAngle) * lift;

    /// <summary>A point a fraction <paramref name="s"/> of the way from hinge to tip, in seat coordinates.</summary>
    internal static (float X, float Y) BladePoint(int hand, float lift, float s)
    {
        var angle = BladeAngle(lift);
        var hingeX = hand == 1 ? HingeX : 63 - HingeX;
        return (hingeX + hand * s * BladeLength * MathF.Cos(angle), HingeY + s * BladeLength * MathF.Sin(angle));
    }

    private void MoveBall(Ball b)
    {
        for (var part = 0; part < Substeps; part++)
        {
            var dt = 1f / Substeps;
            b.Vy += (!coop || b.Y >= 31.5f ? Gravity : -Gravity) * dt;
            ClampSpeed(b);
            b.X += b.Vx * dt;
            b.Y += b.Vy * dt;
            if (b.X < 3 || b.X > 60)
            {
                b.X = Math.Clamp(b.X, 3, 60);
                b.Vx = b.X == 3 ? Math.Abs(b.Vx) * 0.8f : -Math.Abs(b.Vx) * 0.8f;
            }
            if (!coop) BankReturn(b);
            foreach (var c in crystals)
            {
                var dx = b.X - c.X;
                var dy = b.Y - c.Y;
                var distance = MathF.Sqrt(dx * dx + dy * dy);
                if (distance >= 4.6f || distance < 0.001f) continue;
                var nx = dx / distance;
                var ny = dy / distance;
                b.X = c.X + 4.65f * nx;
                b.Y = c.Y + 4.65f * ny;
                var normalSpeed = b.Vx * nx + b.Vy * ny;
                if (normalSpeed >= 0) continue;
                // Powered bumpers give a slow grazing ball enough energy to leave the jewel.
                var kick = 1.25f - normalSpeed;
                b.Vx += kick * nx;
                b.Vy += kick * ny;
                ClampSpeed(b);
                HitCrystal(c);
                if (hatchTick > 0) return;
            }
            var seat = coop && b.Y < 31.5f ? 1 : 0;
            CollideEnd(b, seat, (part + 1f) / Substeps);
        }
    }

    private static void ClampSpeed(Ball b)
    {
        var speed = MathF.Sqrt(b.Vx * b.Vx + b.Vy * b.Vy);
        if (speed <= MaxSpeed) return;
        b.Vx *= MaxSpeed / speed;
        b.Vy *= MaxSpeed / speed;
    }

    // An arched far cushion feeds either side lane. Use the normal of the same curve we draw.
    private static float BankY(float x) => 7 + 0.007f * (x - 31.5f) * (x - 31.5f);

    private static void BankReturn(Ball b)
    {
        var surface = BankY(b.X) + 1;
        if (b.Y >= surface) return;
        b.Y = surface;
        var slope = 0.014f * (b.X - 31.5f);
        var normalSpeed = (-slope * b.Vx + b.Vy) / (1 + slope * slope);
        if (normalSpeed >= 0) return;
        b.Vx += 1.8f * normalSpeed * slope;
        b.Vy -= 1.8f * normalSpeed;
    }

    /// <summary>Inlane guides and both flippers at one end, worked out in that seat's own coordinates.</summary>
    private void CollideEnd(Ball b, int seat, float fraction)
    {
        var x = FromSeat(b.X, seat);
        var y = FromSeat(b.Y, seat);
        var vx = FromVelocity(b.Vx, seat);
        var vy = FromVelocity(b.Vy, seat);
        var end = ends[seat];
        for (var i = 0; i < 2; i++)
        {
            var hand = i == 0 ? 1 : -1;
            var guideTop = hand == 1 ? GuideTopX : 63f - GuideTopX;
            Segment(ref x, ref y, ref vx, ref vy, guideTop, GuideTopY, hand == 1 ? HingeX : 63 - HingeX, HingeY, 0, 0, 0.3f, out _);

            var flipper = end.Flippers[i];
            var lift = flipper.Before + (flipper.Lift - flipper.Before) * fraction;
            var (hx, hy) = BladePoint(hand, lift, 0);
            var (tx, ty) = BladePoint(hand, lift, 1);
            // Surface speed along the blade, per tick, from how far it turned this tick.
            var (bx, by) = BladePoint(hand, flipper.Before, 1);
            var (ax, ay) = BladePoint(hand, flipper.Lift, 1);
            if (!Segment(ref x, ref y, ref vx, ref vy, hx, hy, tx, ty, (ax - bx) * FlipPower, (ay - by) * FlipPower, 0.25f, out var along)) continue;
            var downhill = ty > hy ? 1 : -1;
            var length = MathF.Sqrt((tx - hx) * (tx - hx) + (ty - hy) * (ty - hy));
            vx += downhill * (tx - hx) / length * RollPull / Substeps;
            vy += downhill * (ty - hy) / length * RollPull / Substeps;
            if (flipper.Lift > flipper.Before && along > 0.15f && b.KickCooldown == 0)
            {
                b.KickCooldown = 4;
                if (along >= 0.78f)
                {
                    // A late, tip-of-the-blade flip: the hardest, flattest shot on the table.
                    b.Comet = 18;
                    Sfx.Play(Sfx.Zap, 0.6f);
                    FinalScore += 10;
                }
            }
        }
        b.X = FromSeat(x, seat);
        b.Y = FromSeat(y, seat);
        b.Vx = FromVelocity(vx, seat);
        b.Vy = FromVelocity(vy, seat);
        ClampSpeed(b);
    }

    /// <summary>
    /// Pushes the ball out of the top face of a segment and bounces it off a surface moving at
    /// (tipVx, tipVy) at its far end, scaled linearly from zero at the near end (a hinged blade).
    /// A ball up to three pixels under the face is treated as having passed through it this substep.
    /// </summary>
    private static bool Segment(ref float x, ref float y, ref float vx, ref float vy,
        float x0, float y0, float x1, float y1, float tipVx, float tipVy, float bounce, out float along)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var lengthSquared = dx * dx + dy * dy;
        along = Math.Clamp(((x - x0) * dx + (y - y0) * dy) / lengthSquared, 0, 1);
        var cx = x0 + along * dx;
        var cy = y0 + along * dy;
        var length = MathF.Sqrt(lengthSquared);
        // The face normal points up the table, away from the drain.
        var nx = dy / length;
        var ny = -dx / length;
        if (ny > 0) (nx, ny) = (-nx, -ny);
        var ox = x - cx;
        var oy = y - cy;
        var side = ox * nx + oy * ny;
        var inside = along > 0 && along < 1;
        if (inside)
        {
            if (side >= BallRadius || side < -3) return false;
            // Only a ball that was above the face a substep ago has passed through it. One that was
            // already underneath, falling past a tip into the drain, is not scooped back up.
            var closing = (vx - tipVx * along) * nx + (vy - tipVy * along) * ny;
            if (side - closing / Substeps < -0.3f) return false;
        }
        else
        {
            var distance = MathF.Sqrt(ox * ox + oy * oy);
            if (distance >= BallRadius || distance < 0.001f) return false;
            nx = ox / distance;
            ny = oy / distance;
        }
        x = cx + nx * BallRadius;
        y = cy + ny * BallRadius;
        var sx = tipVx * along;
        var sy = tipVy * along;
        var rx = vx - sx;
        var ry = vy - sy;
        var normalSpeed = rx * nx + ry * ny;
        if (normalSpeed < 0)
        {
            rx -= (1 + bounce) * normalSpeed * nx;
            ry -= (1 + bounce) * normalSpeed * ny;
        }
        vx = rx + sx;
        vy = ry + sy;
        return true;
    }
}
