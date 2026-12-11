using System.Drawing;
using Core;
using Core.Effects;
using Core.Sounds;

namespace Snake;

internal sealed class Viper
{
    internal const int RechargeTicks = 56;
    internal readonly List<Point> Body = new();
    internal readonly Trail Wake = new(5);
    internal readonly Color Ink;
    internal readonly Color Shadow;
    internal Size Heading { get; private set; }
    internal int Wins, Recharge, Boost, Travel;
    internal bool Crashed;
    internal bool? Lamp;
    internal Point Head => Body[0];

    private readonly Queue<Size> turns = new(2);
    private JoystickDirection lastStick;
    private bool heldGreen;

    internal Viper(Color ink, Color shadow) => (Ink, Shadow) = (ink, shadow);

    internal void Reset(Point head, int dx)
    {
        Heading = new Size(dx, 0);
        Body.Clear();
        for (var i = 0; i < 6; i++) Body.Add(new Point(head.X - i * dx, head.Y));
        turns.Clear();
        Wake.Clear();
        lastStick = JoystickDirection.None;
        Lamp = null;
        Crashed = false;
        Recharge = Boost = Travel = 0;
    }

    internal void Read(IPlayerConsole console, bool steer, bool racing)
    {
        var stick = console.ReadJoystick();
        if (steer && stick != lastStick && turns.Count < 2)
        {
            // Only a perpendicular turn can follow the last committed or buffered turn.
            var previous = turns.Count == 0 ? Heading : turns.Last();
            var turn = previous.Width != 0
                ? new Size(0, stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0)
                : new Size(stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0, 0);
            if (!turn.IsEmpty) turns.Enqueue(turn);
        }
        lastStick = steer ? stick : JoystickDirection.None;

        var green = console.ReadButtons().IsGreenPushed();
        if (racing && green && !heldGreen && Recharge == 0)
        {
            Boost = 12;
            Recharge = RechargeTicks;
            Sfx.Play(Sfx.Dash);
        }
        heldGreen = green;
        var ready = racing && Recharge == 0;
        if (Lamp != ready)
        {
            console.LightButtons(false, ready, false, false);
            Lamp = ready;
        }
    }

    internal Point Aim()
    {
        if (turns.TryDequeue(out var turn)) Heading = turn;
        return Head + Heading;
    }

    internal void Move(Point target, bool grow)
    {
        var tail = Body[^1];
        Wake.Push(ViperArena.PixelX(tail.X), ViperArena.PixelY(tail.Y));
        if (!grow) Body.RemoveAt(Body.Count - 1);
        Body.Insert(0, target);
    }
}
