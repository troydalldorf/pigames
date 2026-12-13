using System.Drawing;

namespace Breakout.Bits;

/// <summary>A player's paddle, with their score, lives, power-up timers and this frame's input.</summary>
public class Paddle
{
    public const int Height = 2;

    public Paddle(int id, Color color)
    {
        Id = id;
        Color = color;
    }

    public int Id { get; }
    public Color Color { get; }
    public bool Active { get; set; }
    public float X { get; set; }
    public int Y { get; set; }
    public int Score { get; set; }
    public int Lives { get; set; }

    public int Width => Shrink > 0 ? 6 : Wide > 0 ? 16 : 10;
    public bool InPlay => Active && Lives > 0;

    // Power-up timers, in steps.
    public int Wide { get; set; }
    public int Shrink { get; set; }
    public int Laser { get; set; }
    public int Catch { get; set; }
    public int LaserCooldown { get; set; }
    public int Slow { get; set; }
    public int Magnet { get; set; }
    public int Twin { get; set; }

    /// <summary>NET charges: each bounces one ball that got past the paddles.</summary>
    public int Net { get; set; }

    /// <summary>Where the TWIN paddle sits: mirrored across the screen.</summary>
    public float TwinX => 64 - X - Width;

    // Effects, in steps.
    public int Squash { get; set; }
    public int RedFlash { get; set; }

    // Input, set once per frame by the game's input handlers.
    public int Direction { get; set; }
    public bool GreenDown { get; set; }
    public bool PendingPress { get; set; }
    public int LastPressStep { get; set; } = -100;

    // Stick acceleration: how long the current direction has been held.
    public int HoldSteps { get; set; }
    public int HoldDirection { get; set; }
}
