using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Round42Reference;

public sealed partial class Round42Game
{
    private static readonly Color Ice = Color.FromArgb(92, 243, 255);
    private static readonly Color Hull = Color.FromArgb(51, 112, 195);
    private static readonly Color Amber = Color.FromArgb(255, 179, 64);
    private static readonly Color Orchid = Color.FromArgb(212, 102, 255);
    private static readonly Color Coral = Color.FromArgb(255, 83, 103);
    private static readonly Color Ink = Color.FromArgb(9, 14, 32);
    private static readonly Color Steel = Color.FromArgb(47, 71, 108);
    private static readonly Color[] AlienColors = { Coral, Orchid, Amber };
    private static readonly string[][] Drones =
    {
        new[] { "1...1", ".121.", "12221", ".1.1." },
        new[] { "..2..", ".121.", "12221", "1...1" },
        new[] { ".111.", "12121", "11111", ".2.2." }
    };
    private static readonly string[][] Titans =
    {
        new[] { "11.........11", "1211.....1121", "11211.2.11211", ".11112121111.", "..112222211..", ".11..121..11.", ".1....2....1." },
        new[] { "...1111111...", ".11221112211.", "11111...11111", "1211..2..1121", "11111...11111", ".11221112211.", "...1111111..." },
        new[] { "......2......", ".11..121..11.", "..111222111..", "1112222222111", "..111222111..", ".11..121..11.", "......2......" }
    };

    public void Draw(IDisplay d)
    {
        stars.Draw(d);
        if (phase == Phase.Title)
        {
            DrawTitle(d);
            return;
        }

        if (phase is Phase.Combat or Phase.Warp or Phase.Cleared or Phase.Lost)
        {
            if (IsWarp) DrawTunnel(d);
            foreach (var a in fleet) DrawAlien(d, a);
            foreach (var s in shots)
            {
                int x = (int)s.Pos.X, y = (int)s.Pos.Y;
                if (s.Friendly) d.DrawLine(x, y, x, y + 2, Hull);
                else d.SetPixel(x, y - 1, Coral);
                d.SetPixel(x, y, s.Friendly ? Ice : Amber);
            }
            if (beamTime > 0)
            {
                var color = beamTime > 4 ? Color.White : Orchid;
                d.DrawLine((int)beamStart.X, (int)beamStart.Y, (int)beamEnd.X, (int)beamEnd.Y, color);
            }
            if (lives > 0 && (invulnerable / 3) % 2 == 0)
                DrawShip(d, (int)MathF.Round(ship.X), (int)MathF.Round(ship.Y));
        }
        debris.Draw(d);
        DrawHud(d);
        switch (phase)
        {
            case Phase.Approach:
                TinyFont.DrawCentered(d, 32, 18, Ice, $"ROUND {round:00}");
                TinyFont.DrawCentered(d, 32, 29, IsBoss ? Coral : Amber, EncounterName);
                if (IsWarp) TinyFont.DrawCentered(d, 32, 40, Ice, "STEER TO EXIT");
                else DrawShip(d, 32, 46);
                break;
            case Phase.Cleared:
                DrawBanner(d, IsWarp ? "WARP CLEAR" : "ROUND CLEAR", Ice);
                break;
            case Phase.Lost:
                DrawBanner(d, "SIGNAL LOST", Coral);
                break;
            case Phase.Won:
                DrawLogo(d);
                TinyFont.DrawCentered(d, 32, 42, Ice, "SECTOR CLEARED");
                break;
        }
    }

    private void DrawHud(IDisplay d)
    {
        d.DrawRectangle(0, 0, 64, 7, Ink, Ink);
        TinyFont.Draw(d, 1, 1, Ice, $"R{round:00}");
        string points = FinalScore.ToString("D5");
        TinyFont.Draw(d, 63 - TinyFont.Width(points), 1, Color.WhiteSmoke, points);
        d.DrawRectangle(0, 57, 64, 7, Ink, Ink);
        TinyFont.Draw(d, 1, 58, Ice, $"^{lives}");
        TinyFont.Draw(d, 63 - TinyFont.Width($"P{charges}"), 58, charges > 0 ? Orchid : Steel, $"P{charges}");
        for (int i = 0; i < 7; i++)
        {
            int x = 18 + i * 4;
            d.DrawLine(x, 60, x + 2, 60, i <= (round - 1) / 6 ? Amber : Steel);
        }
    }

    private static void DrawBanner(IDisplay d, string text, Color color)
    {
        d.DrawRectangle(2, 26, 60, 13, Steel, Ink);
        TinyFont.DrawCentered(d, 32, 30, color, text);
    }

    // Slanted, striped numerals modelled as scan lines, like the title cards on CGA.
    private static readonly string[] Logo =
    {
        "##...##..#######", "##...##.......##", "##...##.......##",
        "#######..#######", ".....##..##.....", ".....##..##.....", ".....##..#######"
    };

    private void DrawLogo(IDisplay d)
    {
        for (int y = 0; y < Logo.Length * 3; y++)
        {
            var band = y switch
            {
                < 3 => Color.WhiteSmoke, < 9 => Ice, < 11 => Hull,
                < 13 => Steel, < 16 => Coral, _ => Amber
            };
            for (int col = 0; col < Logo[y / 3].Length; col++)
            {
                if (Logo[y / 3][col] != '#') continue;
                int x = 5 + col * 3 + (20 - y) / 4;
                d.DrawLine(x, 14 + y, x + 2, 14 + y, band);
            }
        }
    }

    private void DrawTitle(IDisplay d)
    {
        TinyFont.DrawCentered(d, 32, 5, Ice, "R O U N D");
        DrawLogo(d);
        d.DrawLine(3, 38, 60, 38, Steel);
        TinyFont.DrawCentered(d, 32, 42, Color.PaleGreen, "GREEN FIRE");
        TinyFont.DrawCentered(d, 32, 49, Ice, "BLUE PHASOR");
        TinyFont.DrawCentered(d, 32, 58, ColorFx.Pulse(Amber, Color.Wheat, frame, 16), "GREEN TO LAUNCH");
    }

    private void DrawShip(IDisplay d, int x, int y)
    {
        d.DrawLine(x, y + 2, x, y + 3 + frame / 3 % 2, Amber);
        d.DrawLine(x - 3, y + 2, x, y - 2, Hull);
        d.DrawLine(x + 3, y + 2, x, y - 2, Hull);
        d.DrawLine(x - 2, y + 1, x + 2, y + 1, Ice);
        d.DrawLine(x, y - 3, x, y, Color.WhiteSmoke);
        d.SetPixel(x, y - 1, Ice);
    }

    private Color AlienColor(Alien a) => AlienColors[(a.Kind + (IsBoss ? 0 : round / 7)) % AlienColors.Length];

    private void DrawAlien(IDisplay d, Alien a)
    {
        int x = (int)MathF.Round(a.Pos.X), y = (int)MathF.Round(a.Pos.Y);
        var body = a.Flash > 0 ? Color.White : AlienColor(a);
        if (IsBoss)
        {
            int hpWidth = Math.Clamp((42 * a.Hp + BossHealth - 1) / BossHealth, 1, 42);
            d.DrawLine(11, 9, 52, 9, Steel);
            d.DrawLine(11, 9, 10 + hpWidth, 9, body);
            if (laserX >= 0)
            {
                if (LaserFiring)
                {
                    d.DrawLine(x, y, laserX, y + 5, Coral);
                    d.DrawRectangle(laserX - 1, y + 5, 3, 52 - y, Coral, Color.White);
                }
                else
                {
                    for (int i = y + 5 + frame % 4; i < 57; i += 4)
                        d.SetPixel(laserX, i, Coral);
                }
            }
        }
        if (gunner == a)
        {
            d.SetPixel(x - 1, y + 2, Coral);
            d.SetPixel(x + 1, y + 2, Coral);
            d.SetPixel(x, y + 3, ColorFx.Pulse(Amber, Color.White, frame, 2));
        }
        var sprite = IsBoss ? Titans[a.Kind] : Drones[a.Kind];
        int w = sprite[0].Length;
        for (int row = 0; row < sprite.Length; row++)
        for (int col = 0; col < w; col++)
        {
            char cell = sprite[row][col];
            if (cell == '.') continue;
            var color = cell == '2' ? Color.WhiteSmoke : body;
            if (!IsBoss && row == 3 && frame / 7 % 2 == 0) color = ColorFx.Dim(color, 0.4f);
            d.SetPixel(x + col - w / 2, y + row - sprite.Length / 2, color);
        }
    }

    private void DrawTunnel(IDisplay d)
    {
        // Perspective rails lead the eye down the tunnel. Only the bright crossbars collide.
        var rail = Color.FromArgb(34, 27, 69);
        d.DrawLine(25, 8, 0, 52, rail);
        d.DrawLine(38, 8, 63, 52, rail);
        d.DrawLine(29, 8, 12, 56, rail);
        d.DrawLine(34, 8, 51, 56, rail);
        foreach (var g in gates)
        {
            int y = (int)g.Y, left = g.Center - g.HalfWidth, right = g.Center + g.HalfWidth;
            var rim = g.Passed ? Steel : g.Exit ? Ice : Orchid;
            d.DrawLine(0, y, left, y, rim);
            d.DrawLine(right, y, 63, y, rim);
            d.DrawLine(left, y - 2, left, y, rim);
            d.DrawLine(right, y - 2, right, y, rim);
            d.SetPixel(left + 1, y, Color.White);
            d.SetPixel(right - 1, y, Color.White);
        }
    }
}
