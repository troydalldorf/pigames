using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace MoonbootMechanic;

public sealed partial class MoonbootGame
{
    private static readonly Color Sky = Color.FromArgb(10, 13, 35);
    private static readonly Color Ridge = Color.FromArgb(35, 38, 68);
    private static readonly Color Rock = Color.FromArgb(82, 61, 91);
    private static readonly Color Steel = Color.FromArgb(66, 102, 127);
    private static readonly Color Ice = Color.FromArgb(139, 226, 235);
    private static readonly Color Gold = Color.FromArgb(255, 200, 71);
    private static readonly Color Orange = Color.FromArgb(239, 104, 65);
    private static readonly Color Blue = Color.FromArgb(96, 169, 255);

    private static readonly string[] Mechanic =
    {
        "..www..", ".wiibb.", ".wibbb.", "sswwww.", "ssoooo.", "ssowwo.",
        "..ww.w.", "..ss.s."
    };
    private static readonly string[] Rocket =
    {
        ".....o.....", "....ooo....", "...owwwo...", "...wwwww...", "...wbbbw...",
        "...wbibw...", "...wbbbw...", "...wwwww...", "..owwwwwo..",
        ".oowwwwwoo.", "ooo.ooo.ooo", "os..sss..so"
    };
    private static readonly string[] Bot =
    {
        "..iiiiii..", ".swwwwwws.", ".wbbbbbbw.", ".wbibbibw.", ".soooooos.",
        "..ss..ss..", ".sss..sss."
    };
    private static readonly string[] Plug =
    {
        "..g.", ".ww.", "..w.", ".ggg", ".ss.", "..s.", ".ss."
    };

    public void Draw(IDisplay display)
    {
        int camera = Camera;
        DrawSky(display, camera);
        if (phase == Phase.Title)
        {
            TinyFont.DrawCentered(display, 32, 4, Ice, "MOONBOOT", 2);
            TinyFont.DrawCentered(display, 32, 17, Gold, "MECHANIC");
            Sprite(display, 5, 31, Rocket);
            Sprite(display, 20, 35, Mechanic);
            TinyFont.DrawCentered(display, 44, 28, Color.White, "GREEN");
            TinyFont.DrawCentered(display, 44, 35, Color.PaleGreen, "JUMP");
            TinyFont.DrawCentered(display, 32, 47, Blue, "HOLD BLUE: POGO");
            TinyFont.DrawCentered(display, 32, 57, Color.White, "GREEN TO START");
            return;
        }

        DrawOutpost(display, camera);
        foreach (var deck in Decks)
            if (!deck.Grate || !hasPlug) DrawDeck(display, deck, camera);

        int lift = phase == Phase.Launch ? Math.Max(0, phaseAge - 15) : 0;
        if (phase == Phase.Launch && phaseAge % 6 < 4)
            Fill(display, RocketX - camera - 2, Floor - lift, 5, 6, Gold);
        Sprite(display, RocketX - camera - 5, Floor - 12 - lift, Rocket);
        if (!hasPlug) Sprite(display, PlugX - camera - 2, Catwalk - 9 - tick / 12 % 2, Plug);
        Sprite(display, RobotX - camera - 5, RobotTop, Bot);
        if (robotFlash > 0) Fill(display, RobotX - camera - 3, RobotTop, 6, 1, Gold);

        if (phase != Phase.Launch)
        {
            int px = (int)MathF.Round(x) - camera, py = (int)MathF.Round(feet);
            int spring = pogo && !grounded ? Math.Clamp(py - 15, 0, 3) : 0;
            Sprite(display, px - 3, py - 8 - spring, Mechanic, facing < 0);
            if (spring > 0)
            {
                Fill(display, px, py - spring, 1, spring, Ice);
                Fill(display, px - 1, py - 1, 3, 1, Gold);
            }
        }

        Fill(display, 0, 0, 64, 7, Sky);
        int seconds = (timeLeft + FramesPerSecond - 1) / FramesPerSecond;
        TinyFont.Draw(display, 55, 1, seconds <= 15 ? Orange : Ice, seconds.ToString());
        if (phase == Phase.Playing)
        {
            string hint = hasPlug ? "TO ROCKET" : feet <= Catwalk ? "< TO PLUG"
                : x >= 334 ? "POGO ON BOT" : x < 65 ? "FIND PLUG >" : "BLUE: POGO >";
            TinyFont.Draw(display, 1, 1, hasPlug ? Gold : Color.White, hint);
        }
        else
        {
            Fill(display, 0, 26, 64, 12, Sky);
            TinyFont.DrawCentered(display, 32, 30, phase == Phase.Launch ? Gold : Orange,
                phase == Phase.Launch ? "LIFTOFF!" : "TIME EXPIRED");
        }
    }

    private void DrawSky(IDisplay d, int camera)
    {
        Fill(d, 0, 0, 64, 64, Sky);
        for (int i = 0; i < 32; i++)
        {
            int sx = (i * 43 + 131 - camera / 6) % 67;
            int sy = 8 + (i * i * 3 + i * 7) % 40;
            Fill(d, sx, sy, 1, 1, i % 5 == 0 ? Ice : Steel);
        }
        int moonX = 48 - camera / 12;
        Fill(d, moonX - 2, 12, 5, 7, Rock);
        Fill(d, moonX - 3, 13, 7, 5, Rock);
        Fill(d, moonX - 2, 14, 2, 2, Ridge);
        for (int px = 0; px < 64; px++)
        {
            int u = px + camera / 3;
            int height = 6 + Math.Abs(u % 38 - 19) / 2 + Math.Abs(u % 23 - 11) / 3;
            Fill(d, px, 58 - height, 1, height + 6, Ridge);
        }
    }

    private static void DrawOutpost(IDisplay d, int camera)
    {
        // Equipment silhouetted on the lower route marks the pump station, array and bot bay.
        int pump = 124 - camera;
        Fill(d, pump, Floor - 10, 16, 10, Ridge);
        Fill(d, pump + 2, Floor - 12, 12, 2, Steel);
        for (int i = 0; i < 3; i++) Fill(d, pump + 3 + i * 4, Floor - 7, 2, 1, Ice);

        int array = 220 - camera;
        for (int i = 0; i < 2; i++)
        {
            int mast = array + 10 * i;
            Fill(d, mast, Floor - 14, 1, 14, Steel);
            Fill(d, mast - 4, Floor - 15, 9, 5, Ridge);
            Fill(d, mast - 4, Floor - 15, 9, 1, Steel);
            Fill(d, mast, Floor - 14, 1, 3, Steel);
        }

        int bay = 382 - camera;
        Fill(d, bay, Catwalk + 4, 2, Floor - Catwalk - 4, Steel);
        for (int y = Catwalk + 8; y < Floor - 2; y += 8)
        {
            Fill(d, bay - 3, y, 8, 1, Steel);
            Fill(d, bay - 2, y - 1, 6, 1, Ridge);
        }
        Fill(d, bay - 2, Floor - 4, 6, 2, Orange);
    }

    private static void DrawDeck(IDisplay d, Deck deck, int camera)
    {
        int left = Math.Max(0, deck.Left - camera), right = Math.Min(63, deck.Right - camera);
        if (left > right) return;
        if (deck.Top == Floor)
        {
            Fill(d, left, Floor, right - left + 1, 7, Rock);
            Fill(d, left, Floor, right - left + 1, 1, Gold);
            for (int px = left; px <= right; px++)
                if ((px + camera) % 7 == 0) Fill(d, px, Floor + 3, 1, 1, Ridge);
        }
        else
        {
            Fill(d, left, Catwalk, right - left + 1, 1, deck.Grate ? Gold : Ice);
            for (int px = left; px <= right; px++)
            {
                int joint = (px + camera) % 8;
                int depth = deck.Grate ? (joint % 3 == 0 ? 3 : 0) : 1 + Math.Min(joint, 7 - joint);
                Fill(d, px, Catwalk + depth, 1, 1, deck.Grate ? Gold : Steel);
            }
        }
    }

    private static void Sprite(IDisplay d, int x, int y, string[] rows, bool mirror = false)
    {
        if (x >= 64 || x + rows[0].Length <= 0 || y >= 64 || y + rows.Length <= 0) return;
        for (int row = 0; row < rows.Length; row++)
        for (int col = 0; col < rows[row].Length; col++)
        {
            char pixel = rows[row][col];
            if (pixel == '.') continue;
            Color color = pixel switch
            {
                'w' => Color.Ivory, 'i' => Ice, 'b' => Blue, 'g' => Gold, 'o' => Orange, _ => Steel
            };
            int px = x + (mirror ? rows[row].Length - 1 - col : col);
            if (px >= 0 && px < 64 && y + row >= 0 && y + row < 64)
                d.SetPixel(px, y + row, color);
        }
    }

    private static void Fill(IDisplay d, int x, int y, int width, int height, Color color)
    {
        int left = Math.Max(0, x), top = Math.Max(0, y);
        int w = Math.Min(64, x + width) - left, h = Math.Min(64, y + height) - top;
        if (w <= 0 || h <= 0) return;
        if (w == 1 && h == 1) d.SetPixel(left, top, color);
        else if (w == 1 || h == 1) d.DrawLine(left, top, left + w - 1, top + h - 1, color);
        else d.DrawRectangle(left, top, w, h, color, color);
    }
}
