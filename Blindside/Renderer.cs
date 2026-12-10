using System.Drawing;
using Core.Display;

namespace Blindside;

/// <summary>
/// Draws one player's half of the panel: rows 32-59 are their 3D view, rows 60-63 (the edge
/// nearest them) their status strip. Player 2's half goes through a RotatedDisplay, so this
/// always draws as if for player 1.
///
/// Walls are cast one ray per column. A half is only 28 rows tall, so the view is wide-angle
/// (about 84°) with heights scaled to match: a wall two tiles off fills half the view, leaving
/// floor and ceiling in sight so you can tell where you are.
/// </summary>
internal sealed class Renderer
{
    private const int W = 64, Top = 32, ViewH = 28, Rows = 32;
    private const double Scale = 32, Fov = 0.9, FogDistance = 9, FogFloor = 0.22;
    private const double Horizon = ViewH / 2.0;

    private static readonly Color[] SectorWalls =
    {
        Color.FromArgb(74, 107, 114), Color.FromArgb(122, 82, 54), Color.FromArgb(91, 76, 122), Color.FromArgb(93, 106, 58),
    };
    private static readonly Color Floor1 = Color.FromArgb(59, 53, 44), Floor2 = Color.FromArgb(47, 42, 35);
    private static readonly Color Ceiling = Color.FromArgb(29, 33, 38), CeilingLight = Color.FromArgb(90, 102, 112);
    private static readonly Color Hud = Color.FromArgb(12, 12, 14), Red = Color.FromArgb(229, 72, 59), RedDim = Color.FromArgb(58, 23, 20);
    private static readonly Color Muzzle = Color.FromArgb(255, 242, 168), White = Color.FromArgb(236, 232, 225), GunEdge = Color.FromArgb(34, 38, 43);

    // Each player is teal or blue; you always see the other one's colour.
    private static readonly Color[][] Paint =
    {
        new[] { Color.FromArgb(79, 179, 165), Color.FromArgb(29, 77, 71) },
        new[] { Color.FromArgb(61, 139, 255), Color.FromArgb(27, 58, 107) },
    };
    private static readonly Color Visor = Color.FromArgb(216, 255, 246);
    private static readonly string[] Figure =
    {
        "..bbbb..", "..vvvv..", "..bbbb..", ".dbbbbd.", "d.bbbb.d", "..bbbb..", "..b..b..", ".dd..dd.",
    };

    private readonly Color[] buffer = new Color[W * Rows];
    private readonly double[] depth = new double[W];

    public void Draw(IDisplay display, Player me, Player foe, Maze maze, double clock, bool matchOver)
    {
        Array.Clear(buffer);
        double c = Math.Cos(me.Angle), s = Math.Sin(me.Angle);
        double planeX = -s * Fov, planeY = c * Fov;

        DrawFloorAndCeiling(me, c, s, planeX, planeY);
        DrawWalls(me, maze, c, s, planeX, planeY);
        if (!foe.Dead) DrawFoe(me, foe, c, s);
        DrawGun(me);
        Set(31, (int)Horizon - 1, me.HitMarker > 0 ? Red : White, me.HitMarker > 0 ? 1 : 0.45);

        if (me.Hurt > 0)
            for (int i = 0; i < W; i++)
            {
                Set(i, ViewH - 1, Red);
                if (i < ViewH)
                {
                    Set(0, i, Red);
                    Set(W - 1, i, Red);
                }
            }
        if (me.Dead) Tint(0.9, 30, 0.3, 0.3);
        else if (matchOver && me.Frags < BlindsideGame.WinningScore) Tint(0.5, 0, 0.5, 0.5);

        DrawStatus(me, foe, clock);
        // Row 0 is the seam between the two halves (and, later, the radar strip).
        for (int x = 0; x < W; x++) Set(x, 0, Hud);

        for (int y = 0; y < Rows; y++)
            for (int x = 0; x < W; x++)
            {
                var color = buffer[y * W + x];
                if (color.ToArgb() != 0) display.SetPixel(x, Top + y, color);
            }
    }

    private void DrawFloorAndCeiling(Player me, double c, double s, double planeX, double planeY)
    {
        for (int y = (int)Horizon + 1; y <= ViewH; y++)
        {
            double rowDistance = Scale / 2 / (y - Horizon + 0.5), fog = Fog(rowDistance);
            for (int x = 0; x < W; x++)
            {
                double t = (x + 0.5) / W;
                double fx = me.X + rowDistance * (c - planeX + 2 * planeX * t);
                double fy = me.Y + rowDistance * (s - planeY + 2 * planeY * t);
                if (y < ViewH)
                    Set(x, y, ((int)Math.Floor(fx * 2) + (int)Math.Floor(fy * 2) & 1) == 1 ? Floor1 : Floor2, fog);
                double lx = fx - Math.Floor(fx), ly = fy - Math.Floor(fy);
                bool lit = lx > 0.35 && lx < 0.65 && ly > 0.35 && ly < 0.65;
                Set(x, ViewH - y, lit ? CeilingLight : Ceiling, fog);
            }
        }
        for (int x = 0; x < W; x++) Set(x, (int)Horizon, Ceiling, 0.3);
    }

    private void DrawWalls(Player me, Maze maze, double c, double s, double planeX, double planeY)
    {
        for (int x = 0; x < W; x++)
        {
            double cam = 2 * (x + 0.5) / W - 1, rx = c + planeX * cam, ry = s + planeY * cam;
            int mx = (int)me.X, my = (int)me.Y;
            double ddx = Math.Abs(1 / rx), ddy = Math.Abs(1 / ry);
            int stepX = rx < 0 ? -1 : 1, stepY = ry < 0 ? -1 : 1;
            double sdx = (rx < 0 ? me.X - mx : mx + 1 - me.X) * ddx;
            double sdy = (ry < 0 ? me.Y - my : my + 1 - me.Y) * ddy;
            bool side = false;
            int tile = 1;
            for (int n = 0; n < 64; n++)
            {
                if (sdx < sdy)
                {
                    sdx += ddx;
                    mx += stepX;
                    side = false;
                }
                else
                {
                    sdy += ddy;
                    my += stepY;
                    side = true;
                }
                tile = maze[mx, my];
                if (tile != 0) break;
            }

            double distance = side ? sdy - ddy : sdx - ddx;
            depth[x] = distance;
            double along = side ? me.X + distance * rx : me.Y + distance * ry;
            int texX = (int)((along - Math.Floor(along)) * 16);
            double height = Scale / distance, top = Horizon - height / 2, fog = Fog(distance) * (side ? 0.72 : 1);
            var wall = SectorWalls[Maze.Sector(mx, my)];
            for (int y = Math.Max(0, (int)Math.Ceiling(top)); y < Math.Min(ViewH, top + height); y++)
            {
                int texY = (int)((y - top) / height * 16);
                double k = 1;
                if (tile == 1)
                {
                    if (texX % 8 == 0 || texY % 8 == 0) k = 0.6; // panel seams
                }
                else if (texX is 3 or 4 or 11 or 12) k = 1.35;    // pipes
                else if (texY == 10) k = 0.6;
                Set(x, y, wall, k * fog);
            }
        }
    }

    private void DrawFoe(Player me, Player foe, double c, double s)
    {
        double dx = foe.X - me.X, dy = foe.Y - me.Y;
        double forward = dx * c + dy * s;
        if (forward < 0.2) return;
        double across = -dx * s + dy * c;
        double centre = W / 2.0 * (1 + across / (forward * Fov));
        double size = Scale / forward * 0.95, bottom = Horizon + Scale / forward / 2, top = bottom - size, left = centre - size / 2;
        double fog = Fog(forward);
        var paint = Paint[foe.Index];
        for (int x = Math.Max(0, (int)Math.Floor(left)); x < Math.Min(W, left + size); x++)
        {
            if (depth[x] < forward) continue;
            int u = (int)((x - left) / size * 8);
            if (u is < 0 or > 7) continue;
            for (int y = Math.Max(0, (int)Math.Floor(top)); y < Math.Min(ViewH, bottom); y++)
            {
                int v = (int)((y - top) / size * 8);
                if (v is < 0 or > 7) continue;
                char ch = Figure[v][u];
                if (ch == '.') continue;
                if (foe.Hurt > 0) Set(x, y, White, fog);
                else if (ch == 'v') Set(x, y, Visor, Math.Max(fog, 0.9));
                else Set(x, y, ch == 'b' ? paint[0] : paint[1], fog);
            }
        }
    }

    private void DrawGun(Player me)
    {
        const int gunRows = 5, gunTop = ViewH - gunRows;
        var paint = Paint[me.Index][0];
        for (int y = gunTop; y < ViewH; y++)
            for (int x = 29; x < 35; x++)
            {
                if (y < gunTop + 2 && (x < 31 || x > 32)) continue; // barrel
                Set(x, y, x is 29 or 34 ? GunEdge : paint, y < gunTop + 3 ? 1.1 : 0.8);
            }
        if (me.Flash > 0)
            for (int y = gunTop - 4; y < gunTop; y++)
                for (int x = 29; x < 35; x++)
                    if (Math.Sqrt((x - 31.5) * (x - 31.5) + (y - (gunTop - 2)) * (y - (gunTop - 2))) < 1.8) Set(x, y, Muzzle);
    }

    // The strip at the player's edge: health, your wrecks of them, their wrecks of you.
    private void DrawStatus(Player me, Player foe, double clock)
    {
        for (int y = ViewH; y < Rows; y++)
            for (int x = 0; x < W; x++)
                Set(x, y, Hud);
        int row = ViewH + 1;
        for (int i = 0; i < BlindsideGame.MaxHealth; i++)
            Block(2 + i * 5, row, 4, i < me.Health ? Red : RedDim);
        // A respawn countdown blinks the empty health blocks.
        if (me.Dead && (int)(clock * 4) % 2 == 0)
            for (int i = 0; i < BlindsideGame.MaxHealth; i++) Block(2 + i * 5, row, 4, Red, 0.4);
        for (int i = 0; i < BlindsideGame.WinningScore; i++)
        {
            Block(20 + i * 3, row, 2, Paint[me.Index][0], i < me.Frags ? 1 : 0.18);
            Block(46 + i * 3, row, 2, Paint[foe.Index][0], i < foe.Frags ? 1 : 0.18);
        }
    }

    private void Block(int x, int y, int width, Color color, double k = 1)
    {
        for (int i = 0; i < width; i++)
        {
            Set(x + i, y, color, k);
            Set(x + i, y + 1, color, k);
        }
    }

    private void Tint(double red, int lift, double green, double blue)
    {
        for (int i = 0; i < W * ViewH; i++)
        {
            var c = buffer[i];
            buffer[i] = Color.FromArgb(Clamp(c.R * red + lift), Clamp(c.G * green), Clamp(c.B * blue));
        }
    }

    private static double Fog(double distance) => Math.Max(FogFloor, 1 - distance / FogDistance);

    private void Set(int x, int y, Color color, double k = 1)
    {
        if (x < 0 || y < 0 || x >= W || y >= Rows) return;
        buffer[y * W + x] = k == 1 ? color : Color.FromArgb(Clamp(color.R * k), Clamp(color.G * k), Clamp(color.B * k));
    }

    private static int Clamp(double v) => v > 255 ? 255 : v < 0 ? 0 : (int)v;
}
