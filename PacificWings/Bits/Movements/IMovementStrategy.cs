namespace PacificWings.Bits.Movements;

internal interface IMovementStrategy
{
    Point StartPosition { get; }
    bool Move(Enemy enemy);
}
