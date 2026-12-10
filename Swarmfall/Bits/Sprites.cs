using System.Drawing;
using Core.Display;

namespace Swarmfall.Bits;

public enum EnemyKind { Drone, Shellback, Splitter, Diver, Bomber, Mini }

/// <summary>Swarmfall's own pixel art: 5x4 enemies with two frames each, the ships and the courier.</summary>
public static class Sprites
{
    private static string R(params string[] rows) => string.Concat(rows);

    private static readonly Dictionary<EnemyKind, string[]> Frames = new()
    {
        [EnemyKind.Drone] = new[] { R(".###.", "#.#.#", "#####", ".#.#."), R(".###.", "#.#.#", "#####", "#...#") },
        [EnemyKind.Shellback] = new[] { R("#####", "#.#.#", "#####", ".#.#."), R("#####", "#.#.#", "#####", "#...#") },
        [EnemyKind.Splitter] = new[] { R("#...#", ".###.", "##.##", ".#.#."), R(".#.#.", ".###.", "##.##", "#...#") },
        [EnemyKind.Diver] = new[] { R("..#..", ".###.", "##.##", "#.#.#"), R("..#..", ".###.", "##.##", ".#.#.") },
        [EnemyKind.Bomber] = new[] { R(".###.", "#####", "#.#.#", ".#.#."), R(".###.", "#####", "#.#.#", "#...#") },
        [EnemyKind.Mini] = new[] { R(".....", ".#.#.", "..#..", ".#.#."), R(".....", "..#..", ".#.#.", "..#..") },
    };

    public static readonly string[] Courier = { R(".###.", "#####", ".#.#."), R(".###.", "#####", "#.#.#") };
    public static readonly string Ship = R("..#..", ".###.", "##.##");
    public static readonly string Pod = R(".#.", "###");

    public static readonly Dictionary<EnemyKind, Color> Colors = new()
    {
        [EnemyKind.Drone] = Color.FromArgb(47, 224, 106),
        [EnemyKind.Shellback] = Color.FromArgb(61, 155, 255),
        [EnemyKind.Splitter] = Color.FromArgb(255, 196, 0),
        [EnemyKind.Diver] = Color.FromArgb(255, 59, 48),
        [EnemyKind.Bomber] = Color.FromArgb(180, 107, 255),
        [EnemyKind.Mini] = Color.FromArgb(255, 220, 90),
    };

    public static string FrameOf(EnemyKind kind, int frame) => Frames[kind][frame & 1];

    /// <summary>Draws a sprite of the given width; <paramref name="upsideDown"/> turns it to face up the screen.</summary>
    public static void Draw(IDisplay d, string sprite, int x, int y, Color color, int width = 5, bool upsideDown = false)
    {
        var height = sprite.Length / width;
        for (var i = 0; i < sprite.Length; i++)
        {
            if (sprite[i] != '#') continue;
            var row = i / width;
            d.SetPixel(x + i % width, y + (upsideDown ? height - 1 - row : row), color);
        }
    }
}
