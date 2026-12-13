using System.Drawing;

namespace Breakout.Bits;

public enum BrickType
{
    Normal,
    Tough,
    Steel,
    Explosive,
    Gem,
    /// <summary>Glides side to side with its row.</summary>
    Slider,
    /// <summary>Grows back 6 s after breaking, while any other breakable brick stands.</summary>
    Regrow,
    /// <summary>Breaks only when hit from below; from the side or above it clangs like steel.</summary>
    Shield,
}

public class Brick
{
    public const int Width = 6;
    public const int Height = 3;

    public Brick(int x, int y, BrickType type, Color color)
    {
        X = BaseX = x;
        Y = y;
        Type = type;
        Color = BaseColor = color;
        Hp = type == BrickType.Tough ? 2 : 1;
    }

    public int X { get; set; }
    public int Y { get; }
    public BrickType Type { get; }
    public Color Color { get; set; }
    public Color BaseColor { get; }
    public int Hp { get; set; }

    /// <summary>A slider's resting column, and which way its row swings first (+1 or -1).</summary>
    public int BaseX { get; }
    public int SlideDirection { get; set; } = 1;

    /// <summary>Steps left to draw the brick white after a hit.</summary>
    public int HitFlash { get; set; }

    /// <summary>When set by a nearby explosion, the brick blows up after this many steps.</summary>
    public int BoomIn { get; set; }

    /// <summary>Who set off the explosion that will take this brick (for scoring).</summary>
    public int BoomOwner { get; set; }

    public bool Breakable => Type != BrickType.Steel;

    public int Points => Type switch
    {
        BrickType.Tough => 25,
        BrickType.Explosive => 15,
        BrickType.Gem => 50,
        BrickType.Shield => 20,
        BrickType.Slider => 15,
        BrickType.Regrow => 5,
        BrickType.Steel => 0,
        _ => 10,
    };

    public bool Overlaps(float x, float y, int size) =>
        x < X + Width && x + size > X && y < Y + Height && y + size > Y;
}
