using System.Device.Gpio;
using System.Device.I2c;
using Core.Inputs.Seesaw;

namespace Core.Inputs;

public class PlayerConsole : IDisposable, IPlayerConsole
{
    private const int BusId = 1;
    private ConsoleOptions options;
    private I2cDevice joystickDevice;
    private Attiny8X7SeeSaw joystickSeesaw;
    private I2cDevice buttonsDevice;
    private Attiny8X7SeeSaw buttonsSeesaw;
    private const ulong Pin18Right = 1 << 18;
    private const ulong Pin19Left = 1 << 19;
    private const ulong Pin20down = 1 << 20;
    private const ulong Pin2Up = 1 << 2;
    private const ulong AllJoystickPins = Pin18Right | Pin19Left | Pin20down | Pin2Up;
    private const ulong Pin18Red = 1 << 18;
    private const ulong Pin19Yellow = 1 << 19;
    private const ulong Pin20Green = 1 << 20;
    private const ulong Pin2Blue = 1 << 2;
    private const ulong AllButtonPins = Pin18Red | Pin19Yellow | Pin20Green | Pin2Blue;
    private const ulong Pin12RedLed = 1 << 12;
    private const ulong Pin13YellowLed = 1 << 13;
    private const ulong Pin0GreenLed = 1 << 0;
    private const ulong Pin1BlueLed = 1 << 1;
    private const ulong AllLeds = Pin12RedLed | Pin13YellowLed | Pin0GreenLed | Pin1BlueLed;
    private const Buttons AllButtons = Buttons.Red | Buttons.Yellow | Buttons.Green | Buttons.Blue;
    private long lastErrorLoggedAt = long.MinValue / 2;

    /// <summary>
    /// Held for every transfer on the controllers' I2C bus, so the background poller
    /// (<see cref="InputPoller"/>) and the main loop never talk over each other.
    /// </summary>
    internal static readonly object BusLock = new();

    public PlayerConsole(int joystickAddress, int buttonsAddress, ConsoleOptions? options = null)
    {
        this.options = options ?? new ConsoleOptions(true);
        LightButtonOnPress = this.options.LightButtonOnPress;
        
        joystickDevice = I2cDevice.Create(new I2cConnectionSettings(BusId, joystickAddress));
        joystickSeesaw = new Attiny8X7SeeSaw(joystickDevice);
        joystickSeesaw.SetGpioPinModeBulk(AllJoystickPins, PinMode.InputPullUp);
        
        buttonsDevice = I2cDevice.Create(new I2cConnectionSettings(BusId, buttonsAddress));
        buttonsSeesaw = new Attiny8X7SeeSaw(buttonsDevice);
        buttonsSeesaw.SetGpioPinModeBulk(AllButtonPins, PinMode.InputPullUp);
        buttonsSeesaw.SetGpioPinModeBulk(AllLeds, PinMode.Output);
    }

    /// <summary>
    /// Light each button while it's held, on every <see cref="ReadButtons"/>. The runner turns this
    /// off for games that set the lights themselves (<see cref="IOwnButtonLights"/>).
    /// </summary>
    public bool LightButtonOnPress { get; set; }

    public virtual JoystickDirection ReadJoystick()
    {
        if (!TryRead(joystickSeesaw, AllJoystickPins, out var data))
            return JoystickDirection.None;
        var result = JoystickDirection.None;
        if ((data & Pin18Right) == 0) result |= JoystickDirection.Right;
        if ((data & Pin19Left) == 0) result |= JoystickDirection.Left;
        if ((data & Pin20down) == 0) result |= JoystickDirection.Down;
        if ((data & Pin2Up) == 0) result |= JoystickDirection.Up;

        // The stick can't point in opposite directions at once: that's a corrupted read.
        var upAndDown = JoystickDirection.Up | JoystickDirection.Down;
        var leftAndRight = JoystickDirection.Left | JoystickDirection.Right;
        if ((result & upAndDown) == upAndDown || (result & leftAndRight) == leftAndRight)
            return JoystickDirection.None;
        return result;
    }
    
    public Buttons ReadButtons()
    {
        if (!TryRead(buttonsSeesaw, AllButtonPins, out var data))
            return Buttons.None;
        var result = Buttons.None;
        if ((data & Pin18Red) == 0) result |= Buttons.Red;
        if ((data & Pin19Yellow) == 0) result |= Buttons.Yellow;
        if ((data & Pin20Green) == 0) result |= Buttons.Green;
        if ((data & Pin2Blue) == 0) result |= Buttons.Blue;

        // A short or zero-filled read reports every button pressed; nobody presses all four at once.
        if (result == AllButtons)
            return Buttons.None;

        if (LightButtonOnPress)
        {
            LightButtons(result.IsRedPushed(), result.IsGreenPushed(), result.IsBluePushed(), result.IsYellowPushed());
        }
        
        return result;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow)
    {
        // Writes every time, even when nothing changed. The games' speeds were tuned with this
        // bus traffic in each frame; skipping unchanged writes made them run too fast.
        try
        {
            lock (BusLock)
            {
                buttonsSeesaw.WriteGpioDigital(12, red);
                buttonsSeesaw.WriteGpioDigital(13, yellow);
                buttonsSeesaw.WriteGpioDigital(1, blue);
                buttonsSeesaw.WriteGpioDigital(0, green);
            }
        }
        catch (IOException ex)
        {
            LogBusError("LED write", ex);
        }
    }

    /// <summary>
    /// Reads the seesaw's GPIO pins, retrying once. A bus error (loose wire, noise) is logged
    /// and reported as no input rather than crashing the arcade.
    /// </summary>
    private bool TryRead(Attiny8X7SeeSaw seesaw, ulong pins, out ulong data)
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                lock (BusLock) data = seesaw.ReadGpioDigitalBulk(pins);
                return true;
            }
            catch (IOException ex) when (attempt == 2)
            {
                LogBusError("read", ex);
            }
            catch (IOException)
            {
                // Retry once.
            }
        }
        data = 0;
        return false;
    }

    private void LogBusError(string what, IOException ex)
    {
        var now = Environment.TickCount64;
        if (now - lastErrorLoggedAt < 5000) return; // Don't flood the log on a bad connection.
        lastErrorLoggedAt = now;
        Console.WriteLine($"Controller I2C {what} failed: {ex.Message}");
    }

    public void Dispose()
    {
        joystickSeesaw.Dispose(); // Also disposes joystickDevice.
        joystickSeesaw = null!;
        joystickDevice = null!;
        buttonsSeesaw.Dispose(); // Also disposes buttonsDevice.
        buttonsSeesaw = null!;
        buttonsDevice = null!;
    }
}