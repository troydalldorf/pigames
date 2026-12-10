using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace DragonEgg;

public sealed partial class DragonEggGame
{
    private static readonly Color Rail = Color.FromArgb(48, 89, 118);
    private static readonly Color Shadow = Color.FromArgb(18, 31, 54);
    private static readonly Color Mint = Color.FromArgb(64, 208, 158);
    private static readonly Color Violet = Color.FromArgb(168, 122, 235);
    private static readonly string[] Egg =
    {
        "   ggg   ", "  gsssg  ", " gs+sssg ", " gs+sssg ", "gsssssddg",
        "gssssdddg", "gsdssdddg", " gdddddg ", "  ggggg  "
    };
    private static readonly string[] Dragon =
    {
        "         g  g     ", "  m      gtgt     ", "  mm    mttttt    ",
        "  mtm   mtwnttt   ", "  mttm  mtttttttm ", "  mmtmmmmtttmmmnm ",
        "   mmmtttttggggg  ", " m   mtttttg      ", "  mmmtttttgg      ",
        "   mmmtmtgg       ", "      m  m        "
    };

    public void Draw(IDisplay display)
    {
        var field = new OffsetDisplay(display);
        shake.Apply(field);
        field.DrawLine(2, coop ? 21 : (int)BankY(2), 2, 42, Rail);
        field.DrawLine(61, coop ? 21 : (int)BankY(61), 61, 42, Rail);
        for (var y = 24; y <= 39; y += 5)
        {
            field.SetPixel(0, y, Shadow);
            field.SetPixel(63, 63 - y, Shadow);
        }
        DrawEnd(field, 0);
        if (coop) DrawEnd(new RotatedDisplay(field), 1);
        else
        {
            for (var x = 2; x < 61; x++)
            {
                field.DrawLine(x, (int)BankY(x), x + 1, (int)BankY(x + 1), Rail);
                field.SetPixel(x, (int)BankY(x) - 2, Shadow);
            }
        }

        // The nest is an inlay. Its three sockets match the actual crystal positions.
        field.DrawLine(25, 34, 29, 37, Shadow);
        field.DrawLine(29, 37, 35, 37, Shadow);
        field.DrawLine(35, 37, 39, 34, Shadow);
        DrawEgg(field);
        foreach (var c in crystals) DrawCrystal(field, c);
        wave?.Draw(field);
        particles.Draw(field);
        foreach (var b in balls)
        {
            var hot = b.Comet > 0 || balls.Count > 1;
            if (b.Comet > 0)
            {
                // A traveling reflection on the cushion leads the tip shot.
                var railX = b.X < 31.5f ? 2 : 61;
                var railY = Math.Clamp((int)(b.Y + 4 * b.Vy), 21, 42);
                field.DrawLine(railX, railY - 1, railX, railY + 1, Gold);
            }
            b.Trail.Draw(field, hot ? Color.OrangeRed : Color.SkyBlue, hot ? 2 : 1);
        }
        // Draw both cores last so a crossing trail never hides either ball.
        foreach (var b in balls) DrawBall(field, b.X, b.Y);
        if (serving)
        {
            var x = serveNumber % 2 == 0 ? 18 : 45;
            DrawBall(field, x, FromSeat(48, serveSeat));
        }
        DrawHud(display, 0);
        if (coop) DrawHud(new RotatedDisplay(display), 1);
    }

    private void DrawEnd(IDisplay d, int seat)
    {
        var color = seat == 0 ? Mint : Violet;
        var end = ends[seat];
        for (var hand = 0; hand < 2; hand++)
        {
            int X(int inset) => hand == 0 ? inset : 63 - inset;
            var tip = (int)MathF.Round(BladeY(1, end.Lift));
            d.DrawLine(X(2), 42, X(12), 50, Rail);
            d.DrawLine(X(2), 44, X(10), 50, Shadow);
            // Lamps chase down the apron outside the ball path.
            for (var i = 0; i < 3; i++)
            {
                var x = X(3 + i * 3);
                var y = 48 + i * 2;
                var ink = (tick / 6 + i) % 8 == 0 ? ColorFx.Dim(color, 0.56f) : Shadow;
                d.DrawLine(x, y, x, y + 2, ink);
                d.SetPixel(X(4 + i * 3), y + 2, ink);
            }
            d.DrawLine(X(12), 51, X(28), tip + 1, ColorFx.Dim(color, 0.42f));
            d.DrawLine(X(12), 50, X(28), tip, color);
            d.DrawRectangle(X(12) - 1, 49, 3, 3, color, Shadow);
        }
    }

    private void DrawHud(IDisplay d, int seat)
    {
        if (serving)
        {
            var hint = seat != serveSeat ? "READY?" : saved ? "BALL SAVED" : "GREEN: FLIP";
            if (tick / 65 % 2 == 1) hint = "LIGHT 3 GEMS";
            TinyFont.Draw(d, 1, 59, Mint, hint);
        }
        else TinyFont.Draw(d, 2, 59, Color.FromArgb(119, 161, 181), FinalScore.ToString());
        for (var i = 0; i < Lives; i++)
            d.DrawRectangle(59 - 4 * i, 60, 2, 3, Gold, Gold);
        if (saver > 0 && !serving && hatchTick == 0)
            d.DrawLine(29, 56, 34, 56, Mint);
    }

    private void DrawCrystal(IDisplay d, Crystal c)
    {
        var color = balls.Count > 1 ? ColorFx.Dim(c.Color, 0.38f) : c.Color;
        for (var y = -4; y <= 4; y++)
        {
            var dx = 3 - (Math.Abs(y) * 3 + 1) / 4;
            d.DrawLine(c.X - dx, c.Y + y, c.X + dx, c.Y + y,
                c.Lit ? ColorFx.Dim(color, 0.72f) : Shadow);
            d.SetPixel(c.X - dx, c.Y + y, color);
            d.SetPixel(c.X + dx, c.Y + y, ColorFx.Dim(color, 0.7f));
        }
        if (c.Lit || ColorFx.Twinkle(tick, c.X, 54, 4))
            d.SetPixel(c.X - 1, c.Y - 1, c.Color);
    }

    private void DrawEgg(IDisplay d)
    {
        if (hatchTick >= BurstAt || balls.Count > 1)
        {
            var bob = balls.Count > 1 && tick / 10 % 2 == 1 ? 1 : 0;
            DrawSprite(d, Dragon, 23, 26 + bob);
            if (hatchTick >= SneezeAt - 4)
            {
                d.DrawLine(40, 31, 44, 29, Gold);
                d.DrawLine(40, 32, 43, 34, Color.Coral);
            }
            return;
        }
        DrawSprite(d, Egg, 28, 27);
        if ((cracks & 1) != 0) d.DrawLine(28, 32, 31, 31, Shadow);
        if ((cracks & 2) != 0) d.DrawLine(33, 33, 36, 32, Shadow);
        if ((cracks & 4) != 0) d.DrawLine(32, 28, 31, 31, Shadow);
        if (hatchTick is >= 8 and < BurstAt)
        {
            d.DrawLine(29, 31, 35, 31, Shadow);
            if (hatchTick != 12)
            {
                d.SetPixel(30, 31, Gold);
                d.SetPixel(34, 31, Gold);
            }
        }
    }

    private static void DrawSprite(IDisplay d, string[] rows, int x, int y)
    {
        for (var j = 0; j < rows.Length; j++)
        for (var i = 0; i < rows[j].Length; i++)
        {
            var ink = rows[j][i];
            if (ink == ' ') continue;
            d.SetPixel(x + i, y + j, ink switch
            {
                'g' => Color.FromArgb(137, 104, 68), 's' => Color.FromArgb(175, 158, 122),
                '+' => Color.Wheat, 'd' => Color.FromArgb(106, 91, 88),
                't' => Mint, 'm' => Color.FromArgb(42, 124, 116),
                'w' => Color.LightYellow, _ => Shadow
            });
        }
    }

    private static void DrawBall(IDisplay d, float x, float y) =>
        d.DrawRectangle((int)MathF.Round(x), (int)MathF.Round(y), 2, 2, Color.White, Color.White);
}
