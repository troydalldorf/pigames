using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Core.Effects;

/// <summary>
/// Small text that rises and fades: "+50", "X3", "SMASH". Drawn with <see cref="TinyFont"/>
/// and kept on screen horizontally.
/// </summary>
public class FloatingText : IGameElement
{
    private class Item
    {
        public string Text = "";
        public int X;
        public float Y;
        public Color Color;
        public int Life;
    }

    private readonly List<Item> items = new();

    /// <summary>Shows <paramref name="text"/> centred on (centerX, y), rising for <paramref name="life"/> steps.</summary>
    public void Add(string text, float centerX, float y, Color color, int life = 28)
    {
        var x = (int)MathF.Round(centerX - TinyFont.Width(text) / 2f);
        x = Math.Clamp(x, 0, Math.Max(0, 64 - TinyFont.Width(text)));
        items.Add(new Item { Text = text, X = x, Y = y, Color = color, Life = life });
    }

    public void Update()
    {
        foreach (var item in items)
        {
            item.Y -= 0.25f;
            item.Life--;
        }
        items.RemoveAll(i => i.Life <= 0);
    }

    public void Draw(IDisplay display)
    {
        foreach (var item in items)
        {
            var color = item.Life < 8 ? ColorFx.Dim(item.Color, 0.5f) : item.Color;
            TinyFont.Draw(display, item.X, (int)MathF.Round(item.Y), color, item.Text);
        }
    }

    public void Clear() => items.Clear();
}

/// <summary>
/// A level-start banner: the playfield wipes away column by column, then a line of text shows
/// on a black strip. Call <see cref="Update"/> each step; <see cref="Active"/> is true while it runs.
/// </summary>
public class Banner
{
    private int frames;
    private int total;
    private string text = "";

    public bool Active => frames > 0;

    public void Show(string message, int forFrames = 40)
    {
        text = message;
        frames = total = forFrames;
    }

    public void Update()
    {
        if (frames > 0) frames--;
    }

    /// <summary>Draw last, on top of the scene. <paramref name="textY"/> is the top of the text.</summary>
    public void Draw(IDisplay display, int textY = 42)
    {
        if (!Active) return;
        var elapsed = total - frames;
        if (elapsed < total / 2)
        {
            // Sweep a black curtain across from the left.
            var width = Math.Min(display.Width, elapsed * 4);
            if (width > 0) display.DrawRectangle(0, 7, width, display.Height - 7, Color.Black, Color.Black);
        }
        display.DrawRectangle(0, textY - 2, display.Width, TinyFont.CharHeight + 4, Color.Black, Color.Black);
        TinyFont.DrawCentered(display, display.Width / 2, textY, Color.White, text);
    }
}
