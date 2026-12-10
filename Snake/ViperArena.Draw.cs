using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Snake;

internal sealed partial class ViperArena
{
    private static readonly Color Trace = Color.FromArgb(15, 31, 49);
    private static readonly Color Rail = Color.FromArgb(33, 70, 85);
    private static readonly Color Amber = Color.FromArgb(241, 92, 37);
    private static readonly string[] ViperMark =
    {
        "      +++++++      ",
        "   +++ooooooo++    ",
        " ++ooo****ooooo++  ",
        "+oo***oo++**ooooo+ ",
        " +++++++   +oo*W*o+",
        "            +oooooo",
        "         ++++oooo++",
        "          ++ +W+ W ",
        "              W    ",
    };

    internal void Draw(IDisplay d)
    {
        DrawBoard(d);
        foreach (var wave in waves) wave.Draw(d);
        if (arcTicks > 0) DrawArc(d);
        sparks.Draw(d);
        foreach (var core in cores) DrawCore(d, core);
        foreach (var s in snakes) DrawViper(d, s);

        if (ready > 15 && round == 1)
        {
            DrawMarquee(d);
        }
        else if (ready > 0)
        {
            RoundBanner(d, "READY", Ice);
        }
        else if (impact is > 0 and < 24)
        {
            var caption = !duel ? (snakes[0].Crashed ? "BURNOUT" : "GRID CLEAR") :
                snakes[0].Crashed && snakes[1].Crashed ? "DOUBLE KO" :
                snakes[0].Crashed ? "P2 SCORES" : "P1 SCORES";
            RoundBanner(d, caption, duel && !snakes[1].Crashed ? Pink : Gold);
        }
        DrawDashboard(d, snakes[0]);
        if (duel) DrawDashboard(new RotatedDisplay(d), snakes[1]);
        else
        {
            d.DrawRectangle(0, 0, 64, 7, Color.Black, Color.Black);
            TinyFont.Draw(d, 1, 1, Mint, Score.ToString());
            var label = frenzy > 0 ? "FRENZY" : chain > 0 ? $"CHAIN {chain}" : "VIPERS";
            TinyFont.Draw(d, 63 - TinyFont.Width(label), 1, frenzy > 0 ? Gold : Ice, label);
        }
    }

    private void DrawBoard(IDisplay d)
    {
        var hot = frenzy > 0;
        var rail = hot ? Color.FromArgb(119, 58, 39) : Rail;
        var trace = hot ? Color.FromArgb(47, 26, 34) : Trace;
        // Etched copper tracks and vias. Live packets travel down opposite rails.
        for (var y = 13; y < 54; y += 9)
        for (var x = 5; x < 62; x += 9)
            d.SetPixel(x, y, trace);
        for (var side = 0; side < 2; side++)
        {
            var face = side == 0 ? d : new RotatedDisplay(d);
            face.DrawLine(2, 8, 17, 8, trace);
            face.DrawLine(17, 8, 21, 12, trace);
            face.DrawLine(21, 12, 30, 12, trace);
            face.DrawRectangle(30, 11, 3, 3, trace);
            face.DrawLine(1, 40, 5, 36, trace);
            face.DrawLine(5, 36, 5, 29, trace);
            face.SetPixel(6, 28, trace);
            face.DrawLine(0, 7, 63, 7, rail);
            face.DrawLine(0, 8, 0, 55, rail);
            int x = (tick * (hot ? 2 : 1)) % 58;
            face.DrawLine(x, 7, x + 5, 7, hot ? Gold : ColorFx.Dim(side == 0 ? Pink : Mint, 0.68f));
            int y = 9 + (tick + side * 17) % 44;
            face.DrawLine(0, y, 0, y + 2, hot ? Amber : Mint);
        }
    }

    private void DrawArc(IDisplay d)
    {
        // The discharge points to the next bite. Its path forks and settles over ten ticks.
        if (cores.Count == 0) return;
        var target = cores.MinBy(p => Math.Abs(p.X - arcOrigin.X) + Math.Abs(p.Y - arcOrigin.Y));
        int x0 = PixelX(arcOrigin.X), y0 = PixelY(arcOrigin.Y);
        int dx = PixelX(target.X) - x0, dy = PixelY(target.Y) - y0;
        int steps = Math.Max(2, Math.Max(Math.Abs(dx), Math.Abs(dy)) / 3);
        int lastX = x0, lastY = y0;
        var ink = ColorFx.Dim(Gold, arcTicks / 10f);
        for (var i = 1; i <= steps; i++)
        {
            var zig = i == steps ? 0 : ((i + tick / 2) % 2 == 0 ? 2 : -2);
            int x = x0 + dx * i / steps - Math.Sign(dy) * zig;
            int y = y0 + dy * i / steps + Math.Sign(dx) * zig;
            d.DrawLine(lastX, lastY, x, y, ink);
            if (i % 3 == 1)
                d.DrawLine(x, y, Math.Clamp(x - Math.Sign(dy) * zig, 1, 62), Math.Clamp(y + Math.Sign(dx) * zig, 8, 55),
                    ColorFx.Dim(Pink, arcTicks / 12f));
            if (arcTicks > 5) d.SetPixel(x, y, Ice);
            lastX = x;
            lastY = y;
        }
    }

    private void DrawCore(IDisplay d, Point p)
    {
        var x = PixelX(p.X);
        var y = PixelY(p.Y);
        var pulse = (tick / 4 + p.X + p.Y) % 4;
        var edge = frenzy > 0 ? Gold : Amber;
        d.DrawLine(x - 1, y, x + 1, y, edge);
        d.DrawLine(x, y - 1, x, y + 1, edge);
        d.SetPixel(x, y, pulse == 0 ? Color.White : Gold);
        if (pulse < 2)
        {
            d.SetPixel(x - 2, y - pulse, ColorFx.Dim(edge, 0.55f));
            d.SetPixel(x + 2, y + pulse, ColorFx.Dim(edge, 0.55f));
        }
        else
        {
            d.SetPixel(x, y - 2, ColorFx.Dim(edge, 0.55f));
            d.SetPixel(x, y + 2, ColorFx.Dim(edge, 0.55f));
        }
    }

    private void DrawViper(IDisplay d, Viper s)
    {
        int burnt = s.Crashed ? BurntSegments(s, ImpactDuration - impact) : 0;
        if (s.Crashed && impact == 0) return;
        var skin = frenzy > 0 ? Gold : s.Ink;
        s.Wake.Draw(d, skin, s.Boost > 0 ? 2 : 1);
        for (int i = s.Body.Count - 1; i >= Math.Max(1, burnt); i--)
        {
            var cell = s.Body[i];
            int x = PixelX(cell.X), y = PixelY(cell.Y);
            bool band = (tick / 3 + i) % 5 == 0;
            d.DrawRectangle(x - 1, y - 1, 3, 3, s.Shadow, skin);
            if (i > burnt)
            {
                var next = s.Body[i - 1];
                d.DrawLine(x, y, PixelX(next.X), PixelY(next.Y), skin);
            }
            d.SetPixel(x, y - 1, band ? Ice : skin);
            d.SetPixel(x - 1, y, band ? skin : s.Shadow);
        }
        if (burnt != 0) return;

        int hx = PixelX(s.Head.X), hy = PixelY(s.Head.Y);
        int dx = s.Heading.Width, dy = s.Heading.Height;
        void Line(int front, int left, int right, Color color) =>
            d.DrawLine(hx + dx * front - dy * left, hy + dy * front + dx * left,
                hx + dx * front - dy * right, hy + dy * front + dx * right, color);

        // The broad jaw, twin eyes and flicking tongue face the committed direction.
        Line(-1, -1, 1, s.Shadow);
        Line(0, -2, 2, skin);
        Line(1, -1, 1, skin);
        Line(1, -1, -1, Ice);
        Line(1, 1, 1, Ice);
        if (tick % 12 < 7 || s.Boost > 0)
            Line(2, 0, 0, s.Boost > 0 ? Ice : Pink);
        if (s.Boost > 0)
        {
            Line(-2, -2, -2, skin);
            Line(-2, 2, 2, skin);
        }
    }

    private void DrawDashboard(IDisplay d, Viper s)
    {
        d.DrawRectangle(0, 57, 64, 7, Color.Black, Color.Black);
        if (duel)
        {
            TinyFont.Draw(d, 1, 58, s.Ink, s == snakes[0] ? "P1" : "P2");
            for (var i = 0; i < WinsNeeded; i++)
                d.DrawRectangle(12 + i * 5, 59, 3, 3, i < s.Wins ? s.Ink : Rail, i < s.Wins ? Ice : Color.Black);
        }
        else if (frenzy > 0 || chainTime > 0)
        {
            var time = frenzy > 0 ? frenzy : chainTime;
            var duration = frenzy > 0 ? FrenzyDuration : ChainWindow;
            d.DrawLine(1, 60, 22, 60, Trace);
            d.DrawLine(1, 60, 1 + 21 * time / duration, 60, Gold);
        }
        else TinyFont.Draw(d, 1, 58, Mint, "1P");

        TinyFont.Draw(d, 26, 58, s.Boost > 0 ? Ice : Color.FromArgb(112, 156, 164), "BOOST");
        for (var i = 0; i < 5; i++)
        {
            var color = i * Viper.RechargeTicks < 5 * (Viper.RechargeTicks - s.Recharge) ? s.Ink : Trace;
            d.DrawLine(45 + 4 * i, 62, 47 + 4 * i, 58, color);
        }
    }

    private void DrawMarquee(IDisplay d)
    {
        d.DrawRectangle(4, 12, 56, 39, Trace, Color.Black);
        for (var side = 0; side < 2; side++)
        {
            var ink = side == 0 ? Mint : Pink;
            for (var y = 0; y < ViperMark.Length; y++)
            for (var x = 0; x < ViperMark[y].Length; x++)
            {
                var pixel = ViperMark[y][x];
                if (pixel == ' ') continue;
                var color = pixel switch { '+' => ColorFx.Dim(ink, 0.40f), 'o' => ColorFx.Dim(ink, 0.72f), 'W' => Ice, _ => ink };
                d.SetPixel(side == 0 ? 10 + x : 53 - x, 15 + y, color);
            }
        }
        TinyFont.DrawCentered(d, 32, 25, Gold, "VOLTAGE");
        TinyFont.DrawCentered(d, 32, 33, Color.FromArgb(28, 84, 106), "VIPERS", 2);
        TinyFont.DrawCentered(d, 31, 32, Ice, "VIPERS", 2);
        TinyFont.DrawCentered(d, 32, 45, Mint, "GREEN BOOST");
    }

    private void RoundBanner(IDisplay d, string text, Color ink)
    {
        Banner(d, text, ink, duel ? 39 : 29);
        if (duel) Banner(new RotatedDisplay(d), text, ink, 39);
    }

    private static void Banner(IDisplay d, string text, Color ink, int y)
    {
        var width = TinyFont.Width(text);
        d.DrawRectangle(30 - width / 2, y - 2, width + 4, 9, Trace, Color.Black);
        TinyFont.DrawCentered(d, 32, y, ink, text);
    }
}
