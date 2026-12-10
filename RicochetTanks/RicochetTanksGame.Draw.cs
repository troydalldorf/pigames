using System.Drawing;
using Core.Display;

namespace RicochetTanks;

public sealed partial class RicochetTanksGame
{
    private static readonly Color[] Paint = { Color.FromArgb(38, 223, 238), Color.FromArgb(255, 108, 66) };
    private static readonly Color[] Track = { Color.FromArgb(20, 98, 127), Color.FromArgb(129, 49, 31) };
    private static readonly Color SteelEdge = Color.FromArgb(76, 102, 125);
    private static readonly Color SteelFace = Color.FromArgb(34, 50, 66);
    private static readonly Color Brick = Color.FromArgb(202, 131, 53);
    private static readonly Color Mortar = Color.FromArgb(93, 54, 29);
    private static readonly Color Unlit = Color.FromArgb(40, 43, 54);

    public void Draw(IDisplay display)
    {
        foreach (var wall in Arena.Steel)
            display.DrawRectangle(wall.X, wall.Y, wall.Width, wall.Height, SteelEdge, SteelFace);
        for (int i = 0; i < Arena.Gates.Length; i++)
        {
            if ((arena.Broken & (1 << i)) != 0) continue;
            var r = Arena.Gates[i];
            display.DrawRectangle(r.X, r.Y, r.Width, r.Height, Brick, Brick);
            display.DrawLine(r.X, r.Y + 2, r.Right - 1, r.Y + 2, Mortar);
            display.SetPixel(r.X + 2, r.Y, Mortar);
            display.SetPixel(r.X + 2, r.Y + 1, Mortar);
            display.SetPixel(r.X + 4, r.Y + 3, Mortar);
        }
        for (int i = 0; i < tanks.Length; i++)
        {
            Tank t = tanks[i];
            for (int lamp = 0; lamp < WinningScore; lamp++)
            {
                int x = i == 0 ? 20 + lamp * 5 : 41 - lamp * 5;
                int y = i == 0 ? 62 : 0;
                var color = lamp < t.Score ? Paint[i] : Unlit;
                display.DrawRectangle(x, y, 3, 2, color, color);
            }
            if (t.Hit) DrawBurst(display, t.Center);
            else DrawTank(display, t, i);
        }
        for (int i = 0; i < tanks.Length; i++)
        {
            var shot = tanks[i].Shot;
            if (shot == null || breakLeft != 0) continue;
            var p = shot.Position;
            display.SetPixel(p.X - shot.Direction.X, p.Y - shot.Direction.Y, Paint[i]);
            display.SetPixel(p.X, p.Y, shot.Bounced ? Color.Gold : Color.White);
        }
    }

    private static void DrawTank(IDisplay display, Tank tank, int player)
    {
        Point c = tank.Center, d = tank.Aim;
        // Rotate the tread and hull pattern within a five-pixel footprint.
        bool diagonal = d.X != 0 && d.Y != 0;
        for (int y = -2; y <= 2; y++)
        {
            for (int x = -2; x <= 2; x++)
            {
                int side = Math.Abs(x * d.Y - y * d.X);
                int forward = x * d.X + y * d.Y;
                if (diagonal && (side > 3 || Math.Abs(forward) > 3)) continue;
                bool tread = side >= 2;
                if (!tread && forward < (diagonal ? -2 : -1)) continue;
                display.SetPixel(c.X + x, c.Y + y, tread && (forward & 1) == 0 ? Track[player] : Paint[player]);
            }
        }
        display.SetPixel(c.X, c.Y, Track[player]);
        display.SetPixel(c.X + d.X, c.Y + d.Y, Color.WhiteSmoke);
        display.SetPixel(c.X + 2 * d.X, c.Y + 2 * d.Y, Color.White);
    }

    private void DrawBurst(IDisplay display, Point c)
    {
        int age = RoundBreak - breakLeft;
        int radius = Math.Min(7, 1 + age / 3);
        Color spark = age < 10 ? Color.White : age < 26 ? Color.Gold : Color.DarkOrange;
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                int px = c.X + x * radius, py = c.Y + y * radius;
                if (px > 0 && px < 63 && py > 3 && py < 60) display.SetPixel(px, py, spark);
            }
    }
}
