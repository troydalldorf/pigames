using System.Drawing;

namespace DigDug.Bits;

internal sealed class Enemy
{
    public readonly Point Spawn;
    public readonly bool Fygar;
    public Point Position, Destination;
    public int Inflation, Stranded, FireTimer, FireCooldown;
    public bool Ghost, Left;

    public Enemy(Point position, bool fygar)
    {
        Spawn = position;
        Fygar = fygar;
        Reset();
    }

    public void Reset()
    {
        Position = Destination = Spawn;
        Inflation = Stranded = FireTimer = 0;
        FireCooldown = 45;
        Ghost = Left = false;
    }

    public void Chase(Tunnel tunnel, Point player, IReadOnlyList<Rock> rocks, int frame, int round)
    {
        if (Position == Destination)
        {
            int here = Tunnel.Cell(Position);
            int next = tunnel.NextStep(here, Tunnel.Cell(player), false, rocks);
            if (tunnel.IsPassage(here) && next >= 0) Ghost = false;
            if (next < 0 || Ghost)
            {
                if (!Ghost && ++Stranded < 65) return;
                if (Fygar) return;
                Ghost = true;
                next = tunnel.NextStep(here, Tunnel.Cell(player), true, rocks);
            }
            if (next < 0) return;
            Stranded = 0;
            Destination = Tunnel.Center(next);
        }
        int period = Ghost ? 5 : round == 3 ? 3 : 4;
        if (frame % period != 0) return;
        int dx = Math.Sign(Destination.X - Position.X), dy = Math.Sign(Destination.Y - Position.Y);
        if (dx != 0) Left = dx < 0;
        Position.Offset(dx, dy);
    }
}
