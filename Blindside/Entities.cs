using System.Drawing;
using Core.Effects;

namespace Blindside;

public enum Gadget
{
    None,
    Sonar, // see the other robot through walls for a few seconds; they get a warning
    Flare, // throw a burning light that sits where it lands
    Decoy, // a hologram of you, flashlight on, that wanders off down the corridors
    Static, // crackle with lightning for a few seconds: it lights you up, and snaps onto the other robot if it is close
}

public sealed class Player
{
    internal Player(int index) => Index = index;

    public int Index { get; }
    public double X { get; internal set; }
    public double Y { get; internal set; }
    public double Angle { get; internal set; }
    public int Tags { get; internal set; }
    public bool Dead { get; internal set; }
    public bool TorchOn { get; internal set; } = true;
    public Gadget Gadget { get; internal set; }
    public double Cooldown { get; internal set; }
    public double Protected { get; internal set; }
    /// <summary>Seconds of Static left: lightning crackles off this robot.</summary>
    public double Charge { get; internal set; }
    /// <summary>The Static has a bolt on the other robot right now.</summary>
    public bool Zapping { get; internal set; }

    // The Static's lightning: as its owner sees it (up from the gun) and as the other robot sees it.
    internal RadialLightning? SelfCrackle, SeenCrackle;

    internal double Vx, Vy, Spin, WalkPhase, RespawnIn;
    internal double Flash, Shake, Reboot, SonarSees, SonarRing, Warned, NewGadget, ScoreFlash;
    internal double TracerLife, TracerX, TracerY, TracerZ;

    // Controls as last read, and whether each button was already down (so a press acts once).
    internal int Forward, Turn;
    internal bool Strafing, Trigger, TorchButton, GadgetButton, TriggerWas, TorchWas, GadgetWas;
    internal (bool Red, bool Green, bool Blue, bool Yellow)? Lights;

    internal void Place(double x, double y, double angle)
    {
        X = x;
        Y = y;
        Angle = angle;
        Vx = Vy = Spin = 0;
        Dead = false;
        Cooldown = 0;
    }

    internal void Countdown(double step)
    {
        Cooldown = Math.Max(0, Cooldown - step);
        Protected = Math.Max(0, Protected - step);
        Flash = Math.Max(0, Flash - step);
        Shake = Math.Max(0, Shake - step);
        Reboot = Math.Max(0, Reboot - step);
        SonarSees = Math.Max(0, SonarSees - step);
        SonarRing = Math.Max(0, SonarRing - step);
        Warned = Math.Max(0, Warned - step);
        NewGadget = Math.Max(0, NewGadget - step);
        ScoreFlash = Math.Max(0, ScoreFlash - step);
        TracerLife = Math.Max(0, TracerLife - step);
        Charge = Math.Max(0, Charge - step);
    }
}

public sealed class Pad
{
    internal Pad(double x, double y, Gadget kind)
    {
        X = x;
        Y = y;
        Kind = kind;
    }

    public double X { get; }
    public double Y { get; }
    public Gadget Kind { get; internal set; }
    public double Wait { get; internal set; }
    public bool Ready => Wait <= 0;
}

internal sealed class Flare
{
    internal double X, Y, Vx, Vy, Life, Rolling;
}

internal sealed class Decoy
{
    internal double X, Y, Angle, Life;
    internal int Owner;
}

/// <summary>A one-pixel speck in the world: confetti, sparks, embers. Z is height, 0 floor to 1 ceiling.</summary>
internal sealed class Particle
{
    internal double X, Y, Z, Vx, Vy, Vz, Life, MaxLife;
    internal Color Color;
    internal bool Gravity;
}
