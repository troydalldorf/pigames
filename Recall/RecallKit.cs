using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;

namespace Recall;

/// <summary>Colours shared by the Recall games.</summary>
public static class RecallColors
{
    public static readonly Color P1 = Color.FromArgb(40, 224, 224);
    public static readonly Color P2 = Color.FromArgb(255, 79, 166);
    public static readonly Color Gold = Color.FromArgb(255, 196, 0);
    public static readonly Color Bad = Color.FromArgb(255, 48, 40);
    public static readonly Color Good = Color.FromArgb(48, 230, 96);
    public static readonly Color Grey = Color.FromArgb(96, 96, 110);
    public static readonly Color Dark = Color.FromArgb(30, 30, 40);

    // The four buttons, as the panel shows them.
    public static readonly Color Red = Color.FromArgb(255, 42, 26);
    public static readonly Color Yellow = Color.FromArgb(255, 208, 0);
    public static readonly Color Green = Color.FromArgb(24, 224, 64);
    public static readonly Color Blue = Color.FromArgb(26, 108, 255);

    public static Color Player(int player) => player == 2 ? P2 : P1;

    public static Color Of(Buttons button) => button switch
    {
        Buttons.Red => Red,
        Buttons.Yellow => Yellow,
        Buttons.Green => Green,
        _ => Blue,
    };

    public static Color Dim(Color c, float f) =>
        Color.FromArgb((int)Math.Clamp(c.R * f, 0, 255), (int)Math.Clamp(c.G * f, 0, 255), (int)Math.Clamp(c.B * f, 0, 255));
}

/// <summary>
/// Turns a clock into fixed 30-per-second steps, so the games run at the same speed however long
/// a frame takes (controller reads are slow I2C transfers). At most three steps catch up per frame.
/// </summary>
public sealed class Stepper
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;
    private readonly Func<double> clockMs;
    private double lastMs = double.NaN;
    private double accumulatedMs;

    public Stepper(Func<double>? clockMs)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
    }

    /// <summary>How many steps to run now.</summary>
    public int Due()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - StepMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var steps = (int)Math.Round(accumulatedMs / StepMs);
        accumulatedMs -= steps * StepMs;
        return Math.Min(steps, 3);
    }
}

/// <summary>
/// One player's controller as the games see it: button presses (each counted once, when it goes
/// down), the stick with hold-to-repeat, and button lights written only when they change (or every
/// half second, in case a write was lost). Only read a seat while its player can act: each read is
/// a slow I2C transfer.
/// </summary>
public sealed class Seat
{
    private const int RepeatDelay = 8;   // A held stick waits 267 ms...
    private const int RepeatEvery = 3;   // ...then moves every 100 ms.

    private Buttons held = Buttons.Red | Buttons.Yellow | Buttons.Green | Buttons.Blue;
    private Buttons pressed;
    private int heldDx, heldDy, heldSteps;
    private int lights = -1;
    private int lightsWrittenAt = int.MinValue;

    public bool Up, Down, Left, Right;

    /// <summary>Reads the controller. Buttons already down when a seat starts listening don't count.</summary>
    public void Read(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        Up = stick.IsUp();
        Down = stick.IsDown();
        Left = stick.IsLeft();
        Right = stick.IsRight();
        pressed |= buttons & ~held;
        held = buttons;
    }

    /// <summary>Stops listening: the stick reads as centred and buttons held now won't count later.</summary>
    public void Idle()
    {
        Up = Down = Left = Right = false;
        held = Buttons.Red | Buttons.Yellow | Buttons.Green | Buttons.Blue;
        pressed = Buttons.None;
    }

    /// <summary>The buttons pressed since the last call.</summary>
    public Buttons TakePresses()
    {
        var p = pressed;
        pressed = Buttons.None;
        return p;
    }

    /// <summary>The cursor move for this step: one square at once, then repeats while held.</summary>
    public (int Dx, int Dy) Move()
    {
        var dx = (Right ? 1 : 0) - (Left ? 1 : 0);
        var dy = (Down ? 1 : 0) - (Up ? 1 : 0);
        if (dx != heldDx || dy != heldDy)
        {
            heldDx = dx;
            heldDy = dy;
            heldSteps = 0;
            return (dx, dy);
        }
        if (dx == 0 && dy == 0) return (0, 0);
        heldSteps++;
        return heldSteps >= RepeatDelay && (heldSteps - RepeatDelay) % RepeatEvery == 0 ? (dx, dy) : (0, 0);
    }

    public void Light(IPlayerConsole console, int step, bool red = false, bool yellow = false, bool green = false, bool blue = false)
    {
        var want = (red ? 1 : 0) | (yellow ? 2 : 0) | (green ? 4 : 0) | (blue ? 8 : 0);
        if (want == lights && step - lightsWrittenAt < Stepper.StepsPerSecond / 2) return;
        console.LightButtons(red, green, blue, yellow);
        lights = want;
        lightsWrittenAt = step;
    }

    public void Light(IPlayerConsole console, int step, Buttons on) =>
        Light(console, step, on.HasFlag(Buttons.Red), on.HasFlag(Buttons.Yellow), on.HasFlag(Buttons.Green), on.HasFlag(Buttons.Blue));
}

public static class Gfx
{
    public static void Box(IDisplay d, int x, int y, int w, int h, Color c)
    {
        for (var i = 0; i < w; i++)
        {
            d.SetPixel(x + i, y, c);
            d.SetPixel(x + i, y + h - 1, c);
        }
        for (var j = 1; j < h - 1; j++)
        {
            d.SetPixel(x, y + j, c);
            d.SetPixel(x + w - 1, y + j, c);
        }
    }

    public static void Fill(IDisplay d, int x, int y, int w, int h, Color c)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++)
            d.SetPixel(x + i, y + j, c);
    }

    /// <summary>A black panel with a coloured edge, for messages drawn over the play.</summary>
    public static void Panel(IDisplay d, int x, int y, int w, int h, Color edge)
    {
        Fill(d, x, y, w, h, Color.Black);
        Box(d, x, y, w, h, edge);
    }
}
