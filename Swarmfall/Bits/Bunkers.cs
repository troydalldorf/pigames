using System.Drawing;
using Core.Display;

namespace Swarmfall.Bits;

/// <summary>Shield bunkers made of single pixels, which shots and enemies chip away.</summary>
public sealed class Bunkers
{
    private static readonly Color Green = Color.FromArgb(79, 138, 58);
    private readonly HashSet<(int X, int Y)> pixels = new();
    private readonly List<(int X, int Y, int Side)> layout = new();
    private readonly Random random = new();

    /// <summary>Adds a bunker centred on x with its top at y. <paramref name="side"/> is the player it protects.</summary>
    public void Add(int x, int y, int side, bool upsideDown = false)
    {
        layout.Add((x, y, side));
        Build(layout.Count - 1, upsideDown);
    }

    private void Build(int index, bool upsideDown)
    {
        var (cx, top, _) = layout[index];
        for (var row = 0; row < 4; row++)
        for (var dx = -3; dx <= 3; dx++)
        {
            var r = upsideDown ? 3 - row : row;
            if (r == 3 && Math.Abs(dx) < 2) continue;   // The notch the ship shelters under.
            if (r == 0 && Math.Abs(dx) == 3) continue;  // Rounded top corners.
            pixels.Add((cx + dx, top + row));
        }
    }

    /// <summary>Rebuilds the bunkers protecting <paramref name="side"/> (or all, for -1).</summary>
    public void Rebuild(int side)
    {
        for (var i = 0; i < layout.Count; i++)
            if (side < 0 || layout[i].Side == side)
                Build(i, upsideDown: layout[i].Side == 1);
    }

    public int Count => pixels.Count;

    /// <summary>Bunkers protecting <paramref name="side"/> with at least 60% of their pixels.</summary>
    public int Intact(int side)
    {
        var n = 0;
        foreach (var (cx, top, s) in layout)
        {
            if (side >= 0 && s != side) continue;
            var have = pixels.Count(p => Math.Abs(p.X - cx) <= 3 && p.Y >= top && p.Y < top + 4);
            if (have >= 14) n++;
        }
        return n;
    }

    /// <summary>If (x, y) is bunker, chips it and some neighbours away and returns true.</summary>
    public bool Hit(float x, float y)
    {
        var p = ((int)MathF.Round(x), (int)MathF.Round(y));
        if (!pixels.Contains(p)) return false;
        pixels.Remove(p);
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            if (random.NextDouble() < 0.6) pixels.Remove((p.Item1 + dx, p.Item2 + dy));
        return true;
    }

    public void Erase(int x, int y, int width, int height)
    {
        for (var j = 0; j < height; j++)
            for (var i = 0; i < width; i++)
                pixels.Remove((x + i, y + j));
    }

    public void Draw(IDisplay d)
    {
        foreach (var (x, y) in pixels) d.SetPixel(x, y, Green);
    }
}
