using Core.Display.Sprites;

namespace PacificWings.Bits.Movements;

internal class TopRightToBottomLeft : IMovementStrategyFactory
{
    private readonly int spacing;
    private readonly ISprite sprite;

    public TopRightToBottomLeft(int spacing, ISprite sprite)
    {
        this.spacing = spacing;
        this.sprite = sprite;
    }
    
    public IMovementStrategy Create(int no)
    {
        int delay = no * (sprite.Width + spacing);
        return new LinearMovementStrategy(new(51, -sprite.Height), new(-7, 70), delay);
    }
}
