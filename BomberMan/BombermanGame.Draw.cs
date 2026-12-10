using System.Drawing;
using BomberMan.Bits;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace BomberMan;

public sealed partial class BombermanGame
{
    private static readonly Color Mint = Color.FromArgb(40, 240, 191), Pink = Color.FromArgb(255, 69, 143);
    private static readonly Color Gold = Color.FromArgb(255, 214, 92), Ember = Color.FromArgb(255, 101, 36);
    private static readonly Color Copper = Color.FromArgb(188, 105, 56), Ice = Color.FromArgb(227, 255, 239);
    private static readonly Color Steel = Color.FromArgb(77, 111, 129), Ink = Color.FromArgb(12, 21, 37);
    private static readonly Color Rail = Color.FromArgb(39, 60, 76), Hot = Color.FromArgb(244, 56, 44);
    private static readonly Color[] TileInk =
    {
        Color.FromArgb(14, 31, 39), Color.FromArgb(18, 38, 47), Color.FromArgb(29, 49, 56),
        Ink, Color.FromArgb(49, 73, 92), Steel, Color.FromArgb(110, 147, 148),
        Color.FromArgb(67, 40, 41), Color.FromArgb(131, 73, 47), Copper, Color.FromArgb(232, 156, 81)
    };
    private static readonly string[] FloorArt = { "0000000", "0111111", "0121111", "0111111", "0111111", "0111111", "0111111" };
    private static readonly string[] PillarArt = { "3555553", "5644443", "5444543", "5445443", "5454443", "5444463", "3333333" };
    private static readonly string[] CrateArt = { "7999997", "A8888A8", "9888A88", "977A778", "98A8888", "9A88888", "7888887" };
    private readonly record struct Stripe(int X, int Y, int End, Color Color);
    private readonly List<Stripe> backdrop = new();
    private bool repaint = true;
    private const int TileSize = 7, YardTop = 7;

    private static (int X, int Y) Pixel(Point cell) => (cell.X * TileSize, YardTop + cell.Y * TileSize);

    // Cache horizontal runs of identical LEDs so the cabinet doesn't redraw the yard pixel by pixel.
    private void PaintBackdrop()
    {
        backdrop.Clear();
        for (var y = 0; y < Grid.Height * TileSize; y++)
        {
            int start = 0, previousInk = -1;
            for (var x = 0; x <= Grid.Width * TileSize; x++)
            {
                var ink = -1;
                if (x < Grid.Width * TileSize)
                {
                    var art = grid.Tiles[x / TileSize, y / TileSize] switch
                    {
                        Tile.Crate => CrateArt, Tile.Pillar => PillarArt, _ => FloorArt
                    };
                    var symbol = art[y % TileSize][x % TileSize];
                    ink = symbol == 'A' ? 10 : symbol - '0';
                }
                if (ink == previousInk) continue;
                if (previousInk >= 0) backdrop.Add(new Stripe(start, y + YardTop, x - 1, TileInk[previousInk]));
                start = x;
                previousInk = ink;
            }
        }
        repaint = false;
    }

    public void Draw(IDisplay display)
    {
        var world = new OffsetDisplay(display);
        shake.Apply(world);
        if (repaint) PaintBackdrop();
        foreach (var s in backdrop) world.DrawLine(s.X, s.Y, s.End, s.Y, s.Color);
        for (var y = 0; y < Grid.Height; y++)
        for (var x = 0; x < Grid.Width; x++)
        {
            var cell = new Point(x, y);
            var (px, py) = Pixel(cell);
            var remaining = CollapseAt(cell) - roundTime;
            if (remaining <= 0)
            {
                world.DrawRectangle(px, py, 7, 7, Color.Maroon, Color.FromArgb(80, 22, 36));
                var seam = (tick / 4 + x + y) % 4;
                world.DrawLine(px + seam, py + 6, px + 6, py + seam, Ember);
            }
            else if (remaining <= Warning && tick / 5 % 2 == 0)
                world.DrawRectangle(px, py, 7, 7, Hot);

            if (fireUntil[x, y] > tick) DrawFlame(world, cell);
            else if (remaining > 0 && grid.At(cell) == Tile.Floor && grid.Prizes[x, y] != Prize.None)
                DrawPrize(world, px, py, grid.Prizes[x, y]);
        }
        foreach (var b in bombs)
        {
            if (phase == Phase.Playing && b.GoesOff - tick <= 16)
                DrawFuseWarning(world, b);
            DrawBomb(world, b);
        }
        foreach (var wave in waves) wave.Draw(world);
        debris.Draw(world);
        DrawPlayer(world, one, false);
        DrawPlayer(world, two, true);
        var far = new RotatedDisplay(display);
        DrawHud(display, one, Mint, "P1");
        if (solo) DrawHud(display, two, Pink, "CPU", top: true);
        else DrawHud(far, two, Pink, "P2");
        if (phase == Phase.Ready || phase == Phase.Result && countdown < ResultDuration - 18)
        {
            if (solo) DrawBanner(display, 24);
            else
            {
                DrawBanner(display, 33);
                DrawBanner(far, 33);
            }
        }
    }

    private void DrawFlame(IDisplay d, Point cell)
    {
        var (x, y) = Pixel(cell);
        int life = fireUntil[cell.X, cell.Y] - tick;
        var axis = fireAxis[cell.X, cell.Y];
        bool high = life > 5;
        var shell = high ? Hot : Color.FromArgb(157, 48, 40);
        var inner = high ? Gold : Ember;
        int w = high ? 5 : 3, margin = (7 - w) / 2;
        if (axis.IsLeft() || axis.IsRight())
        {
            d.DrawRectangle(x, y + margin, 7, w, shell, inner);
            d.DrawLine(x, y + 3, x + 6, y + 3, high ? Ice : Gold);
        }
        if (axis.IsUp() || axis.IsDown())
        {
            d.DrawRectangle(x + margin, y, w, 7, shell, inner);
            d.DrawLine(x + 3, y, x + 3, y + 6, high ? Ice : Gold);
        }
        // Tongues of fire race away from the fuse and break up the edges of each arm.
        int flicker = (FireLife - life + cell.X + cell.Y) % 6;
        if (axis.IsLeft() || axis.IsRight())
        {
            int fx = x + (axis.IsLeft() ? 6 - flicker : flicker);
            d.DrawLine(fx, y + 2, fx, y + 4, inner);
            d.SetPixel(fx, y + (flicker % 2 == 0 ? 0 : 6), high ? Ember : shell);
        }
        if (axis.IsUp() || axis.IsDown())
        {
            int fy = y + (axis.IsUp() ? 6 - flicker : flicker);
            d.DrawLine(x + 2, fy, x + 4, fy, inner);
            d.SetPixel(x + (flicker % 2 == 0 ? 0 : 6), fy, high ? Ember : shell);
        }
    }

    private void DrawFuseWarning(IDisplay d, Bomb bomb)
    {
        var light = ColorFx.Pulse(Copper, Ember, tick, 3);
        foreach (var (cell, direction) in grid.Blast(bomb.Cell, bomb.Range, bombs))
        {
            if (cell == bomb.Cell || fireUntil[cell.X, cell.Y] > tick) continue;
            var (x, y) = Pixel(cell);
            if (direction.IsLeft() || direction.IsRight())
                d.DrawLine(x + 2, y + 3, x + 4, y + 3, light);
            else d.DrawLine(x + 3, y + 2, x + 3, y + 4, light);
        }
    }

    private void DrawBomb(IDisplay d, Bomb bomb)
    {
        var (x, y) = Pixel(bomb.Cell);
        var left = bomb.GoesOff - tick;
        var beat = left < 15 ? 2 : left < 32 ? 4 : 8;
        var rim = ColorFx.Pulse(Steel, left < 32 ? Ember : Ice, tick, beat);
        var body = ColorFx.Pulse(Ink, left < 15 ? Hot : Rail, tick, beat);
        int swell = left <= 20 && tick / beat % 2 == 0 ? 1 : 0;
        d.DrawLine(x + 2, y + 2, x + 4, y + 2, rim);
        d.DrawRectangle(x + 1 - swell, y + 3, 5 + 2 * swell, 3, body, body);
        d.SetPixel(x + 1 - swell, y + 3, rim);
        d.SetPixel(x + 5 + swell, y + 4, Steel);
        d.DrawLine(x + 2, y + 6, x + 4, y + 6, Steel);
        d.DrawLine(x + 3, y + 1, x + 4, y + 1, Copper);
        d.SetPixel(x + 4 + tick % 2, y, Gold);
        d.SetPixel(x + 2, y + 3, bomb.Owner == one ? Mint : Pink);
    }

    private void DrawPrize(IDisplay d, int x, int y, Prize prize)
    {
        var glow = prize == Prize.Flame ? Gold : Mint;
        d.DrawRectangle(x, y, 7, 7, ColorFx.Pulse(Rail, ColorFx.Dim(glow, 0.55f), tick, 7), Ink);
        if (prize == Prize.Flame)
        {
            d.DrawLine(x + 2, y + 4, x + 4, y + 4, Ember);
            d.DrawLine(x + 3, y + 2, x + 3, y + 5, Gold);
            d.SetPixel(x + 4, y + 1, Ice);
        }
        else
        {
            d.DrawRectangle(x + 2, y + 3, 3, 3, Mint, Ink);
            d.SetPixel(x + 4, y + 2, Gold);
        }
    }

    private void DrawPlayer(IDisplay d, Player p, bool far)
    {
        if (p.Out) return;
        var (x, y) = Pixel(p.Cell);
        var lag = Math.Clamp(p.NextStep - tick - 1, 0, 2);
        x += (p.From.X - p.Cell.X) * lag * 2;
        y += (p.From.Y - p.Cell.Y) * lag * 2;
        var suit = far ? Pink : Mint;
        var shadow = ColorFx.Dim(suit, 0.52f);
        // Flip the helmet and boots for the person looking in from the far rail.
        int Row(int row) => y + (far ? 6 - row : row);
        d.SetPixel(x + 3, Row(0), suit);
        var helmet = far ? Color.FromArgb(241, 173, 210) : Ice;
        var face = Color.FromArgb(255, 207, 150);
        d.DrawLine(x + 2, Row(1), x + 4, Row(1), helmet);
        d.DrawLine(x + 1, Row(2), x + 5, Row(2), helmet);
        d.DrawLine(x + 1, Row(3), x + 5, Row(3), face);
        d.SetPixel(x + 2, Row(3), Ink);
        d.SetPixel(x + 4, Row(3), Ink);
        d.DrawLine(x + 1, Row(4), x + 5, Row(4), helmet);
        d.DrawLine(x + 2, Row(5), x + 4, Row(5), suit);
        d.SetPixel(x, Row(5), shadow);
        d.SetPixel(x + 6, Row(5), suit);
        var stride = lag > 0 ? 1 : 0;
        d.DrawLine(x + 1 - stride, Row(6), x + 2 - stride, Row(6), suit);
        d.DrawLine(x + 4, Row(6 - stride), x + 5, Row(6 - stride), suit);
        if (bombs.Any(b => b.Cell == p.Cell)) d.SetPixel(x + 6, Row(tick % 2), Gold);
    }

    private void DrawHud(IDisplay d, Player p, Color color, string name, bool top = false)
    {
        int y = top ? 0 : 57;
        int railY = top ? 6 : 57;
        d.DrawRectangle(0, y, 64, 7, Ink, Ink);
        d.DrawLine(0, railY, 63, railY, Rail);
        TinyFont.Draw(d, 1, y + 1, color, name);
        for (var i = 0; i < 2; i++)
        {
            var lit = i < p.Wins ? color : Rail;
            d.DrawRectangle(14 + i * 5, y + 2, 3, 3, lit, lit);
        }
        if (p.PickupUntil > tick && phase == Phase.Playing)
        {
            bool flame = p.LastPrize == Prize.Flame;
            TinyFont.Draw(d, 26, y + 1, flame ? Gold : Mint, flame ? "FIRE UP" : "BOMB +1");
            return;
        }
        d.DrawRectangle(28, y + 3, 3, 3, Mint);
        d.SetPixel(31, y + 2, Gold);
        TinyFont.Draw(d, 33, y + 1, Ice, p.Capacity.ToString());
        d.DrawLine(40, y + 5, 42, y + 1, Ember);
        TinyFont.Draw(d, 45, y + 1, Gold, p.Range.ToString());
        int left = Math.Max(0, FirstCollapse - roundTime);
        var time = left > 0 ? ((left + 29) / 30).ToString("00") : "!!";
        TinyFont.Draw(d, 55, y + 1, left <= Warning ? Hot : Steel, time);
    }

    private void DrawBanner(IDisplay d, int y)
    {
        bool ready = phase == Phase.Ready;
        var color = ready ? Gold : roundResult switch
        {
            GameOverState.Player1Wins => Mint, GameOverState.Player2Wins => Pink, _ => Gold
        };
        var title = ready ? $"ROUND {round}" : roundResult switch
        {
            GameOverState.Player1Wins => "P1 WINS", GameOverState.Player2Wins => solo ? "CPU WINS" : "P2 WINS", _ => "DRAW"
        };
        d.DrawRectangle(5, y, 54, 15, Rail, Ink);
        d.DrawLine(9, y, 54, y, color);
        TinyFont.DrawCentered(d, 32, y + 2, color, title);
        string detail = ready ? (round == 1 ? "GREEN: BOMB" : "GET READY") : $"{one.Wins} - {two.Wins}";
        TinyFont.DrawCentered(d, 32, y + 8, Ice, detail);
    }
}
