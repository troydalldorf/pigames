using System.Drawing;
using Core.Display;
using Core.Effects;

namespace Breakout.Bits;

/// <summary>
/// Slow, dim animated backgrounds, one per world, drawn first so everything else covers them.
/// Kept to a few dozen faint pixels: they shouldn't pull the eye, cost draw time on the Pi, or load
/// the power supply. Everything is worked out from the step count, so there's no state to keep.
/// </summary>
public static class Backdrop
{
    private const int Top = 7; // Below the score row and its dotted line.

    public static void Draw(IDisplay d, int world, int step)
    {
        switch (world)
        {
            case 0: Stars(d, step); break;
            case 1: Embers(d, step); break;
            case 2: Orbit(d, step); break;
            default: Rings(d, step); break;
        }
    }

    /// <summary>Neon: a sparse starfield drifting slowly down, the odd star twinkling.</summary>
    private static void Stars(IDisplay d, int step)
    {
        var dim = Color.FromArgb(22, 24, 42);
        var bright = Color.FromArgb(62, 66, 104);
        for (var i = 0; i < 18; i++)
        {
            var x = (int)(Hash(i) % 64);
            var speed = 0.03f + (i % 3) * 0.02f;
            var y = Top + (int)((Hash(i + 100) % 57 + step * speed) % 57);
            Set(d, x, y, ColorFx.Twinkle(step, i * 13, 48, 4) ? bright : dim);
        }
    }

    /// <summary>Foundry: embers rise from the floor, swaying and fading.</summary>
    private static void Embers(IDisplay d, int step)
    {
        var hot = Color.FromArgb(96, 34, 6);
        for (var i = 0; i < 14; i++)
        {
            var period = 220 + i * 17;
            var age = (step + (int)(Hash(i) % (uint)period)) % period;
            var f = age / (float)period;
            var x = (int)(Hash(i + 50) % 62) + 1 + (int)MathF.Round(MathF.Sin((step + i * 23) * 0.045f) * 1.5f);
            var y = 63 - (int)(f * (63 - Top));
            Set(d, x, y, ColorFx.Dim(hot, 1 - f * 0.8f));
        }
    }

    /// <summary>Orbit: a faint dotted orbit with one small moon going round, and a few still stars.</summary>
    private static void Orbit(IDisplay d, int step)
    {
        var ring = Color.FromArgb(26, 14, 46);
        for (var i = 0; i < 28; i++)
        {
            var a = i * MathF.Tau / 28;
            Set(d, 32 + (int)MathF.Round(MathF.Cos(a) * 28), 33 + (int)MathF.Round(MathF.Sin(a) * 14), ring);
        }
        var moon = Color.FromArgb(92, 58, 160);
        for (var k = 0; k < 3; k++)
        {
            var a = step * 0.008f - k * 0.06f;
            Set(d, 32 + (int)MathF.Round(MathF.Cos(a) * 28), 33 + (int)MathF.Round(MathF.Sin(a) * 14), ColorFx.Dim(moon, 1 - k * 0.35f));
        }
        for (var i = 0; i < 8; i++)
        {
            var star = ColorFx.Twinkle(step, i * 29, 60, 5) ? Color.FromArgb(60, 50, 90) : Color.FromArgb(24, 22, 36);
            Set(d, (int)(Hash(i + 7) % 64), Top + (int)(Hash(i + 70) % 57), star);
        }
    }

    /// <summary>Core: rings pulse slowly out from the middle and fade.</summary>
    private static void Rings(IDisplay d, int step)
    {
        var red = Color.FromArgb(80, 12, 10);
        for (var k = 0; k < 2; k++)
        {
            var r = (step * 0.22f + k * 30) % 60;
            if (r < 4) continue;
            var color = ColorFx.Dim(red, 1 - r / 60);
            for (var i = 0; i < 24; i++)
            {
                var a = i * MathF.Tau / 24 + k * 0.13f;
                Set(d, 32 + (int)MathF.Round(MathF.Cos(a) * r), 35 + (int)MathF.Round(MathF.Sin(a) * r * 0.75f), color);
            }
        }
    }

    private static void Set(IDisplay d, int x, int y, Color color)
    {
        if (x >= 0 && x < 64 && y >= Top && y < 64) d.SetPixel(x, y, color);
    }

    private static uint Hash(int i)
    {
        var h = (uint)i * 2654435761u;
        h ^= h >> 15;
        h *= 2246822519u;
        return h ^ (h >> 13);
    }
}
