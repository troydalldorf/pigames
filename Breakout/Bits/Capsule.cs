using System.Drawing;

namespace Breakout.Bits;

public enum PowerUpKind
{
    Wide,
    Multi,
    Laser,
    Catch,
    Fire,
    Shrink,

    // From World 2 (level 9) on.
    /// <summary>A line under the paddles that bounces one lost ball back. Stacks to 3 charges.</summary>
    Net,
    /// <summary>Your balls move at two-thirds speed for 8 s.</summary>
    Slow,

    // From World 3 (level 17) on.
    /// <summary>Falling balls curve gently toward your paddle for 10 s.</summary>
    Magnet,
    /// <summary>A see-through second paddle mirrors yours across the screen for 10 s.</summary>
    Twin,
    /// <summary>An extra life: gems only, about one in six.</summary>
    ExtraLife,

    /// <summary>Boss fights only: a 3x3 ball that breaks any brick in one hit and does 3 damage.</summary>
    Mega,
}

/// <summary>A falling power-up capsule.</summary>
public class Capsule
{
    public const int Width = 4;
    public const int Height = 3;

    public Capsule(float x, float y, PowerUpKind kind)
    {
        X = x;
        Y = y;
        Kind = kind;
    }

    public float X { get; }
    public float Y { get; set; }
    public PowerUpKind Kind { get; }
    public bool Gone { get; set; }

    public Color Color => ColorOf(Kind);

    public static Color ColorOf(PowerUpKind kind) => kind switch
    {
        PowerUpKind.Wide => Color.FromArgb(47, 224, 106),
        PowerUpKind.Multi => Color.FromArgb(40, 224, 224),
        PowerUpKind.Laser => Color.FromArgb(255, 59, 48),
        PowerUpKind.Catch => Color.FromArgb(255, 196, 0),
        PowerUpKind.Fire => Color.FromArgb(255, 138, 31),
        PowerUpKind.Net => Color.FromArgb(61, 123, 255),
        PowerUpKind.Slow => Color.FromArgb(170, 225, 255),
        PowerUpKind.Magnet => Color.FromArgb(255, 230, 120),
        PowerUpKind.Twin => Color.FromArgb(120, 255, 200),
        PowerUpKind.ExtraLife => Color.FromArgb(255, 79, 166),
        PowerUpKind.Mega => Color.White,
        _ => Color.FromArgb(180, 107, 255),
    };

    public static string NameOf(PowerUpKind kind) => kind switch
    {
        PowerUpKind.Wide => "WIDE",
        PowerUpKind.Multi => "MULTI",
        PowerUpKind.Laser => "LASER",
        PowerUpKind.Catch => "CATCH",
        PowerUpKind.Fire => "FIRE",
        PowerUpKind.Net => "NET",
        PowerUpKind.Slow => "SLOW",
        PowerUpKind.Magnet => "MAGNET",
        PowerUpKind.Twin => "TWIN",
        PowerUpKind.ExtraLife => "1UP",
        PowerUpKind.Mega => "MEGA",
        _ => "SHRINK",
    };
}
