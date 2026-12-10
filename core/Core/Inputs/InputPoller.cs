using System.Diagnostics;

namespace Core.Inputs;

/// <summary>
/// A controller read from a background thread by <see cref="InputPoller"/>. The game's reads return
/// the latest state at once instead of waiting on the I2C bus, and button lights are written by the
/// poller, only when they change. A button pressed and let go between two of the game's reads still
/// shows as pressed on the next one, so quick taps aren't lost.
/// </summary>
public sealed class PolledConsole : IPlayerConsole
{
    private readonly IPlayerConsole hardware;
    private readonly object gate = new();
    private JoystickDirection stick, stickSinceRead;
    private Buttons buttons, buttonsSinceRead;
    private (bool Red, bool Green, bool Blue, bool Yellow)? wanted, written;

    public PolledConsole(IPlayerConsole hardware)
    {
        this.hardware = hardware;
    }

    /// <summary>Light each button while it's held, unless the game sets the lights itself.</summary>
    public bool LightButtonOnPress { get; set; }

    /// <summary>The buttons held at the last poll, without using up a tap the game hasn't seen yet.</summary>
    public Buttons Held
    {
        get { lock (gate) return buttons; }
    }

    /// <summary>Forgets taps and light settings from before: call when a game starts using it.</summary>
    public void Reset()
    {
        lock (gate)
        {
            stickSinceRead = JoystickDirection.None;
            buttonsSinceRead = Buttons.None;
            wanted = null;
            written = null; // Someone else may have changed the lights meanwhile: write them again.
        }
    }

    public JoystickDirection ReadJoystick()
    {
        lock (gate)
        {
            var result = stick | stickSinceRead;
            stickSinceRead = JoystickDirection.None;
            // A flick from one side to the other between reads isn't a real direction.
            const JoystickDirection upDown = JoystickDirection.Up | JoystickDirection.Down;
            const JoystickDirection leftRight = JoystickDirection.Left | JoystickDirection.Right;
            if ((result & upDown) == upDown || (result & leftRight) == leftRight) return stick;
            return result;
        }
    }

    public Buttons ReadButtons()
    {
        lock (gate)
        {
            var result = buttons | buttonsSinceRead;
            buttonsSinceRead = Buttons.None;
            return result;
        }
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow)
    {
        lock (gate) wanted = (red, green, blue, yellow);
    }

    /// <summary>One poll: read the stick and buttons, and write the lights if they need changing.</summary>
    internal void Poll()
    {
        var s = hardware.ReadJoystick();
        var b = hardware.ReadButtons();
        (bool Red, bool Green, bool Blue, bool Yellow)? lights;
        lock (gate)
        {
            stick = s;
            stickSinceRead |= s;
            buttons = b;
            buttonsSinceRead |= b;
            lights = wanted ?? (LightButtonOnPress
                ? (b.IsRedPushed(), b.IsGreenPushed(), b.IsBluePushed(), b.IsYellowPushed())
                : null);
            if (lights == null || lights == written) return;
            written = lights;
        }
        var l = lights.Value;
        hardware.LightButtons(l.Red, l.Green, l.Blue, l.Yellow);
    }
}

/// <summary>
/// Reads controllers on a background thread, so a frame doesn't wait on the I2C bus (each transfer
/// takes several milliseconds on the Pi). The runner switches it on only while a game that times
/// itself by a clock (<see cref="IClockTimed"/>) is playing: faster frames would speed up the rest.
/// </summary>
public sealed class InputPoller : IDisposable
{
    private const int RestMs = 2; // Between polls, so the bus isn't busy every moment.

    private readonly Thread thread;
    private readonly ManualResetEventSlim running = new(false);
    private volatile PolledConsole[] consoles = Array.Empty<PolledConsole>();
    private volatile bool disposed;
    private long polls;
    private long lastErrorLoggedAt = long.MinValue / 2;

    public InputPoller()
    {
        thread = new Thread(Loop) { IsBackground = true, Name = "Controller poller" };
        thread.Start();
    }

    public bool Running => running.IsSet;

    /// <summary>Polls since the poller started; the runner logs the rate.</summary>
    public long Polls => Interlocked.Read(ref polls);

    /// <summary>Starts (or switches to) polling these controllers.</summary>
    public void Start(params PolledConsole[] which)
    {
        consoles = which;
        running.Set();
    }

    /// <summary>Stops polling. A poll already under way finishes; it holds the bus lock while it talks.</summary>
    public void Stop() => running.Reset();

    private void Loop()
    {
        while (!disposed)
        {
            running.Wait(500);
            if (!running.IsSet) continue;
            foreach (var console in consoles)
            {
                try
                {
                    console.Poll();
                }
                catch (Exception ex) when (ex is not ThreadInterruptedException)
                {
                    // Bus errors are already caught and logged by PlayerConsole; this is anything else.
                    var now = Environment.TickCount64;
                    if (now - lastErrorLoggedAt > 5000)
                    {
                        lastErrorLoggedAt = now;
                        Console.WriteLine($"Controller poll failed: {ex.Message}");
                    }
                }
            }
            Interlocked.Increment(ref polls);
            Thread.Sleep(RestMs);
        }
    }

    public void Dispose()
    {
        disposed = true;
        running.Set();
        thread.Join(1000);
        running.Dispose();
    }
}
