using System.Drawing;
using Core.Display;
using Core.Fonts;
using DigDug.Bits;

public sealed partial class DigDugGame
{
    private static readonly Color Ink = Color.FromArgb(18, 13, 26), Ivory = Color.FromArgb(255, 240, 202),
        Gold = Color.FromArgb(255, 203, 62), Aqua = Color.FromArgb(112, 220, 240);
    private static readonly Color[] Clay = { Color.FromArgb(156, 96, 44), Color.FromArgb(145, 68, 30),
        Color.FromArgb(112, 47, 37), Color.FromArgb(87, 39, 49) };
    private static readonly Color[] Grain = { Color.FromArgb(198, 142, 71), Color.FromArgb(186, 101, 52),
        Color.FromArgb(149, 75, 59), Color.FromArgb(125, 65, 66) };
    private static readonly string[] MinerArt = { "..www..", ".wwbww.", ".wwnnww", ".rrww..", "r.bbwww", "..bb...", ".ww.ww." };
    private static readonly string[] PookaArt = { "..rrr..", ".rrrrr.", "ryyyyyy", "rynynyy", ".rrrrr.", "..r.r..", ".yy.yy." };
    private static readonly string[] FygarArt = { ".g.g...", ".gggg..", "gggwngg", "dgggggg", "ddggyy.", "..gg...", ".gg.gg." };
    private static readonly string[] RockArt = { "..hhh..", ".hsssh.", "hssasss", "hsasssa", ".ssasaa", ".aaaaa." };
    private static readonly string[] HelmetArt = { ".www.", "wwbbw", ".www." };

    private static Color Pigment(char c) => c switch
    {
        'w' => Ivory, 'b' => Aqua, 'n' => Ink, 'r' => Color.FromArgb(248, 67, 49), 'y' => Gold,
        'g' => Color.FromArgb(108, 217, 70), 'd' => Color.FromArgb(43, 136, 85),
        'h' => Color.FromArgb(222, 203, 173), 's' => Color.FromArgb(156, 148, 150),
        _ => Color.FromArgb(100, 87, 104)
    };

    private static void Sprite(IDisplay d, Point center, string[] art, bool left = false, int inflate = 0)
    {
        int width = art[0].Length + inflate * 2, height = art.Length + inflate;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            char c = art[y * art.Length / height][(left ? width - 1 - x : x) * art[0].Length / width];
            int px = center.X + x - width / 2, py = center.Y + y - height / 2;
            if (c != '.' && px >= 0 && px < 64 && py >= 0 && py < 64) d.SetPixel(px, py, Pigment(c));
        }
    }

    public void Draw(IDisplay d)
    {
        DrawMine(d);
        foreach (var e in enemies)
        {
            if (e.Ghost)
            {
                d.DrawLine(e.Position.X - 2, e.Position.Y, e.Position.X - 1, e.Position.Y, Aqua);
                d.DrawLine(e.Position.X + 1, e.Position.Y, e.Position.X + 2, e.Position.Y, Aqua);
                continue;
            }
            int swell = e.Inflation == 0 ? 0 : 1 + (e.Inflation - 1) / 10;
            Sprite(d, e.Position, e.Fygar ? FygarArt : PookaArt, e.Left, swell);
            if (e.FireTimer > 0) DrawFire(d, e);
        }
        if (hoseLength > 0)
        {
            d.DrawLine(miner.Position.X, miner.Position.Y, hoseEnd.X, hoseEnd.Y,
                hooked != null && frame % 8 < 4 ? Gold : Ivory);
            d.SetPixel(hoseEnd.X, hoseEnd.Y, Aqua);
        }
        if (scene != Scene.Mining || grace == 0 || frame % 8 < 5)
        {
            Sprite(d, miner.Position, MinerArt, miner.Facing.Width < 0);
            var nozzle = new Point(miner.Position.X + 3 * miner.Facing.Width, miner.Position.Y + 3 * miner.Facing.Height);
            d.SetPixel(nozzle.X, nozzle.Y, Gold);
        }
        foreach (var rock in rocks)
        {
            var p = rock.Position;
            if (!rock.Falling && rock.Wobble > 0) p.Offset(rock.Wobble / 3 % 2, 0);
            Sprite(d, p, RockArt);
        }
        debris.Draw(d);
        TinyFont.Draw(d, 1, 1, Ivory, FinalScore.ToString("D4"));
        TinyFont.Draw(d, 31, 1, Gold, $"R{round}");
        for (int i = 0; i < lives; i++) Sprite(d, new Point(46 + i * 7, 3), HelmetArt);
        if (scene == Scene.Mining) return;
        string message = scene switch
        {
            Scene.Ready => $"ROUND {round}",
            Scene.Hit => lives == 0 ? "GAME OVER" : "OUCH!",
            _ => round == Mines.Rounds.Length ? "MINE CLEARED!" : "ROUND CLEAR"
        };
        d.DrawRectangle(0, 25, 64, 15, Gold, Ink);
        TinyFont.DrawCentered(d, 32, 30, Ivory, message);
        if (scene == Scene.Ready)
        {
            d.DrawRectangle(6, 40, 52, 9, Ink, Ink);
            TinyFont.DrawCentered(d, 32, 42, Aqua, "GREEN: PUMP");
        }
    }

    private void DrawMine(IDisplay d)
    {
        d.DrawRectangle(0, 0, 64, Tunnel.Top, Ink, Ink);
        for (int y = Tunnel.Top; y < 64; y++)
        {
            int band = SoilBand(y);
            d.DrawLine(0, y, 63, y, Clay[band]);
            for (int x = (y * 7) % 11; x < 64; x += 11)
                d.SetPixel(x, y, Grain[band]);
            int start = -1;
            for (int x = 0; x <= 64; x++)
            {
                if (tunnel.IsAir(new Point(x, y)))
                {
                    if (start < 0) start = x;
                }
                else if (start >= 0)
                {
                    d.DrawLine(start, y, x - 1, y, Ink);
                    start = -1;
                }
            }
        }
    }

    private void DrawFire(IDisplay d, Enemy e)
    {
        int dx = e.Left ? -1 : 1;
        if (!Flaming(e))
        {
            d.SetPixel(e.Position.X + 3 * dx, e.Position.Y, frame % 6 < 3 ? Ivory : Gold);
            return;
        }
        int length = FlameLength(e);
        for (int i = 3; i <= length; i++)
        {
            int x = e.Position.X + dx * i;
            d.SetPixel(x, e.Position.Y, Gold);
            d.SetPixel(x, e.Position.Y + ((frame + i) % 2 == 0 ? 1 : -1), Color.OrangeRed);
        }
    }
}
