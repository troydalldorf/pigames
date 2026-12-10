using System.Drawing;
using Core;

namespace BomberMan.Bits;

internal sealed class Player
{
    public Point Cell, From;
    public JoystickDirection Stick;
    public bool Plant, GreenHeld, Out;
    public bool? Lamp;
    public int NextStep, Range, Capacity, Wins;
    public int PickupUntil;
    public Prize LastPrize;

    public void StartAt(Point cell)
    {
        Cell = From = cell;
        Out = Plant = false;
        NextStep = PickupUntil = 0;
        Range = 2;
        Capacity = 1;
    }

    public void Read(IPlayerConsole console, bool canPlant, bool playing)
    {
        Stick = console.ReadJoystick();
        var green = console.ReadButtons().IsGreenPushed();
        Plant |= playing && green && !GreenHeld;
        GreenHeld = green;
        var ready = playing && canPlant;
        if (Lamp != ready) console.LightButtons(false, ready, false, false);
        Lamp = ready;
    }
}
