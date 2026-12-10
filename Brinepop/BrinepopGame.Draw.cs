using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Brinepop;

public sealed partial class BrinepopGame
{
    // Facing right, feet down: frilled gills, a wide smile at the front, pale belly, tail behind.
    private static readonly string[] AxolotlSprite =
        { "...f.f.", "..fbbbf", "..bbbeb", "t.bbbbm", "tbbvvvb", ".bbvvv.", ".b..b.." };
    private static readonly Color Green = Color.FromArgb(144, 235, 102), Blue = Color.FromArgb(104, 192, 255);
    private static readonly Color Gill = Color.FromArgb(255, 122, 172);
    private static readonly Color CrabRed = Color.FromArgb(240, 92, 52), CrabClaw = Color.FromArgb(255, 160, 90);
    private static readonly Color AngryPurple = Color.FromArgb(214, 70, 230), AngryClaw = Color.FromArgb(255, 150, 255);
    private static readonly Color UndertowBlue = Color.FromArgb(40, 90, 230);
    private static readonly Color Foam = Color.FromArgb(128, 232, 234);
    private static readonly Color[] Stone =
    {
        Color.FromArgb(141, 123, 158), Color.FromArgb(81, 157, 146), Color.FromArgb(188, 127, 97),
        Color.FromArgb(96, 132, 196), Color.FromArgb(170, 150, 80)
    };
    // The rooms cycle through the stone colours.
    private Color StoneHere => Stone[Room % Stone.Length];
    private static readonly Color Shadow = Color.FromArgb(45, 53, 80);
    private static readonly Color Gold = Color.FromArgb(255, 209, 105);

    private static Color PlayerColor(Axolotl p) => p.Gravity > 0 ? Green : Blue;

    public void Draw(IDisplay display)
    {
        // Rising specks of silt.
        for (int i = 0; i < 18; i++)
            display.SetPixel((i * 23 + 7) % 64, 7 + ((i * 17 + 64 - tick / (2 + i % 3)) % 49 + 49) % 49, Color.FromArgb(28, 34, 50));
        var gap = Here.Gap;
        foreach (var y in new[] { Grotto.Ceiling - 1, Grotto.Floor })
        {
            DrawShelf(display, new Shelf(0, y, gap.Left - 1));
            DrawShelf(display, new Shelf(gap.Right + 1, y, 63));
        }
        foreach (var shelf in Here.Shelves) DrawShelf(display, shelf);
        foreach (var c in Crabs)
            if (!c.Trapped) DrawCrab(display, (int)MathF.Round(c.X), (int)MathF.Round(c.Y), c.Gravity, tick, c.Angry);
        foreach (var b in Bubbles) DrawBubble(display, b);
        foreach (var pearl in Pearls) DrawPearl(display, pearl);
        DrawPlayers(display);
        if (Whirlpool != null) DrawUndertow(display, Whirlpool);
        foam.Draw(display);
        foreach (var ring in rings) ring.Draw(display);
        var rotated = new RotatedDisplay(display);
        notes[0].Draw(display);
        notes[1].Draw(rotated);
        DrawSeat(display, Green);
        if (Players.Length > 1) DrawSeat(rotated, Blue);
    }

    private void DrawShelf(IDisplay display, Shelf shelf)
    {
        if (shelf.Right < shelf.Left) return;
        display.DrawLine(shelf.Left, shelf.Y, shelf.Right, shelf.Y, StoneHere);
        display.DrawLine(shelf.Left, shelf.Y + 1, shelf.Right, shelf.Y + 1, Shadow);
        for (int x = shelf.Left + 2; x <= shelf.Right; x += 5)
            display.SetPixel(x, shelf.Y + 1, StoneHere);
    }

    // gravity +1 stands on a shelf, -1 hangs beneath one; claws up, legs scuttling. Angry crabs go purple.
    private static void DrawCrab(IDisplay display, int x, int y, int gravity, int frame, bool angry = false)
    {
        var shell = angry ? AngryPurple : CrabRed;
        var claw = angry ? AngryClaw : CrabClaw;
        display.DrawRectangle(x - 2, y - 1, 5, 3, shell, shell);
        var step = frame % 12 < 6 ? 1 : 2;
        for (int side = -1; side <= 1; side += 2)
        {
            display.SetPixel(x + side, y - 2 * gravity, Color.White);
            display.SetPixel(x + side * 3, y - gravity, claw);
            display.SetPixel(x + side * 3, y - 2 * gravity, claw);
            display.SetPixel(x + side * step, y + 2 * gravity, shell);
        }
        display.SetPixel(x, y, Shadow);
    }

    private void DrawBubble(IDisplay display, Bubble b)
    {
        int x = (int)MathF.Round(b.X), y = (int)MathF.Round(b.Y);
        if (b.Catch is Crab crab) DrawCrab(display, x, y, crab.Gravity, tick / 3, crab.Angry);
        var rim = b.Flash > 0 ? Color.White
            : b.Expiring && tick % 8 < 4 ? Gold
            : b.PopIn >= 0 ? Color.White
            : Foam;
        var radius = b.Floating ? 3 : 2;
        display.DrawCircle(x, y, radius, rim);
        display.SetPixel(x - 1, y - radius + 1, Color.White);
    }

    private void DrawPearl(IDisplay display, Pearl pearl)
    {
        if (pearl.Age > Pearl.Life - 30 && tick % 6 < 3) return;
        int x = (int)MathF.Round(pearl.X), y = (int)MathF.Round(pearl.Y) - (tick % 24 < 12 ? 1 : 0);
        var big = pearl.Value >= 400;
        var body = big ? Gold : Color.FromArgb(232, 228, 255);
        display.DrawRectangle(x - 1, y - 1, 3, 3, body, body);
        display.SetPixel(x, y - 2, body);
        display.SetPixel(x, y + 2, body);
        display.SetPixel(x - 2, y, body);
        display.SetPixel(x + 2, y, body);
        display.SetPixel(x - 1, y - 1, Color.White);
    }

    // A dark whirlpool: three arms spiralling round a deep blue eye.
    private void DrawUndertow(IDisplay display, Undertow w)
    {
        int cx = (int)MathF.Round(w.X), cy = (int)MathF.Round(w.Y);
        display.DrawCircle(cx, cy, 4, Color.FromArgb(18, 30, 80));
        for (int arm = 0; arm < 3; arm++)
        for (int r = 1; r <= 4; r++)
        {
            var angle = tick * 0.35f + arm * 2.094f + r * 0.7f;
            var color = r == 4 ? Color.White : r >= 2 ? Color.FromArgb(120, 170, 255) : UndertowBlue;
            display.SetPixel(cx + (int)MathF.Round(MathF.Cos(angle) * r), cy + (int)MathF.Round(MathF.Sin(angle) * r), color);
        }
        display.SetPixel(cx, cy, Color.FromArgb(10, 16, 50));
    }

    private static char SpritePixel(Axolotl p, int x, int y)
    {
        var col = 3 + (x - (int)MathF.Round(p.X)) * p.Facing;
        var row = 3 + (y - (int)MathF.Round(p.Y)) * p.Gravity;
        return col is >= 0 and < 7 && row is >= 0 and < 7 ? AxolotlSprite[row][col] : '.';
    }

    private void DrawPlayers(IDisplay display)
    {
        foreach (var p in Players)
        {
            int cx = (int)MathF.Round(p.X), cy = (int)MathF.Round(p.Y);
            bool first = p == Players[0];
            var body = PlayerColor(p);
            var pale = first ? Color.Honeydew : Color.LightCyan;
            bool blink = p.Protection > 0 && tick % 6 < 3;
            for (int y = cy - 3; y <= cy + 3; y++)
            for (int x = cx - 3; x <= cx + 3; x++)
            {
                if (y is < 0 or > 63) continue;
                var part = SpritePixel(p, x, y);
                if (part == '.') continue;
                if (!first)
                {
                    var under = SpritePixel(Players[0], x, y);
                    // Keep both faces and interleave only pixels occupied by both bodies.
                    if (under == 'e' || (under != '.' && part != 'e' && ((x + y) & 1) == 0)) continue;
                }
                var color = part switch {
                    'e' => Shadow, 'f' => Gill, 'm' => pale, 'v' => pale,
                    't' => first ? Color.SeaGreen : Color.SteelBlue, _ => blink ? pale : body
                };
                display.SetPixel(x, y, color);
            }
        }
    }

    private void DrawSeat(IDisplay view, Color color)
    {
        for (int i = 0; i < 3; i++)
            view.DrawRectangle(3 + 4 * i, 61, 3, 2, i < Hearts ? color : Shadow, i < Hearts ? color : Shadow);
        // A strip along each seat's edge, one pixel a room: cleared, current, still to come.
        for (int i = 0; i < Grotto.Rooms.Length; i++)
            view.SetPixel(60 - Grotto.Rooms.Length + i, 62, i < Room ? ColorFx.Dim(Gold, 0.45f) : i == Room ? Gold : Shadow);
        if (hurryBanner > 0 && Stage == Phase.Playing)
        {
            view.DrawRectangle(14, 40, 36, 9, Color.Black, Color.Black);
            TinyFont.DrawCentered(view, 32, 42, tick % 8 < 4 ? AngryPurple : Color.White, "HURRY");
        }
        if (Stage is not (Phase.Intro or Phase.Results)) return;
        view.DrawRectangle(2, 30, 60, 28, Shadow, Color.Black);
        if (Stage == Phase.Intro && Room == 0)
        {
            TinyFont.DrawCentered(view, 32, 32, color, Here.Name);
            TinyFont.DrawCentered(view, 32, 39, Green, "GREEN JUMP");
            TinyFont.DrawCentered(view, 32, 46, Blue, "BLUE BUBBLE");
            TinyFont.DrawCentered(view, 32, 53, Gold, "HOLD TO BOUNCE");
        }
        else if (Stage == Phase.Intro)
        {
            TinyFont.DrawCentered(view, 32, 36, Gold, $"ROOM {Room + 1}");
            TinyFont.DrawCentered(view, 32, 46, color, Here.Name);
        }
        else
        {
            var title = Hearts == 0 ? "GAME OVER" : Room < Grotto.Rooms.Length - 1 ? "ROOM CLEAR"
                : Players.Length > 1 ? "TEAM WINS" : "GROTTO CLEAR";
            TinyFont.DrawCentered(view, 32, 36, color, title);
            TinyFont.DrawCentered(view, 32, 46, Gold, $"SCORE {Score}");
        }
    }
}
