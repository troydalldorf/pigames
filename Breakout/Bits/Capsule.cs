using System.Drawing;

namespace Breakout.Bits;

public enum PowerUpKind
{
    Wide,
    Multi,
    Laser,
    Catch,
    Fire,
    Zap,
    Storm,
    Shrink, // Keep last: gems drop anything but the last kind.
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
        PowerUpKind.Zap => Color.FromArgb(215, 225, 255),
        PowerUpKind.Storm => Color.FromArgb(70, 120, 255),
        _ => Color.FromArgb(180, 107, 255),
    };

    public static string NameOf(PowerUpKind kind) => kind switch
    {
        PowerUpKind.Wide => "WIDE",
        PowerUpKind.Multi => "MULTI",
        PowerUpKind.Laser => "LASER",
        PowerUpKind.Catch => "CATCH",
        PowerUpKind.Fire => "FIRE",
        PowerUpKind.Zap => "ZAP",
        PowerUpKind.Storm => "STORM",
        _ => "SHRINK",
    };
}
