using System.Drawing;
using Core;

namespace DigDug.Bits;

internal sealed class Player
{
    public Point Position;
    public Size Facing = new(1, 0);
    private int digDelay;

    public void Move(JoystickDirection stick, Tunnel tunnel, IReadOnlyList<Rock> rocks)
    {
        if (stick == JoystickDirection.None) return;
        Size wanted = stick.IsLeft() ? new(-1, 0) : stick.IsRight() ? new(1, 0)
                    : stick.IsUp() ? new(0, -1) : new(0, 1);
        // A perpendicular turn finishes the current tile before entering the junction.
        bool turning = (wanted.Width == 0) != (Facing.Width == 0);
        if (!turning || Tunnel.IsCenter(Position)) Facing = wanted;
        Point next = Position + Facing;
        if (next.X < 3 || next.X > 59 || next.Y < Tunnel.Top + 3 || next.Y > 59) return;
        var edge = new Point(next.X + (Facing.Width > 0 ? 4 : 3) * Facing.Width,
                             next.Y + (Facing.Height > 0 ? 4 : 3) * Facing.Height);
        if (Rock.Blocks(rocks, edge)) return;
        if (!tunnel.IsAir(edge) && digDelay-- > 0) return;
        digDelay = 1;
        Position = next;
        tunnel.Carve(next);
    }
}
