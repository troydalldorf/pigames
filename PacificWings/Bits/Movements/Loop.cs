using Core.Display.Sprites;

namespace PacificWings.Bits.Movements;

internal class Loop : IMovementStrategyFactory
{
    private readonly int spacing;
    private readonly ISprite sprite;

    public Loop(int spacing, ISprite sprite)
    {
        this.spacing = spacing;
        this.sprite = sprite;
    }
    
    public IMovementStrategy Create(int no)
    {
        var targets = new List<Point>
        {
            new(64+sprite.Width, -sprite.Height),
            new(24, 46),
            new(4, 28),
            new(28, 4),
            new(52, 28),
            new(-sprite.Width, 64)
        };
        var delay = no * (sprite.Width + spacing);
        var offset = new Point(0, 0);
        return new CatmullRomMovementStrategy(targets, delay, offset);
    }
}