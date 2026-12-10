using System.Drawing;
using Core.Display;

namespace Core.Effects;

/// <summary>
/// Fading marks left along a fast mover's path: a hard-dropped piece's streak, a dash, a thrown
/// puck. Each mark is a rectangle that dims over its lifetime. Call <see cref="Update"/> once per
/// game step and <see cref="Draw"/> once per frame, before the mover so it sits on top.
/// </summary>
public class Afterimage : IGameElement
{
    private struct Mark
    {
        public int X, Y, Width, Height, Life, MaxLife;
        public Color Color;
    }

    private readonly List<Mark> marks = new();

    /// <param name="brightness">How bright a fresh mark is, from 0 to 1; it fades to nothing.</param>
    public Afterimage(float brightness = 0.2f)
    {
        Brightness = brightness;
    }

    public float Brightness { get; set; }
    public bool Active => marks.Count > 0;

    /// <summary>Leaves a fading rectangle at (x, y) for <paramref name="life"/> steps.</summary>
    public void Add(int x, int y, int width, int height, Color color, int life = 7)
    {
        if (width <= 0 || height <= 0) return;
        marks.Add(new Mark { X = x, Y = y, Width = width, Height = height, Color = color, Life = life, MaxLife = life });
    }

    /// <summary>
    /// Leaves the area swept by a <paramref name="width"/>×<paramref name="height"/> shape moving in a
    /// straight line from (fromX, fromY) to (toX, toY), not counting where it ends up.
    /// </summary>
    public void AddPath(int fromX, int fromY, int toX, int toY, int width, int height, Color color, int life = 7)
    {
        if (fromX == toX)
        {
            // Straight up or down: one rectangle covering the gap.
            var top = Math.Min(fromY, toY);
            var bottom = Math.Max(fromY, toY);
            Add(fromX, fromY < toY ? top : top + height, width, bottom - top, color, life);
            return;
        }
        var steps = Math.Max(Math.Abs(toX - fromX), Math.Abs(toY - fromY));
        for (var i = 0; i < steps; i++)
            Add(fromX + (toX - fromX) * i / steps, fromY + (toY - fromY) * i / steps, width, height, color, life);
    }

    public void Update()
    {
        for (var i = marks.Count - 1; i >= 0; i--)
        {
            var m = marks[i];
            if (--m.Life <= 0) marks.RemoveAt(i);
            else marks[i] = m;
        }
    }

    public void Draw(IDisplay display)
    {
        foreach (var m in marks)
        {
            var color = ColorFx.Dim(m.Color, Brightness * m.Life / m.MaxLife + 0.04f);
            display.DrawRectangle(m.X, m.Y, m.Width, m.Height, color, color);
        }
    }

    public void Clear() => marks.Clear();
}
