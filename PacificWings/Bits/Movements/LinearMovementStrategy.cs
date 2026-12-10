namespace PacificWings.Bits.Movements;

internal sealed class LinearMovementStrategy : IMovementStrategy
{
    private readonly Point end;
    private int delay;
    private float t;

    public LinearMovementStrategy(Point start, Point end, int delay = 0) =>
        (StartPosition, this.end, this.delay) = (start, end, delay);

    public Point StartPosition { get; }

    public bool Move(Enemy enemy)
    {
        if (delay > 0)
        {
            delay--;
            return true;
        }
        if (t >= 1) return false;
        enemy.X = (int)(StartPosition.X + (end.X - StartPosition.X) * t);
        enemy.Y = (int)(StartPosition.Y + (end.Y - StartPosition.Y) * t);
        t += enemy.Speed / 100f;
        return true;
    }
}
