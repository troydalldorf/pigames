using System.Drawing;
using Core;

namespace Undercut.Bits;

public enum Compound { Soft, Medium, Hard, Wet }

public static class Tires
{
    public static readonly Color[] Colors =
    {
        Color.FromArgb(255, 59, 59), Color.FromArgb(244, 207, 58), Color.FromArgb(235, 235, 235), Color.FromArgb(47, 123, 255),
    };
    public static readonly string[] Letters = { "S", "M", "H", "W" };
    public static readonly string[] Names = { "SOFTS", "MEDIUMS", "HARDS", "WETS" };

    /// <summary>Grip on a track this wet (0 dry, 1 soaked). Slicks lose almost half in the rain; wets lose a little in the dry.</summary>
    public static float Grip(Compound c, float wet) => c switch
    {
        Compound.Soft => 1.15f * (1 - .45f * wet),
        Compound.Medium => 1f * (1 - .45f * wet),
        Compound.Hard => .9f * (1 - .45f * wet),
        _ => .82f + .23f * wet,
    };

    /// <summary>
    /// Wear per unit of distance. On a clean lap that works out at about 1.5 laps for softs, 2.5 for
    /// mediums and 3.5 for hards. Wets in the dry overheat and last barely a lap.
    /// </summary>
    public static float WearRate(Compound c, float wet) => c switch
    {
        Compound.Soft => .0005f * (1 - .3f * wet),
        Compound.Medium => .0003f * (1 - .3f * wet),
        Compound.Hard => .00021f * (1 - .3f * wet),
        _ => .0009f - .00068f * wet,
    };

    public static Color WearColor(float wear) =>
        wear < .5f ? Color.FromArgb(60, 207, 110) : wear < .8f ? Color.FromArgb(244, 207, 58) : Color.FromArgb(255, 77, 61);
}

/// <summary>A player's car: where it is, what it's carrying, and what the player is pressing.</summary>
public sealed class Racer
{
    public const float TopSpeed = 40, BoostSpeed = 9, Limiter = 13, TankUnits = 3600, StartFuel = .75f;

    public int SfxCool, LastRank;

    public Racer(int id, Color body, float d, float x)
    {
        Id = id;
        Body = body;
        D = d;
        X = x;
    }

    public int Id { get; }
    public Color Body { get; }

    public float D, X, V;
    public float Fuel = StartFuel, Wear, Battery = .6f;
    public Compound Tires = Compound.Medium;
    public Compound? Planned;     // Co-op: the tires the crew chief has ready for the next stop.
    public bool Save, Box, PitLane, Serviced;
    public float ExitAt;
    public PitCrew? Crew;
    public int Stops;

    // What happened this step, for drawing and effects.
    public bool Braking, Boosting, Sliding, OffRoad, Bumped;

    public int Lap;               // Laps completed.
    public bool Finished;
    public int FinishPos;
    public float FinishTime;
    public int Warned;            // 1 once told the tires are going, 2 once they're gone.
    public bool FuelWarnedThisLap;
    public float Background;      // Skyline scroll.

    public string Message = "";
    public int MessageSteps;

    // Input: held state, plus presses since the last step.
    public bool Up, Down, Left, Right, Green, Blue, Red, Yellow;
    public Buttons Pressed;
    public JoystickDirection Pushed;

    // Button lights as last written to the controller.
    public (bool R, bool G, bool B, bool Y) LightsShown;
    public int LightsWrittenAt = -1000;

    public void Say(string text, int steps = 60)
    {
        Message = text;
        MessageSteps = steps;
    }

    /// <summary>Range left in the tank, in units of distance, at the current fuel-save setting.</summary>
    public float Range => Fuel * TankUnits / (Save ? .6f : 1f);
}

/// <summary>A computer car. It drives a lane, slows for bends and worn tires, and stops on its planned lap.</summary>
public sealed class Rival
{
    public Rival(Color body, float d, float lane, float pace, int pitLap)
    {
        Body = body;
        D = d;
        X = Lane = lane;
        Pace = pace;
        PitLap = pitLap;
    }

    public Color Body { get; }
    public float D, X, Lane, Pace, V, Wear;
    public int PitLap;
    public bool OnWets;
    public bool Pitting, Pitted, Stopped, WantsWets;
    public float StopLeft, ExitAt;
    public float FinishTime = -1;
    public bool InBox => StopLeft > 0;
}

/// <summary>
/// The stop itself. Each wheel has its own gun, worked by the button of the same colour: press it to
/// loosen the nut (the old wheel comes off), then press again while the meter's marker is inside the
/// bright window to lock the new one on. A press outside the window cross-threads the nut and costs
/// a third of a second. All four guns can work at once. Fuel flows for as long as the car stays.
/// </summary>
public sealed class PitCrew
{
    public const float LoosenTime = .4f, WindowWidth = .26f, SweepSpeed = 1.7f, Penalty = .35f, FuelRate = .2f;

    public sealed class Wheel
    {
        public int Stage;          // 0 waiting, 1 loosening, 2 tightening, 3 done.
        public float Timer, Sweep, Window, Penalty;
        public float Marker => Triangle(Sweep);
        public bool InWindow => Stage == 2 && Penalty <= 0 && Marker >= Window && Marker <= Window + WindowWidth;
    }

    private readonly Random random;

    public PitCrew(Compound current, Random random)
    {
        this.random = random;
        Pick = current;
    }

    public Wheel[] Wheels { get; } = { new(), new(), new(), new() };
    public Compound Pick;
    public float Time;
    public int Misses;
    public bool Ready => Wheels.All(w => w.Stage == 3);

    public static float Triangle(float p)
    {
        var m = p % 2;
        return m < 1 ? m : 2 - m;
    }

    /// <summary>Wheel order: front left, front right, rear left, rear right.</summary>
    public static readonly Buttons[] WheelButtons = { Buttons.Green, Buttons.Blue, Buttons.Red, Buttons.Yellow };

    /// <summary>Advances one step. Returns true if a press missed its window.</summary>
    public bool Step(float dt, Buttons pressed)
    {
        Time += dt;
        var missed = false;
        for (var i = 0; i < 4; i++)
        {
            var w = Wheels[i];
            var press = (pressed & WheelButtons[i]) != 0;
            switch (w.Stage)
            {
                case 0:
                    if (press)
                    {
                        w.Stage = 1;
                        w.Timer = 0;
                    }
                    break;
                case 1:
                    w.Timer += dt;
                    if (w.Timer >= LoosenTime)
                    {
                        w.Stage = 2;
                        w.Sweep = 0;
                        w.Window = .12f + (float)random.NextDouble() * .6f;
                    }
                    break;
                case 2:
                    if (w.Penalty > 0)
                    {
                        w.Penalty -= dt;
                        break;
                    }
                    if (press)
                    {
                        if (w.InWindow) w.Stage = 3;
                        else
                        {
                            w.Penalty = Penalty;
                            Misses++;
                            missed = true;
                        }
                    }
                    w.Sweep += dt * SweepSpeed;
                    break;
            }
        }
        return missed;
    }
}
