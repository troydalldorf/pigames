using static System.Math;

namespace All.Shelves;

/// <summary>
/// A dim moving background for each shelf, drawn behind the carousel. Every colour here is kept
/// under about a fifth of full brightness so the menu never loads the panel's supply heavily.
/// </summary>
public static class Backdrops
{
    private static int F(double v) => (int)Floor(v);

    public static void Draw(PixelCanvas g, Shelf shelf, double t)
    {
        switch (shelf)
        {
            case Shelf.Recent:
                for (var i = 0; i < 24; i++)
                {
                    var on = (Sin(t * 1.5 + i) + 1) / 2;
                    g.S(i * 37 % 64, (i * 23 + 7) % 64,
                        System.Drawing.Color.FromArgb((int)(40 * on + 10), (int)(36 * on + 10), (int)(60 * on + 14)));
                }
                break;
            case Shelf.Shooters:
                for (var i = 0; i < 34; i++)
                {
                    var sp = i % 3 + 1;
                    g.S(i * 29 % 64, F((i * 17 + t * sp * 8) % 64), sp > 2 ? "#3a5a8a" : "#1e2c48");
                }
                break;
            case Shelf.Action:
            {
                var o = F(t * 10);
                for (var y = 7; y < 64; y++)
                for (var x = 0; x < 64; x++)
                    if ((x + y + o) % 12 < 2) g.S(x, y, "#2a1608");
                break;
            }
            case Shelf.Platform:
            {
                var o = F(t * 6);
                foreach (var gy in new[] { 9, 48, 60 })
                for (var x = 0; x < 64; x++)
                {
                    g.S(x, gy, "#3a0f1c");
                    if ((x + o) % 6 == 0) g.S(x, gy + 1, "#3a0f1c");
                }
                break;
            }
            case Shelf.BatAndBall:
            {
                var o = F(t * 4);
                for (var y = 8; y < 64; y++)
                for (var x = 0; x < 64; x++)
                {
                    var bx = (x + o + y / 4 % 2 * 4) % 8;
                    if (y % 4 == 0 || bx == 0) g.S(x, y, "#0b2f28");
                }
                break;
            }
            case Shelf.DriveAndFly:
            {
                var o = F(t * 24);
                for (var y = 8; y < 64; y++)
                {
                    if ((y + o) % 8 < 4) { g.S(4, y, "#3a3210"); g.S(59, y, "#3a3210"); }
                    g.S(1, y, "#20200c"); g.S(62, y, "#20200c");
                }
                break;
            }
            case Shelf.Puzzle:
                for (var i = 0; i < 9; i++)
                    g.R(i * 7 % 61, F((i * 13 + t * (3 + i % 3) * 3) % 70) - 4, 3, 3, "#24163d");
                break;
            case Shelf.Tabletop:
            {
                var o = F(t * 3);
                for (var y = 8; y < 64; y++)
                for (var x = 0; x < 64; x++)
                    if (((x + o) / 8 + (y + o) / 8) % 2 == 1) g.S(x, y, "#121e0b");
                break;
            }
        }
    }
}
