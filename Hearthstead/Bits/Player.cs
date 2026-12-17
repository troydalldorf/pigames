using Core;

namespace Hearthstead.Bits;

/// <summary>What a seat (or the computer) is holding this tick.</summary>
public struct Pad
{
    public bool Up, Down, Left, Right, Green, Blue, Red;

    public static Pad From(JoystickDirection stick, Buttons b) => new()
    {
        Up = stick.IsUp(), Down = stick.IsDown(), Left = stick.IsLeft(), Right = stick.IsRight(),
        Green = b.IsGreenPushed(), Blue = b.IsBluePushed(), Red = b.IsRedPushed(),
    };
}

public enum Tool { Wall, Lamp, Mask }

public sealed class Item
{
    public Tool Tool;
    public int Count;
    public Item(Tool tool, int count) => (Tool, Count) = (tool, count);
}

/// <summary>Someone on the island: position (the body's centre), which side they stand on, and what they carry.</summary>
public sealed class Player
{
    public readonly int Id;
    public bool Computer;
    public double X = 24, Y = 40, Z = 24, Vy, Yaw, Pitch, TurnV, KickX, KickZ;
    /// <summary>1 on top, -1 on the Underside (gravity pulls towards the core from both).</summary>
    public int Side = 1;
    /// <summary>How far the view has rolled over: 0 on top, π underneath.</summary>
    public double Roll;
    public bool Grounded, Locked, BlueUsed;
    /// <summary>Seconds Blue has been down.</summary>
    public double BlueHeld;
    public Pad Pad, Last;
    public List<Item> Items = new();
    public int Selected;
    /// <summary>Gold Rush: ore carried and ore banked, by block id.</summary>
    public readonly int[] Carried = new int[Blocks.Count], Banked = new int[Blocks.Count];
    public int Points;
    public double Cooldown, Safe, Splat, Dead, Ping;
    /// <summary>The cell a hider is standing in as a block, or -1.</summary>
    public int MaskCell = -1;
    public byte MaskBlock;
    /// <summary>Gold Rush: the nearest ore they still need on this side, or -1.</summary>
    public int Nearest = -1;
    public int DigCell = -1;
    public double DigTime;
    public Hit? Target;
    public string? Message;
    public Rgb MessageColor;
    public double MessageTime;
    public readonly Mind Mind = new();

    public Player(int id) => Id = id;

    public bool Masked => MaskCell >= 0;
    public Item? Item => Items.Count > 0 ? Items[Selected] : null;
    public double EyeY => Y + Math.Cos(Roll) * .72;

    public void Say(string text, Rgb color, double seconds = 1.6) => (Message, MessageColor, MessageTime) = (text, color, seconds);

    /// <summary>The view: forward, right and up, with the roll through the core.</summary>
    public View See()
    {
        double c = Math.Cos(Roll), q = Math.Sin(Roll), ph = Pitch * c;
        double cp = Math.Cos(ph), sp = Math.Sin(ph), cy = Math.Cos(Yaw), sy = Math.Sin(Yaw);
        double ux = -sp * sy, uy = cp, uz = -sp * cy;
        return new View(X, EyeY, Z, cp * sy, sp, cp * cy,
            cy * c + ux * q, uy * q, -sy * c + uz * q,
            ux * c - cy * q, uy * c, uz * c + sy * q);
    }
}

public readonly record struct View(double X, double Y, double Z, double Fx, double Fy, double Fz, double Rx, double Ry, double Rz, double Ux, double Uy, double Uz);

/// <summary>What the computer rival remembers between ticks.</summary>
public sealed class Mind
{
    public int Ore = -1, Stuck;
    public byte OreKind;
    public double OreTime, OreTotal, Veer, Rest, CheckTime, LastX, LastZ, Unstick, Wait, WrongSide, GoalTime;
    public bool Locked, Arrived, HasGoal, HasGuess;
    public double GoalX, GoalZ, GuessX, GuessZ;
    public int GoalSide = 1, GuessSide = 1;
    public readonly HashSet<int> Skip = new();
}
