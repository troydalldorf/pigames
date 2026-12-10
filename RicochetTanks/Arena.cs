using System.Drawing;

namespace RicochetTanks;

internal sealed class Arena
{
    // Entries are paired by a half turn. The two brick gates leave a tank-wide gap.
    internal static readonly Rectangle[] Steel =
    {
        new(0, 3, 64, 1), new(0, 60, 64, 1), new(0, 4, 1, 56), new(63, 4, 1, 56),
        new(28, 25, 8, 14),
        new(10, 30, 7, 4), new(47, 30, 7, 4),
        new(23, 30, 5, 4), new(36, 30, 5, 4),
        new(11, 16, 12, 3), new(41, 45, 12, 3),
        new(11, 19, 3, 4), new(50, 41, 3, 4)
    };

    internal static readonly Rectangle[] Gates = { new(17, 30, 6, 4), new(41, 30, 6, 4) };
    internal int Broken { get; set; }

    // The collision grid stores permanent steel as -1 and each gate as a distinct bit.
    private readonly int[,] cells = new int[64, 64];

    internal Arena()
    {
        foreach (var wall in Steel) Stamp(wall, -1);
        for (int i = 0; i < Gates.Length; i++) Stamp(Gates[i], 1 << i);
    }

    private void Stamp(Rectangle block, int material)
    {
        for (int y = block.Top; y < block.Bottom; y++)
            for (int x = block.Left; x < block.Right; x++)
                cells[x, y] = material;
    }

    internal int At(int x, int y)
    {
        if (x <= 0 || x >= 63 || y <= 3 || y >= 60) return -1;
        int cell = cells[x, y];
        return cell > 0 && (cell & Broken) != 0 ? 0 : cell;
    }

    internal bool Fits(Point center)
    {
        for (int y = center.Y - 2; y <= center.Y + 2; y++)
            for (int x = center.X - 2; x <= center.X + 2; x++)
                if (At(x, y) != 0) return false;
        return true;
    }
}
