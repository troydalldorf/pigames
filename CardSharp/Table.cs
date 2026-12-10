using Core.Effects;

namespace CardSharp;

internal enum Part { Wall, Post, Bumper, Sling, Card }

/// <summary>A line with a thickness. Walls, posts, bumpers, slingshots and cards are all capsules.</summary>
internal sealed class Capsule
{
    public Capsule(Part part, float x0, float y0, float x1, float y1, float radius = 0.5f, float bounce = 0.35f, int index = 0) =>
        (Part, X0, Y0, X1, Y1, Radius, Bounce, Index) = (part, x0, y0, x1, y1, radius, bounce, index);
    public readonly Part Part;
    public readonly float X0, Y0, X1, Y1, Radius, Bounce;
    public readonly int Index;
    public bool Active = true;
    public int Flash;
}

internal sealed class Ball
{
    public Ball(float x, float y) => (X, Y) = (x, y);
    // X and Y are the centre of the 2x2 ball.
    public float X, Y, Vx, Vy;
    public int KickCooldown;
    public readonly Trail Trail = new(4);
}

internal sealed class Flipper
{
    public bool Held, Pending;
    public int Up;
    // Lift at the start and end of the current tick, 0 resting and 1 fully raised.
    public float Before, Lift;
}

/// <summary>
/// The playfield, 64 wide and 104 tall, gravity down. The field runs from the left wall (x 2) to the
/// plunger-lane wall (x 55) and is symmetric about x 28.5; the plunger lane is x 55 to 61.
/// </summary>
internal sealed class Table
{
    public const int Height = 104;
    public const float BallRadius = 1.1f, Gravity = 0.05f, MaxSpeed = 3.6f;
    public const float HingeY = 91, BladeLength = 13.6f, LaneDividerX = 55, LaneX = 58, PlungerY = 100;
    public const float RolloverY = 16;
    public static readonly (int X0, int Y0, int X1, int Y1) Deflector = (2, 27, 9, 34);
    public static readonly float[] HingeX = { 12, 45 };
    public static readonly int[] LaneCentres = { 18, 28, 38, 48 };
    // Posts between the top lanes. The last lane runs from the last post to the plunger-lane wall.
    public static readonly int[] PostX = { 13, 23, 33, 43 };
    public static readonly (float X, float Y)[] BumperSpots = { (19, 33), (38, 33), (28.5f, 43) };
    public static readonly float[] CardX = { 9, 21, 36, 48 };
    public const float CardTop = 57.5f, CardBottom = 60.5f, CardHalfWidth = 2.5f;
    private const int Substeps = 8;
    private const float RollPull = 0.05f, FlipPower = 1.3f, SlingKick = 1.5f, BumperKick = 1.35f;
    private static readonly float RestAngle = MathF.Atan2(5, 16), RaisedAngle = MathF.Atan2(-6, 16);

    public readonly List<Capsule> Parts = new();
    public readonly Capsule[] Cards = new Capsule[4];
    public readonly Capsule[] Bumpers = new Capsule[3];
    public readonly Capsule[] Slings = new Capsule[2];
    public readonly Flipper[] Flippers = { new(), new() };
    /// <summary>The arch over the top, as the points it is drawn through.</summary>
    public readonly List<(float X, float Y)> Arch = new();

    /// <summary>Something was struck hard enough to count.</summary>
    public Action<Capsule>? Hit;
    /// <summary>The ball rolled down through a top lane, 0 to 3 from the left.</summary>
    public Action<int>? Rollover;

    public Table()
    {
        for (var a = 180; a >= 0; a -= 12)
        {
            var t = a * MathF.PI / 180;
            Arch.Add((31.5f + 29.5f * MathF.Cos(t), 24 - 21 * MathF.Sin(t)));
        }
        for (var i = 1; i < Arch.Count; i++)
            Parts.Add(new Capsule(Part.Wall, Arch[i - 1].X, Arch[i - 1].Y, Arch[i].X, Arch[i].Y, bounce: 0.6f));
        Parts.Add(new Capsule(Part.Wall, 2, 24, 2, Height + 4));
        Parts.Add(new Capsule(Part.Wall, 61, 24, 61, Height + 4));
        Parts.Add(new Capsule(Part.Wall, LaneDividerX, 32, LaneDividerX, Height + 4));

        // Under the far end of the arch, a deflector turns a ball that rode all the way round into the bumpers.
        Parts.Add(new Capsule(Part.Wall, Deflector.X0, Deflector.Y0, Deflector.X1, Deflector.Y1, 0.6f, 0.55f));
        foreach (var x in PostX)
            Parts.Add(new Capsule(Part.Post, x, 13, x, 18, 0.6f, 0.5f));
        for (var i = 0; i < 3; i++)
            Parts.Add(Bumpers[i] = new Capsule(Part.Bumper, BumperSpots[i].X, BumperSpots[i].Y, BumperSpots[i].X, BumperSpots[i].Y, 3, 0.4f, i));
        for (var i = 0; i < 4; i++)
            Parts.Add(Cards[i] = new Capsule(Part.Card, CardX[i], CardTop, CardX[i], CardBottom, CardHalfWidth, 0.3f, i));

        // Slingshots: a triangle each side whose inner face kicks. Then the inlane guide down to the flipper.
        foreach (var side in new[] { 0, 1 })
        {
            float X(float x) => side == 0 ? x : 57 - x;
            Parts.Add(new Capsule(Part.Wall, X(7), 70, X(7), 80));
            Parts.Add(new Capsule(Part.Wall, X(7), 80, X(13), 84));
            Parts.Add(Slings[side] = new Capsule(Part.Sling, X(7), 70, X(13), 84, 0.5f, 0.3f, side));
            Parts.Add(new Capsule(Part.Wall, X(7), 85, HingeX[side], HingeY, 0.5f, 0.25f));
        }
    }

    private static float BladeAngle(float lift) => RestAngle + (RaisedAngle - RestAngle) * lift;

    /// <summary>A point a fraction <paramref name="s"/> of the way from hinge to tip. Side 0 is the left flipper.</summary>
    public static (float X, float Y) BladePoint(int side, float lift, float s)
    {
        var angle = BladeAngle(lift);
        var hand = side == 0 ? 1 : -1;
        return (HingeX[side] + hand * s * BladeLength * MathF.Cos(angle), HingeY + s * BladeLength * MathF.Sin(angle));
    }

    public static bool InPlungerLane(Ball b) => b.X > LaneDividerX;

    /// <summary>Where the ball rests on the plunger, pulled back by <paramref name="pull"/>.</summary>
    public static float PlungerTop(float pull) => PlungerY + 3 * pull - BallRadius;

    public void UpdateFlippers()
    {
        foreach (var f in Flippers)
        {
            // A tap between two controller reads still gives a full flip.
            if (f.Pending) f.Up = 4;
            f.Pending = false;
            f.Before = f.Lift;
            f.Lift = Math.Clamp(f.Lift + (f.Held || f.Up > 0 ? 0.5f : -0.2f), 0, 1);
            if (f.Up > 0) f.Up--;
        }
    }

    public void Move(Ball b, float pull)
    {
        if (b.KickCooldown > 0) b.KickCooldown--;
        for (var part = 0; part < Substeps; part++)
        {
            var dt = 1f / Substeps;
            var oldY = b.Y;
            b.Vy += Gravity * dt;
            b.X += b.Vx * dt;
            b.Y += b.Vy * dt;
            if (InPlungerLane(b) && b.Y > PlungerTop(pull))
            {
                // The plunger only stops a ball coming down onto it.
                b.Y = PlungerTop(pull);
                if (b.Vy > 0) b.Vy = 0;
                b.Vx = 0;
            }
            if (oldY < RolloverY && b.Y >= RolloverY && b.Vy > 0)
                for (var lane = 0; lane < 4; lane++)
                    if (Math.Abs(b.X - LaneCentres[lane]) < 5)
                        Rollover?.Invoke(lane);
            foreach (var c in Parts)
                if (c.Active) Collide(b, c);
            for (var side = 0; side < 2; side++)
                Blade(b, side, (part + 1f) / Substeps);
            ClampSpeed(b);
        }
    }

    private static void ClampSpeed(Ball b)
    {
        var speed = MathF.Sqrt(b.Vx * b.Vx + b.Vy * b.Vy);
        if (speed <= MaxSpeed) return;
        b.Vx *= MaxSpeed / speed;
        b.Vy *= MaxSpeed / speed;
    }

    private void Collide(Ball b, Capsule c)
    {
        var dx = c.X1 - c.X0;
        var dy = c.Y1 - c.Y0;
        var lengthSquared = dx * dx + dy * dy;
        var t = lengthSquared < 1e-6f ? 0 : Math.Clamp(((b.X - c.X0) * dx + (b.Y - c.Y0) * dy) / lengthSquared, 0, 1);
        var ox = b.X - (c.X0 + t * dx);
        var oy = b.Y - (c.Y0 + t * dy);
        var reach = BallRadius + c.Radius;
        var distanceSquared = ox * ox + oy * oy;
        if (distanceSquared >= reach * reach) return;
        var distance = MathF.Sqrt(distanceSquared);
        float nx, ny;
        if (distance < 1e-4f)
        {
            // Dead centre: push away from the way the ball came in.
            var speed = MathF.Max(1e-4f, MathF.Sqrt(b.Vx * b.Vx + b.Vy * b.Vy));
            (nx, ny) = (-b.Vx / speed, -b.Vy / speed);
        }
        else (nx, ny) = (ox / distance, oy / distance);
        b.X += nx * (reach - distance);
        b.Y += ny * (reach - distance);
        var normalSpeed = b.Vx * nx + b.Vy * ny;
        if (normalSpeed >= 0) return;
        b.Vx -= (1 + c.Bounce) * normalSpeed * nx;
        b.Vy -= (1 + c.Bounce) * normalSpeed * ny;
        switch (c.Part)
        {
            case Part.Bumper:
                b.Vx += BumperKick * nx;
                b.Vy += BumperKick * ny;
                break;
            case Part.Sling when normalSpeed < -0.3f:
                b.Vx += SlingKick * nx;
                b.Vy += SlingKick * ny;
                break;
            case Part.Sling:
            case Part.Wall:
            case Part.Post:
                return;
        }
        c.Flash = 6;
        Hit?.Invoke(c);
    }

    /// <summary>
    /// The top face of a flipper. A ball up to three pixels under the face, that was above it a
    /// substep ago, has been swept through by the rising blade and is put back on top.
    /// </summary>
    private void Blade(Ball b, int side, float fraction)
    {
        var f = Flippers[side];
        var lift = f.Before + (f.Lift - f.Before) * fraction;
        var (x0, y0) = BladePoint(side, lift, 0);
        var (x1, y1) = BladePoint(side, lift, 1);
        // Surface speed of the tip, per tick, from how far it turned this tick.
        var (bx, by) = BladePoint(side, f.Before, 1);
        var (ax, ay) = BladePoint(side, f.Lift, 1);
        var tipVx = (ax - bx) * FlipPower;
        var tipVy = (ay - by) * FlipPower;

        var dx = x1 - x0;
        var dy = y1 - y0;
        var lengthSquared = dx * dx + dy * dy;
        var along = Math.Clamp(((b.X - x0) * dx + (b.Y - y0) * dy) / lengthSquared, 0, 1);
        var cx = x0 + along * dx;
        var cy = y0 + along * dy;
        var length = MathF.Sqrt(lengthSquared);
        var nx = dy / length;
        var ny = -dx / length;
        if (ny > 0) (nx, ny) = (-nx, -ny);
        var ox = b.X - cx;
        var oy = b.Y - cy;
        var sideDistance = ox * nx + oy * ny;
        if (along > 0 && along < 1)
        {
            if (sideDistance >= BallRadius || sideDistance < -3) return;
            var closing = (b.Vx - tipVx * along) * nx + (b.Vy - tipVy * along) * ny;
            if (sideDistance - closing / Substeps < -0.3f) return;
        }
        else
        {
            var distance = MathF.Sqrt(ox * ox + oy * oy);
            if (distance >= BallRadius || distance < 1e-3f) return;
            nx = ox / distance;
            ny = oy / distance;
        }
        b.X = cx + nx * BallRadius;
        b.Y = cy + ny * BallRadius;
        var sx = tipVx * along;
        var sy = tipVy * along;
        var rx = b.Vx - sx;
        var ry = b.Vy - sy;
        var normalSpeed = rx * nx + ry * ny;
        if (normalSpeed < 0)
        {
            rx -= 1.25f * normalSpeed * nx;
            ry -= 1.25f * normalSpeed * ny;
        }
        b.Vx = rx + sx;
        b.Vy = ry + sy;
        // A resting blade is steep on a real table; here the ball gets extra downhill pull.
        var downhill = y1 > y0 ? 1 : -1;
        b.Vx += downhill * dx / length * RollPull / Substeps;
        b.Vy += downhill * dy / length * RollPull / Substeps;
    }
}
