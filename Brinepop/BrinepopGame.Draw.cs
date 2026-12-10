using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Brinepop;

// Drawn for a 64x64 LED panel: light is added, never painted over, so the scene is mostly dark
// with dim glows (caustics, bubble halos, tide water) and a few bright points. Nothing fills the
// whole screen brightly, which the box's power supply can't take.
public sealed partial class BrinepopGame
{
    // Facing right, feet down: frilled gills, a wide smile at the front, pale belly, tail behind.
    // The last row alternates while walking.
    private static readonly string[] AxolotlSprite =
        { "...f.f.", "..fbbbf", "..bbbeb", "t.bbbbm", "tbbvvvb", ".bbvvv.", ".b..b.." };
    private const string StrideRow = "..b..b.";
    private static readonly Color Green = Color.FromArgb(144, 235, 102), Blue = Color.FromArgb(104, 192, 255);
    private static readonly Color Gill = Color.FromArgb(255, 122, 172);
    private static readonly Color CrabRed = Color.FromArgb(240, 92, 52), CrabClaw = Color.FromArgb(255, 160, 90);
    private static readonly Color AngryPurple = Color.FromArgb(214, 70, 230), AngryClaw = Color.FromArgb(255, 150, 255);
    private static readonly Color UndertowBlue = Color.FromArgb(40, 90, 230);
    private static readonly Color Foam = Color.FromArgb(128, 232, 234);
    private static readonly Color Water = Color.FromArgb(0, 22, 58), WaterDeep = Color.FromArgb(0, 14, 40);
    private static readonly Color[] Stone =
    {
        Color.FromArgb(141, 123, 158), Color.FromArgb(81, 157, 146), Color.FromArgb(188, 127, 97),
        Color.FromArgb(96, 132, 196), Color.FromArgb(170, 150, 80)
    };
    // The rooms cycle through the stone colours.
    private Color StoneHere => Stone[Room % Stone.Length];
    private static readonly Color Shadow = Color.FromArgb(45, 53, 80);
    private static readonly Color Gold = Color.FromArgb(255, 209, 105);

    // Digits three pixels wide and four tall, to fit the four rows below the floor.
    private static readonly string[] Digits =
    {
        "111101101111", "010110010111", "110001010111", "111011001111", "101101111001",
        "111110001110", "100111101111", "111001010010", "111111101111", "111101111001"
    };

    private static Color PlayerColor(Axolotl p) => p.Gravity > 0 ? Green : Blue;

    public void Draw(IDisplay display)
    {
        var world = new OffsetDisplay(display);
        shake.Apply(world);
        DrawCaustics(world);
        DrawDrift(world);
        var gap = Here.Gap;
        foreach (var y in new[] { Grotto.Ceiling - 1, Grotto.Floor })
        {
            DrawShelf(world, new Shelf(0, y, gap.Left - 1));
            DrawShelf(world, new Shelf(gap.Right + 1, y, 63));
        }
        foreach (var shelf in Here.Shelves) DrawShelf(world, shelf);
        trails.Draw(world);
        foreach (var c in Crabs)
            if (!c.Trapped) DrawCrab(world, (int)MathF.Round(c.X), (int)MathF.Round(c.Y), c.Gravity, tick, c.Angry);
        foreach (var b in Bubbles) DrawBubble(world, b);
        foreach (var pearl in Pearls) DrawPearl(world, pearl);
        DrawPlayers(world);
        if (Whirlpool != null) DrawUndertow(world, Whirlpool);
        foam.Draw(world);
        shards.Draw(world);
        shardsUp.Draw(world);
        foreach (var ring in rings) ring.Draw(world);

        DrawEdges(display);
        DrawTide(display);
        var rotated = new RotatedDisplay(display);
        notes[0].Draw(display);
        notes[1].Draw(rotated);
        DrawSeat(display, Green);
        if (Players.Length > 1) DrawSeat(rotated, Blue);
    }

    // Faint caustics: a slowly shifting web of thin light lines, where two warped waves cross zero.
    private void DrawCaustics(IDisplay display)
    {
        var t = tick;
        for (int y = Grotto.Ceiling + 1; y < Grotto.Floor; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                var a = MathF.Sin(x * 0.23f + t * 0.04f + MathF.Sin(y * 0.19f + t * 0.03f) * 1.6f);
                var b = MathF.Sin(y * 0.29f - t * 0.035f + MathF.Sin(x * 0.16f - t * 0.02f) * 1.3f);
                var line = MathF.Abs(a + b);
                if (line > 0.16f) continue;
                var glow = 1 - line / 0.16f;
                display.SetPixel(x, y, Color.FromArgb(0, (int)(12 + 24 * glow), (int)(26 + 40 * glow)));
            }
        }
    }

    // Tiny bubbles drifting toward each seat's far side, weaving as they go.
    private void DrawDrift(IDisplay display)
    {
        for (int i = 0; i < 7; i++)
        {
            var span = Grotto.Floor - Grotto.Ceiling - 2;
            var travelled = (tick * (0.18f + 0.04f * (i % 3)) + i * 19) % span;
            var rising = i % 2 == 0 || Players.Length == 1;
            var y = rising ? Grotto.Floor - 1 - travelled : Grotto.Ceiling + 1 + travelled;
            var x = (i * 29 + 5) % 60 + 2 + MathF.Sin(tick * 0.08f + i) * 1.5f;
            display.SetPixel((int)MathF.Round(x), (int)MathF.Round(y), Color.FromArgb(34, 70, 84));
        }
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
        // Claws snap open and shut.
        var snap = frame % 16 < 8 ? 2 : 1;
        for (int side = -1; side <= 1; side += 2)
        {
            display.SetPixel(x + side, y - 2 * gravity, Color.White);
            display.SetPixel(x + side * 3, y - gravity, claw);
            display.SetPixel(x + side * 3, y - snap * gravity, claw);
            display.SetPixel(x + side * step, y + 2 * gravity, shell);
        }
        display.SetPixel(x, y, Shadow);
    }

    private void DrawBubble(IDisplay display, Bubble b)
    {
        int x = (int)MathF.Round(b.X), y = (int)MathF.Round(b.Y);
        // A crab about to break out rocks its bubble.
        if (b.Catch != null && b.Expiring) x += tick % 4 < 2 ? 1 : -1;
        var radius = b.Floating ? 3 : 2;
        // A dim ring just outside reads as glow on the LEDs and makes the bubble look round.
        if (b.Floating && b.PopIn < 0) display.DrawCircle(x, y, radius + 1, ColorFx.Dim(Foam, 0.16f));
        if (b.Catch is Crab crab) DrawCrab(display, x, y, crab.Gravity, tick / 3, crab.Angry);
        var rim = b.Flash > 0 ? Color.White
            : b.Expiring && tick % 8 < 4 ? Gold
            : b.PopIn >= 0 ? Color.White
            : Foam;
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
        // Now and then a four-point twinkle flares off it.
        var twinkle = (tick + pearl.Value / 10) % 36;
        if (twinkle < 6)
        {
            var reach = twinkle < 3 ? 3 : 4;
            var glint = ColorFx.Dim(Color.White, twinkle < 3 ? 0.9f : 0.4f);
            display.SetPixel(x, y - reach, glint);
            display.SetPixel(x, y + reach, glint);
            display.SetPixel(x - reach, y, glint);
            display.SetPixel(x + reach, y, glint);
        }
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

    private char SpritePixel(Axolotl p, int x, int y)
    {
        var col = 3 + (x - (int)MathF.Round(p.X)) * p.Facing;
        var row = 3 + (y - (int)MathF.Round(p.Y)) * p.Gravity;
        if (col is < 0 or >= 7 || row is < 0 or >= 7) return '.';
        // Legs swap while walking on something.
        if (row == 6 && p.Walk != 0 && p.Grounded && tick / 4 % 2 == 1) return StrideRow[col];
        return AxolotlSprite[row][col];
    }

    private Color PixelColor(Axolotl p, char part)
    {
        var first = p == Players[0];
        var body = PlayerColor(p);
        var pale = first ? Color.Honeydew : Color.LightCyan;
        // Each axolotl blinks every few seconds, out of step with the other.
        var eyeShut = (tick + (first ? 0 : 47)) % 110 < 3;
        return part switch
        {
            'e' => eyeShut ? body : Shadow,
            // The gills breathe: a slow pulse of brightness.
            'f' => ColorFx.Dim(Gill, 0.7f + 0.3f * MathF.Sin(tick * 0.14f + (first ? 0 : 2))),
            'm' => p.PuffTicks > 0 ? Foam : pale,
            'v' => pale,
            't' => first ? Color.SeaGreen : Color.SteelBlue,
            _ => p.Protection > 0 && tick % 6 < 3 ? pale : body
        };
    }

    private void DrawPlayers(IDisplay display)
    {
        foreach (var p in Players)
        {
            int cx = (int)MathF.Round(p.X), cy = (int)MathF.Round(p.Y);
            bool first = p == Players[0];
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
                display.SetPixel(x, y, PixelColor(p, part));
            }
        }
    }

    // The left and right screen edges: a flash for hits and big chains, a slow purple pulse while it's hurry time.
    private void DrawEdges(IDisplay display)
    {
        Color? color = null;
        if (edgeFlash > 0) color = ColorFx.Dim(edgeColor, Math.Min(1f, edgeFlash / 10f));
        else if (Stage == Phase.Playing && RoomTicks >= HurryAt)
            color = ColorFx.Dim(AngryPurple, 0.2f + 0.2f * MathF.Sin(tick * (Whirlpool != null ? 0.4f : 0.2f)));
        if (color is not { } c) return;
        for (int y = Grotto.Ceiling + 1; y < Grotto.Floor; y++)
        {
            display.SetPixel(0, y, c);
            display.SetPixel(63, y, c);
        }
    }

    // Between rooms the grotto floods from each seat's floor, then drains to show the next room.
    private void DrawTide(IDisplay display)
    {
        var cover = TideCover();
        if (cover <= 0) return;
        var reach = Players.Length > 1 ? cover * 34 : cover * 66;
        DrawWater(display, reach, fromBottom: true);
        if (Players.Length > 1) DrawWater(display, reach, fromBottom: false);
    }

    private void DrawWater(IDisplay display, float reach, bool fromBottom)
    {
        for (int x = 0; x < 64; x++)
        {
            var wave = MathF.Sin(x * 0.4f + tick * 0.3f) + 0.5f * MathF.Sin(x * 0.9f - tick * 0.2f);
            var depth = (int)MathF.Round(reach + wave);
            for (int d = 0; d < depth && d < 64; d++)
            {
                var y = fromBottom ? 63 - d : d;
                var color = d == depth - 1 ? Foam : d == depth - 2 ? ColorFx.Dim(Foam, 0.3f) : (x + y) % 2 == 0 ? Water : WaterDeep;
                display.SetPixel(x, y, color);
            }
        }
        // A few bubbles rising through it.
        for (int i = 0; i < 5; i++)
        {
            var d = (tick * 0.6f + i * 13) % Math.Max(1, reach - 2);
            var x = (i * 23 + 9) % 62 + 1;
            display.SetPixel(x, (int)(fromBottom ? 63 - d : d), ColorFx.Dim(Foam, 0.6f));
        }
    }

    private static void DrawNumber(IDisplay view, int right, int top, int value, Color color)
    {
        var text = Math.Min(value, 99999).ToString();
        var x = right - text.Length * 4 + 1;
        foreach (var ch in text)
        {
            var glyph = Digits[ch - '0'];
            for (int i = 0; i < 12; i++)
                if (glyph[i] == '1') view.SetPixel(x + i % 3, top + i / 3, color);
            x += 4;
        }
    }

    private void DrawSeat(IDisplay view, Color color)
    {
        // Hearts at the left of each seat's edge, the score beside them, then one pixel a room.
        for (int i = 0; i < MaxHearts; i++)
        {
            var lit = i < Hearts;
            if (!lit && i >= 3) continue;
            var c = lit ? (heartFlash > 0 && i == Hearts - 1 && tick % 6 < 3 ? Gold : color) : Shadow;
            view.DrawRectangle(1 + 3 * i, 61, 2, 2, c, c);
        }
        DrawNumber(view, 36, 60, ShownScore, ShownScore < Score ? Gold : ColorFx.Dim(Color.White, 0.75f));
        for (int i = 0; i < Grotto.Rooms.Length; i++)
            view.SetPixel(39 + i, 62, i < Room ? ColorFx.Dim(Gold, 0.45f) : i == Room ? Gold : Shadow);
        if (hurryBanner > 0 && Stage == Phase.Playing)
        {
            view.DrawRectangle(14, 40, 36, 9, Color.Black, Color.Black);
            TinyFont.DrawCentered(view, 32, 42, tick % 8 < 4 ? AngryPurple : Color.White, "HURRY");
        }
        // The card waits for the tide: it shows before the water rises and after it drains.
        if (Stage is not (Phase.Intro or Phase.Results) || TideCover() > 0) return;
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
            TinyFont.DrawCentered(view, 32, 34, color, title);
            if (Hearts > 0 && LastBonus > 0) TinyFont.DrawCentered(view, 32, 42, Foam, $"FAST +{LastBonus}");
            TinyFont.DrawCentered(view, 32, 50, Gold, $"{Score}");
        }
    }
}
