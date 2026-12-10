using System.Drawing;

namespace Core.Effects;

/// <summary>Colour helpers for LED effects: dimming, pulsing between two colours, and twinkles.</summary>
public static class ColorFx
{
    /// <summary>The colour at <paramref name="factor"/> brightness (0 = off, 1 = unchanged).</summary>
    public static Color Dim(Color color, float factor)
    {
        factor = Math.Clamp(factor, 0f, 1f);
        return Color.FromArgb((int)(color.R * factor), (int)(color.G * factor), (int)(color.B * factor));
    }

    /// <summary>Alternates between two colours every <paramref name="period"/> frames.</summary>
    public static Color Pulse(Color a, Color b, int frame, int period = 6) => frame / period % 2 == 0 ? a : b;

    /// <summary>
    /// True for a short glint now and then. <paramref name="seed"/> (a position, say) staggers
    /// different objects so they don't all glint together.
    /// </summary>
    public static bool Twinkle(int frame, int seed, int every = 24, int length = 3) =>
        (frame + seed) % every < length;
}
