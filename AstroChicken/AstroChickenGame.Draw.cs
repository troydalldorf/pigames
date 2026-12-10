using System.Drawing;
using Core.Display;
using Core.Display.Sprites;
using Core.Fonts;
using SixLabors.ImageSharp.PixelFormats;

namespace AstroChicken;

public partial class AstroChicken
{
    private static readonly Color Ink = Color.FromArgb(15, 13, 40);
    private static readonly Color Starlight = Color.FromArgb(63, 76, 119);
    private static readonly Color Violet = Color.FromArgb(115, 81, 172);
    private static readonly Color Plum = Color.FromArgb(57, 37, 90);
    private static readonly Color Coral = Color.FromArgb(255, 94, 110);
    private static readonly Color Aqua = Color.FromArgb(68, 231, 224);
    private static readonly Color Gold = Color.FromArgb(255, 192, 58);
    private static readonly Color Shell = Color.FromArgb(255, 240, 189);
    private static readonly Lazy<Sprite> TitleArt = new(LoadTitle);
    private IDisplay? panel;
    private RotatedDisplay? opposite;

    private static Sprite LoadTitle()
    {
        using var stream = typeof(AstroChicken).Assembly.GetManifestResourceStream("AstroChicken.intro.png")!;
        using var image = SixLabors.ImageSharp.Image.Load<Rgba32>(stream);
        var pixels = new Color?[image.Width, image.Height];
        for (var y = 0; y < image.Height; y++)
        for (var x = 0; x < image.Width; x++)
        {
            var pixel = image[x, y];
            if (pixel.A != 0) pixels[x, y] = Color.FromArgb(pixel.R, pixel.G, pixel.B);
        }
        return new Sprite(pixels, image.Width, image.Height);
    }

    public void Draw(IDisplay display)
    {
        if (!launched)
        {
            TitleArt.Value.Draw(display, 0, 0);
            TinyFont.DrawCentered(display, 32, 45, Gold, versus ? "RACE TO 3 EGGS" : "BRING EGGS HOME");
            TinyFont.DrawCentered(display, 32, 52, Shell, "STICK TO STEER");
            TinyFont.DrawCentered(display, 32, 59, Aqua, tick / 45 % 2 == 0 ? "GREEN TO START" : "GREEN TO BOOST");
            return;
        }

        DrawCourse(display, First, Coral);
        if (!versus) return;
        if (display != panel)
        {
            panel = display;
            opposite = new RotatedDisplay(display);
        }
        DrawCourse(opposite!, pilots[1], Aqua);
    }

    private void DrawCourse(IDisplay d, Pilot p, Color suit)
    {
        var top = versus ? 32 : 0;
        for (var i = 0; i < (versus ? 21 : 47); i++)
        {
            var x = (17 * i + i * i * 3 + 5) % 64;
            var y = top + (11 * i + i / 4) % (59 - top);
            d.SetPixel(x, y, (tick / 15 + i) % 9 == 0 ? Violet : Starlight);
        }
        // The rim of the egg moon runs along the far edge of each course.
        for (var x = 0; x < 64; x++)
        {
            var rim = top + 2 + (int)(1.4 * Math.Sin(x * 0.19) + 0.8 * Math.Cos(x * 0.61));
            d.DrawLine(x, top, x, rim, Plum);
            d.SetPixel(x, rim, Violet);
        }

        if (!versus)
        {
            // A distant ringed planet sits behind the flight path.
            d.DrawCircle(48, 8, 5, Plum, Ink);
            d.DrawLine(44, 7, 50, 5, Plum);
            d.DrawLine(40, 11, 55, 6, Starlight);
            d.DrawLine(41, 12, 56, 7, Plum);
        }
        DrawNest(d, p.EggX, EggY, !p.Carrying);
        if (!p.Carrying && tick % 48 < 10)
        {
            var glintY = Math.Max(top + 1, EggY - 4);
            d.SetPixel(p.EggX + 4, glintY, Shell);
            if (tick % 48 < 5)
                d.DrawLine(p.EggX + 3, glintY, p.EggX + 5, glintY, Gold);
        }
        foreach (var lane in lanes)
            for (var x = lane.FirstX; x < 74; x += lane.Spacing)
                DrawComet(d, x, lane.Y, lane.Speed > 0 ? 1 : -1);

        DrawDock(d, p, suit);
        if (p.Recovery > 0)
            DrawFeathers(d, p, suit, top);
        else
            DrawChicken(d, p, suit);

        if (versus)
        {
            for (var i = 0; i < RaceGoal; i++)
                DrawEgg(d, 4 + 6 * i, 60, i < p.Deliveries ? Gold : Plum);
        }
        else
        {
            DrawEgg(d, 3, 60, Gold);
            TinyFont.Draw(d, 7, 58, Shell, p.Deliveries.ToString());
            for (var i = 0; i < p.Lives; i++)
            {
                var x = 48 + i * 5;
                d.DrawLine(x, 59, x + 2, 61, suit);
                d.DrawLine(x + 2, 61, x + 3, 59, suit);
            }
        }
    }

    private static void DrawNest(IDisplay d, int x, int y, bool hasEgg)
    {
        d.DrawLine(x - 4, y + 2, x + 4, y + 2, Violet);
        d.DrawLine(x - 3, y + 3, x + 3, y + 3, Plum);
        d.SetPixel(x - 4, y + 1, Shell);
        d.SetPixel(x + 4, y + 1, Shell);
        if (hasEgg) DrawEgg(d, x, y - 1, Gold);
    }

    private static void DrawEgg(IDisplay d, int x, int y, Color shell)
    {
        d.DrawLine(x, y - 2, x, y + 1, shell);
        d.DrawRectangle(x - 1, y - 1, 3, 3, shell, shell);
        if (shell == Gold) d.SetPixel(x, y - 1, Shell);
    }

    private void DrawDock(IDisplay d, Pilot p, Color suit)
    {
        var beacon = p.Celebration > 0 ? Gold : p.Carrying && tick / 5 % 2 == 0 ? Shell : suit;
        d.DrawRectangle(HomeX - 8, 60, 17, 4, Violet, Ink);
        d.DrawLine(HomeX - 7, 59, HomeX + 7, 59, beacon);
        for (var x = HomeX - 6; x <= HomeX + 6; x += 3) d.SetPixel(x, 62, Starlight);
        for (var side = -1; side <= 1; side += 2)
        {
            var x = HomeX + side * 9;
            d.DrawLine(x, 56, x, 61, Plum);
            d.SetPixel(x, 55, beacon);
        }
        if (p.Carrying)
            TinyFont.DrawCentered(d, HomeX, 53, beacon, "V");
        if (p.Celebration > 0)
            TinyFont.DrawCentered(d, HomeX, 53, Gold, "+1");
    }

    private static void Dot(IDisplay d, int x, int y, Color c)
    {
        if ((uint)x < (uint)d.Width && (uint)y < (uint)d.Height) d.SetPixel(x, y, c);
    }

    private void DrawComet(IDisplay d, int x, int y, int dir)
    {
        // Only the rocky head is solid. The tail points away from its travel.
        for (var i = 3; i <= 7; i++)
            Dot(d, x - i * dir, y + (i > 5 ? (tick / 4 + y) % 2 : 0), i < 5 ? Coral : Plum);
        Dot(d, x - 4 * dir, y - 1, Violet);
        for (var i = -2; i <= 2; i++)
        {
            Dot(d, x + i, y, Violet);
            if (Math.Abs(i) < 2)
            {
                Dot(d, x + i, y - 1, Coral);
                Dot(d, x + i, y + 1, Plum);
            }
        }
        Dot(d, x, y - 2, Coral);
        Dot(d, x + dir, y - 1, Gold);
        Dot(d, x - dir, y, Plum);
    }

    private void DrawChicken(IDisplay d, Pilot p, Color suit)
    {
        var x = (int)MathF.Round(p.X);
        var y = (int)MathF.Round(p.Y);
        int side = p.FacingRight ? 1 : -1;
        void Feather(int dx, int dy, Color c) => d.SetPixel(x + dx * side, y + dy, c);
        if (p.Boost > 0)
        {
            for (var i = 3; i <= 7; i++)
            {
                var py = y - (int)MathF.Round(i * p.BoostY);
                if (py >= (versus ? 32 : 0))
                    Dot(d, x - (int)MathF.Round(i * p.BoostX), py, i < 5 ? Aqua : Starlight);
            }
        }
        d.DrawRectangle(x - 2, y - 1, 5, 4, Shell, Shell);
        Feather(1, -3, Coral);
        Feather(2, -3, Coral);
        Feather(1, -2, Shell);
        Feather(2, -2, Aqua);
        Feather(2, -1, Ink);
        Feather(3, 0, Gold);
        Feather(-3, -1, Shell);
        Feather(-3, -2, suit);
        Feather(-1, 0, suit);
        Feather(0, 1, suit);
        Feather(-2, tick / 5 % 2 == 0 ? 0 : 1, suit);
        Feather(-1, 3, Gold);
        Feather(1, 3, Gold);
        if (p.Carrying) DrawEgg(d, x - 2 * side, y - 1, Gold);
    }

    private static void DrawFeathers(IDisplay d, Pilot p, Color suit, int top)
    {
        var distance = (23 - p.Recovery) / 3;
        for (var i = 0; i < 8; i++)
        {
            var angle = i * MathF.PI / 4;
            var x = (int)MathF.Round(p.X + distance * MathF.Cos(angle));
            var y = (int)MathF.Round(p.Y + distance * MathF.Sin(angle));
            if (y >= top) Dot(d, x, y, i % 2 == 0 ? Shell : suit);
        }
    }
}
