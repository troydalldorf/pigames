namespace Core.Pinball;

// Pinball physics at real size: millimetres, seconds, a playfield tilted 6.5 degrees.
// The shapes are exact (capsules, discs, tapered flippers) and only the picture is low-res, so a
// table can be laid out from real measurements and drawn at whatever scale the panel allows.
//
// The ball is a solid steel sphere. Besides its velocity it carries the velocity its spin would
// give it if it were rolling (RollX/RollY) and a spin about the vertical (Spin). After a bounce the
// two disagree and the ball skids until playfield friction makes it roll again, losing a little
// speed and line the way a real ball does. Contacts have rubber restitution that falls with impact
// speed and Coulomb friction that trades slide for spin.
//
// A flipper is a rigid body: a tapered rubber capsule on a hinge, driven by a coil whose torque
// falls with speed, pulled back by a spring and stopped by end stops that it bounces off. A ball
// hitting it pushes it back, so it can catch a ball as well as hit one.

public enum PartKind { Wall, Rubber, Sling, Target, Gate }

/// <summary>A line with a thickness. Walls, rubbers, slingshot faces, targets and gates.</summary>
public sealed class Capsule
{
    public Capsule(float x0, float y0, float x1, float y1, float radius, PartKind kind = PartKind.Wall, float bounce = 0.3f, int tag = 0)
    {
        (X0, Y0, X1, Y1, Radius, Kind, Bounce, Tag) = (x0, y0, x1, y1, radius, kind, bounce, tag);
        Grip = kind == PartKind.Wall ? 0.12f : 0.3f;
    }
    public readonly float X0, Y0, X1, Y1, Radius;
    public readonly PartKind Kind;
    public readonly int Tag;
    public float Bounce, Grip;
    /// <summary>For a slingshot: the speed it adds along the contact normal when struck hard enough.</summary>
    public float Kick = 1400, KickThreshold = 250;
    public bool Active = true;
}

/// <summary>A pop bumper: a disc that fires the ball away from its centre on every touch.</summary>
public sealed class Bumper
{
    public Bumper(float x, float y, float radius, int tag) => (X, Y, Radius, Tag) = (x, y, radius, tag);
    public readonly float X, Y, Radius;
    public readonly int Tag;
    public float Kick = 1500;
    internal float Cooldown;
}

public sealed class Flipper
{
    /// <param name="direction">1 for a left flipper (tip to the right of the hinge), -1 for a right one.</param>
    public Flipper(float hingeX, float hingeY, int direction, float length = 70, float baseRadius = 12, float tipRadius = 6.5f,
        float restDegrees = 30, float upDegrees = -26)
    {
        (HingeX, HingeY, Direction, Length, BaseRadius, TipRadius) = (hingeX, hingeY, direction, length, baseRadius, tipRadius);
        RestAngle = restDegrees * MathF.PI / 180;
        UpAngle = upDegrees * MathF.PI / 180;
        Angle = RestAngle;
        Inertia = 2.6f * length * length;
    }
    public readonly float HingeX, HingeY, Length, BaseRadius, TipRadius, RestAngle, UpAngle;
    public readonly int Direction;
    /// <summary>Moment of inertia in ball masses × mm². 2.6 × length² makes the tip weigh about 2.6 balls.</summary>
    public float Inertia;
    /// <summary>Coil acceleration from rest (rad/s²) and the speed at which the coil stops adding any.</summary>
    public float Coil = 4200, TopSpeed = 55, Spring = 450;
    /// <summary>The hold winding's share of the coil's pull, once the flipper has reached the top.</summary>
    public float Hold = 0.15f;
    private bool EndOfStroke;
    /// <summary>Angle below the horizontal, in radians: RestAngle down, UpAngle raised. Omega is its rate.</summary>
    public float Angle, Omega;
    public bool Held;

    public (float X, float Y) Axis => (Direction * MathF.Cos(Angle), MathF.Sin(Angle));
    public (float X, float Y) Tip { get { var (dx, dy) = Axis; return (HingeX + dx * Length, HingeY + dy * Length); } }
    /// <summary>How far up it is, 0 at rest and 1 fully raised.</summary>
    public float Lift => (RestAngle - Angle) / (RestAngle - UpAngle);

    internal void Step(float dt)
    {
        // Once fully up the power winding cuts out and the weaker hold winding keeps it there,
        // so a ball landing on a raised flipper pushes it down a little.
        if (!Held) EndOfStroke = false;
        var coil = EndOfStroke ? Coil * Hold : Coil * MathF.Max(0, 1 + MathF.Min(0, Omega) / TopSpeed);
        Omega += (Held ? -coil : Spring) * dt;
        Omega *= 1 - 1.5f * dt;
        Angle += Omega * dt;
        if (Angle < UpAngle) { Angle = UpAngle; if (Omega < 0) Omega = -Omega * 0.2f; EndOfStroke = Held; }
        if (Angle > RestAngle) { Angle = RestAngle; if (Omega > 0) Omega = -Omega * 0.25f; }
    }

    /// <summary>Signed distance from (x, y) to the flipper's surface, with the outward normal and how far along it is (0 hinge, 1 tip).</summary>
    public float Distance(float x, float y, out float nx, out float ny, out float along)
    {
        var (dx, dy) = Axis;
        var (ex, ey) = (-dy, dx);
        var qx = x - HingeX;
        var qy = y - HingeY;
        var a = qx * dx + qy * dy;
        var side = qx * ex + qy * ey;
        var px = MathF.Abs(side);
        var b = (BaseRadius - TipRadius) / Length;
        var c = MathF.Sqrt(1 - b * b);
        var k = -b * px + c * a;
        float dist, lx, ly;
        if (k < 0)
        {
            var l = MathF.Max(1e-4f, MathF.Sqrt(px * px + a * a));
            (dist, lx, ly) = (l - BaseRadius, px / l, a / l);
        }
        else if (k > c * Length)
        {
            var l = MathF.Max(1e-4f, MathF.Sqrt(px * px + (a - Length) * (a - Length)));
            (dist, lx, ly) = (l - TipRadius, px / l, (a - Length) / l);
        }
        else (dist, lx, ly) = (px * c + a * b - BaseRadius, c, b);
        if (side < 0) lx = -lx;
        nx = lx * ex + ly * dx;
        ny = lx * ey + ly * dy;
        along = Math.Clamp(a / Length, 0, 1);
        return dist;
    }
}

/// <summary>A ramp or habitrail: a path the ball follows off the playfield, with a height profile.</summary>
public sealed class Rail
{
    private const float Spacing = 2;
    private readonly List<(float X, float Y)> points = new();

    /// <param name="controls">Points the path passes through, in order from the mouth.</param>
    /// <param name="peak">Height above the playfield at the top, in mm.</param>
    public Rail(IReadOnlyList<(float X, float Y)> controls, float peak, int tag = 0)
    {
        Tag = tag;
        Peak = peak;
        var raw = new List<(float X, float Y)>();
        (float X, float Y) P(int i) => controls[Math.Clamp(i, 0, controls.Count - 1)];
        for (var i = 0; i < controls.Count - 1; i++)
        for (var t = 0f; t < 1; t += 0.02f)
        {
            var (p0, p1, p2, p3) = (P(i - 1), P(i), P(i + 1), P(i + 2));
            float C(float a, float b, float c, float d) =>
                0.5f * (2 * b + (-a + c) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (-a + 3 * b - 3 * c + d) * t * t * t);
            raw.Add((C(p0.X, p1.X, p2.X, p3.X), C(p0.Y, p1.Y, p2.Y, p3.Y)));
        }
        raw.Add(controls[^1]);
        var cumulative = new float[raw.Count];
        for (var i = 1; i < raw.Count; i++)
            cumulative[i] = cumulative[i - 1] + MathF.Sqrt(Sq(raw[i].X - raw[i - 1].X) + Sq(raw[i].Y - raw[i - 1].Y));
        var j = 0;
        for (var s = 0f; s <= cumulative[^1]; s += Spacing)
        {
            while (cumulative[j + 1] < s) j++;
            var f = (s - cumulative[j]) / MathF.Max(1e-6f, cumulative[j + 1] - cumulative[j]);
            points.Add((raw[j].X + (raw[j + 1].X - raw[j].X) * f, raw[j].Y + (raw[j + 1].Y - raw[j].Y) * f));
        }
        Length = (points.Count - 1) * Spacing;
    }

    public readonly int Tag;
    public readonly float Peak;
    public float Length { get; }
    /// <summary>Where a ball can get on: a box around the mouth, entered moving into the path faster than MinSpeed.</summary>
    public (float X0, float Y0, float X1, float Y1) Mouth;
    public float MinSpeed = 300;

    public (float X, float Y) At(float s)
    {
        var f = Math.Clamp(s / Spacing, 0, points.Count - 1.001f);
        var i = (int)f;
        var u = f - i;
        return (points[i].X + (points[i + 1].X - points[i].X) * u, points[i].Y + (points[i + 1].Y - points[i].Y) * u);
    }

    public (float X, float Y) Tangent(float s)
    {
        var a = At(s - 2);
        var b = At(s + 2);
        var l = MathF.Max(1e-4f, MathF.Sqrt(Sq(b.X - a.X) + Sq(b.Y - a.Y)));
        return ((b.X - a.X) / l, (b.Y - a.Y) / l);
    }

    public float HeightAt(float s)
    {
        static float Smooth(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
        return Peak * Smooth(s / 140) * Smooth((Length - s) / 110);
    }

    private static float Sq(float v) => v * v;
}

public sealed class PinBall
{
    public const float Radius = 13.5f;
    public PinBall(float x, float y) => (X, Y) = (x, y);
    public float X, Y, Vx, Vy;
    /// <summary>The velocity the ball's spin would give it if it were rolling; equal to (Vx, Vy) once it rolls.</summary>
    public float RollX, RollY;
    /// <summary>Spin about the vertical, rad/s.</summary>
    public float Spin;
    /// <summary>Height above the playfield, for drawing a ball on a ramp.</summary>
    public float Height;
    /// <summary>The rail it is riding, or null on the playfield.</summary>
    public Rail? Rail;
    public float RailS, RailSpeed;
    /// <summary>Held still by the table (a saucer, the plunger before launch): no physics.</summary>
    public bool Frozen;
    /// <summary>Three marks on the ball's surface, unit vectors with z toward the viewer, turned by its rolling.</summary>
    public readonly float[][] Marks = { new[] { 0.55f, -0.5f, 0.67f }, new[] { -0.7f, 0.2f, 0.68f }, new[] { 0.1f, 0.8f, 0.59f } };
    public float Speed => MathF.Sqrt(Vx * Vx + Vy * Vy);
    public bool Skidding => MathF.Abs(Vx - RollX) + MathF.Abs(Vy - RollY) > 40;
}

public sealed class PinballWorld
{
    public const float Gravity = 9810, Slope = 6.5f * MathF.PI / 180;
    public static readonly float DownTable = Gravity * MathF.Sin(Slope);
    public const float MaxSpeed = 7000;

    public readonly List<Capsule> Parts = new();
    public readonly List<Bumper> Bumpers = new();
    public readonly List<Flipper> Flippers = new();
    public readonly List<Rail> Rails = new();
    public readonly List<PinBall> Balls = new();

    /// <summary>Playfield sliding friction coefficient and rolling resistance (mm/s²).</summary>
    public float SlideFriction = 0.2f, RollResistance = 35;
    /// <summary>Flipper rubber: restitution for a slow touch and for a 3 m/s hit, and grip.</summary>
    public float RubberSoft = 0.78f, RubberHard = 0.42f, FlipperGrip = 0.35f;

    /// <summary>A part was struck. The float is the closing speed, mm/s.</summary>
    public Action<PinBall, Capsule, float>? PartHit;
    public Action<PinBall, Bumper>? BumperHit;
    /// <summary>A flipper struck the ball: closing speed and where along the flipper, 0 hinge to 1 tip.</summary>
    public Action<PinBall, Flipper, float, float>? FlipperHit;
    /// <summary>A ball left a rail: true at the far end, false when it rolled back out of the mouth.</summary>
    public Action<PinBall, Rail, bool>? RailExit;
    public Action<PinBall, Rail>? RailEnter;
    /// <summary>Runs after every substep for each ball, for table rules that need the fine timing (saucers, plunger lanes).</summary>
    public Action<PinBall, float>? AfterSubstep;

    public void Step(float dt)
    {
        foreach (var f in Flippers) f.Step(dt);
        foreach (var b in Bumpers) b.Cooldown -= dt;
        for (var i = 0; i < Balls.Count; i++)
        {
            var b = Balls[i];
            if (b.Frozen) continue;
            if (b.Rail != null) RideRail(b, dt);
            else Roll(b, dt);
            Turn(b, dt);
            AfterSubstep?.Invoke(b, dt);
        }
        for (var i = 0; i < Balls.Count; i++)
        for (var j = i + 1; j < Balls.Count; j++)
            BallPair(Balls[i], Balls[j]);
    }

    private void Roll(PinBall b, float dt)
    {
        b.Vy += DownTable * dt;
        // Playfield friction acts on the slip between the ball's motion and its spin.
        var sx = b.Vx - b.RollX;
        var sy = b.Vy - b.RollY;
        var slip = MathF.Sqrt(sx * sx + sy * sy);
        if (slip > 1e-6f)
        {
            var dv = SlideFriction * Gravity * dt;
            if (3.5f * dv >= slip)
            {
                // Rolling: angular momentum about the contact point is kept, (5v + 2u) / 7.
                b.Vx = b.RollX = (5 * b.Vx + 2 * b.RollX) / 7;
                b.Vy = b.RollY = (5 * b.Vy + 2 * b.RollY) / 7;
            }
            else
            {
                b.Vx -= dv * sx / slip;
                b.Vy -= dv * sy / slip;
                b.RollX += 2.5f * dv * sx / slip;
                b.RollY += 2.5f * dv * sy / slip;
            }
        }
        var speed = b.Speed;
        if (speed > 0)
        {
            var keep = MathF.Max(0, 1 - RollResistance * dt / speed);
            b.Vx *= keep; b.Vy *= keep; b.RollX *= keep; b.RollY *= keep;
        }
        b.Spin *= 1 - 1.2f * dt;
        b.X += b.Vx * dt;
        b.Y += b.Vy * dt;

        foreach (var c in Parts)
            if (c.Active) HitCapsule(b, c);
        foreach (var p in Bumpers) HitBumper(b, p);
        foreach (var f in Flippers) HitFlipper(b, f);

        speed = b.Speed;
        if (speed > MaxSpeed)
        {
            b.Vx *= MaxSpeed / speed; b.Vy *= MaxSpeed / speed;
        }
        foreach (var r in Rails)
        {
            var m = r.Mouth;
            if (b.X < m.X0 || b.X > m.X1 || b.Y < m.Y0 || b.Y > m.Y1) continue;
            var (tx, ty) = r.Tangent(1);
            var along = b.Vx * tx + b.Vy * ty;
            if (along < r.MinSpeed) continue;
            b.Rail = r;
            b.RailS = 2;
            b.RailSpeed = along;
            RailEnter?.Invoke(b, r);
            break;
        }
    }

    private float RailEnergy(Rail r, float s) => -DownTable * r.At(s).Y + Gravity * r.HeightAt(s);

    private void RideRail(PinBall b, float dt)
    {
        var r = b.Rail!;
        var dE = (RailEnergy(r, b.RailS + 1) - RailEnergy(r, b.RailS - 1)) / 2;
        b.RailSpeed += (-(5f / 7) * dE - 60 * MathF.Sign(b.RailSpeed)) * dt;
        b.RailS += b.RailSpeed * dt;
        (b.X, b.Y) = r.At(b.RailS);
        b.Height = r.HeightAt(b.RailS);
        var (tx, ty) = r.Tangent(b.RailS);
        b.Vx = b.RollX = tx * b.RailSpeed;
        b.Vy = b.RollY = ty * b.RailSpeed;
        if (b.RailS >= r.Length)
        {
            (tx, ty) = r.Tangent(r.Length - 1);
            Leave(b, r, tx * b.RailSpeed, ty * b.RailSpeed, true);
        }
        else if (b.RailS <= 0)
        {
            (tx, ty) = r.Tangent(1);
            var (x, y) = r.At(0);
            b.X = x - tx * 4;
            b.Y = y - ty * 4;
            Leave(b, r, tx * b.RailSpeed, ty * b.RailSpeed, false);
        }
    }

    private void Leave(PinBall b, Rail r, float vx, float vy, bool completed)
    {
        b.Rail = null;
        b.Height = 0;
        b.Vx = b.RollX = vx;
        b.Vy = b.RollY = vy;
        RailExit?.Invoke(b, r, completed);
    }

    /// <summary>Turns the surface marks with the ball's spin, so the picture of the ball rolls.</summary>
    private static void Turn(PinBall b, float dt)
    {
        var wx = -b.RollY / PinBall.Radius;
        var wy = b.RollX / PinBall.Radius;
        var wz = b.Spin;
        foreach (var m in b.Marks)
        {
            var (x, y, z) = (m[0], m[1], m[2]);
            m[0] += (wy * z - wz * y) * dt;
            m[1] += (wz * x - wx * z) * dt;
            m[2] += (wx * y - wy * x) * dt;
            var l = MathF.Sqrt(m[0] * m[0] + m[1] * m[1] + m[2] * m[2]);
            m[0] /= l; m[1] /= l; m[2] /= l;
        }
    }

    private float Rubber(float closing)
    {
        var v = MathF.Abs(closing);
        return v < 40 ? 0 : RubberSoft - (RubberSoft - RubberHard) * MathF.Min(1, v / 3000);
    }

    /// <summary>
    /// An impulse along the normal (nx, ny) against a surface moving at (svx, svy), with friction.
    /// <paramref name="otherInverseMass"/> is how much the other body gives (0 for a fixed one).
    /// Returns the normal impulse per unit ball mass, or 0 if the ball was already leaving.
    /// </summary>
    private static float Contact(PinBall b, float nx, float ny, float svx, float svy, float bounce, float grip, float otherInverseMass)
    {
        var rvx = b.Vx - svx;
        var rvy = b.Vy - svy;
        var vn = rvx * nx + rvy * ny;
        if (vn >= 0) return 0;
        var j = -(1 + bounce) * vn / (1 + otherInverseMass);
        b.Vx += j * nx;
        b.Vy += j * ny;
        if (grip > 0)
        {
            // The contact point's sideways speed includes the spin; a solid sphere's effective mass there is 2/7.
            var tx = -ny;
            var ty = nx;
            var vt = rvx * tx + rvy * ty - b.Spin * PinBall.Radius;
            var jt = Math.Clamp(-vt / 3.5f, -grip * j, grip * j);
            b.Vx += jt * tx;
            b.Vy += jt * ty;
            b.Spin -= 2.5f * jt / PinBall.Radius;
        }
        return j;
    }

    private void HitCapsule(PinBall b, Capsule c)
    {
        if (c.Kind == PartKind.Gate)
        {
            // A gate stops only a ball on its left-hand side (looking from X0,Y0 to X1,Y1).
            var side = (c.X1 - c.X0) * (b.Y - c.Y0) - (c.Y1 - c.Y0) * (b.X - c.X0);
            if (side > 0) return;
        }
        var dx = c.X1 - c.X0;
        var dy = c.Y1 - c.Y0;
        var l2 = dx * dx + dy * dy;
        var t = l2 < 1e-6f ? 0 : Math.Clamp(((b.X - c.X0) * dx + (b.Y - c.Y0) * dy) / l2, 0, 1);
        var ox = b.X - (c.X0 + t * dx);
        var oy = b.Y - (c.Y0 + t * dy);
        var reach = PinBall.Radius + c.Radius;
        var d2 = ox * ox + oy * oy;
        if (d2 >= reach * reach) return;
        var d = MathF.Max(1e-4f, MathF.Sqrt(d2));
        var nx = ox / d;
        var ny = oy / d;
        b.X += nx * (reach - d);
        b.Y += ny * (reach - d);
        var vn = b.Vx * nx + b.Vy * ny;
        var bounce = c.Kind == PartKind.Wall ? c.Bounce : MathF.Max(c.Bounce, Rubber(vn) * 0.8f);
        if (Contact(b, nx, ny, 0, 0, bounce, c.Grip, 0) == 0) return;
        if (c.Kind == PartKind.Sling && vn < -c.KickThreshold)
        {
            b.Vx += nx * c.Kick;
            b.Vy += ny * c.Kick;
        }
        PartHit?.Invoke(b, c, -vn);
    }

    private void HitBumper(PinBall b, Bumper p)
    {
        var ox = b.X - p.X;
        var oy = b.Y - p.Y;
        var reach = PinBall.Radius + p.Radius;
        var d2 = ox * ox + oy * oy;
        if (d2 >= reach * reach) return;
        var d = MathF.Max(1e-4f, MathF.Sqrt(d2));
        var nx = ox / d;
        var ny = oy / d;
        b.X += nx * (reach - d);
        b.Y += ny * (reach - d);
        if (Contact(b, nx, ny, 0, 0, 0.4f, 0.2f, 0) == 0 || p.Cooldown > 0) return;
        p.Cooldown = 0.06f;
        b.Vx += nx * p.Kick;
        b.Vy += ny * p.Kick;
        BumperHit?.Invoke(b, p);
    }

    private void HitFlipper(PinBall b, Flipper f)
    {
        var dist = f.Distance(b.X, b.Y, out var nx, out var ny, out var along);
        if (dist >= PinBall.Radius) return;
        b.X += nx * (PinBall.Radius - dist);
        b.Y += ny * (PinBall.Radius - dist);
        // The surface under the ball moves as the flipper turns: v = omega x r.
        var cx = b.X - nx * PinBall.Radius;
        var cy = b.Y - ny * PinBall.Radius;
        var rx = cx - f.HingeX;
        var ry = cy - f.HingeY;
        var svx = f.Omega * f.Direction * -ry;
        var svy = f.Omega * f.Direction * rx;
        var vn = (b.Vx - svx) * nx + (b.Vy - svy) * ny;
        if (vn >= 0) return;
        var lever = f.Direction * (-ry * nx + rx * ny);
        var give = lever * lever / f.Inertia;
        // Against an end stop the flipper can't give way, so it hits as if it had no end of mass.
        // The hit changes Omega by -j × lever / Inertia with j > 0, so its sign is that of -lever.
        // Omega > 0 lowers the flipper.
        if ((f.Angle >= f.RestAngle - 1e-4f && lever < 0) || (f.Angle <= f.UpAngle + 1e-4f && lever > 0)) give = 0;
        var j = Contact(b, nx, ny, svx, svy, Rubber(vn), FlipperGrip, give);
        if (give > 0) f.Omega -= j * lever / f.Inertia;
        FlipperHit?.Invoke(b, f, -vn, along);
    }

    private static void BallPair(PinBall a, PinBall b)
    {
        if (a.Frozen || b.Frozen || a.Rail != null || b.Rail != null) return;
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var d2 = dx * dx + dy * dy;
        var reach = 2 * PinBall.Radius;
        if (d2 >= reach * reach || d2 < 1e-6f) return;
        var d = MathF.Sqrt(d2);
        var nx = dx / d;
        var ny = dy / d;
        var push = (reach - d) / 2;
        a.X -= nx * push; a.Y -= ny * push;
        b.X += nx * push; b.Y += ny * push;
        var vn = (b.Vx - a.Vx) * nx + (b.Vy - a.Vy) * ny;
        if (vn >= 0) return;
        var j = -(1 + 0.9f) * vn / 2;
        a.Vx -= j * nx; a.Vy -= j * ny;
        b.Vx += j * nx; b.Vy += j * ny;
    }
}
