namespace LunarLander.Bits;

public struct Controls
{
    public bool Left, Right, Thrust, Abort;
}

public enum CraftState { Flying, Landed, Crashed }

public enum Grade { Hard, Good, Perfect }

public enum CraftEvent
{
    /// <summary>Touched down safely on a pad.</summary>
    Landed,
    /// <summary>Hit the ground and broke up.</summary>
    Crashed,
    /// <summary>Fuel fell below a fifth.</summary>
    LowFuel,
    /// <summary>The tank ran dry.</summary>
    Empty,
    /// <summary>The abort burn started.</summary>
    Abort,
}

/// <summary>
/// The lander and its flight: rotation, thrust, fuel and the touchdown rules. Pure and deterministic,
/// one call per 1/60 s tick, so the game, the autopilot and the tests share it. Angle 0 is upright;
/// positive leans right (clockwise on screen). Speeds are units per second; y grows downwards.
/// </summary>
public sealed class Craft
{
    public const float Dt = 1f / LunarRules.TicksPerSecond;
    public const float ThrustAcc = 7.2f, AbortAcc = 12.5f;
    public const float TurnRate = 3.6f;              // rad/s, about 205°/s
    public const float Burn = 6.2f, AbortBurn = 15f; // fuel per second (the tank holds up to 100)
    public const float MaxLean = 1.75f;              // you can't flip over: about 100°

    // Touchdown limits.
    public const float SafeVy = 6.5f, SafeVx = 3.6f, SafeAngle = 0.21f;        // 12°
    public const float GoodVy = 4.2f, GoodVx = 2.2f;
    public const float PerfectVy = 2.4f, PerfectVx = 1.1f, PerfectAngle = 0.07f; // 4°

    /// <summary>Foot positions (local, upright): the gear spans 8 units.</summary>
    public const float FootX = 4, FootY = 4;

    private static readonly (float X, float Y)[] Hull =
        { (0, -4.5f), (-2.5f, -3.5f), (2.5f, -3.5f), (-4, -0.5f), (4, -0.5f), (-3, 2), (3, 2), (0, 2.5f) };

    public float X, Y, Vx, Vy, Angle;
    public float Fuel;
    public CraftState State = CraftState.Flying;
    public bool Thrusting, Aborting;
    public Grade Grade;
    public Pad? Pad;
    public string Cause = "";
    /// <summary>Speed at the moment of touchdown, for the effects.</summary>
    public float ImpactVy, ImpactVx;

    public Craft(Moon moon, float fuel)
    {
        X = moon.StartX;
        Y = moon.StartY;
        Vx = moon.StartVx;
        Fuel = fuel;
    }

    public bool Flying => State == CraftState.Flying;

    /// <summary>The direction the engine pushes: straight up when upright.</summary>
    public (float X, float Y) Up => (MathF.Sin(Angle), -MathF.Cos(Angle));

    /// <summary>A point given in the lander's own frame, in the world.</summary>
    public (float X, float Y) ToWorld(float lx, float ly)
    {
        var c = MathF.Cos(Angle);
        var s = MathF.Sin(Angle);
        return (X + lx * c - ly * s, Y + lx * s + ly * c);
    }

    public void Step(Moon moon, Controls input, float wind, List<(CraftEvent Event, float X, float Y)>? events)
    {
        if (!Flying) return;
        var fuelBefore = Fuel;

        Aborting = input.Abort && Fuel > 0;
        if (Aborting)
        {
            if (!wasAborting) events?.Add((CraftEvent.Abort, X, Y));
            var turn = TurnRate * 1.6f * Dt;
            Angle = MathF.Abs(Angle) <= turn ? 0 : Angle - MathF.Sign(Angle) * turn;
        }
        else
        {
            if (input.Left) Angle -= TurnRate * Dt;
            if (input.Right) Angle += TurnRate * Dt;
            Angle = Math.Clamp(Angle, -MaxLean, MaxLean);
        }
        wasAborting = Aborting;

        Thrusting = !Aborting && input.Thrust && Fuel > 0;
        var acc = Aborting ? AbortAcc : Thrusting ? ThrustAcc : 0;
        if (acc > 0) Fuel = MathF.Max(0, Fuel - (Aborting ? AbortBurn : Burn) * Dt);
        var (ux, uy) = Up;
        Vx += (ux * acc + wind) * Dt;
        Vy += (uy * acc + moon.Gravity) * Dt;
        X = Moon.Wrap(X + Vx * Dt);
        Y += Vy * Dt;
        if (Y < Moon.Ceiling)
        {
            Y = Moon.Ceiling;
            Vy = MathF.Max(0, Vy);
        }

        if (fuelBefore >= 20 && Fuel < 20) events?.Add((CraftEvent.LowFuel, X, Y));
        if (fuelBefore > 0 && Fuel <= 0) events?.Add((CraftEvent.Empty, X, Y));

        CheckGround(moon, events);
    }

    private bool wasAborting;

    private void CheckGround(Moon moon, List<(CraftEvent, float, float)>? events)
    {
        var a = ToWorld(-FootX, FootY);
        var b = ToWorld(FootX, FootY);
        var touching = a.Y >= moon.GroundAt(a.X) || b.Y >= moon.GroundAt(b.X);
        if (touching)
        {
            ImpactVy = Vy;
            ImpactVx = Vx;
            var pad = moon.PadUnder(a.X, b.X);
            if (pad == null) Crash(moon, "MISSED PAD", events);
            else if (MathF.Abs(Angle) > SafeAngle) Crash(moon, "TILTED", events);
            else if (Vy > SafeVy || MathF.Abs(Vx) > SafeVx) Crash(moon, "TOO FAST", events);
            else
            {
                State = CraftState.Landed;
                Pad = pad;
                Grade = Vy <= PerfectVy && MathF.Abs(Vx) <= PerfectVx && MathF.Abs(Angle) <= PerfectAngle ? Grade.Perfect
                    : Vy <= GoodVy && MathF.Abs(Vx) <= GoodVx ? Grade.Good : Grade.Hard;
                Y = pad.Y - FootY;
                Angle = 0;
                Vx = Vy = 0;
                Thrusting = Aborting = false;
                events?.Add((CraftEvent.Landed, X, Y));
            }
            return;
        }
        foreach (var (lx, ly) in Hull)
        {
            var p = ToWorld(lx, ly);
            if (p.Y < moon.GroundAt(p.X)) continue;
            ImpactVy = Vy;
            ImpactVx = Vx;
            Crash(moon, "HIT ROCK", events);
            return;
        }
    }

    /// <summary>Breaks the lander up (the ground, or a lava bomb).</summary>
    public void Crash(Moon moon, string cause, List<(CraftEvent, float, float)>? events)
    {
        if (!Flying) return;
        State = CraftState.Crashed;
        Cause = cause;
        Thrusting = Aborting = false;
        events?.Add((CraftEvent.Crashed, X, Y));
    }

    /// <summary>Whether coming down right now would be a safe landing, ignoring where.</summary>
    public bool SafeNow => Vy <= SafeVy && MathF.Abs(Vx) <= SafeVx && MathF.Abs(Angle) <= SafeAngle;
}
