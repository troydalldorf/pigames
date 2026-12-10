using System.Drawing;
using Core.Display;

namespace Core.Effects;

/// <summary>
/// Shakes the whole picture: while active, <see cref="Apply"/> moves an <see cref="OffsetDisplay"/>
/// by up to <c>amplitude</c> pixels in a random direction each frame.
/// </summary>
public class ScreenShake
{
    private readonly Random random = new();
    private int frames;
    private int amplitude = 1;
    private bool sideways;

    public bool Active => frames > 0;

    /// <summary>
    /// Starts a shake, or extends a running one. <paramref name="sidewaysOnly"/> rocks it left and
    /// right instead of in every direction, which reads as a thud rather than an explosion.
    /// </summary>
    public void Start(int forFrames, int withAmplitude = 1, bool sidewaysOnly = false)
    {
        frames = Math.Max(frames, forFrames);
        amplitude = Math.Max(1, withAmplitude);
        sideways = sidewaysOnly;
    }

    public void Update()
    {
        if (frames > 0) frames--;
    }

    public void Apply(OffsetDisplay display)
    {
        if (Active && sideways)
        {
            display.OffsetX = frames % 2 == 0 ? amplitude : -amplitude;
            display.OffsetY = 0;
            return;
        }
        display.OffsetX = Active ? random.Next(-amplitude, amplitude + 1) : 0;
        display.OffsetY = Active ? random.Next(-amplitude, amplitude + 1) : 0;
    }

    public void Stop() => frames = 0;
}

/// <summary>
/// Freezes game updates for a few steps after a big hit, which makes it feel heavy. Keep drawing
/// while frozen; only skip the game's update.
/// </summary>
public class HitStop
{
    private int frames;

    public bool Active => frames > 0;

    /// <summary>Freezes for at least <paramref name="forFrames"/> steps.</summary>
    public void Trigger(int forFrames) => frames = Math.Max(frames, forFrames);

    /// <summary>Call once per step: returns true (and counts down) if this step should be skipped.</summary>
    public bool Consume()
    {
        if (frames <= 0) return false;
        frames--;
        return true;
    }
}

/// <summary>Fills the screen with a colour for a few frames. Draw it first so the scene sits on top.</summary>
public class ScreenFlash
{
    private int frames;
    private Color color = Color.White;

    public bool Active => frames > 0;

    public void Start(int forFrames, Color withColor)
    {
        frames = forFrames;
        color = withColor;
    }

    public void Update()
    {
        if (frames > 0) frames--;
    }

    public void Draw(IDisplay display)
    {
        if (!Active) return;
        display.DrawRectangle(0, 0, display.Width, display.Height, color, color);
    }
}

/// <summary>Remembers an object's last few positions and draws them fading out behind it.</summary>
public class Trail
{
    private readonly int length;
    private readonly List<(int X, int Y)> points = new();

    public Trail(int length = 2)
    {
        this.length = length;
    }

    public void Push(float x, float y)
    {
        points.Insert(0, ((int)MathF.Round(x), (int)MathF.Round(y)));
        if (points.Count > length) points.RemoveAt(points.Count - 1);
    }

    public void Clear() => points.Clear();

    /// <summary>Draws each remembered position as a <paramref name="size"/>-pixel square, dimmer with age.</summary>
    public void Draw(IDisplay display, Color color, int size = 1)
    {
        for (var i = points.Count - 1; i >= 0; i--)
        {
            var dimmed = ColorFx.Dim(color, 0.42f / (i + 1));
            var (x, y) = points[i];
            display.DrawRectangle(x, y, size, size, dimmed, dimmed);
        }
    }
}
