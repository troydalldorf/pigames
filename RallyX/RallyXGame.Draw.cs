using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace RallyX;

public sealed partial class RallyXGame
{
    private const int ViewWidth = 45, ViewTop = 8, ViewHeight = 64 - ViewTop;
    private static readonly Color Road = Color.FromArgb(37, 33, 42);
    private static readonly Color Hedge = Color.FromArgb(17, 74, 52);
    private static readonly Color Leaf = Color.FromArgb(38, 115, 68);
    private static readonly Color Panel = Color.FromArgb(12, 20, 33);
    private static readonly Color BlueCar = Color.DeepSkyBlue;
    private static readonly Color RedCar = Color.OrangeRed;
    private static readonly string[] Body = { ".HBH.", "TBBBT", ".WWW.", ".BBB.", ".BWB.", "TBBBT", ".LBL." };

    public void Draw(IDisplay display)
    {
        if (phase == Phase.Title)
        {
            DrawTitle(display);
            return;
        }

        var cameraX = Math.Clamp(player.X - ViewWidth / 2, 0, Course.Size * Course.Tile - ViewWidth);
        var cameraY = Math.Clamp(player.Y - ViewHeight / 2, 0, Course.Size * Course.Tile - ViewHeight);
        Fill(display, 0, ViewTop, ViewWidth, ViewHeight, Road);
        for (var y = cameraY / Course.Tile; y <= (cameraY + ViewHeight - 1) / Course.Tile; y++)
        for (var x = cameraX / Course.Tile; x <= (cameraX + ViewWidth - 1) / Course.Tile; x++)
        {
            var cell = new Point(x, y);
            var sx = x * Course.Tile - cameraX;
            var sy = y * Course.Tile - cameraY + ViewTop;
            switch (course.At(cell))
            {
                case '#':
                    ViewRect(display, sx, sy, 8, 8, Hedge);
                    ViewRect(display, sx + 1, sy + 1, 3, 1, Leaf);
                    ViewRect(display, sx + 4, sy + 4, 2, 2, Leaf);
                    break;
                case 'o':
                    ViewRect(display, sx + 1, sy + 3, 6, 3, Color.SlateGray);
                    ViewRect(display, sx + 2, sy + 2, 4, 2, Color.LightSlateGray);
                    break;
                default:
                    if (course.Flags.Contains(cell))
                    {
                        var cloth = cell == course.Special ? Color.DeepPink : Color.Gold;
                        ViewRect(display, sx + 2, sy + 1, 1, 6, Color.Ivory);
                        ViewRect(display, sx + 3, sy + 1, 4, 2, cloth);
                        ViewRect(display, sx + 3, sy + 3, 2, 1, cloth);
                    }
                    break;
            }
        }

        foreach (var puff in smoke)
        {
            var x = puff.X - cameraX;
            var y = puff.Y - cameraY + ViewTop;
            var spread = puff.Time < 30 ? 3 : 2;
            ViewRect(display, x - spread, y - 2, 4, 3, Color.DarkGray);
            ViewRect(display, x, y, spread + 1, 3, Color.Silver);
        }
        foreach (var car in rivals)
            DrawCar(display, car.X - cameraX, car.Y - cameraY + ViewTop, Math.Max(0, car.Heading),
                car.Stun > 0 ? Color.SlateGray : RedCar);
        DrawCar(display, player.X - cameraX, player.Y - cameraY + ViewTop, player.Heading, BlueCar);
        DrawHud(display);

        var message = phase switch
        {
            Phase.Ready => $"ROUND {round}",
            Phase.Clear => "CLEAR!",
            Phase.Crash => fuel == 0 ? "NO FUEL" : "CRASH!",
            _ => null
        };
        if (message != null)
        {
            Fill(display, 0, 27, ViewWidth, 11, Panel);
            TinyFont.DrawCentered(display, ViewWidth / 2, 30, phase == Phase.Crash ? RedCar : Color.Gold, message);
        }
    }

    private void DrawHud(IDisplay d)
    {
        Fill(d, 0, 0, 64, ViewTop, Panel);
        TinyFont.Draw(d, 1, 1, Color.Ivory, FinalScore.ToString());
        TinyFont.Draw(d, 45, 1, Color.Gold, $"R{round}");
        Fill(d, ViewWidth, ViewTop, 64 - ViewWidth, ViewHeight, Panel);
        const int radarX = 46, radarY = 10;
        Fill(d, radarX, radarY, Course.Size, Course.Size, Hedge);
        foreach (var cell in course.Flags)
            d.SetPixel(radarX + cell.X, radarY + cell.Y, cell == course.Special ? Color.DeepPink : Color.Gold);
        foreach (var car in rivals)
            d.SetPixel(radarX + car.Cell.X, radarY + car.Cell.Y, RedCar);
        d.SetPixel(radarX + player.Cell.X, radarY + player.Cell.Y, tick % 12 < 6 ? Color.White : BlueCar);

        TinyFont.Draw(d, 47, 30, Color.Gold, $"F{course.Flags.Count}");
        if (doublePoints) TinyFont.Draw(d, 47, 37, Color.DeepPink, "X2");
        for (var i = 0; i < lives; i++)
        {
            Fill(d, 47 + i * 5, 45, 3, 5, BlueCar);
            d.SetPixel(48 + i * 5, 46, Color.White);
        }
        TinyFont.Draw(d, 47, 53, Color.Silver, "FUEL");
        Fill(d, 46, 60, 17, 3, Road);
        Fill(d, 46, 60, (17 * fuel + FullTank - 1) / FullTank, 3,
            fuel < FullTank / 4 ? RedCar : Color.LimeGreen);
    }

    private static void DrawTitle(IDisplay d)
    {
        Fill(d, 0, 0, 64, 64, Panel);
        for (var x = 0; x < 64; x += 4)
        {
            var y = x % 8 == 0 ? 2 : 5;
            Fill(d, x, y, 4, 3, Color.Ivory);
            Fill(d, x, 63 - y - 2, 4, 3, Color.Ivory);
        }
        TinyFont.DrawCentered(d, 32, 13, Color.Gold, "RALLY-X", 2);
        DrawCar(d, 8, 29, 1, BlueCar);
        TinyFont.Draw(d, 16, 27, Color.Ivory, "GET 10 FLAGS");
        TinyFont.DrawCentered(d, 32, 37, Color.Silver, "STICK TO STEER");
        TinyFont.DrawCentered(d, 32, 44, Color.Silver, "GREEN FOR SMOKE");
        TinyFont.DrawCentered(d, 32, 50, Color.LimeGreen, "GREEN TO START");
    }

    private static void DrawCar(IDisplay d, int x, int y, int heading, Color paint)
    {
        for (var row = 0; row < Body.Length; row++)
        for (var col = 0; col < Body[row].Length; col++)
        {
            var part = Body[row][col];
            if (part == '.') continue;
            var dx = col - 2;
            var dy = row - 3;
            var (sx, sy) = heading switch { 1 => (-dy, dx), 2 => (-dx, -dy), 3 => (dy, -dx), _ => (dx, dy) };
            var color = part switch
            {
                'W' => Color.LightCyan, 'T' => Color.Black,
                'H' => Color.LightYellow, 'L' => Color.Coral, _ => paint
            };
            if (x + sx >= 0 && x + sx < ViewWidth && y + sy >= ViewTop && y + sy < 64)
                d.SetPixel(x + sx, y + sy, color);
        }
    }

    private static void ViewRect(IDisplay d, int x, int y, int w, int h, Color color)
    {
        var left = Math.Max(0, x);
        var top = Math.Max(ViewTop, y);
        Fill(d, left, top, Math.Min(ViewWidth, x + w) - left, Math.Min(64, y + h) - top, color);
    }

    private static void Fill(IDisplay d, int x, int y, int w, int h, Color color)
    {
        if (w > 0 && h > 0) d.DrawRectangle(x, y, w, h, color, color);
    }
}
