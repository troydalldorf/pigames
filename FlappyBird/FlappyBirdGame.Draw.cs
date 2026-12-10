using System.Drawing;
using Core.Display;
using Core.Fonts;
using static FlappyBird.Bits.PixelArt;

namespace FlappyBird;

public partial class FlappyBirdGame
{
    private static readonly Color Ink = Color.FromArgb(28, 30, 54);
    private static readonly Color Cream = Color.FromArgb(255, 239, 192);
    private static readonly Color Gold = Color.FromArgb(255, 195, 75);
    private static readonly Color Foam = Color.FromArgb(132, 211, 198);
    private static readonly Color Sea = Color.FromArgb(35, 94, 112);
    private static readonly Color Headland = Color.FromArgb(69, 71, 103);
    private static readonly Color[] Sky = Enumerable.Range(0, 51).Select(y =>
        Color.FromArgb(44 + y * 2, 49 + y, 93 + y / 3)).ToArray();

    // The wing changes silhouette at the top and bottom of the stroke.
    private static readonly string[] Bird =
    {
        "   ####   ",
        "  #ggww#  ",
        " #yggwk#  ",
        "#yyggww###",
        " #yyygooob",
        "  #cccb## ",
        "   ###    ",
    };

    public void Draw(IDisplay display)
    {
        DrawCoast(display);
        foreach (var pipe in pipes) pipe.Draw(display);
        DrawBird(display);

        if (phase == Phase.Ready)
        {
            TitleWord(display, "FLAPPY", 3, Cream);
            TitleWord(display, "BIRD", 15, Gold);
            Fill(display, 5, 44, 54, 11, Ink);
            Fill(display, 7, 43, 50, 1, Foam);
            Fill(display, 8, 48, 3, 3, Color.SpringGreen);
            promptFont.DrawText(display, 13, 52, Cream, "TAP TO FLAP");
        }
        else
        {
            string score = FinalScore.ToString();
            int width = TinyFont.Width(score);
            bool showBonus = lastAward == 2 && scorePulse > 0;
            Fill(display, 1, 1, width + (showBonus ? 17 : 6), 9, Ink);
            Fill(display, 1, 2, 1, 7, scorePulse > 0 ? Gold : Foam);
            TinyFont.Draw(display, 4, 3, scorePulse > 0 ? Gold : Cream, score);
            if (showBonus)
                TinyFont.Draw(display, width + 9, 3, Gold, "+2");
        }
    }

    private static void TitleWord(IDisplay d, string word, int y, Color face)
    {
        TinyFont.DrawCentered(d, 32, y + 2, Ink, word, 2);
        TinyFont.DrawCentered(d, 32, y, face, word, 2);
    }

    private void DrawCoast(IDisplay d)
    {
        for (int y = 0; y < Sky.Length; y++)
            d.DrawLine(0, y, 63, y, Sky[y]);

        // The striped setting sun stays still while the headlands and shore drift past.
        var sun = Color.FromArgb(242, 177, 125);
        Fill(d, 46, 27, 5, 1, sun);
        Fill(d, 44, 28, 9, 2, sun);
        Fill(d, 43, 30, 11, 4, sun);
        Fill(d, 44, 35, 9, 2, sun);
        Fill(d, 46, 38, 5, 1, sun);

        int far = (int)(distance * 0.18f);
        int near = (int)(distance * 0.36f);
        DrawCloud(d, 69 - (far + 60) % 84, 24);
        DrawCloud(d, 69 - (far + 21) % 84, 11);
        for (int x = 0; x < 64; x++)
        {
            int ridge = Math.Abs((x + far) % 46 - 23);
            int y = 41 + ridge / 3;
            d.DrawLine(x, y, x, 50, Headland);
        }

        var rock = Color.FromArgb(44, 59, 83);
        for (int x = 0; x < 64; x++)
        {
            int coast = (x + near + 40) % 88;
            int y = 43 + Math.Abs(coast - 43) / 3;
            if (y <= 51) d.DrawLine(x, y, x, 51, rock);
        }
        int towerX = 91 - (near + 88) % 88;
        DrawLighthouse(d, towerX);
        DrawLighthouse(d, towerX - 88);

        Fill(d, 0, 51, 64, GroundY - 51, Sea);
        for (int i = 0; i < 8; i++)
        {
            int x = 64 - (i * 17 + near) % 70;
            Fill(d, x, 52 + i % 4, i % 3 + 2, 1, Color.FromArgb(75, 145, 154));
        }
        Fill(d, 0, GroundY, 64, 1, Foam);
        Fill(d, 0, GroundY + 1, 64, 2, Color.FromArgb(185, 143, 91));
        Fill(d, 0, GroundY + 3, 64, 3, Color.FromArgb(104, 80, 77));
        for (int x = -((int)distance % 8); x < 64; x += 8)
        {
            Fill(d, x, GroundY + 2, 3, 1, Color.FromArgb(140, 103, 78));
            Fill(d, x + 5, GroundY + 4, 2, 1, Color.FromArgb(166, 117, 84));
        }
    }

    private static void DrawCloud(IDisplay d, int x, int y)
    {
        var haze = Color.FromArgb(156, 126, 150);
        Fill(d, x + 3, y, 4, 1, haze);
        Fill(d, x + 1, y + 1, 8, 1, haze);
        Fill(d, x - 3, y + 2, 16, 1, haze);
    }

    private void DrawLighthouse(IDisplay d, int x)
    {
        if (x < -3 || x > 66) return;
        var stone = Color.FromArgb(185, 159, 147);
        var brick = Color.FromArgb(154, 83, 88);
        Fill(d, x - 2, 35, 5, 1, Ink);
        Fill(d, x - 1, 33, 3, 2, frame % 64 < 14 ? Cream : Gold);
        Fill(d, x - 2, 32, 5, 1, brick);
        Fill(d, x, 31, 1, 1, brick);
        Fill(d, x - 1, 36, 3, 7, stone);
        Fill(d, x - 1, 38, 3, 2, brick);
        Fill(d, x - 2, 42, 5, 2, stone);
    }

    private void DrawBird(IDisplay d)
    {
        int y = (int)MathF.Round(birdY);
        for (int row = 0; row < Bird.Length; row++)
        for (int col = 0; col < Bird[row].Length; col++)
        {
            char pixel = Bird[row][col];
            if (pixel == ' ') continue;
            var color = pixel switch
            {
                '#' or 'k' => Ink,
                'y' => Gold,
                'g' => Color.FromArgb(255, 219, 86),
                'w' => Color.Ivory,
                'o' => Color.Coral,
                'b' => Color.Sienna,
                _ => Cream
            };
            int py = y - 3 + row;
            if (py >= 0 && py < GroundY) d.SetPixel(BirdX - 5 + col, py, color);
        }

        bool raised = phase == Phase.Ready ? frame % 12 < 6 : wingAge < 4;
        int wing = y + (raised ? -2 : 1);
        Fill(d, BirdX - 5, wing, 3, 2, Ink);
        Fill(d, BirdX - 4, wing + 1, 3, 1, Cream);
        Fill(d, BirdX - 3, wing + 2, 2, 1, Gold);

        if (phase == Phase.Crashed)
        {
            Fill(d, BirdX + 1, y - 1, 2, 1, Ink);
            if (crashAge < 7)
            {
                int spread = 5 + crashAge;
                Fill(d, BirdX - spread, y - spread / 2, 2, 1, Cream);
                Fill(d, BirdX + spread, y - spread / 2 - 1, 2, 1, Gold);
                Fill(d, BirdX - 2, y - spread, 1, 2, Cream);
            }
        }
    }
}
