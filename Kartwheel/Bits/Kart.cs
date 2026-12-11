namespace Kartwheel.Bits;

public enum ItemKind { None, Turbo, Fizz, Slick, Wasp, Blackout, Shield, Magnet }

public struct KartInput
{
    /// <summary>-1 full left to 1 full right. The cabinet stick gives -1, 0 or 1; the computer steers smoothly.</summary>
    public float Steer;
    public bool Gas, Brake, Drift, Item;
}

public sealed record Driver(string Name, int Body);

public sealed class Kart
{
    public static readonly Driver[] Drivers =
    {
        new("EMBER", Pal.Rgb(232, 52, 40)), new("VOLT", Pal.Rgb(250, 212, 40)), new("MOSS", Pal.Rgb(64, 200, 84)),
        new("TIDE", Pal.Rgb(40, 196, 236)), new("PLUM", Pal.Rgb(176, 84, 236)), new("FROST", Pal.Rgb(220, 228, 244)),
        new("CORAL", Pal.Rgb(255, 112, 164)), new("RUST", Pal.Rgb(242, 132, 40)),
    };

    public readonly int Id;
    public readonly Driver Driver;
    /// <summary>0 or 1 for a person's kart, -1 for a computer's.</summary>
    public readonly int Human;

    public float X, Y, Ang, MoveAng, CamAng, Speed;
    public float Steer, Slip, SpinVis;
    public int Drift, Charge, Boost, Spin, Hop, Stall, Invuln;
    public bool PrevDrift, PrevItem;

    public int Idx, Lap, LapStart, LastLap, BestLap, Place, FinishTick;
    public int Rank = 1;
    public readonly List<int> LapTimes = new();

    public ItemKind Item;
    public int SfxCool;
    public int Roll, Shield, Magnet, Dark, Draft, Turbos;
    public int Lanterns = 3, Hits, Spins, Tows;
    public bool Out;

    /// <summary>For computer karts: base pace, current pace after catch-up help, the line they hold, item patience.</summary>
    public float Base = 1, Top = 1, Lane;
    public int AiTicks;

    public int WrongWay, GasAt = -1, Stuck;
    public string Message = "";
    public int MessageTicks, MessageColor = Pal.White;

    public Kart(int id, Driver driver, int human)
    {
        Id = id;
        Driver = driver;
        Human = human;
    }

    public bool IsHuman => Human >= 0;
    public bool Finished => Place > 0;
    public int DriftLevel => Charge >= 210 ? 3 : Charge >= 130 ? 2 : Charge >= 60 ? 1 : 0;

    public void Say(string text, int ticks = 70, int? color = null)
    {
        Message = text;
        MessageTicks = ticks;
        MessageColor = color ?? Pal.White;
    }

    public void Place0(float x, float y, float ang, int idx)
    {
        X = x;
        Y = y;
        Ang = MoveAng = CamAng = ang;
        Idx = idx;
    }
}

public sealed class Shot
{
    public float X, Y, VX, VY;
    public int Life = 110, Age, Bounces;
    public Kart Owner = null!;
}

public sealed class Wasp
{
    public float X, Y, Ang;
    public int Life = 420, Age;
    public Kart Owner = null!;
    public Kart? Target;
}

public sealed class Slick
{
    public float X, Y;
    public int Life = 1500;
}

public sealed class Crate
{
    public float X, Y;
    public int Off;
}

/// <summary>A rock thrown up by Cinder Pass's volcano: a shadow while <see cref="Warn"/> counts down, then a rock in the road.</summary>
public sealed class Rock
{
    public float X, Y;
    public int Warn = 90, Life = 300;
}
