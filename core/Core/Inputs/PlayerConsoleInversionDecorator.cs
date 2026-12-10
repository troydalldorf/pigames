namespace Core.Inputs;

public class PlayerConsoleInversionDecorator : IPlayerConsole
{
    private readonly IPlayerConsole concrete;

    public PlayerConsoleInversionDecorator(IPlayerConsole concrete)
    {
        this.concrete = concrete;
    }

    public JoystickDirection ReadJoystick()
    {
        var raw = concrete.ReadJoystick(); // Read once so all four directions come from the same moment.
        var stick = JoystickDirection.None;
        if (raw.IsDown()) stick |= JoystickDirection.Up;
        if (raw.IsUp()) stick |= JoystickDirection.Down;
        if (raw.IsLeft()) stick |= JoystickDirection.Right;
        if (raw.IsRight()) stick |= JoystickDirection.Left;
        return stick;
    }

    public Buttons ReadButtons()
    {
        return concrete.ReadButtons();
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow)
    {
        concrete.LightButtons(red, green, blue, yellow);
    }
}