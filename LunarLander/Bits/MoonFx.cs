using System.Drawing;

namespace LunarLander.Bits;

public enum Bit
{
    /// <summary>Engine exhaust: turns into a sheet of dust where it hits the ground.</summary>
    Flame,
    /// <summary>Regolith kicked up: skims along the ground and settles.</summary>
    Dust,
    /// <summary>A hot fleck: bounces once, then dies.</summary>
    Spark,
    /// <summary>A piece of lander: tumbles, bounces and comes to rest.</summary>
    Debris,
    /// <summary>A molten rock from a vent: deadly to the lander, splashes on the ground.</summary>
    Lava,
    /// <summary>A soft light with no body (fireballs, the flash of a landing).</summary>
    Glow,
}

public sealed class Particle
{
    public float X, Y, Vx, Vy, Gravity;
    public Color Color;
    public int Life, Max, Size = 1;
    public Bit Kind;
}

/// <summary>
/// Effects that live on the moon's surface, in world units, so they stay put as the camera pans
/// and zooms, wrap round the moon like everything else, and collide with the ground.
/// Speeds are units per second, stepped once per 1/60 s tick.
/// </summary>
public sealed class MoonFx
{
    public sealed class Ring
    {
        public float X, Y, R, Max, Speed;
        public Color Color;
    }

    public sealed class Word
    {
        public string Text = "";
        public float X, Y;
        public Color Color;
        public int Life;
    }

    private const float Dt = Craft.Dt;
    private readonly Random random;

    public MoonFx(Random random)
    {
        this.random = random;
    }

    public List<Particle> Particles { get; } = new();
    public List<Ring> Rings { get; } = new();
    public List<Word> Words { get; } = new();
    /// <summary>The colour dust takes when the exhaust hits this moon.</summary>
    public Color DustColor = Color.FromArgb(150, 150, 160);

    public void Clear()
    {
        Particles.Clear();
        Rings.Clear();
        Words.Clear();
    }

    public Particle Add(Bit kind, float x, float y, float vx, float vy, Color color, int life, float gravity = 0, int size = 1)
    {
        var p = new Particle { Kind = kind, X = x, Y = y, Vx = vx, Vy = vy, Color = color, Life = life, Max = life, Gravity = gravity, Size = size };
        if (Particles.Count < 700) Particles.Add(p);
        return p;
    }

    public void AddRing(float x, float y, float max, Color color, float speed = 40) =>
        Rings.Add(new Ring { X = x, Y = y, R = 1, Max = max, Color = color, Speed = speed });

    public void Say(string text, float x, float y, Color color, int life = 70) =>
        Words.Add(new Word { Text = text, X = x, Y = y, Color = color, Life = life });

    public float Rand(float min, float max) => min + (float)random.NextDouble() * (max - min);

    public void Update(Moon moon)
    {
        for (var i = 0; i < Particles.Count; i++)
        {
            var p = Particles[i];
            p.Life--;
            p.Vy += p.Gravity * Dt;
            p.X = Moon.Wrap(p.X + p.Vx * Dt);
            p.Y += p.Vy * Dt;
            if (p.Kind == Bit.Glow) continue;
            var ground = moon.GroundAt(p.X);
            if (p.Y < ground) continue;
            switch (p.Kind)
            {
                case Bit.Flame:
                    // The exhaust splashes out sideways as dust.
                    p.Kind = Bit.Dust;
                    p.Y = ground - 0.3f;
                    var side = p.Vx != 0 ? MathF.Sign(p.Vx) : (random.Next(2) * 2 - 1);
                    p.Vx = side * (MathF.Abs(p.Vx) * 0.5f + Rand(4, 14));
                    p.Vy = -Rand(0.5f, 4);
                    p.Gravity = 6;
                    p.Color = DustColor;
                    p.Life = p.Max = 20 + random.Next(26);
                    break;
                case Bit.Dust:
                    p.Y = ground - 0.2f;
                    p.Vy = 0;
                    p.Vx *= 0.9f;
                    break;
                case Bit.Spark:
                    p.Y = ground - 0.1f;
                    p.Vy *= -0.35f;
                    p.Vx *= 0.6f;
                    p.Life = Math.Min(p.Life, 8);
                    break;
                case Bit.Debris:
                    p.Y = ground - 0.1f;
                    if (MathF.Abs(p.Vy) < 3)
                    {
                        p.Vy = 0;
                        p.Vx *= 0.8f;
                        var slope = moon.GroundAt(p.X + 1) - moon.GroundAt(p.X - 1);
                        p.Vx += slope * 1.5f; // rolls downhill
                    }
                    else
                    {
                        p.Vy *= -0.42f;
                        p.Vx *= 0.7f;
                    }
                    break;
                case Bit.Lava:
                    p.Life = 0;
                    for (var k = 0; k < 4; k++)
                        Add(Bit.Spark, p.X, ground - 0.5f, Rand(-8, 8), -Rand(3, 12), k % 2 == 0 ? Color.FromArgb(255, 200, 60) : Color.FromArgb(255, 90, 20), 14 + random.Next(10), 20);
                    break;
            }
        }
        Particles.RemoveAll(p => p.Life <= 0);
        foreach (var r in Rings) r.R += r.Speed * Dt;
        Rings.RemoveAll(r => r.R > r.Max);
        foreach (var w in Words)
        {
            w.Life--;
            w.Y -= 4 * Dt;
        }
        Words.RemoveAll(w => w.Life <= 0);
    }
}
