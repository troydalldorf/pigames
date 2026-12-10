using System.Drawing;
using Core.Display;

namespace Lanternfall.Bits;

/// <summary>
/// Sparks, dust and flame: points that drift, fall under their own gravity and dim as they fade. Unlike
/// <see cref="Core.Effects.Particles"/>, each one keeps its own gravity, so flame can rise in the same
/// pool that dust falls in. Positions are room pixels.
/// </summary>
public class Motes
{
    private struct Mote
    {
        public float X, Y, Vx, Vy, Gravity;
        public Color Color;
        public int Life, MaxLife;
    }

    private readonly List<Mote> motes = new();
    private readonly float gravity;

    public Motes(float gravity) => this.gravity = gravity;

    public int Count => motes.Count;

    public void Add(float x, float y, float vx, float vy, Color color, int life, float? gravity = null)
    {
        if (motes.Count >= 500) motes.RemoveAt(0);
        motes.Add(new Mote { X = x, Y = y, Vx = vx, Vy = vy, Gravity = gravity ?? this.gravity, Color = color, Life = life, MaxLife = life });
    }

    public void Update()
    {
        for (var i = motes.Count - 1; i >= 0; i--)
        {
            var m = motes[i];
            m.Vy += m.Gravity;
            m.X += m.Vx;
            m.Y += m.Vy;
            m.Life--;
            if (m.Life <= 0 || m.Y > Mine.Height + 4 || m.Y < -12 || m.X < -4 || m.X > Mine.Width + 4) motes.RemoveAt(i);
            else motes[i] = m;
        }
    }

    /// <summary>Draws each mote at its room position, <paramref name="top"/> pixels down the screen.</summary>
    public void Draw(IDisplay display, int top)
    {
        foreach (var m in motes)
        {
            var c = m.Life < m.MaxLife * 0.3f ? FxView.Scale(m.Color, 0.5f) : m.Color;
            display.SetPixel((int)MathF.Round(m.X), (int)MathF.Round(m.Y) + top, c);
        }
    }

    public void Clear() => motes.Clear();
}
