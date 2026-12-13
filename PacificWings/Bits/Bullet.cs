namespace PacificWings.Bits;

internal sealed class Bullet
{
    private readonly float dx, dy;
    private float x, y;
    public Bullet(float x, float y, float dx, float dy) =>
        (this.x, this.y, this.dx, this.dy) = (x, y, dx, dy);

    public int X => (int)MathF.Round(x);
    public int Y => (int)MathF.Round(y);
    public float Dy => dy;
    public float Dx => dx;
    public float Fx => x;
    public float Fy => y;
    /// <summary>A player's bullet fired at high altitude (true) or from the wavetop.</summary>
    public bool High { get; init; } = true;
    public bool Offscreen => X < 0 || X > 63 || Y < 6 || Y > 64;
    public void Update() { x += dx; y += dy; }
}
