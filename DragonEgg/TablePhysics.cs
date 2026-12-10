namespace DragonEgg;

public sealed partial class DragonEggGame
{
    private const float HingeX = 12, HingeY = 50, BladeLength = 16;
    private const float Gravity = 0.055f;
    private static float BladeY(float travel, float lift) => HingeY + travel * (5 - 11 * lift);
    private static float GuideY(float x) => 42 + (x - 2) * 0.8f;

    private void MoveBall(Ball b)
    {
        if (b.Seat >= 0)
        {
            RideBlade(b);
            return;
        }
        // Less than two pixels per substep, even on the fastest bumper rebound.
        for (var part = 0; part < 2; part++)
        {
            var oldY = b.Y;
            b.Vy += (!coop || b.Y >= 31.5f ? Gravity : -Gravity) * 0.5f;
            b.Vy = Math.Clamp(b.Vy, -2.8f, 2.8f);
            b.X += b.Vx * 0.5f;
            b.Y += b.Vy * 0.5f;
            if (b.X < 3 || b.X > 60)
            {
                b.X = Math.Clamp(b.X, 3, 60);
                b.Vx = b.X == 3 ? Math.Abs(b.Vx) : -Math.Abs(b.Vx);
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
                b.Vx = Math.Clamp(b.Vx + kick * nx, -2.5f, 2.5f);
                b.Vy = Math.Clamp(b.Vy + kick * ny, -2.8f, 2.8f);
                HitCrystal(c);
                if (hatchTick > 0) return;
            }
            var seat = coop && b.Y < 31.5f ? 1 : 0;
            if (TouchFlipper(b, seat, oldY)) return;
        }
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

    private bool TouchFlipper(Ball b, int seat, float oldY)
    {
        var x = FromSeat(b.X, seat);
        var y = FromSeat(b.Y, seat);
        var hand = x < 31.5f ? 1 : -1;
        var inset = hand == 1 ? x : 63 - x;
        if (inset < HingeX)
        {
            var guide = GuideY(inset) - 1;
            if (y < guide || FromSeat(oldY, seat) > guide + 2) return false;
            b.Y = FromSeat(guide, seat);
            b.Vx = FromVelocity(hand * 0.85f, seat);
            b.Vy = FromVelocity(0.7f, seat);
            return false;
        }

        var travel = (inset - HingeX) / BladeLength;
        if (travel > 1.03f || FromVelocity(b.Vy, seat) < 0) return false;
        var end = ends[seat];
        var top = BladeY(travel, end.Lift) - 1;
        // A rising blade sweeps the whole space between its resting and raised positions.
        if (y < top - 0.5f || FromSeat(oldY, seat) > BladeY(travel, 0) + 1) return false;
        b.Seat = seat;
        b.Hand = hand;
        b.Travel = Math.Clamp(travel, 0, 1);
        RideBlade(b);
        return true;
    }

    private void RideBlade(Ball b)
    {
        var seat = b.Seat;
        var end = ends[seat];
        var inset = HingeX + BladeLength * b.Travel;
        b.X = FromSeat(b.Hand == 1 ? inset : 63 - inset, seat);
        b.Y = FromSeat(BladeY(b.Travel, end.Lift) - 1, seat);
        if (end.Firing)
        {
            // Early flips go almost straight up. Farther out, the faster blade sends a cross-shot.
            var vx = b.Hand * (2.25f * b.Travel - 0.55f);
            var vy = -(1.05f + 2.0f * b.Travel);
            if (b.Travel >= 0.84f)
            {
                vx = -b.Hand * 2.3f;
                vy = -2.35f;
                b.Comet = 18;
                FinalScore += 10;
            }
            b.Vx = FromVelocity(vx, seat);
            b.Vy = FromVelocity(vy, seat);
            b.Y -= FromVelocity(1, seat);
            b.Seat = -1;
            return;
        }
        // Hold to trap near the hinge. Release to roll toward the tip and choose a shot.
        b.Travel = Math.Max(0.12f, b.Travel + (end.Held ? -0.04f : 0.045f));
        if (b.Travel <= 1.04f) return;
        b.Seat = -1;
        b.Vx = FromVelocity(b.Hand * 0.72f, seat);
        b.Vy = FromVelocity(0.65f, seat);
    }
}
