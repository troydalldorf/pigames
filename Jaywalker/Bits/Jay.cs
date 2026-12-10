namespace Jaywalker.Bits;

/// <summary>Moves in screen terms: Up is up the screen. Leap and Dash come from the buttons.</summary>
public enum Move { None, Up, Down, Left, Right, Leap, Dash }

/// <summary>One walker: where Jay is, the hop in progress, and that player's score, powers and input.</summary>
public class Jay
{
    public Jay(int id, int forward)
    {
        Id = id;
        Forward = forward;
    }

    public int Id { get; }
    /// <summary>+1 if this walker crosses up the screen, -1 if down (player 2 in Crossfire).</summary>
    public int Forward { get; }

    // Where: a row, and a column that is whole except when riding a log.
    public int R;
    public float C;
    public int FromR, ToR;
    public float FromC, ToC;
    public int HopLeft, HopLength = 1, Leap;
    public bool Dashing;
    public Vehicle? Ride;
    public int Face = 1;
    public int Squash, Invulnerable;
    public bool Down;
    public int DeadLeft;
    public int LastHopAt = -100;

    // Score and powers.
    public int Score, Lives = 3, Stomps = 1, Combo, ComboLeft, DashCooldown, OverdriveLeft, MaxRow, Crossings;
    public float Meter;
    public int Charge, LeapCharge;

    // Input, latched between frames and used on the next tick.
    public readonly Queue<Move> Queue = new();
    public Move Held, StickWas;
    public bool GreenHeld, GreenWas, BlueWas, RedWas, YellowWas, PendingStomp, PendingOverdrive;
    public (bool Red, bool Green, bool Blue, bool Yellow) LightsShown;
    public int LightsWrittenAt = -100;

    public bool Airborne => HopLeft > 0;
    public float Progress => HopLeft > 0 ? 1 - HopLeft / (float)HopLength : 1;
    public float VisualRow => HopLeft > 0 ? FromR + (ToR - FromR) * Progress : R;
    public float VisualCol => HopLeft > 0 ? FromC + (ToC - FromC) * Progress : C;

    /// <summary>Pixels above the ground at this point of the hop.</summary>
    public int Lift => HopLeft > 0 ? (int)MathF.Round(MathF.Sin(Progress * MathF.PI) * (Leap > 1 ? 5 : Dashing ? 0 : 2)) : 0;

    public void Place(int row, float col)
    {
        R = FromR = ToR = row;
        C = FromC = ToC = col;
        HopLeft = 0;
        Leap = 0;
        Dashing = false;
        Ride = null;
        Down = false;
        Queue.Clear();
    }
}
