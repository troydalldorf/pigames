using System.Drawing;
using Core.Display;
using static FlappyBird.Bits.PixelArt;

namespace FlappyBird.Bits;

internal sealed class PipeColumn
{
    private const int Width = 9;
    public float X;
    private int Left => (int)MathF.Floor(X);
    public int Right => Left + Width;
    private readonly int top, bottom, center;
    private readonly bool golden;
    public bool Passed, RingCollected;

    public PipeColumn(float x, int center, int gap, bool golden)
    {
        X = x;
        this.center = center;
        top = center - gap / 2;
        bottom = top + gap;
        this.golden = golden;
    }

    public bool Hits(Rectangle bird)
    {
        if (bird.Left >= Right || bird.Right <= Left) return false;
        // The two outer pixels belong only to the lips of the pipes.
        if (bird.Right > Left + 1 && bird.Left < Right - 1)
            return bird.Top < top || bird.Bottom > bottom;
        return bird.IntersectsWith(new Rectangle(Left, top - 3, Width, 3))
            || bird.IntersectsWith(new Rectangle(Left, bottom, Width, 3));
    }

    public void TryCollectRing(Rectangle bird)
    {
        if (golden && !RingCollected && bird.Contains(Left + Width / 2, center))
            RingCollected = true;
    }

    public void Draw(IDisplay display)
    {
        if (Right <= 0 || Left >= display.Width) return;
        Pipe.Draw(display, Left, 0, top, true, golden);
        Pipe.Draw(display, Left, bottom, FlappyBirdGame.GroundY - bottom, false, golden);
        if (golden && !RingCollected)
        {
            var gold = Color.FromArgb(255, 196, 59);
            int x = Left + Width / 2;
            Fill(display, x - 1, center - 2, 3, 1, Color.LightYellow);
            Fill(display, x - 2, center - 1, 1, 3, gold);
            Fill(display, x + 2, center - 1, 1, 3, gold);
            Fill(display, x - 1, center + 2, 3, 1, gold);
        }
    }
}
