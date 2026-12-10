using System.Drawing;
using Core.Display;

namespace Core.Effects;

/// <summary>
/// One pool for all of a game's particles: each has a position, velocity, colour and lifetime,
/// falls under gravity, and dims as it fades. Call <see cref="Update"/> once per game step and
/// <see cref="Draw"/> once per frame.
/// </summary>
public class Particles : IGameElement
{
    private struct Particle
    {
        public float X, Y, Vx, Vy;
        public Color Color;
        public int Life, MaxLife;
    }

    private readonly List<Particle> particles = new();

    // Homing particles from Fling, in groups that call back once every one has arrived.
    private class Homing
    {
        public float X, Y, Speed, Wobble;
        public Color Color;
        public FlingGroup Group = null!;
    }
    private class FlingGroup
    {
        public float ToX, ToY;
        public int Left;
        public Action? OnArrive;
    }
    private readonly List<Homing> homing = new();
    private readonly Random random = new();

    /// <param name="gravity">Added to each particle's downward speed every step.</param>
    /// <param name="maxParticles">Oldest particles are dropped past this, to keep frames cheap.</param>
    public Particles(float gravity = 0.09f, int maxParticles = 400)
    {
        Gravity = gravity;
        MaxParticles = maxParticles;
    }

    public float Gravity { get; set; }
    public int MaxParticles { get; }
    public int Count => particles.Count + homing.Count;

    /// <summary>True while any flung particles are still on their way.</summary>
    public bool Flinging => homing.Count > 0;

    /// <summary>
    /// Sends <paramref name="count"/> particles from around (fromX, fromY) to (toX, toY), weaving a
    /// little and speeding up as they go, then calls <paramref name="onArrive"/> once they've all
    /// arrived: rubble sent to a rival, a score flying to a counter. Gravity doesn't apply to them.
    /// </summary>
    public void Fling(float fromX, float fromY, float toX, float toY, Color color, int count, Action? onArrive = null,
        float spread = 4, Color? altColor = null)
    {
        count = Math.Max(1, count);
        var group = new FlingGroup { ToX = toX, ToY = toY, Left = count, OnArrive = onArrive };
        for (var i = 0; i < count; i++)
        {
            homing.Add(new Homing
            {
                X = fromX + Rand(-spread, spread),
                Y = fromY + Rand(-spread, spread),
                Speed = Rand(1.4f, 2.4f),
                Wobble = Rand(0, 6.28f),
                Color = altColor != null && i % 3 == 0 ? altColor.Value : color,
                Group = group,
            });
        }
    }

    public void Add(float x, float y, float vx, float vy, Color color, int life)
    {
        if (particles.Count >= MaxParticles) particles.RemoveAt(0);
        particles.Add(new Particle { X = x, Y = y, Vx = vx, Vy = vy, Color = color, Life = life, MaxLife = life });
    }

    /// <summary>Sprays <paramref name="count"/> particles from random points in a rectangle, mostly upward.</summary>
    public void Burst(float x, float y, float width, float height, Color color, int count, float pushX = 0)
    {
        for (var i = 0; i < count; i++)
        {
            Add(x + Rand(0, width), y + Rand(0, height),
                Rand(-0.6f, 0.6f) + pushX * 0.4f, Rand(-1.1f, 0.2f), color, (int)Rand(14, 26));
        }
    }

    /// <summary>
    /// Breaks a filled rectangle into its own pixels, which fly apart and fall. <paramref name="pushX"/>
    /// carries them along with whatever hit it (a ball's horizontal speed, say).
    /// </summary>
    public void Shatter(int x, int y, int width, int height, Color color, float pushX = 0)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
        {
            var spread = (i - (width - 1) / 2f) * 0.18f;
            Add(x + i, y + j, spread + pushX * 0.5f + Rand(-0.2f, 0.2f), -Rand(0.2f, 1.1f), color, (int)Rand(16, 28));
        }
    }

    public void Update()
    {
        for (var i = homing.Count - 1; i >= 0; i--)
        {
            var h = homing[i];
            var dx = h.Group.ToX - h.X;
            var dy = h.Group.ToY - h.Y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance < h.Speed + 0.5f)
            {
                homing.RemoveAt(i);
                if (--h.Group.Left == 0) h.Group.OnArrive?.Invoke();
                continue;
            }
            h.Wobble += 0.3f;
            h.X += dx / distance * h.Speed + MathF.Cos(h.Wobble) * 0.3f;
            h.Y += dy / distance * h.Speed + MathF.Sin(h.Wobble) * 0.3f;
            h.Speed = Math.Min(3.5f, h.Speed * 1.04f);
        }

        for (var i = particles.Count - 1; i >= 0; i--)
        {
            var p = particles[i];
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vy += Gravity;
            p.Life--;
            if (p.Life <= 0 || p.Y >= 64 || p.X < -1 || p.X > 65) particles.RemoveAt(i);
            else particles[i] = p;
        }
    }

    public void Draw(IDisplay display)
    {
        foreach (var p in particles)
        {
            var x = (int)MathF.Round(p.X);
            var y = (int)MathF.Round(p.Y);
            if (x < 0 || y < 0 || x >= display.Width || y >= display.Height) continue;
            var color = p.Life < p.MaxLife * 0.4f ? ColorFx.Dim(p.Color, 0.45f) : p.Color;
            display.SetPixel(x, y, color);
        }
        foreach (var h in homing)
        {
            var x = (int)MathF.Round(h.X);
            var y = (int)MathF.Round(h.Y);
            if (x < 0 || y < 0 || x >= display.Width || y >= display.Height) continue;
            display.SetPixel(x, y, h.Color);
        }
    }

    /// <summary>Removes every particle. Flung ones vanish without calling back.</summary>
    public void Clear()
    {
        particles.Clear();
        homing.Clear();
    }

    private float Rand(float min, float max) => min + (float)random.NextDouble() * (max - min);
}
