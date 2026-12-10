using System.Drawing;
using Core.Display;

namespace Core.Effects;

/// <summary>
/// A slow field of dim stars drifting behind the action, nearer ones brighter and faster. Raise
/// <see cref="Speed"/> to make the scene feel faster. Draw it first.
/// </summary>
public class Starfield : IGameElement
{
    private readonly (float X, float Y, float Depth)[] stars;
    private readonly float dx, dy;

    /// <param name="directionX">Drift direction, e.g. (0, 1) for down the screen, (1, 0) sideways.</param>
    public Starfield(int count = 26, float directionX = 0, float directionY = 1, int seed = 1)
    {
        var random = new Random(seed);
        stars = Enumerable.Range(0, count)
            .Select(_ => ((float)random.NextDouble() * 64, (float)random.NextDouble() * 64, 0.2f + (float)random.NextDouble() * 0.8f))
            .ToArray();
        var length = MathF.Max(0.001f, MathF.Sqrt(directionX * directionX + directionY * directionY));
        dx = directionX / length;
        dy = directionY / length;
    }

    /// <summary>Pixels per step for the nearest stars.</summary>
    public float Speed { get; set; } = 0.25f;

    public void Update()
    {
        for (var i = 0; i < stars.Length; i++)
        {
            var (x, y, depth) = stars[i];
            x = (x + dx * Speed * depth + 64) % 64;
            y = (y + dy * Speed * depth + 64) % 64;
            stars[i] = (x, y, depth);
        }
    }

    public void Draw(IDisplay display)
    {
        foreach (var (x, y, depth) in stars)
        {
            var level = (int)(22 + depth * 40);
            display.SetPixel((int)x, (int)y, Color.FromArgb(level, level, (int)(level * 1.5f)));
        }
    }
}
