using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace PacMan;

public sealed partial class PacManGame
{
    private static readonly Color Wall = Color.FromArgb(35, 85, 225);
    private static readonly Color Dot = Color.FromArgb(243, 200, 166);
    private static readonly Color[] PlayerColors = { Color.Gold, Color.SpringGreen };
    private static readonly Color[] GhostColors = { Color.OrangeRed, Color.HotPink, Color.DeepSkyBlue };

    public void Draw(IDisplay display)
    {
        for (var y = 0; y < Maze.Height; y++)
        for (var x = 0; x < Maze.Width; x++)
        {
            int px = 3 + x * Maze.Tile, py = 7 + y * Maze.Tile;
            switch (Food[x, y])
            {
                case '#':
                    display.SetPixel(px, py, Wall);
                    if (x + 1 < Maze.Width && Maze.Rows[y][x + 1] == '#')
                        display.DrawLine(px, py, px + Maze.Tile, py, Wall);
                    if (y + 1 < Maze.Height && Maze.Rows[y + 1][x] == '#')
                        display.DrawLine(px, py, px, py + Maze.Tile, Wall);
                    break;
                case '.':
                    display.SetPixel(px, py, Dot);
                    break;
                case 'o':
                    display.SetPixel(px, py, Color.White);
                    if (tick % 20 < 13)
                    {
                        display.DrawLine(px - 1, py, px + 1, py, Dot);
                        display.DrawLine(px, py - 1, px, py + 1, Dot);
                    }
                    break;
            }
        }

        for (var i = 0; i < Ghosts.Length; i++)
        {
            var ghost = Ghosts[i];
            if (ghost.Rest > 0 && i != 0) continue;
            var color = ghost.Rest > 0 ? Color.SlateGray : Power == 0 ? GhostColors[i]
                : Power < 50 && Power % 12 < 6 ? Color.White : Color.RoyalBlue;
            DrawGhost(display, ghost.Pixel, color);
        }

        for (var i = 0; i < Players.Length; i++)
        {
            var player = Players[i];
            DrawPac(display, player, i, i == 1 && player.Pixel == Players[0].Pixel);
        }
        var otherSeat = new RotatedDisplay(display);
        DrawHud(display, PlayerColors[0]);
        DrawHud(otherSeat, PlayerColors[1]);
        if (ready > 0 || hitFlash > 0)
        {
            var label = hitFlash > 0 ? (Lives > 0 ? "CAUGHT!" : "GAME OVER") : $"MAZE {Round}";
            Banner(display, label);
            Banner(otherSeat, label);
        }
    }

    private void DrawHud(IDisplay display, Color color)
    {
        TinyFont.Draw(display, 2, 59, color, FinalScore.ToString());
        for (var i = 0; i < Lives; i++)
        {
            var x = 59 - i * 5;
            display.DrawLine(x - 1, 60, x + 1, 60, color);
            display.DrawLine(x - 1, 61, x, 61, color);
            display.DrawLine(x - 1, 62, x + 1, 62, color);
        }
    }

    private static void Banner(IDisplay display, string text)
    {
        var width = TinyFont.Width(text) + 4;
        display.DrawRectangle(32 - width / 2, 38, width, 9, Color.Black, Color.Black);
        TinyFont.DrawCentered(display, 32, 40, Color.White, text);
    }

    private static void DrawGhost(IDisplay display, Point p, Color color)
    {
        for (int dy = -2; dy <= 2; dy++)
        for (int dx = -2; dx <= 2; dx++)
        {
            if (dy == -2 && Math.Abs(dx) == 2 || dy == 2 && Math.Abs(dx) != 2) continue;
            var ink = dy == -1 && Math.Abs(dx) == 1 ? Color.WhiteSmoke : color;
            SpritePixel(display, p, dx, dy, ink);
        }
    }

    private void DrawPac(IDisplay display, Mover player, int index, bool sharedCell)
    {
        var color = hitFlash > 0 && hitFlash % 8 < 4 ? Color.White : PlayerColors[index];
        var heading = player.Heading == Size.Empty ? Maze.Steps[index * 2] : player.Heading;
        var p = player.Pixel;
        for (int dy = -2; dy <= 2; dy++)
        for (int dx = -2; dx <= 2; dx++)
        {
            if (dx * dx + dy * dy > 5 || sharedCell && dy > 0) continue;
            int forward = dx * heading.Width + dy * heading.Height;
            int side = dx * heading.Height - dy * heading.Width;
            if (forward > 0 && (side == 0 || tick % 10 < 5 && Math.Abs(side) < forward)) continue;
            SpritePixel(display, p, dx, dy, color);
        }
    }

    private static void SpritePixel(IDisplay display, Point p, int dx, int dy, Color color)
    {
        // Fold sprites at the tunnel seam, keeping both halves visible.
        int x = (p.X + dx + Maze.Width * Maze.Tile) % (Maze.Width * Maze.Tile);
        display.SetPixel(3 + x, 7 + p.Y + dy, color);
    }
}
