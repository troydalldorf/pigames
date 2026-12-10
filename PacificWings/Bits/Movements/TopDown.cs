using Core.Display.Sprites;

namespace PacificWings.Bits.Movements;

internal class TopDown : IMovementStrategyFactory
{
    private readonly int total;
    private readonly int spacing;
    private readonly ISprite sprite;

    public TopDown(int total, int spacing, ISprite sprite)
    {
        this.total = total;
        this.spacing = spacing;
        this.sprite = sprite;
    }
    
    public IMovementStrategy Create(int no)
    {
        int stride = sprite.Width + spacing;
        int x = (64 - (total - 1) * stride) / 2 + no * stride;
        return new LinearMovementStrategy(new(x, -sprite.Height), new(x, 72));
    }
}
