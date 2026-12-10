using System.Drawing;
using Core;
using Core.Display;

namespace PacificWings.Bits;

internal sealed class Ocean : IGameElement
{
    private const int Period = 256;
    private static readonly Color Deep = Color.FromArgb(8, 46, 77);
    private static readonly Color Swell = Color.FromArgb(13, 61, 89);
    private static readonly Color Ripple = Color.FromArgb(24, 79, 99);
    private static readonly Color Reef = Color.FromArgb(20, 90, 105);
    private static readonly Color Shoal = Color.FromArgb(44, 117, 117);
    private static readonly Color Sand = Color.FromArgb(156, 145, 99);
    private static readonly Color Grass = Color.FromArgb(68, 105, 70);
    private static readonly Color Trees = Color.FromArgb(38, 85, 64);
    private readonly record struct Run(int Left, int Right, Color Color);
    private static readonly Run[][] Rows = BuildMap();
    private int scroll, tick;

    private static Run[][] BuildMap()
    {
        var map = new Color[Period, 64];
        var random = new Random(1942);
        for (int y = 0; y < Period; y++)
        for (int x = 0; x < 64; x++)
            map[y, x] = Deep;
        for (int i = 0; i < 640; i++)
        {
            int x = random.Next(64), y = random.Next(Period);
            int end = Math.Min(64, x + random.Next(2, 8));
            for (int dx = x; dx < end; dx++) map[y, dx] = Swell;
            if (i % 4 == 0) map[y, x] = Ripple;
        }
        void Island(int cx, int cy, int rx, int ry)
        {
            for (int y = Math.Max(0, cy - ry - 4); y < Math.Min(Period, cy + ry + 5); y++)
            for (int x = Math.Max(0, cx - rx - 4); x < Math.Min(64, cx + rx + 5); x++)
            {
                double dx = (x - cx) / (double)rx, dy = (y - cy) / (double)ry;
                double d = dx * dx + dy * dy + 0.12 * Math.Sin(y * 0.65) + 0.10 * Math.Sin(x * 0.55 + y * 0.22);
                if (d < 1.4)
                    map[y, x] = d switch { > 1.12 => Reef, > 0.93 => Shoal, > 0.66 => Sand, _ => Grass };
            }
            for (int i = 0; i < rx; i++)
            {
                int x = cx + random.Next(-rx / 2, rx / 2 + 1), y = cy + random.Next(-ry / 2, ry / 2 + 1);
                if (x < 1 || x > 62 || map[y, x] != Grass) continue;
                map[y, x - 1] = map[y - 1, x] = map[y, x + 1] = map[y + 1, x] = Trees;
            }
        }
        Island(1, 27, 9, 15);
        Island(8, 45, 3, 5);
        Island(65, 104, 10, 19);
        Island(57, 124, 3, 7);
        Island(-3, 199, 14, 21);
        Island(8, 227, 3, 4);

        var rows = new Run[Period][];
        for (int y = 0; y < Period; y++)
        {
            var runs = new List<Run>();
            for (int x = 0; x < 64;)
            {
                int left = x++;
                while (x < 64 && map[y, x] == map[y, left]) x++;
                if (map[y, left] != Deep) runs.Add(new Run(left, x - 1, map[y, left]));
            }
            rows[y] = runs.ToArray();
        }
        return rows;
    }

    public void Update()
    {
        if (++tick % 2 == 0) scroll = (scroll + 1) % Period;
    }

    public void Draw(IDisplay display)
    {
        display.DrawRectangle(0, 0, 64, 64, Deep, Deep);
        for (int y = 7; y < 64; y++)
            foreach (var run in Rows[(y - scroll + Period) % Period])
                display.DrawLine(run.Left, y, run.Right, y, run.Color);
    }
}
