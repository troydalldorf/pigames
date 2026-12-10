using System.Drawing;
using Core.Display;

namespace Core.Effects;

/// <summary>
/// A soft band of light that travels across the screen once: up a tower when a new zone starts,
/// down a board when a level clears. Ask <see cref="Intensity"/> for how much to brighten a row
/// (for games that blend their own pixels), or call <see cref="Draw"/> for a plain bright line.
/// </summary>
public class Sweep : IGameElement
{
    private int ticks, total;
    private float from, to;

    public bool Active => ticks > 0;

    /// <summary>Runs the band from row <paramref name="fromY"/> to row <paramref name="toY"/> over <paramref name="forTicks"/> steps.</summary>
    public void Start(float fromY, float toY, int forTicks = 40, float halfWidth = 5)
    {
        from = fromY;
        to = toY;
        ticks = total = Math.Max(1, forTicks);
        HalfWidth = halfWidth;
    }

    public float HalfWidth { get; private set; } = 5;
    public Color Color { get; set; } = Color.FromArgb(255, 240, 200);

    /// <summary>Where the middle of the band is now.</summary>
    public float Y => from + (to - from) * (1 - ticks / (float)total);

    /// <summary>0 outside the band, rising to 1 at its middle.</summary>
    public float Intensity(int y) => Active ? Math.Max(0, 1 - Math.Abs(y - Y) / HalfWidth) : 0;

    public void Update()
    {
        if (ticks > 0) ticks--;
    }

    public void Draw(IDisplay display)
    {
        if (!Active) return;
        var y = (int)MathF.Round(Y);
        for (var x = 0; x < display.Width; x++) display.SetPixel(x, y, Color);
    }
}
