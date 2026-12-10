using System.Drawing;

namespace Rallyquake.Bits;

/// <summary>The things on the court that move: balls and paddles, in screen pixels, per 60 Hz tick.</summary>
public static class Court
{
    public const int Size = 64;
    public const int BallSize = 2;
    public const int FullPaddle = 10;
    public const int ShrunkPaddle = 6;
    public const int MaxHeat = 8;
    public const int MaxMeter = 3;
    public const int QuakeCost = 3;
    public const int GhostCost = 2;

    /// <summary>Ball speed along the court, in pixels per tick, after <paramref name="heat"/> returns.</summary>
    public static float SpeedAt(int heat) => Math.Min(0.55f + heat * 0.07f, 1.5f);

    /// <summary>The fastest any ball may go, whatever pushes it.</summary>
    public static float SpeedCap => SpeedAt(MaxHeat) * 1.9f;

    /// <summary>Cool cyan to white-hot, one colour per heat level.</summary>
    public static readonly Color[] Heat =
    {
        Color.FromArgb(60, 200, 255), Color.FromArgb(80, 255, 220), Color.FromArgb(170, 255, 110),
        Color.FromArgb(255, 240, 70), Color.FromArgb(255, 170, 40), Color.FromArgb(255, 95, 30),
        Color.FromArgb(255, 40, 60), Color.FromArgb(255, 110, 200), Color.FromArgb(255, 255, 255),
    };

    public static Color HeatColor(int heat) => Heat[Math.Min(heat, MaxHeat)];
}

public class Ball
{
    public float X, Y, Vx, Vy, Spin;
    public int Heat;
    /// <summary>The player whose ghost shot this is, or -1.</summary>
    public int Ghost = -1;
    public readonly List<(float X, float Y)> Trail = new();

    public Ball Copy(float vxChange) => new()
    {
        X = X, Y = Y, Vx = Vx + vxChange, Vy = Vy, Spin = Spin, Heat = Heat, Ghost = Ghost,
    };

    /// <summary>True while a ghost shot is hidden in the middle of the court.</summary>
    public bool Hidden(int tick) => Ghost >= 0 && Y is > 14 and < 48 && tick % 8 != 0;
}

/// <summary>One player's paddle and what they have charged up. Player 0 is at the bottom, 1 at the top.</summary>
public class Paddle
{
    public Paddle(int id)
    {
        Id = id;
        Row = id == 0 ? 61 : 1;
    }

    public int Id { get; }
    /// <summary>The top of the paddle's two rows.</summary>
    public int Row { get; }
    /// <summary>The paddle's centre.</summary>
    public float X = Court.Size / 2f;
    public int Width = Court.FullPaddle;
    public float Vx;
    public int Dir = 1;
    public int Meter, DashCooldown, ArmTicks, WhiffTicks;
    public bool GhostLoaded;

    public float Left => X - Width / 2f;
    public float Right => X + Width / 2f;

    /// <summary>True if <paramref name="ball"/> is heading for this paddle's goal.</summary>
    public bool Facing(Ball ball) => Id == 0 ? ball.Vy > 0 : ball.Vy < 0;

    /// <summary>The ball row (its top edge) at which this paddle meets it.</summary>
    public float ContactY => Id == 0 ? Row - Court.BallSize : Row + 2;

    public bool CanDash => DashCooldown == 0;
    public bool CanQuake => Meter >= Court.QuakeCost;
    public bool CanGhost => Meter >= Court.GhostCost && !GhostLoaded;
}

/// <summary>What a player asks for in one tick.</summary>
public struct QuakeInput
{
    /// <summary>-1 left, 0, or 1 right, in screen terms.</summary>
    public int Move;
    public bool Smash, Dash, Quake, Ghost;
}
