using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace RootBeerTapper;

public sealed partial class RootBeerTapperGame
{
    private static readonly Color Walnut = Color.FromArgb(73, 38, 38);
    private static readonly Color Oak = Color.FromArgb(147, 72, 42);
    private static readonly Color Brass = Color.FromArgb(243, 174, 76);
    private static readonly Color Foam = Color.FromArgb(255, 239, 200);
    private static readonly Color Glass = Color.FromArgb(134, 224, 222);
    private static readonly Color Brew = Color.FromArgb(226, 115, 35);
    private static readonly Color Ready = Color.FromArgb(113, 244, 137);
    private static readonly Color Skin = Color.FromArgb(250, 179, 128);
    private static readonly Color Apron = Color.FromArgb(66, 154, 151);
    private static readonly Color[] Coats = { Color.IndianRed, Color.CadetBlue, Color.MediumPurple, Color.Goldenrod };

    public void Draw(IDisplay d)
    {
        if (phase == Phase.Title)
        {
            DrawTitle(d);
            return;
        }

        TinyFont.Draw(d, 1, 1, Brass, $"S{shift}");
        var digits = score.ToString();
        TinyFont.Draw(d, 63 - TinyFont.Width(digits), 1, Foam, digits);
        for (var i = 0; i < lives; i++) DrawMug(d, 20 + i * 5, 5, 2);
        d.DrawLine(0, 7, 63, 7, Walnut);

        for (var row = 0; row < LaneCount; row++)
        {
            var y = 18 + row * 14;
            var left = Door(row);
            var right = Tap(row);
            d.DrawRectangle(left - 3, y - 8, 5, 9, Walnut);
            d.DrawLine(left - 1, y - 6, left - 1, y - 1, Oak);
            d.DrawRectangle(left, y, right - left + 2, 4, Walnut, Oak);
            d.DrawLine(left, y, right + 1, y, Brass);
            for (var x = left + 3; x < right; x += 9)
                d.SetPixel(x, y + 2, Brass);
            // The brass spigot sits behind the bartender at each station.
            d.DrawLine(right + 6, y - 4, right + 6, y - 1, Oak);
            d.DrawLine(right + 4, y - 4, right + 6, y - 4, Brass);
            d.SetPixel(right + 4, y - 3, Brass);

            foreach (var guest in guests)
                if (guest.Lane == row) DrawGuest(d, guest, y);
            if (tips[row] != 0)
            {
                var x = tips[row];
                d.DrawLine(x - 1, y - 1, x + 1, y - 1, Brass);
                d.SetPixel(x, y - 2, tick / 5 % 2 == 0 ? Foam : Brass);
            }
            foreach (var mug in mugs)
                if (mug.Lane == row)
                    DrawMug(d, (int)mug.X, y - 1, mug.Empty ? 0 : 2);

            if (row == lane)
            {
                DrawBartender(d, (int)bartenderX + 1, y);
                if (fill > 0)
                {
                    DrawMug(d, right - 3, y - 1, fill == FillTime ? 2 : 1);
                    d.DrawLine(right - 5, y + 2, right - 5 + (fill - 1) / 2, y + 2,
                        fill == FillTime ? Ready : Foam);
                }
            }
            if (phase == Phase.Spill && row == faultLane && timer / 5 % 2 == 0)
                d.DrawLine(left, y, right + 1, y, Color.Tomato);
        }
        if (phase == Phase.Spill)
            DrawSign(d, fault, lives == 0 ? "LAST CALL" : $"{lives} LEFT", Color.Salmon);
        if (phase == Phase.ShiftClear)
            DrawSign(d, "SHIFT CLEAR", "+250", Brass);
    }

    private void DrawGuest(IDisplay d, Guest guest, int y)
    {
        var x = (int)guest.X;
        var coat = Coats[guest.Style];
        var head = y - 7;
        d.DrawRectangle(x - 2, head + 4, 4, 3, coat, coat);
        d.DrawRectangle(x - 1, head + 1, 3, 3, Skin, Skin);
        d.SetPixel(x + 1, head + 2, Walnut);
        d.DrawLine(x - 2, head + 1, x, head + 1, Walnut);
        if (guest.Style % 2 == 0)
        {
            d.DrawLine(x - 1, head - 1, x, head - 1, coat);
            d.DrawLine(x - 2, head, x + 2, head, coat);
        }
        else d.DrawLine(x - 1, head, x + 1, head, Oak);
        if (guest.Thirsty)
            d.SetPixel(x + 2, y - 2 - (tick / 8 + guest.Style) % 2, Skin);
        else DrawMug(d, x + 2, y - 2, 2);
    }

    private static void DrawBartender(IDisplay d, int x, int y)
    {
        d.DrawLine(x, y - 8, x + 2, y - 8, Foam);
        d.DrawLine(x - 1, y - 7, x + 3, y - 7, Foam);
        d.DrawRectangle(x, y - 6, 3, 3, Skin, Skin);
        d.DrawLine(x - 1, y - 4, x + 1, y - 4, Walnut);
        d.DrawRectangle(x, y - 3, 4, 3, Foam, Foam);
        d.DrawLine(x, y - 2, x, y - 1, Apron);
        d.DrawLine(x, y, x + 3, y, Apron);
        d.SetPixel(x - 1, y - 2, Skin);
    }

    private static void DrawMug(IDisplay d, int x, int bottom, int filling)
    {
        d.DrawRectangle(x - 1, bottom - 3, 3, 4, filling == 0 ? Glass : Brass, Color.Black);
        d.SetPixel(x + 2, bottom - 2, filling == 0 ? Glass : Brass);
        if (filling > 0) d.SetPixel(x, bottom - 1, Brew);
        if (filling == 2)
        {
            d.SetPixel(x, bottom - 2, Brew);
            d.DrawLine(x - 1, bottom - 3, x + 1, bottom - 3, Foam);
        }
    }

    private static void DrawSign(IDisplay d, string top, string bottom, Color color)
    {
        d.DrawRectangle(3, 23, 58, 18, Oak, Color.Black);
        TinyFont.DrawCentered(d, 32, 26, color, top);
        TinyFont.DrawCentered(d, 32, 33, Foam, bottom);
    }

    private void DrawTitle(IDisplay d)
    {
        d.DrawRectangle(1, 1, 62, 33, Oak, Walnut);
        d.DrawRectangle(3, 3, 58, 29, Brass, Color.FromArgb(36, 25, 34));
        for (var x = 6; x <= 57; x += 5)
            d.SetPixel(x, 5, (x + tick / 8) % 2 == 0 ? Foam : Oak);
        TinyFont.DrawCentered(d, 32, 9, Foam, "ROOT BEER");
        TinyFont.DrawCentered(d, 32, 18, Brass, "TAPPER", 2);
        if (tick / 110 % 2 == 0)
        {
            TinyFont.DrawCentered(d, 32, 37, Glass, "UP/DOWN BARS");
            TinyFont.DrawCentered(d, 32, 44, Foam, "HOLD GREEN FILL");
            TinyFont.DrawCentered(d, 32, 51, Foam, "RELEASE SERVE");
        }
        else
        {
            TinyFont.DrawCentered(d, 32, 37, Glass, "LEFT/RIGHT RUN");
            TinyFont.DrawCentered(d, 32, 44, Foam, "CATCH EMPTIES");
            TinyFont.DrawCentered(d, 32, 51, Brass, "PICK UP TIPS");
        }
        TinyFont.DrawCentered(d, 32, 59, Ready, "GREEN TO OPEN");
    }
}
