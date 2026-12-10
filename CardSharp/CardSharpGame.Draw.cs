using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace CardSharp;

public sealed partial class CardSharpGame
{
    // The top six rows hold the score; the table scrolls in the 58 rows below.
    internal const int HudHeight = 6, ViewHeight = 64 - HudHeight;
    private static readonly Color Gold = Color.FromArgb(255, 190, 60);
    private static readonly Color Rail = Color.FromArgb(52, 74, 128);
    private static readonly Color Felt = Color.FromArgb(10, 34, 22);
    private static readonly Color Shadow = Color.FromArgb(20, 28, 48);
    private static readonly Color P1Color = Color.FromArgb(80, 220, 150);
    private static readonly Color P2Color = Color.FromArgb(240, 120, 200);
    private static readonly Color CardFace = Color.FromArgb(150, 145, 130);
    private static readonly Color CardRed = Color.FromArgb(210, 30, 40);
    private static readonly Color CardBlack = Color.FromArgb(20, 30, 90);

    private static readonly string[] CardLetters = { "A", "K", "Q", "J" };
    private static Color CardInk(int i) => i % 2 == 0 ? CardBlack : CardRed;
    private static Color BumperColor(int i) => i switch { 0 => Color.FromArgb(60, 150, 255), 1 => Color.FromArgb(255, 80, 70), _ => Gold };

    // Spades, hearts, diamonds, clubs: one per top lane.
    private static readonly string[][] Suits =
    {
        new[] { "..#..", ".###.", "#####", "..#..", ".###." },
        new[] { ".#.#.", "#####", "#####", ".###.", "..#.." },
        new[] { "..#..", ".###.", "#####", ".###.", "..#.." },
        new[] { "..#..", "##.##", "#####", "..#..", ".###." },
    };
    private static Color SuitColor(int i) => i is 1 or 2 ? Color.FromArgb(240, 50, 60) : Color.FromArgb(190, 200, 230);

    public void Draw(IDisplay display)
    {
        // The table turns to face whoever is shooting.
        var screen = Current == 1 ? new RotatedDisplay(display) : display;
        // Shake sets its own view's offset, so the camera scroll sits in a second view inside it.
        var shaken = new OffsetDisplay(screen);
        shake.Apply(shaken);
        var field = new OffsetDisplay(shaken, 0, HudHeight - (int)MathF.Round(camera));
        DrawTable(field);
        particles.Draw(field);
        foreach (var r in rings) r.Draw(field);
        if (Stage is Phase.Play or Phase.Plunge)
        {
            Ball.Trail.Draw(field, Color.SkyBlue);
            field.DrawRectangle((int)MathF.Round(Ball.X - 0.5f), (int)MathF.Round(Ball.Y - 0.5f), 2, 2, Color.White, Color.White);
        }
        DrawHud(screen);
        if (banner > 0 || Stage == Phase.Turn) DrawBanner(screen);
    }

    private void DrawTable(IDisplay d)
    {
        for (var i = 1; i < Table.Arch.Count; i++)
            d.DrawLine((int)MathF.Round(Table.Arch[i - 1].X), (int)MathF.Round(Table.Arch[i - 1].Y),
                (int)MathF.Round(Table.Arch[i].X), (int)MathF.Round(Table.Arch[i].Y), Rail);
        d.DrawLine(2, 24, 2, Table.Height, Rail);
        d.DrawLine(61, 24, 61, Table.Height, Rail);
        d.DrawLine((int)Table.LaneDividerX, 32, (int)Table.LaneDividerX, Table.Height, Rail);
        d.DrawLine(Table.Deflector.X0, Table.Deflector.Y0, Table.Deflector.X1, Table.Deflector.Y1, Color.Silver);

        // Top lanes: posts, and a suit in each lane that lights when the ball rolls through.
        foreach (var x in Table.PostX) d.DrawLine(x, 13, x, 18, Color.Silver);
        var up = Players[Current];
        for (var lane = 0; lane < 4; lane++)
        {
            var lit = up.Suits[lane];
            var skill = Stage == Phase.Plunge && lane == skillLane && tick % 10 < 6;
            var color = skill ? Color.Cyan : lit ? SuitColor(lane) : ColorFx.Dim(SuitColor(lane), 0.18f);
            DrawGlyph(d, Suits[lane], Table.LaneCentres[lane] - 2, RollerY, color);
        }

        // Multiplier ladder down the middle: lit up to the current bonus.
        for (var m = 2; m <= 5; m++)
            d.SetPixel(28 + (m - 2) % 2, 48 + (m - 2) / 2 * 2, m <= Multiplier ? Color.Orange : Shadow);

        foreach (var b in Table.Bumpers)
        {
            var color = BumperColor(b.Index);
            var flash = b.Flash > 0;
            Disc(d, b.X0, b.Y0, 3, flash ? Color.White : ColorFx.Dim(color, 0.35f), flash ? color : ColorFx.Dim(color, 0.9f));
        }

        foreach (var card in Table.Cards)
        {
            var x = (int)card.X0 - 2;
            var y = (int)(Table.CardTop - 2);
            if (card.Active)
            {
                var royal = cardReset > 0 && tick % 6 < 3;
                d.DrawRectangle(x, y, 5, 7, royal ? Gold : CardFace, royal ? Gold : ColorFx.Dim(CardFace, 0.75f));
                TinyFont.Draw(d, x + 1, y + 1, CardInk(card.Index), CardLetters[card.Index]);
            }
            else
            {
                // A dropped card leaves its slot, and its letter glows faintly in the felt.
                d.DrawLine(x, y + 6, x + 4, y + 6, ColorFx.Dim(CardFace, 0.4f));
                TinyFont.Draw(d, x + 1, y + 1, ColorFx.Dim(CardInk(card.Index) == CardRed ? CardRed : Color.SteelBlue, 0.3f), CardLetters[card.Index]);
            }
        }

        foreach (var side in new[] { 0, 1 })
        {
            int X(int x) => side == 0 ? x : 57 - x;
            var sling = Table.Slings[side];
            var kick = sling.Flash > 0 ? Color.White : Color.FromArgb(220, 90, 40);
            d.DrawLine(X(7), 70, X(7), 80, Rail);
            d.DrawLine(X(7), 80, X(13), 84, Rail);
            d.DrawLine(X(7), 70, X(13), 84, kick);
            d.DrawLine(X(7), 85, (int)Table.HingeX[side], (int)Table.HingeY, Rail);
            DrawFlipper(d, side);
        }

        // Kickback lamp at the foot of the left outlane: an arrow pointing back up.
        var kickLamp = Players[Current].Kickback ? (tick % 20 < 14 ? Color.LightGreen : Color.Green) : Shadow;
        d.SetPixel(4, 98, kickLamp);
        d.DrawLine(3, 99, 5, 99, kickLamp);
        d.DrawLine(4, 100, 4, 102, kickLamp);

        // The plunger: a spring that squashes as it is drawn back.
        var rod = (int)MathF.Round(Table.PlungerY + 3 * Pull);
        for (var y = rod; y < Table.Height; y += 2) d.DrawLine(57, y, 59, y, Color.FromArgb(120, 120, 140));
        d.DrawLine(57, rod, 59, rod, Pull > 0.95f && tick % 4 < 2 ? Color.White : Gold);
        if (saver > 0 && Stage == Phase.Play && tick % 10 < 6)
            d.DrawLine(26, 100, 31, 100, Color.LightGreen);
    }

    private void DrawFlipper(IDisplay d, int side)
    {
        var lift = Table.Flippers[side].Lift;
        var (hx, hy) = Table.BladePoint(side, lift, 0);
        var (tx, ty) = Table.BladePoint(side, lift, 1);
        var color = Current == 0 ? P1Color : P2Color;
        var (x0, y0, x1, y1) = ((int)MathF.Round(hx), (int)MathF.Round(hy), (int)MathF.Round(tx), (int)MathF.Round(ty));
        d.DrawLine(x0, y0 + 1, x1, y1 + 1, ColorFx.Dim(color, 0.4f));
        d.DrawLine(x0, y0, x1, y1, color);
        d.DrawRectangle(x0 - 1, y0 - 1, 3, 3, color, Shadow);
    }

    private void DrawHud(IDisplay d)
    {
        d.DrawRectangle(0, 0, 64, HudHeight, Color.Black, Color.Black);
        var up = Players[Current];
        var color = Current == 0 ? P1Color : P2Color;
        var x = 0;
        if (Players.Length == 2)
        {
            TinyFont.Draw(d, 0, 0, color, (Current + 1).ToString());
            x = 5;
        }
        TinyFont.Draw(d, x, 0, Color.White, up.Score.ToString());
        if (Multiplier > 1) TinyFont.Draw(d, 44, 0, Color.Orange, "X" + Multiplier);
        // Balls left, counting the one in play, as dots at the right.
        for (var i = 0; i < up.BallsLeft + up.ExtraBalls; i++)
            d.DrawRectangle(62 - i * 3, 1, 2, 2, i >= up.BallsLeft ? Color.LightGreen : Gold, i >= up.BallsLeft ? Color.LightGreen : Gold);
        d.DrawLine(0, HudHeight - 1, 63, HudHeight - 1, Shadow);
    }

    private void DrawBanner(IDisplay d)
    {
        var text = banner > 0 ? bannerText : $"PLAYER {Current + 1}";
        var width = TinyFont.Width(text);
        var x = (64 - width) / 2;
        d.DrawRectangle(x - 2, 27, width + 4, 9, Color.FromArgb(40, 40, 60), Color.Black);
        TinyFont.Draw(d, x, 29, banner % 8 < 6 ? bannerColor : Color.White, text);
    }

    private static void DrawGlyph(IDisplay d, string[] rows, int x, int y, Color color)
    {
        for (var j = 0; j < rows.Length; j++)
        for (var i = 0; i < rows[j].Length; i++)
            if (rows[j][i] == '#') d.SetPixel(x + i, y + j, color);
    }

    private static void Disc(IDisplay d, float cx, float cy, int radius, Color edge, Color fill)
    {
        for (var y = -radius; y <= radius; y++)
        for (var x = -radius; x <= radius; x++)
        {
            var r = MathF.Sqrt(x * x + y * y);
            if (r > radius + 0.3f) continue;
            d.SetPixel((int)cx + x, (int)cy + y, r > radius - 0.8f ? edge : fill);
        }
    }
}
