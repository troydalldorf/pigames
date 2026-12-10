using Core.Display.Sprites;

namespace PacificWings.Bits.Movements;

internal class TopLeftToBottomRight : IMovementStrategyFactory
{
    private readonly int spacing;
    private readonly ISprite sprite;

    public TopLeftToBottomRight(int spacing, ISprite sprite)
    {
        this.spacing = spacing;
        this.sprite = sprite;
    }
    
    public IMovementStrategy Create(int no)
    {
        int delay = no * (sprite.Width + spacing);
        return new LinearMovementStrategy(new(12, -sprite.Height), new(70, 70), delay);
    }
}
