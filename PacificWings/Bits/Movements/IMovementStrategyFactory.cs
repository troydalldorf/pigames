namespace PacificWings.Bits.Movements;

internal interface IMovementStrategyFactory
{
    IMovementStrategy Create(int no);
}
