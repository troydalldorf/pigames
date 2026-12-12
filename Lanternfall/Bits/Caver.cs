namespace Lanternfall.Bits;

/// <summary>
/// Wick, played by one seat: where they are and how they're moving, plus what each player keeps
/// for themselves (lives, score, lantern oil, flares). Positions are pixels inside the room, the
/// top-left corner of a 3x6 body.
/// </summary>
public class Caver
{
    public const int Wide = 3, Tall = 6;
    public const int StartLives = 5, StartFlares = 3, FullOil = 100;

    public Caver(int id) => Id = id;

    public int Id { get; }
    public float X, Y, Vy;
    /// <summary>The highest point of the current fall, for fall deaths.</summary>
    public float FallTop;
    public bool Climbing, Grounded, Down;
    public int Face = 1, Walk, DownTicks;
    /// <summary>Ticks left of the grace after coming back: beetles and embers can't hurt yet.</summary>
    public int Safe;
    /// <summary>Ticks spent with their head under water, without the cork boots.</summary>
    public int Breath;
    /// <summary>The rope column just leapt from, and ticks left before it can catch the caver again.</summary>
    public int RopeLeft = -1, RopeGrace;

    public int Lives = StartLives, Score, Oil = FullOil, Flares = StartFlares, Blaze;

    // Controls, latched between the frame that reads them and the tick that uses them.
    public bool Left, Right, Up, DownHeld, JumpPressed, FlarePressed, BlazePressed, UpPressed, DownPressed;
    public bool GreenWas, RedWas, BlueWas, UpWas, DownWas;
    public (bool Red, bool Green, bool Blue, bool Yellow) LightsShown;
    public int LightsWrittenAt = -1000;

    public void Reset()
    {
        Lives = StartLives;
        Score = 0;
        Oil = FullOil;
        Flares = StartFlares;
        Blaze = 0;
    }
}
