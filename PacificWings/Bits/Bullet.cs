using System.Drawing;
using Core.Display;

namespace PacificWings.Bits;

internal sealed class Bullet
{
    private readonly float dx, dy;
    private float x, y;
    public Bullet(float x, float y, float dx, float dy) =>
        (this.x, this.y, this.dx, this.dy) = (x, y, dx, dy);

    public int X => (int)MathF.Round(x);
    public int Y => (int)MathF.Round(y);
    public bool Offscreen => X < 0 || X > 63 || Y < 6 || Y > 64;
    public void Update() { x += dx; y += dy; }

    public void Draw(IDisplay display, bool hostile)
    {
        if (hostile)
        {
            display.SetPixel(X, Y - 1, Color.OrangeRed);
            display.SetPixel(X, Y, Color.FromArgb(255, 222, 102));
        }
        else
        {
            display.DrawLine(X, Y, X, Y + 2, Color.FromArgb(122, 222, 239));
            display.SetPixel(X, Y, Color.White);
        }
    }
}
