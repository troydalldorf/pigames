using System.Drawing;
using Core.Display;

namespace Core.Effects;

/// <summary>
/// An expanding ring, drawn in two alternating colours: a shockwave, a nova bomb, a pulse. The
/// game asks <see cref="Contains"/> to find what the ring has swept over.
/// </summary>
public class Ring : IGameElement
{
    public Ring(float x, float y, float speed = 1.6f, float maxRadius = 30)
    {
        X = x;
        Y = y;
        Speed = speed;
        MaxRadius = maxRadius;
    }

    public float X { get; }
    public float Y { get; }
    public float Radius { get; private set; }
    public float Speed { get; }
    public float MaxRadius { get; }
    public bool Active => Radius <= MaxRadius;
    public Color Color { get; set; } = Color.White;
    public Color AltColor { get; set; } = Color.FromArgb(38, 103, 217);

    /// <summary>True if (x, y) is inside the ring's current radius.</summary>
    public bool Contains(float x, float y)
    {
        var dx = x - X;
        var dy = y - Y;
        return dx * dx + dy * dy <= Radius * Radius;
    }

    public void Update()
    {
        if (Active) Radius += Speed;
    }

    public void Draw(IDisplay display)
    {
        if (!Active) return;
        var points = Math.Max(16, (int)(Radius * 6.3f));
        for (var i = 0; i < points; i++)
        {
            var angle = i * MathF.Tau / points;
            var x = (int)MathF.Round(X + MathF.Cos(angle) * Radius);
            var y = (int)MathF.Round(Y + MathF.Sin(angle) * Radius);
            if (x < 0 || y < 0 || x >= display.Width || y >= display.Height) continue;
            display.SetPixel(x, y, i % 2 == 0 ? Color : AltColor);
        }
    }
}
