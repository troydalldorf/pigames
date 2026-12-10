using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Skyspring.Bits;

/// <summary>
/// Sparks, rings and floating words in world coordinates, so they stay put on the sky as it scrolls.
/// (The library's Particles and Ring cull anything above the screen's top row, and here the climb
/// goes into negative y.) Drawn wrapped round the tower's sides, like everything else in it.
/// </summary>
public class SkyFx
{
    private class Spark
    {
        public float X, Y, Vx, Vy, Gravity;
        public Color Color;
        public int Life, Max;
    }

    private class Ring
    {
        public float X, Y, R, Max, Speed;
        public Color Color, Alt;
    }

    private class Word
    {
        public string Text = "";
        public float X, Y;
        public Color Color;
        public int Life;
    }

    private readonly List<Spark> sparks = new();
    private readonly List<Ring> rings = new();
    private readonly List<Word> words = new();

    public void Add(float x, float y, float vx, float vy, Color color, int life, float gravity = 0.05f)
    {
        if (sparks.Count < 300) sparks.Add(new Spark { X = x, Y = y, Vx = vx, Vy = vy, Color = color, Life = life, Max = life, Gravity = gravity });
    }

    public void Burst(Random random, float x, float y, int count, Color color, float speed, int life = 22, float gravity = 0.04f)
    {
        for (var i = 0; i < count; i++)
            Add(x, y, ((float)random.NextDouble() - 0.5f) * speed, ((float)random.NextDouble() - 0.5f) * speed - 0.3f, color,
                life / 2 + random.Next(life / 2 + 1), gravity);
    }

    public void AddRing(float x, float y, float max, Color color, Color alt, float speed = 0.7f) =>
        rings.Add(new Ring { X = x, Y = y, R = 1, Max = max, Color = color, Alt = alt, Speed = speed });

    public void Say(string text, float x, float y, Color color, int life = 45) =>
        words.Add(new Word { Text = text, X = x, Y = y, Color = color, Life = life });

    public void Update()
    {
        foreach (var s in sparks)
        {
            s.Vy += s.Gravity;
            s.X += s.Vx;
            s.Y += s.Vy;
            s.Life--;
        }
        sparks.RemoveAll(s => s.Life <= 0);
        foreach (var r in rings) r.R += r.Speed;
        rings.RemoveAll(r => r.R > r.Max);
        foreach (var w in words)
        {
            w.Life--;
            w.Y -= 0.25f;
        }
        words.RemoveAll(w => w.Life <= 0);
    }

    public void Draw(IDisplay view, float cam, int width, int tick)
    {
        foreach (var s in sparks)
            Put(view, s.X, s.Y - cam, width, s.Life < s.Max * 0.35f ? ColorFx.Dim(s.Color, 0.5f) : s.Color);
        foreach (var r in rings)
        {
            var points = Math.Max(16, (int)(r.R * 6.3f));
            for (var i = 0; i < points; i++)
            {
                var a = i * MathF.Tau / points;
                Put(view, r.X + MathF.Cos(a) * r.R, r.Y - cam + MathF.Sin(a) * r.R, width, i % 2 == 0 ? r.Color : r.Alt);
            }
        }
        foreach (var w in words)
        {
            var color = w.Life < 10 && tick % 4 < 2 ? ColorFx.Dim(w.Color, 0.5f) : w.Color;
            var x = (int)MathF.Round(w.X - TinyFont.Width(w.Text) / 2f);
            x = Math.Clamp(x, 0, Math.Max(0, width - TinyFont.Width(w.Text)));
            TinyFont.Draw(view, x, (int)MathF.Round(w.Y - cam), color, w.Text);
        }
    }

    public static void Put(IDisplay view, float x, float y, int width, Color color)
    {
        var px = (int)MathF.Round(x);
        var py = (int)MathF.Round(y);
        if (py < 0 || py > 63) return;
        px = ((px % width) + width) % width;
        view.SetPixel(px, py, color);
    }
}
